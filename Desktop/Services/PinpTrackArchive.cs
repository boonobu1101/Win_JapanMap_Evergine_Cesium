using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Win_AirMap.Models;
using Win_AirMap.Services;

namespace Win_JapanMap.Services;

// Called by a single serial worker. Keep only the decompression buffer between flights.
internal sealed class PinpTrackArchive
{
    private static readonly TimeSpan Gap = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(25);
    private byte[] buffer = [];

    internal IReadOnlyList<RenderedTrackPoint> Read(string folder, RenderedAircraft plane, DateTime until,
        CancellationToken token, DateTime? since = null)
    {
        token.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(plane.Key) || until <= DateTime.MinValue.AddDays(2) ||
            !Directory.Exists(folder)) return [];
        var limit = until.AddDays(-1);
        if (since > limit) limit = since.Value;
        if (limit > until) return [];

        var marker = Encoding.UTF8.GetBytes($"\"{plane.Key}\"");
        var result = new List<RenderedTrackPoint>();
        var flight = plane.RouteFlight;
        var registration = plane.Reg;
        var latest = until;
        var nextPoll = until;
        bool airborne = !plane.IsGround;
        try
        {
            foreach (var path in Archives(folder, until, limit))
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    // The recorder updates the newest ZIP in place. Never deny it write access.
                    using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var zip = new ZipArchive(file, ZipArchiveMode.Read);
                    foreach (var entry in zip.Entries.Where(e => e.FullName.StartsWith("polling/",StringComparison.Ordinal))
                                 .OrderByDescending(e => e.FullName,StringComparer.Ordinal))
                    {
                        token.ThrowIfCancellationRequested();
                        var name = entry.FullName.AsSpan("polling/".Length);
                        if (name.Length < 15 || !DateTime.TryParseExact(name[..15], "yyyyMMdd-HHmmss",
                                CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) || time > nextPoll) continue;
                        if (time < limit.AddSeconds(-1) || latest-time > Gap) return Finish();
                        nextPoll = time - Interval;
                        AircraftUpdate? fix;
                        try { fix = ReadFix(entry, marker, plane.Key); }
                        catch (JsonException) { continue; }
                        if (fix is not { Lat: >= -90 and <= 90, Lon: >= -180 and <= 180 } ||
                            fix.PositionTime < limit || fix.PositionTime > until ||
                            result.Count > 0 && fix.PositionTime >= latest) continue;
                        if (latest-fix.PositionTime > Gap || !Matches(ref flight,fix.Flight) ||
                            !Matches(ref registration,fix.Reg)) return Finish();

                        double lat = fix.Lat.Value, lon = fix.Lon.Value;
                        if (result.Count > 0 && GeoMath.DistanceNm(lat,lon,result[^1].Lat,result[^1].Lon) >
                            2 + (latest-fix.PositionTime).TotalHours * 850) return Finish();
                        latest = fix.PositionTime;
                        result.Add(new(lat,lon,fix.AltitudeFt,fix.IsGround == true,fix.VRateFtMin,latest));
                        if (fix.IsGround == true && airborne) return Finish();
                        if (fix.IsGround == false) airborne = true;
                    }
                }
                catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
                {
                    // An incomplete write can race the read. The gap rule still applies to older archives.
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return Finish();

        IReadOnlyList<RenderedTrackPoint> Finish()
        {
            token.ThrowIfCancellationRequested();
            result.Reverse();
            return result;
        }
    }

    private static bool Matches(ref string expected, string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return true;
        if (string.IsNullOrWhiteSpace(expected)) expected = value;
        return string.Equals(expected,value,StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> Archives(string folder, DateTime until, DateTime limit)
    {
        const string prefix = "aircraft-recordings-";
        // The day directory is based on the start of the recording window.
        for (var day = until.Date; day >= limit.Date.AddDays(-1); day = day.AddDays(-1))
        {
            var directory = Path.Combine(folder,day.ToString("yyyyMMdd",CultureInfo.InvariantCulture));
            if (!Directory.Exists(directory)) continue;
            foreach (var path in Directory.EnumerateFiles(directory,prefix+"*.zip").OrderDescending(StringComparer.Ordinal))
            {
                var name = Path.GetFileNameWithoutExtension(path);
                if (name.Length < prefix.Length+18 ||
                    !DateTime.TryParseExact(name.AsSpan(prefix.Length,13),"yyyyMMdd-HHmm",CultureInfo.InvariantCulture,
                        DateTimeStyles.None,out var start) || start > until) continue;
                if (TimeOnly.TryParseExact(name.AsSpan(prefix.Length+14),"HHmm",CultureInfo.InvariantCulture,
                        DateTimeStyles.None,out var end))
                {
                    var stop = start.Date + end.ToTimeSpan();
                    if (stop <= start) stop = stop.AddDays(1);
                    if (stop < limit) continue;
                }
                yield return path;
            }
        }
    }

    private AircraftUpdate? ReadFix(ZipArchiveEntry entry, byte[] marker, string key)
    {
        if (entry.Length is <= 0 or > 8_000_000) return null;
        int size = (int)entry.Length;
        if (buffer.Length < size) buffer = new byte[Math.Max(size, 1024 * 1024)];
        using var stream = entry.Open();
        var payload = buffer.AsSpan(0,size);
        stream.ReadExactly(payload);
        // The polling format uses flat update objects. Verify the key after the byte search
        // so an incidental match in a callsign cannot select another aircraft.
        int offset = 0;
        while (offset < payload.Length)
        {
            int index = payload[offset..].IndexOf(marker);
            if (index < 0) break;
            int match = offset+index;
            int begin = payload[..match].LastIndexOf((byte)'{');
            if (begin < 0) return null;
            var reader = new Utf8JsonReader(payload[begin..]);
            var fix = JsonSerializer.Deserialize<AircraftUpdate>(ref reader);
            if (fix?.Key == key) return fix;
            offset = match+marker.Length;
        }
        return null;
    }
}
