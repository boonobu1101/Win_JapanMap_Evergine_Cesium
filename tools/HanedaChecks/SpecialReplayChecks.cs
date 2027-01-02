using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Win_AirMap.Models;
using Win_AirMap.Services;
using Win_JapanMap;
using JapanFlightVisibility = Win_JapanMap.Aircraft.JapanFlightVisibility;
using Win_JapanMap.Services;

internal static partial class Program
{
    // Held-out days. The labels below are expectations, never inputs to the detector.
    private sealed record SpecialReplayCase(string Key, string Flight, params string[] Expected);

    private static void TestSpecialReplay(string root, string cache)
    {
        var history = new FlightRouteHistory();
        history.Load(root, new DateTime(2027, 1, 1), cache, default);
        var failures = new List<string>();
        Replay("20270101", 1600, 2245,
        [
            new("FR24:4334CBFF", "HD59", "oval", "return"),
            new("FR24:4334E768", "JL285"),
            new("FR24:4335193E", "BC177", "oval", "alternate:RJTT"),
            new("FR24:43353215", "JL137", "alternate:RJBB")
        ]);
        Replay("20270102", 1300, 2030,
        [
            new("FR24:433741DA", "NH1071", "return"),
            new("FR24:4337827C", "7C1603", "go:1", "go:2", "departed", "alternate:RJAA"),
            new("FR24:43378AA9", "NH1895", "go:1"),
            // Same flight numbers as the previous day, this time on their usual routes.
            new("FR24:4337541E", "JL256"),
            new("FR24:4337ACF9", "BC177"),
            new("FR24:4337CA9D", "JL137"),
            new("FR24:4337A3CF", "NH285"),
            new("FR24:4337A8C5", "NH638"),
            new("FR24:4337A7CF", "NH537")
        ]);
        Check(failures.Count == 0, "Special flight replay: " + string.Join("; ", failures));
        Console.WriteLine("PASS special flight holdout replay, 6 event flights and 7 controls");

        void Replay(string day, int start, int end, SpecialReplayCase[] cases)
        {
            var detector = new SpecialFlightDetector(history);
            var first = cases.ToDictionary(c => c.Key, _ => new Dictionary<string, DateTime>());
            var timeline = ReadSpecialReplay(Path.Combine(root, day), start, end, cases);
            foreach (var fix in timeline)
            {
                var plane = new RenderedAircraft
                {
                    Key = fix.Key, Flight = fix.Flight, Reg = fix.Reg, TypeCode = fix.TypeCode,
                    Lat = fix.Lat!.Value, Lon = fix.Lon!.Value, IsGround = fix.IsGround == true,
                    AltitudeFt = fix.AltitudeFt, GroundSpeedKt = fix.GroundSpeedKt,
                    TrackDeg = fix.TrackDeg, VRateFtMin = fix.VRateFtMin,
                    OriginAirportCode = fix.OriginAirportCode, DestinationAirportCode = fix.DestinationAirportCode,
                    ReceivedOrigin = fix.OriginAirportCode, ReceivedDestination = fix.DestinationAirportCode,
                    DivertedToAirportCode = fix.DivertedToAirportCode ?? ""
                };
                if (detector.Observe(plane, fix.PositionTime) is { } info &&
                    first[fix.Key].TryAdd(info.EventId, fix.PositionTime))
                    Console.WriteLine($"{day} {fix.PositionTime:HH:mm:ss} {plane.Flight} {info.EventId} {info.Caption}");
            }

            // Exercise the live application's interpolation, visibility and selection gates too.
            var repo = new AircraftRepository { GenerateLocalTrackPoints = false };
            repo.SetReferenceAirports(AirportTourPlanner.Airports.Select(a => new AirportReference(
                a.Code,a.Name,a.Latitude,a.Longitude,a.ElevationMeters,a.IataCode,AirportTourPlanner.GetAircraftRunwayPoints(a))));
            var app = new AppSettings { DisplayDelaySeconds = 20 };
            var displayed = new SpecialFlightDetector(history);
            var eligible = cases.ToDictionary(c => c.Key, _ => new HashSet<string>());
            var coastal = new HashSet<string>();
            var prior = new Dictionary<(string,string),DateTime>();
            var filter = new JapanFlightVisibility.FrameFilter();
            int at = 0;
            for (var now = timeline.First().PositionTime; now <= timeline.Last().PositionTime; now = now.AddSeconds(1))
            {
                while (at < timeline.Length && timeline[at].PositionTime <= now)
                    repo.MergeRange([timeline[at++]],app,now);
                var rows = filter.Filter(repo.BuildRenderedSnapshot(app,now,null,out _),false,0);
                foreach (var p in rows)
                {
                    if (!p.IsFresh(app.MaxAgeSeconds) || displayed.Observe(p,now) is not {} hit) continue;
                    if (GeoPreview.PickSpecial([p],_=>hit,prior,now,app.MaxAgeSeconds,null) == null) continue;
                    eligible[p.Key].Add(hit.EventId);
                    if (JapanOutline.Allows(p,20)) coastal.Add(p.Flight + "/" + hit.EventId);
                }
            }
            if (day == "20270101") Check(coastal.Contains("HD59/oval"), "Oval eligible with the default land filter");
            Console.WriteLine("Within 20 km of land: " + string.Join(", ",coastal));
            foreach (var sample in cases)
            {
                var points = timeline.Where(f => f.Key == sample.Key).ToArray();
                var actual = first[sample.Key];
                var picked = eligible[sample.Key];
                Console.WriteLine($"After interpolation and camera eligibility: {sample.Flight} [{string.Join(", ",picked)}]");
                foreach (var expected in sample.Expected)
                    if (!picked.Contains(expected)) failures.Add($"{sample.Flight} camera missing {expected}");
                foreach (var id in picked.Except(sample.Expected))
                    if (id != "hold" || !sample.Expected.Contains("oval")) failures.Add($"{sample.Flight} camera unexpected {id}");
                var name = $"{day} {sample.Flight} {sample.Key}";
                Console.WriteLine($"{name} fixes={points.Length} usual={history.Find(sample.Flight)?.Destination} events=[{string.Join(", ", actual.Keys)}]");
                if (points.Length < 500 || !points.Any(f => f.Flight == sample.Flight && !f.IsGround.GetValueOrDefault() && f.AltitudeFt > 3500))
                    failures.Add($"{name} incomplete recording");
                foreach (string id in sample.Expected)
                    if (!actual.ContainsKey(id)) failures.Add($"{name} missing {id}");
                foreach (string id in actual.Keys.Except(sample.Expected))
                    if (id != "hold" || !sample.Expected.Contains("oval")) failures.Add($"{name} unexpected {id}");
                var times = sample.Expected.Where(actual.ContainsKey).Select(id => actual[id]).ToArray();
                if (!times.SequenceEqual(times.Order()))
                    failures.Add($"{name} event order");
            }
        }
    }

    private static AircraftUpdate[] ReadSpecialReplay(string folder, int start, int end, SpecialReplayCase[] cases)
    {
        var markers = cases.Select(c => (c.Key, Pattern: Encoding.UTF8.GetBytes($"\"{c.Key}\""))).ToArray();
        var fixes = new Dictionary<(string Key, DateTime Time), AircraftUpdate>();
        var buffer = Array.Empty<byte>();
        foreach (string file in Directory.EnumerateFiles(folder, "aircraft-recordings-*.zip").Order())
        {
            int hhmm = int.Parse(Path.GetFileName(file).Split('-')[3]);
            if (hhmm < start || hhmm >= end) continue;
            using var zip = ZipFile.OpenRead(file);
            foreach (var entry in zip.Entries.Where(e => e.FullName.StartsWith("polling/", StringComparison.Ordinal) &&
                         e.Name.EndsWith(".json", StringComparison.Ordinal)).OrderBy(e => e.Name))
            {
                if (entry.Length > 8_000_000) throw new InvalidDataException(entry.FullName);
                if (entry.Length > buffer.Length) buffer = new byte[Math.Max((int)entry.Length, 1024 * 1024)];
                using var stream = entry.Open();
                var payload = buffer.AsSpan(0, (int)entry.Length);
                stream.ReadExactly(payload);
                // These archives contain flat update objects. Decode only the selected keys.
                foreach (var marker in markers)
                {
                    int pos = payload.IndexOf(marker.Pattern);
                    if (pos < 0) continue;
                    int begin = payload[..pos].LastIndexOf((byte)'{');
                    if (begin < 0) throw new InvalidDataException(entry.FullName);
                    var reader = new Utf8JsonReader(payload[begin..]);
                    var fix = JsonSerializer.Deserialize<AircraftUpdate>(ref reader);
                    if (fix is { Lat: not null, Lon: not null } && fix.Key == marker.Key && fix.PositionTime != default)
                        fixes.TryAdd((fix.Key, fix.PositionTime), fix);
                }
            }
        }
        return fixes.Values.OrderBy(f => f.PositionTime).ToArray();
    }
}
