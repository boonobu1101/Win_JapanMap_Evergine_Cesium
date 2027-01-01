using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using Win_AirMap.Models;
using Win_AirMap.Services;
using Win_JapanMap.Aircraft;
using Win_JapanMap.Services;
using Update = Win_AirMap.Models.AircraftUpdate;

internal static partial class Program
{
    private sealed record PredictionPoll(DateTime PollTime, Update[] Updates);
    private readonly record struct PredictionPoint(double Lat, double Lon, string Flight, bool Final,
        bool Estimated, double Opacity);

    // Optional, offline A/B replay. No live settings, schedule lookups or network requests.
    // Use the same range as the original 20 s delay investigation, including the warm-up ZIP.
    private static void TestFlightPredictionReplay(string directory, string root)
    {
        var date = DateTime.ParseExact(new DirectoryInfo(root).Name, "yyyyMMdd", CultureInfo.InvariantCulture);
        var start = new DateTimeOffset(date.AddHours(22), TimeSpan.FromHours(9)).LocalDateTime;
        const int delay = 20;
        const int length = 89 * 60;
        var polls = new List<PredictionPoll>();
        for (int minute = -15; minute < 90; minute += 15)
        {
            var from = date.AddHours(22).AddMinutes(minute);
            var path = Path.Combine(root, $"aircraft-recordings-{date:yyyyMMdd}-{from:HHmm}-{from.AddMinutes(15):HHmm}.zip");
            using var archive = ZipFile.OpenRead(path);
            foreach (var entry in archive.Entries.Where(e => e.FullName.StartsWith("polling/", StringComparison.Ordinal)))
            {
                using var stream = entry.Open();
                if (JsonSerializer.Deserialize<PredictionPoll>(stream) is not { Updates: { } updates } p) continue;
                var low = updates.Where(a => a.Lat is >= 23 and <= 46 && a.Lon is >= 122 and <= 147 &&
                    a.AltitudeFt is <= 6500).ToArray();
                polls.Add(p with { Updates = low });
            }
        }
        polls.Sort((a,b) => a.PollTime.CompareTo(b.PollTime));
        var ids = polls.SelectMany(p => p.Updates).Where(a => a.GroundSpeedKt >= 70 && a.IsGround == false)
            .Select(a => a.Key).ToHashSet();
        polls = polls.Select(p => p with { Updates = p.Updates.Where(a => ids.Contains(a.Key)).ToArray() }).ToList();
        Check(polls.Count > 0 && polls[0].PollTime < start && polls[^1].PollTime >= start.AddSeconds(length+delay),
            "Incomplete FR24 holdout recordings");
        Console.WriteLine($"FR24 {date:yyyy-MM-dd} 22:00:00-23:28:59 JST display time, {polls.Count} polls incl. warmup, 20 s delay, 1 Hz");

        var sites = AirportTourPlanner.Airports.Select(a => new AirportReference(a.Code, a.Name, a.Latitude, a.Longitude,
            a.ElevationMeters, a.IataCode, AirportTourPlanner.GetAircraftRunwayPoints(a), LandingAltitudeProfileCatalog.SlopeFor(a.Code))
            { LandingRunways = LandingAltitudeProfileCatalog.RunwaysFor(a.Code) }).ToArray();
        AircraftRepository Repository(string name)
        {
            var repo = new AircraftRepository(new TrajectoryPatternStore(Path.Combine(directory,name+".csv")))
                { GenerateLocalTrackPoints = false };
            repo.SetReferenceAirports(sites);
            return repo;
        }
        AppSettings Settings(bool enabled) => new()
        {
            CenterLat=35.5536, CenterLon=139.7856, RadiusNm=120, FetchRadiusMultiplier=3,
            E190AircraftBlockEnableBit=true, EnableHelicopterRegistrationWildcardBlock=true, EnableBroadHelicopterBlock=true,
            DisplayDelaySeconds=delay, EnableInterpolation=true, EnableEnhancedInterpolation=true,
            MaxAgeSeconds=120, ShowTrails=false, ShowGround=true, HideGroundTest=true,
            EnableFlightAwareScheduleFilter=false, LandingAltitudeInterpolationEnableBit=true,
            RunwayLandingCorrectionEnableBit=true, FlightPrediction = { EnableBit=enabled }
        };

        // Keep non-final positions too, so a change of classification is not mistaken for a hidden aircraft.
        Dictionary<(string Key,int Time),PredictionPoint> Replay(bool enabled)
        {
            var settings = Settings(enabled);
            var repo = Repository(enabled ? "on" : "off");
            var result = new Dictionary<(string,int),PredictionPoint>();
            int index=0;
            for (int t=-180; t<length; t++)
            {
                var now = start.AddSeconds(t+delay);
                while (index < polls.Count && polls[index].PollTime <= now)
                {
                    var poll = polls[index++];
                    repo.MergeRange(poll.Updates,settings,poll.PollTime);
                }
                foreach (var a in repo.BuildRenderedSnapshot(settings,now))
                {
                    if (t<0 || a.PositionOpacity<=0 || !JapanFlightVisibility.ShouldShow(a,false) ||
                        !JapanAircraftClassifier.ShouldShow(a)) continue;
                    bool final = !a.IsGround && a.GroundSpeedKt >= 80 && a.DisplayState == AircraftDisplayState.FinalApproach;
                    result[(a.Key,t)] = new(a.Lat,a.Lon,a.Flight,final,a.IsPositionEstimated,a.PositionOpacity);
                }
            }
            return result;
        }
        var baseline = Replay(false);
        var predicted = Replay(true);
        static double Step(PredictionPoint a, PredictionPoint b) =>
            GeoMath.DistanceNm(a.Lat,a.Lon,b.Lat,b.Lon)*GeoMath.NauticalMileToMeters;

        // Measure a stop by elapsed intervals (four identical samples span three seconds).
        // Compare exactly the same timestamps separately, including points no longer shown.
        List<(string Key,int First,int Seconds)> Summary(string mode, Dictionary<(string Key,int Time),PredictionPoint> rows)
        {
            var stops = new List<(string Key,int First,int Seconds)>();
            int count=0, jumps=0, estimated=0, fading=0, planes=0;
            foreach (var group in rows.Where(r => r.Value.Final).GroupBy(r => r.Key.Key))
            {
                planes++;
                int run=0, previous=-2;
                PredictionPoint last=default;
                foreach(var (k,p) in group.OrderBy(r => r.Key.Time))
                {
                    count++;
                    if (p.Estimated) estimated++;
                    if (p.Opacity<1) fading++;
                    double step = k.Time==previous+1 ? Step(last,p) : -1;
                    if (step>250) jumps++;
                    if (step is >=0 and <.01) run++;
                    else
                    {
                        if (run>=3) stops.Add((group.Key,previous-run,run));
                        run=0;
                    }
                    previous=k.Time;
                    last=p;
                }
                if (run>=3) stops.Add((group.Key,previous-run,run));
            }
            Console.WriteLine($"{mode} final>=80kt keys={planes} samples={count} estimated={estimated} fading={fading} " +
                $"stops={stops.Count} stopped_s={stops.Sum(r=>r.Seconds)} long_10s={stops.Count(r=>r.Seconds>=10)} " +
                $"affected={stops.Select(r=>r.Key).Distinct().Count()} jumps_gt250m_s={jumps}");
            return stops;
        }
        var original = Summary("OFF",baseline);
        var updated = Summary("ON",predicted);
        int absent=0, changed=0, moving=0, still=0, fading=0;
        foreach (var stop in original)
        {
            int hidden=0, moved=0;
            for(int t=stop.First+1; t<=stop.First+stop.Seconds; t++)
            {
                if (!predicted.TryGetValue((stop.Key,t),out var p)) { absent++; hidden++; continue; }
                if (p.Opacity<1) fading++;
                if (!p.Final || !predicted.TryGetValue((stop.Key,t-1),out var prior)) changed++;
                else if (Step(prior,p)<.01) still++;
                else { moving++; moved++; }
            }
            string flight=baseline[(stop.Key,stop.First)].Flight;
            if (flight is "NH77" or "NH81" or "BC26")
                Console.WriteLine($"{flight} {start.AddSeconds(stop.First).ToUniversalTime().AddHours(9):HH:mm:ss} JST " +
                    $"OFF_stop_s={stop.Seconds} ON_moving_s={moved} absent_s={hidden}");
        }
        Console.WriteLine($"OFF stopped seconds on same ON timeline: moving={moving} still={still} absent={absent} " +
            $"changed_class_or_reappeared={changed} (of all visible: fading={fading})");
        Check(original.Count>0 && updated.Count<original.Count && moving>0,"Prediction replay stop regression");

        // One blind gap per aircraft. Keep only reports available through the pivot;
        // the next observed airborne point about 12 seconds later is for scoring only.
        var errors = new List<(double Held,double Linear,double Model)>();
        int attempted=0;
        var tracks = polls.SelectMany(p=>p.Updates.Select(a=>(p.PollTime,Fix:a))).GroupBy(r=>r.Fix.Key);
        foreach (var track in tracks)
        {
            var reports=track.DistinctBy(r=>r.Fix.PositionTime).ToArray();
            for(int i=3; i<reports.Length-1; i++)
            {
                var pivot=reports[i].Fix;
                int time=(int)Math.Round((pivot.PositionTime-start).TotalSeconds);
                if (!baseline.TryGetValue((track.Key,time),out var point) || !point.Final ||
                    pivot.IsGround!=false || pivot.GroundSpeedKt is not (>=80 and <=230) || pivot.TrackDeg==null ||
                    reports[i].PollTime>pivot.PositionTime.AddSeconds(delay) ||
                    (pivot.PositionTime-reports[i-3].Fix.PositionTime).TotalSeconds>30) continue;
                var truth=reports.Skip(i+1).Select(r=>r.Fix).FirstOrDefault(a=>
                    (a.PositionTime-pivot.PositionTime).TotalSeconds is >=11 and <=13 &&
                    a.IsGround==false && a.GroundSpeedKt>=80 && (a.Lat!=pivot.Lat || a.Lon!=pivot.Lon));
                if (truth==null) continue;
                attempted++;
                RenderedAircraft? Blind(double neuralWeight)
                {
                    var repo=Repository("blind");
                    var cfg=Settings(true);
                    cfg.FlightPrediction.NeuralWeightPercent=neuralWeight;
                    foreach (var (received,fix) in reports.Take(i+1).Where(r=>r.Fix.PositionTime<=pivot.PositionTime &&
                        (pivot.PositionTime-r.Fix.PositionTime).TotalSeconds<=90))
                        repo.MergeRange([fix],cfg,received);
                    for(int sec=0; sec<11; sec++) repo.BuildRenderedSnapshot(cfg,pivot.PositionTime.AddSeconds(delay+sec));
                    return repo.BuildRenderedSnapshot(cfg,truth.PositionTime.AddSeconds(delay)).SingleOrDefault();
                }
                var linear=Blind(0);
                var estimate=Blind(100);
                if (linear is { IsPositionEstimated:true, PositionOpacity:>0 } &&
                    estimate is { IsPositionEstimated:true, PositionOpacity:>0 })
                {
                    double metres(double lat,double lon)=>GeoMath.DistanceNm(lat,lon,truth.Lat!.Value,truth.Lon!.Value)*1852;
                    double lat=pivot.Lat!.Value,lon=pivot.Lon!.Value;
                    errors.Add((metres(lat,lon),metres(linear.Lat,linear.Lon),metres(estimate.Lat,estimate.Lon)));
                }
                break;
            }
        }
        Check(errors.Count>0,"No paired final approach predictions");
        static string Error(IEnumerable<double> values)
        {
            var sorted=values.Order().ToArray();
            return $"mean={sorted.Average():F1} median={sorted[sorted.Length/2]:F1} p95={sorted[(int)Math.Ceiling(sorted.Length*.95)-1]:F1}";
        }
        Console.WriteLine($"Blind 11-13s FR24 horizontal error m paired={errors.Count}/{attempted}; " +
            $"held {Error(errors.Select(e=>e.Held))}; NN0 {Error(errors.Select(e=>e.Linear))}; " +
            $"NN100 {Error(errors.Select(e=>e.Model))}");
        Console.WriteLine("PASS Flight prediction replay");
    }
}
