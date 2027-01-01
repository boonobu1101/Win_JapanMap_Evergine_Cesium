using Win_JapanMap.Services;
using Win_JapanMap.Settings;

internal static partial class Program
{
    private static void TestAircraftZoom()
    {
        var rng = new Random(70102);
        var settings = new AirportTourSettings();
        var fixedPath = LargeAircraftFollowPath.Fixed(rng);
        var starts = new List<double>();
        for (int i = 0; i < 5000; i++)
        {
            var camera = new LargeAircraftView(settings, fixedPath, rng);
            double start = camera.Sample(0, 90).Distance;
            starts.Add(start);
            Check(start is >= 2000 and <= 100000 && camera.Sample(60,90).Distance == fixedPath.Distance &&
                camera.Sample(90,90).Distance == fixedPath.Distance, "Fixed approach and hold");
            // At the midpoint both paths have covered half their logarithmic span.
            Check(camera.Sample(30,90).Distance < fixedPath.Sample(30,90).Distance,
                "Smaller zoom change over the same 60 seconds");
        }
        starts.Sort();
        Check(starts[0]<2100 && starts[^1]>99000 && starts[2500] is >12500 and <16000, "Close start distribution");

        foreach (double side in new[] { 6000d, 12000, 50000 })
        {
            settings.LargeAircraftOrbitDistanceMeters = side;
            settings.LargeAircraftApproachSeconds = 20;
            foreach (double duration in new[] { 0d, 57 })
            {
                settings.StaySeconds = 380;
                settings.LargeAircraftOrbitSeconds = duration;
                var camera = new LargeAircraftView(settings, null, rng);
                double far = Math.Max(100000, 4 * side);
                double first = camera.Sample(0,0).Distance;
                Check(first >= 1.25 * side && first <= far && camera.Sample(20,0).Distance==side &&
                    camera.TotalSeconds==(duration==0 ? 380 : 77), "Normal approach limits and timing");
                double cycle = duration==0 ? 60 : duration/2;
                var peaks = new HashSet<double>();
                for (double end=20+cycle; end<=camera.TotalSeconds; end+=cycle)
                {
                    double peak=camera.Sample(end,0).Distance;
                    Check(peak is >=1200 and <=4500 && peaks.Add(peak) &&
                        Math.Abs(camera.Sample(end-cycle/2,0).Distance-800)<1e-6 &&
                        Math.Abs(camera.Sample(end-1e-4,0).Distance-peak)<.001 &&
                        Math.Abs(camera.Sample(end+1e-4,0).Distance-peak)<.001, "Independent, continuous orbit retreats");
                }
                Check(camera.Sample(0,180).Distance == first, "Preloaded distance matches live heading");
            }
        }

        foreach (bool rising in new[]{true,false})
        {
            var sun = LargeAircraftFollowPath.Solar(rng, new(DateTimeOffset.UnixEpoch, rising));
            var camera = new LargeAircraftView(settings, sun, rng);
            Check(camera.Sample(0,0).Distance is >=2000 and <100000 &&
                camera.Sample(60,0).Distance==sun.Distance, "Random solar approach");
        }
        foreach (var kind in Enum.GetValues<AircraftShotKind>())
        {
            var follow=LargeAircraftFollowPath.Cinematic(rng,480,settings.LargeAircraftOrbitDistanceMeters,kind);
            var camera=new LargeAircraftView(settings,follow,rng);
            var first=camera.Sample(0,70);
            var arrival=camera.Sample(60,70);
            Check(first.Distance is >=2000 and <=100000 && first.Distance>arrival.Distance &&
                arrival==follow.Sample(60,70) && camera.TotalSeconds==follow.TotalSeconds, "Cinematic approach "+kind);
            var last=first;
            for (int frame=1; frame<=camera.TotalSeconds*60; frame++)
            {
                double seconds=frame/60d;
                var pose=camera.Sample(seconds,70);
                Check(Math.Abs(Math.Log(pose.Distance/last.Distance))<.003 &&
                    (seconds>60 || pose.Distance<=last.Distance), "Continuous zoom "+kind);
                last=pose;
            }
            if (kind<=AircraftShotKind.Free)
                Check(camera.Sample(110,70).Distance==500 && camera.Sample(160,70).Distance is >=650 and <1200 &&
                    camera.Sample(210,70).Distance==500, "Cinematic retreat "+kind);
            if (kind is AircraftShotKind.HeadOn or AircraftShotKind.Overtake)
                Check(last.Distance is >=650 and <1200, "Pass retreat "+kind);
            if (kind==AircraftShotKind.PullAway)
                Check(last.Distance==2500000, "Dedicated national pull-away retained");
            Check(camera.Sample(0,70)==first, "Repeatable camera keyframes "+kind);
        }
        Console.WriteLine($"PASS random aircraft approaches, 5000 fixed median {starts[2500]:F0}m, repeated zooms and 15 shots at 60fps");
    }
}
