using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using Win_AirMap.Models;
using Win_AirMap.Services;
using Win_JapanMap.Aircraft;
using Win_JapanMap.Services;
using ObservedFix = Win_AirMap.Models.AircraftUpdate;

internal static partial class Program
{
    // One event per last moving report. Count recovery frames separately from missing reports.
    private sealed class LandingGap(ObservedFix anchor)
    {
        internal readonly ObservedFix Anchor = anchor;
        internal int Samples, Added, GroundSamples;
        internal DateTime GroundAt;
        internal double Lat, Lon, RollMetres;
        internal bool Outside, AlreadyGround;
        internal string Site = "";
    }

    // Natural gaps only. Both arms run the existing flight predictor with a 20 second delay.
    // The extra ZIPs provide warm-up and independent observations after the scored hour.
    private static void TestLandingPredictionReplay(string directory, string root, int hour)
    {
        var day=DateTime.ParseExact(new DirectoryInfo(root).Name,"yyyyMMdd",CultureInfo.InvariantCulture);
        var jst=day.AddHours(hour);
        var start=new DateTimeOffset(jst,TimeSpan.FromHours(9)).LocalDateTime;
        const int delay=20;
        var polls=new List<PredictionPoll>();
        for(int minute=-15;minute<=60;minute+=15)
        {
            var from=jst.AddMinutes(minute);
            var path=Path.Combine(root,$"aircraft-recordings-{from:yyyyMMdd}-{from:HHmm}-{from.AddMinutes(15):HHmm}.zip");
            using var archive=ZipFile.OpenRead(path);
            foreach(var entry in archive.Entries.Where(e=>e.FullName.StartsWith("polling/",StringComparison.Ordinal)))
            {
                using var stream=entry.Open();
                if(JsonSerializer.Deserialize<PredictionPoll>(stream) is not { Updates:{} updates } poll) continue;
                // Keep the ground reports and climb-outs as well as the approaches.
                var nearby=updates.Where(a=>a.Lat is >=23 and <=46 && a.Lon is >=122 and <=147 &&
                    a.AltitudeFt is <=12000).ToArray();
                polls.Add(poll with { Updates=nearby });
            }
        }
        polls.Sort((a,b)=>a.PollTime.CompareTo(b.PollTime));
        Check(polls.Count>0 && polls[0].PollTime<start.AddMinutes(-3) && polls[^1].PollTime>start.AddMinutes(63),
            "Incomplete landing replay coverage");
        var keys=polls.SelectMany(p=>p.Updates).Where(a=>a.AltitudeFt<=5000 && a.GroundSpeedKt>=45)
            .Select(a=>a.Key).ToHashSet();
        polls=polls.Select(p=>p with { Updates=p.Updates.Where(a=>keys.Contains(a.Key)).ToArray() }).ToList();
        var sites=AirportTourPlanner.Airports.Select(a=>new AirportReference(a.Code,a.Name,a.Latitude,a.Longitude,
            a.ElevationMeters,a.IataCode,AirportTourPlanner.GetAircraftRunwayPoints(a),LandingAltitudeProfileCatalog.SlopeFor(a.Code))
            { LandingRunways=LandingAltitudeProfileCatalog.RunwaysFor(a.Code) }).ToArray();
        var paths=sites.SelectMany(s=>s.LandingRunways.Select(r=>new RunwayLandingPath(
            r.First,r.Second,r.WidthMeters,s.LandingSlopeFtPerNm,s.Code))).ToArray();
        AircraftRepository Repository(string suffix)
        {
            var repo=new AircraftRepository(new TrajectoryPatternStore(Path.Combine(directory,$"landing-{suffix}.csv")))
                {GenerateLocalTrackPoints=false};
            repo.SetReferenceAirports(sites);
            return repo;
        }
        static AppSettings Settings(bool landing)=>new()
        {
            CenterLat=35.5536, CenterLon=139.7856, RadiusNm=120, FetchRadiusMultiplier=3,
            E190AircraftBlockEnableBit=true, EnableHelicopterRegistrationWildcardBlock=true, EnableBroadHelicopterBlock=true,
            DisplayDelaySeconds=20, EnableInterpolation=true, EnableEnhancedInterpolation=true,
            MaxAgeSeconds=120, ShowTrails=false, ShowGround=true, HideGroundTest=true,
            EnableFlightAwareScheduleFilter=false, LandingAltitudeInterpolationEnableBit=true,
            RunwayLandingCorrectionEnableBit=true, FlightPrediction={ EnableBit=true }, LandingPrediction={ EnableBit=landing }
        };
        var off=Repository("off");
        var on=Repository("on");
        var before=Settings(false);
        var after=Settings(true);
        static bool Visible(RenderedAircraft a)=>a.PositionOpacity>0 && JapanFlightVisibility.ShouldShow(a,false)
            && JapanAircraftClassifier.ShouldShow(a);
        var anchors=new Dictionary<string,ObservedFix>();
        var gaps=new Dictionary<(string Key,DateTime Anchor),LandingGap>();
        var approaches=new HashSet<string>();
        int index=0, offGround=0, onGround=0;
        for(int t=-180;t<3600;t++)
        {
            var display=start.AddSeconds(t);
            var now=display.AddSeconds(delay);
            while(index<polls.Count && polls[index].PollTime<=now)
            {
                var p=polls[index++];
                off.MergeRange(p.Updates,before,p.PollTime);
                on.MergeRange(p.Updates,after,p.PollTime);
                foreach(var fix in p.Updates)
                {
                    if(anchors.TryGetValue(fix.Key,out var last) && (last.PositionTime>=fix.PositionTime ||
                        (last.Lat==fix.Lat && last.Lon==fix.Lon && last.IsGround==fix.IsGround))) continue;
                    anchors[fix.Key]=fix;
                }
            }
            var reference=off.BuildRenderedSnapshot(before,now).Where(Visible).ToDictionary(a=>a.Key);
            var current=on.BuildRenderedSnapshot(after,now);
            if(t<0) continue;
            foreach(var a in reference.Values)
            {
                if(a.DisplayState==AircraftDisplayState.FinalApproach) approaches.Add(a.Key);
                if(a.IsPositionEstimated && a.IsGround) offGround++;
            }
            foreach(var a in current)
            {
                if(!Visible(a) || !a.IsPositionEstimated) continue;
                if(a.IsGround) onGround++;
                // Do not count the built-in smoothing after a new report as a forecast.
                if (!a.IsLandingForecast) continue;
                if(!anchors.TryGetValue(a.Key,out var last) || last.PositionTime>=display) continue;
                reference.TryGetValue(a.Key,out var original);
                if(original!=null && a.IsGround==original.IsGround &&
                    Math.Abs(a.PositionOpacity-original.PositionOpacity)<.001 &&
                    Math.Abs((a.AltitudeFt??0)-(original.AltitudeFt??0))<1 &&
                    GeoMath.DistanceNm(a.Lat,a.Lon,original.Lat,original.Lon)*1852<1) continue;
                var id=(a.Key,last.PositionTime);
                if(!gaps.TryGetValue(id,out var gap)) gaps[id]=gap=new LandingGap(last);
                gap.Samples++;
                if(original==null) gap.Added++;
                if(!a.IsGround) continue;
                if(gap.GroundSamples++==0)
                {
                    gap.GroundAt=display;
                    gap.AlreadyGround=last.IsGround==true || original?.IsGround==true;
                    gap.Lat=a.Lat;
                    gap.Lon=a.Lon;
                    gap.Site=sites.MinBy(s=>GeoMath.DistanceNm(a.Lat,a.Lon,s.Latitude,s.Longitude))!.Code;
                }
                gap.RollMetres=Math.Max(gap.RollMetres,1852*GeoMath.DistanceNm(gap.Lat,gap.Lon,a.Lat,a.Lon));
                gap.Outside |= !paths.Any(path=>
                {
                    var pos=path.Project(a.Lat,a.Lon);
                    return pos.AlongNm>=0 && pos.AlongNm<=path.LengthNm && pos.CrossNm<=path.SurfaceWidthNm;
                });
            }
        }

        // Compare raw, newly received positions only. A later ground fix confirms landing in
        // the vicinity, not the exact instant or position of touchdown. Do not relabel no-data as success.
        var contacts=gaps.Values.Where(g=>g.GroundSamples>0).ToArray();
        var evidence=polls.SelectMany(p=>p.Updates.Select(f=>(p.PollTime,ObservedFix:f))).ToLookup(r=>r.ObservedFix.Key);
        string Outcome(LandingGap gap)
        {
            var following=evidence[gap.Anchor.Key]
                .Where(r=>r.PollTime>gap.GroundAt.AddSeconds(delay) && r.PollTime<=gap.GroundAt.AddSeconds(delay+180))
                .Select(r=>r.ObservedFix).Where(f=>f.PositionTime>gap.GroundAt && f.PositionTime<=gap.GroundAt.AddSeconds(180)
                    && (f.Lat!=gap.Anchor.Lat || f.Lon!=gap.Anchor.Lon))
                .DistinctBy(f=>f.PositionTime).OrderBy(f=>f.PositionTime);
            double elevation=sites.First(s=>s.Code==gap.Site).ElevationMeters/.3048;
            bool any=false;
            foreach(var f in following)
            {
                any=true;
                if(f.IsGround==true && GeoMath.DistanceNm(gap.Lat,gap.Lon,f.Lat!.Value,f.Lon!.Value)<3) return "ground";
                if(f.IsGround==false && f.AltitudeFt>elevation+500 && (f.VRateFtMin>300 ||
                    f.AltitudeFt>gap.Anchor.AltitudeFt+300)) return "climb";
            }
            return any ? "other" : "unknown";
        }
        var touchdown=contacts.Where(g=>!g.AlreadyGround && g.Anchor.IsGround==false).ToArray();
        var rollout=contacts.Where(g=>g.AlreadyGround).ToArray();
        Console.WriteLine($"FR24 {jst:yyyy-MM-dd HH}:00 JST, 1h, 1Hz, 20s delay, flight prediction ON, approaches={approaches.Count}");
        Console.WriteLine($"Estimated ground aircraft-seconds incl. recovery OFF={offGround} ON={onGround}");
        Console.WriteLine($"Changed natural gaps={gaps.Count} keys={gaps.Keys.Select(g=>g.Key).Distinct().Count()} " +
            $"no_ground={gaps.Count-contacts.Length} contact_anchor_unknown={contacts.Length-touchdown.Length-rollout.Length} " +
            $"changed_s={gaps.Values.Sum(g=>g.Samples)} previously_hidden_s={gaps.Values.Sum(g=>g.Added)}");
        foreach(var (name,set) in new[]{("air_to_ground",touchdown),("already_ground",rollout)})
        {
            var outcomes=set.Select(g=>(Gap:g,Status:Outcome(g))).ToArray();
            Console.WriteLine($"{name} gaps={set.Length} keys={set.Select(g=>g.Anchor.Key).Distinct().Count()} " +
                $"ground_s={set.Sum(g=>g.GroundSamples)} " +
                $"roll_gt30m={set.Count(g=>g.RollMetres>30)} outside_runway={set.Count(g=>g.Outside)} " +
                string.Join(" ",new[]{"ground","climb","other","unknown"}.Select(s=>$"{s}={outcomes.Count(x=>x.Status==s)}")));
            foreach(var (g,status) in outcomes.OrderByDescending(x=>x.Gap.Outside || x.Status=="climb")
                .ThenByDescending(x=>x.Gap.RollMetres).Take(5))
                Console.WriteLine($"{g.Site} {g.Anchor.Flight} {g.GroundAt.ToUniversalTime().AddHours(9):HH:mm:ss} JST " +
                    $"anchor_age={(g.GroundAt-g.Anchor.PositionTime).TotalSeconds:F1}s ground_s={g.GroundSamples} " +
                    $"roll={g.RollMetres:F0}m outside={g.Outside} follow={status}");
        }
        Check(approaches.Count>0,"No arrival coverage in replay");
        Console.WriteLine("PASS Landing prediction replay completed");
    }
}
