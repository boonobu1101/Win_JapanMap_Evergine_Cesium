using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using Win_AirMap.Services;

namespace Win_JapanMap.Services;

// Only observations made before the flight day may contribute to its usual route.
// The archive is never changed. Cache daily endpoints, not positions or complete feeds.
internal sealed class FlightRouteHistory
{
    internal sealed record Route(string Flight, string Origin, string Destination);
    private volatile Dictionary<string, Route> routes = new();
    internal Route? Find(string flight) => routes.GetValueOrDefault(flight);

    internal void Learn(IEnumerable<Route[]> days)
    {
        var result = new Dictionary<string, Route>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in days.SelectMany(d => d).GroupBy(r => r.Flight, StringComparer.OrdinalIgnoreCase))
        {
            var top = group.GroupBy(r => r.Destination).MaxBy(g => g.Count())!;
            if (top.Count() < 3 || top.Count() * 5 < group.Count() * 4) continue;
            var origins = top.Where(r => r.Origin.Length > 0).GroupBy(r => r.Origin).MaxBy(g => g.Count());
            string origin = origins != null && origins.Count() >= 3 && origins.Count() * 5 >= top.Count(r => r.Origin.Length > 0) * 4
                ? origins.Key : "";
            result[group.Key] = new(group.Key, origin, top.Key);
        }
        routes = result;
    }

    internal void Load(string folder, DateTime before, string cache, CancellationToken token)
    {
        if (!Directory.Exists(folder)) return;
        var days = new List<Route[]>();
        foreach (var dir in Directory.EnumerateDirectories(folder)
            .Where(d => DateTime.TryParseExact(Path.GetFileName(d), "yyyyMMdd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var date) && date < before.Date && date >= before.Date.AddDays(-60))
            .OrderDescending().Take(24))
        {
            token.ThrowIfCancellationRequested();
            var files = new DirectoryInfo(dir).GetFiles("aircraft-recordings-*.zip").OrderBy(f => f.Name).ToArray();
            if (files.Length == 0) continue;
            try
            {
                var path = Path.Combine(cache, Path.GetFileName(dir) + ".json");
                var stamp = $"{dir}|{files.Length}|{files.Sum(f => f.Length)}|{files.Max(f => f.LastWriteTimeUtc.Ticks)}";
                var data = ReadCache(path, stamp);
                if (data == null)
                {
                    data = ReadDay(files, token);
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        Directory.CreateDirectory(cache);
                        File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(new Daily(stamp, data)));
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                }
                days.Add(data);
                if (days.Count >= 3) Learn(days);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
            {
                // A damaged archive must not make a partial route authoritative.
                continue;
            }
        }
    }

    private sealed record Daily(string Stamp, Route[] Routes);
    private static Route[]? ReadCache(string path, string stamp)
    {
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<Daily>(File.ReadAllBytes(path)) is {} data &&
                data.Stamp == stamp && data.Routes != null && data.Routes.All(r => r is { Flight: not null, Origin: not null, Destination: not null }))
                return data.Routes;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return null;
    }

    private sealed class Trip
    {
        internal string? Origin, Destination;
        internal bool Airborne;
    }

    private sealed record Poll(Fix[]? Updates);
    private sealed record Fix(string Key, string Flight, double? Lat, double? Lon, double? AltitudeFt, bool? IsGround);

    private static Route[] ReadDay(FileInfo[] files, CancellationToken token)
    {
        var trips = new Dictionary<(string Key, string Flight), Trip>();
        foreach (var file in files)
        {
            token.ThrowIfCancellationRequested();
            using var zip = ZipFile.OpenRead(file.FullName);
            // One sample per two minutes suffices for airport endpoints.
            DateTime last = DateTime.MinValue;
            foreach (var entry in zip.Entries.Where(e => e.FullName.StartsWith("polling/", StringComparison.Ordinal))
                         .OrderBy(e => e.Name))
            {
                if (entry.Name.Length < 15 || !DateTime.TryParseExact(entry.Name.AsSpan(0,15), "yyyyMMdd-HHmmss",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) || (time-last).TotalSeconds < 120 ||
                    entry.Length > 8_000_000) continue;
                token.ThrowIfCancellationRequested();
                last = time;
                using var stream = entry.Open();
                if (JsonSerializer.Deserialize<Poll>(stream)?.Updates is not {} updates) continue;
                foreach (var p in updates)
                {
                    if (string.IsNullOrWhiteSpace(p.Flight) || string.IsNullOrWhiteSpace(p.Key) ||
                        p.Lat is not {} lat || p.Lon is not {} lon) continue;
                    var id = (p.Key,p.Flight);
                    if (!trips.TryGetValue(id, out var trip)) trips.Add(id, trip = new());
                    if (p.AltitudeFt >= 3500 && p.IsGround != true)
                    {
                        trip.Airborne = true;
                        trip.Destination = null;
                    }
                    else if ((p.IsGround == true || p.AltitudeFt < 3000) && Nearest(lat,lon,6) is {} ap &&
                        (p.IsGround == true || p.AltitudeFt - ap.ElevationMeters / .3048 < 1300))
                    {
                        if (!trip.Airborne) trip.Origin ??= ap.Code;
                        else trip.Destination = ap.Code;
                    }
                }
            }
        }
        return trips.Where(t => t.Value.Destination != null && t.Value.Destination != t.Value.Origin)
            .Select(t => new Route(t.Key.Flight, t.Value.Origin ?? "", t.Value.Destination!))
            .GroupBy(r => r.Flight).Where(g => g.Count() == 1).Select(g => g.First()).ToArray();
    }

    internal static TourAirport? Nearest(double lat, double lon, double limitKm)
    {
        TourAirport? result = null;
        foreach (var a in AirportTourPlanner.Airports)
        {
            if (Math.Abs(lat-a.Latitude)*110 > limitKm || Math.Abs(lon-a.Longitude)*70 > limitKm) continue;
            double km = GeoMath.DistanceNm(lat,lon,a.Latitude,a.Longitude)*1.852;
            if (km < limitKm) { limitKm = km; result = a; }
        }
        return result;
    }
}
