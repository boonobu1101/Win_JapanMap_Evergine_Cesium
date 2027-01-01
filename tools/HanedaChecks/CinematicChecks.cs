using Win_JapanMap.Services;

internal static partial class Program
{
    private static IEnumerable<LargeAircraftShot> CinematicExamples()
    {
        var random = new Random(738);
        var seen = new HashSet<(AircraftShotKind, int)>();
        for (int i=0; i<1000 && seen.Count<30; i++)
        {
            var shot = LargeAircraftFollowPath.Cinematic(random,410,12000).Shot!;
            if (seen.Add((shot.Kind, shot.Side))) yield return shot;
        }
        Check(seen.Count == 30, "All 15 shots in both directions");
    }

    private static void TestCinematicShots()
    {
        var random = new Random(350);
        var cfg=FollowWeights();
        cfg.NormalOrbit.Weight=cfg.FixedFollow.Weight=10;
        cfg.Sunrise.Weight=60;
        cfg.Shot(AircraftShotKind.Over).EnableBit=true;
        cfg.Shot(AircraftShotKind.Over).Weight=20;
        var plane=new Win_AirMap.Models.RenderedAircraft { Key="ANA793",TypeCode="B763",GroundSpeedKt=410 };
        var solar = SolarFollow.Preview(DateTimeOffset.UnixEpoch, 35, 140, 9800, true);
        foreach (bool dawn in new[] {false, true})
        {
            int[] counts = new int[4];
            for (int i=0; i<100000; i++)
            {
                var shot = TourSelection.Draw(cfg,random,false,false,plane,dawn ? solar : null)!.Value.Follow;
                counts[shot == null ? 0 : shot.Value.Sun != null ? 1 : shot.Value.Shot != null ? 2 : 3]++;
            }
            int[] expected = dawn ? [10000,60000,20000,10000] : [25000,0,50000,25000];
            Check(counts.Zip(expected).All(p => Math.Abs(p.First-p.Second)<650), "Cinematic selection mix");
            Console.WriteLine($"PASS cinematic dawn={dawn} orbit/sun/new/hold={string.Join('/',counts)}");
        }
        foreach (var shot in CinematicExamples())
        {
            var first = shot.Sample(0, 0);
            var arrival = shot.Sample(60, 0);
            Check(first.Distance == 100000 && first.Pitch == 75 && arrival.Distance == shot.StartDistance &&
                Math.Abs(arrival.Pitch - shot.StartPitch)<1e-6, "Aerial approach");
            var prev = first;
            for (int i=1; i<=shot.TotalSeconds*60; i++)
            {
                var p = shot.Sample(i/60d, 0);
                Check(p.Pitch is >= -70 and <= 88 && p.Distance is >= 500 and <= 2500000 &&
                    Math.Abs(Math.Log(p.Distance / prev.Distance)) < .003 &&
                    Math.Abs(p.Yaw-prev.Yaw)*180/Math.PI < .06 && Math.Abs(p.Pitch-prev.Pitch) < .04,
                    "Cinematic frame continuity");
                prev=p;
            }
            var midpoint = shot.Sample((60+shot.TotalSeconds)/2, 0);
            switch (shot.Kind)
            {
                case AircraftShotKind.Over: Check(midpoint.Pitch>79, "Upper arc"); break;
                case AircraftShotKind.Under: Check(midpoint.Pitch< -69, "Lower arc"); break;
                case AircraftShotKind.Front: Check(Math.Cos(midpoint.Yaw)< -.95, "Nose arc"); break;
                case AircraftShotKind.Back: Check(Math.Cos(midpoint.Yaw)> .95, "Tail arc"); break;
                case AircraftShotKind.Top: Check(prev.Pitch==88, "Top hold"); break;
                case AircraftShotKind.Belly: Check(prev.Pitch== -70, "Belly hold"); break;
                case AircraftShotKind.Overtake: Check(Math.Cos(prev.Yaw)< -.8, "Overtake"); break;
                case AircraftShotKind.HeadOn: Check(Math.Cos(prev.Yaw)> .9, "Head on"); break;
                case AircraftShotKind.Tail: Check(prev.Distance==500 && prev.Pitch==0, "Wake"); break;
                case AircraftShotKind.PullAway: Check(prev.Distance>=2000000, "National view"); break;
                case AircraftShotKind.Flyby:
                    var anchor = FlybyAnchor.Place(35,140,9500,arrival);
                    var pass = anchor.LookAt(anchor.Lat,140,9500);
                    var exit = anchor.LookAt(35.16,140,9500);
                    Check(Math.Abs(Math.Cos(pass.Yaw))<1e-6 && Math.Cos(exit.Yaw)>.8 &&
                        pass.Distance<arrival.Distance && pass.Distance<exit.Distance, "Fixed flyby point");
                    break;
            }
        }
        Check(LargeAircraftShot.ClearTerrain(-1, 800, 9900, 3200)==-1 &&
            LargeAircraftShot.ClearTerrain(-1, 800, 80, 10)>0 &&
            LargeAircraftShot.ClearTerrain(-1, 800, 3450, 3400)>0, "Altitude and terrain protection");
        Console.WriteLine("PASS 15 cinematic paths x 2 sides, 60 fps, terrain and flyby");
    }

    private static void TestCinematicFrames(CommonGeoRenderer.Native.TileRenderer renderer)
    {
        foreach (var shot in CinematicExamples().DistinctBy(s => s.Kind))
        {
            foreach (double time in new[] {60d, (60+shot.TotalSeconds)/2, shot.TotalSeconds})
            {
                var p = shot.Sample(time,255);
                renderer.Draw((float)p.Yaw,(float)(p.Pitch*Math.PI/180),(float)p.Distance,1,true,seconds:time);
                var centre=renderer.AircraftCentre;
                Check(renderer.AircraftPixels>5 && Math.Abs(centre.X-384)<90 && Math.Abs(centre.Y-256)<70,
                    $"Cinematic {shot.Kind} t={time} centre={centre} pixels={renderer.AircraftPixels}");
            }
        }
        Console.WriteLine("PASS DX11 15 cinematic shots x 3 frames");
    }
}
