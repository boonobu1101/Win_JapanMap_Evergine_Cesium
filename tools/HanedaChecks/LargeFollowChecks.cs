using Win_JapanMap.Services;
using Win_JapanMap.Settings;
using Win_AirMap.Models;

internal static partial class Program
{
    private static AirportTourSettings FollowWeights()
    {
        var cfg=new AirportTourSettings();
        cfg.NormalOrbit.EnableBit=cfg.FixedFollow.EnableBit=true;
        cfg.NormalOrbit.Weight=cfg.FixedFollow.Weight=1;
        cfg.Sunrise.EnableBit=cfg.Sunset.EnableBit=true;
        cfg.Sunrise.Weight=cfg.Sunset.Weight=3;
        foreach(var kind in Enum.GetValues<AircraftShotKind>()) cfg.Shot(kind).EnableBit=false;
        return cfg;
    }

    private static void TestSolarFollow()
    {
        var cfg=FollowWeights();
        var plane=new RenderedAircraft { Key="ANA793",TypeCode="B763" };
        const double lat=35.55, lon=139.78, height=9700;
        var day=new DateTimeOffset(2026,12,31,0,0,0,TimeSpan.FromHours(9));
        var events=Enumerable.Range(0,1440).Select(m=>SolarFollow.NearEvent(day.AddMinutes(m),lat,lon,height)).ToArray();
        Check(events[0]==null && events[720]==null,"No night or noon solar follow");
        foreach(bool rising in new[]{true,false})
        {
            var window=events.Where(e=>e?.Rising==rising).Select(e=>e!.Value).ToArray();
            Check(window.Length==60 && (window[30].Reference.Hour<12)==rising,"Exclusive one-hour solar window");
            foreach(int hour in new[]{0,12,23})
            {
                var preview=SolarFollow.Preview(day.AddHours(hour),lat,lon,height,rising);
                Check(preview.Rising==rising && Math.Abs((preview.Reference-window[30].Reference).TotalMinutes)<1,
                    "Preview at any time must find the requested event");
            }
            var sun=window[30];
            var random=new Random(793);
            int solar=0, orbit=0;
            for(int i=0;i<36000;i++)
            {
                var path=TourSelection.Draw(cfg,random,false,false,plane,sun)!.Value.Follow;
                if(path==null) orbit++;
                else if(path.Value.Sun==sun) solar++;
            }
            Check(Math.Abs(solar-21600)<500 && Math.Abs(orbit-7200)<500 && Math.Abs(28800-solar-orbit)<500,"Solar visit weights");
            for(int i=0;i<=1800;i++)
            {
                var time=sun.Reference.AddSeconds(i/60d);
                double longitude=lon+i*.00004;
                var pose=SolarFollow.Pose(time,1,lat,longitude,height);
                var actual=CommonGeoRenderer.FlightLighting.Sun(time,lat,longitude).Direction;
                Check(Math.Abs(pose.Yaw+Math.Atan2(actual.X,actual.Y))<1e-9 &&
                    pose==SolarFollow.Pose(time,10,lat,longitude,height),"Real sun position independent of shot time");
            }
            Console.WriteLine($"PASS solar {sun.Name} solar={solar}, orbit={orbit}, fixed={36000-solar-orbit}, 1800 frames");
        }
    }

    private static void TestLargeFollow()
    {
        TestSolarFollow();
        TestCinematicShots();
        var cfg=FollowWeights();
        var plane=new RenderedAircraft { Key="ANA793",TypeCode="B763" };
        const int trials = 36000;
        var random = new Random(793);
        var directions = new int[9];
        double minPitch = 17, maxPitch = 0, minDistance = 700, maxDistance = 500;
        for (int i = 0; i < trials; i++)
        {
            if (TourSelection.Draw(cfg,random,false,false,plane,null)!.Value.Follow is not { } path) continue;
            Check(path.Direction is >= 0 and < 9 && path.Pitch is >= 0 and <= 17 &&
                path.Distance is >= 500 and <= 700, "Large follow random bounds");
            directions[path.Direction]++;
            minPitch = Math.Min(minPitch, path.Pitch);
            maxPitch = Math.Max(maxPitch, path.Pitch);
            minDistance = Math.Min(minDistance, path.Distance);
            maxDistance = Math.Max(maxDistance, path.Distance);
        }
        int chosen = directions.Sum();
        Check(Math.Abs(chosen - trials/2) < trials*.02, "Large follow / orbit probability");
        Check(directions.All(n => Math.Abs(n - chosen/9d) < chosen/90d), "Large follow nine directions");
        Check(minPitch < 1 && maxPitch > 16 && minDistance < 510 && maxDistance > 690,
            "Large follow pitch and distance variation");
        Check(LargeAircraftFollowPath.DurationSeconds == 90, "Large follow duration");

        for (int direction = 0; direction < 9; direction++)
        {
            var path = new LargeAircraftFollowPath(direction, 17d*direction/8, 500 + direction*25);
            var previous = path.Sample(0, 300);
            Check(Math.Abs(previous.Distance - 100000) < .001 && Math.Abs(previous.Pitch - 75) < .001,
                "Large follow aerial start");
            for (int frame = 1; frame <= 90*60; frame++)
            {
                double seconds = frame/60d;
                // Cross north during the hold to exercise the 360-to-0 heading wrap.
                double track = (300 + seconds*.8) % 360;
                var pose = path.Sample(seconds, track);
                if (seconds < 60)
                {
                    Check(pose.Distance <= previous.Distance && pose.Distance > path.Distance &&
                        pose.Pitch <= previous.Pitch && pose.Pitch >= path.Pitch, "Large follow descent");
                }
                else
                {
                    double relative = 180 - pose.Yaw*180/Math.PI - track;
                    Check(Math.Abs(Math.IEEERemainder(relative - 40*direction, 360)) < 1e-6 &&
                        Math.Abs(pose.Distance - path.Distance) < .001 && Math.Abs(pose.Pitch - path.Pitch) < 1e-6,
                        "Large follow fixed relative bearing, pitch and distance");
                }
                previous = pose;
            }
        }
        Console.WriteLine($"PASS large follow {chosen}/{trials}, directions {string.Join("/",directions)}, 60s approach + 30s hold");
    }
}
