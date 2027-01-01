using System.IO;
using Win_AirMap.Models;
using Win_AirMap.Services;

internal static partial class Program
{
    private static void TestFlightPrediction(string directory)
    {
        var cfg = new AppSettings { EnableInterpolation=true, EnableEnhancedInterpolation=false,
            DisplayDelaySeconds=20, ShowGround=true, MaxAgeSeconds=120, EnableFlightAwareScheduleFilter=false };
        var options=cfg.FlightPrediction;
        var start=new DateTime(2027,1,1,11,0,0,DateTimeKind.Local);
        var repo=new AircraftRepository(new TrajectoryPatternStore(Path.Combine(directory,"nn-check.csv")));
        void Add(int s,double north,double height=18000,bool ground=false)
        {
            var stamp=start.AddSeconds(s);
            repo.MergeRange([new AircraftUpdate { Key="NN1",Flight="ANA123",Source="FR24",TypeCode="B788",
                Lat=35+north/60, Lon=139, TrackDeg=0, GroundSpeedKt=ground?0:150,
                AltitudeFt=height, IsGround=ground,PositionTime=stamp,DataTime=stamp }],cfg,stamp);
        }
        RenderedAircraft? At(double offset) => repo.BuildRenderedSnapshot(cfg,start.AddSeconds(20+offset)).SingleOrDefault();
        Add(0,0); Add(6,0); Add(12,.5);
        Check(At(6)!.Lat==35,"Legacy interpolation unchanged");
        options.EnableBit=true;
        Check(Math.Abs(At(6)!.Lat-(35+.25/60))<1e-7,"Bridge repeated fix at 20 second delay");
        options.SkipRepeatedFixes=false;
        Check(At(6)!.Lat==35,"Optional repeat removal");
        options.SkipRepeatedFixes=true;
        Add(18,.75); Add(24,.75);
        var last=At(18)!;
        var next=At(24)!;
        Check(next.IsPositionEstimated && next.AvoidNewTracking && next.Lat>last.Lat &&
            next.PositionOpacity==1 && next.PositionAgeSeconds==26,"Predict only past changed fix");
        var fade=At(30)!;
        Check(fade.PositionOpacity is >0 and <1,"Fade after forecast limit");
        Check(At(33)==null,"Expired forecast");
        Add(51,2.125);
        Check(At(34)==null,"Do not replay through a long gap");
        for(int i=35;i<51;i++) At(i);
        Add(57,2.375);
        At(51.03);
        Check(At(52) is {PositionOpacity:>0 and <1},"Recovery after hidden interval");
        Check(At(54.1) is {PositionOpacity:1, IsPositionEstimated:false},"Moving interpolation window resumes after gap");
        options.EnableBit=false;
        Check(At(52) is {IsPositionEstimated:false, PositionOpacity:1},"Disable restores observation");
        repo.Clear();
        options.EnableBit=true;
        Add(0,0);Add(6,.25);
        var before=At(10)!;
        Add(15,.8);
        var recovering=At(11)!;
        Check(recovering.IsPositionEstimated && recovering.Lat>before.Lat && recovering.Lat<35+.55/60,
            "No position snap at recovery");
        Check(At(14) is {IsPositionEstimated:false},"Recovery complete");
        repo.Clear();
        Add(0,0,0,true);Add(10,0,0,true);
        Check(At(50) is {IsGround:true,IsPositionEstimated:false},"Stationary ground traffic retained");
        repo.Clear();
        var threshold=new LandingRunwayThreshold("36",35,139,100) { GlideSlopeDeg=3, CrossingHeightFt=52 };
        var end=new LandingRunwayThreshold("18",35.025,139,100);
        repo.SetReferenceAirports([new AirportReference("TEST","Test",35,139,30.48)
            {LandingRunways=[new LandingRunway(45,threshold,end)]}]);
        cfg.RunwayLandingCorrectionEnableBit=true;
        for(int i=0;i<6;i++) Add(i*6,-3+i*.25,900-80*i);
        var anchor=At(30)!;
        var projected=At(42)!;
        Check(anchor.RunwaySurfaceAltitudeFt is >99 and <101 && projected.IsPositionEstimated &&
            projected.PositionOpacity==1 && !projected.IsGround && projected.AltitudeFt>100 &&
            projected.AltitudeFt<anchor.AltitudeFt && projected.RunwaySurfaceAltitudeFt==anchor.RunwaySurfaceAltitudeFt,
            $"Runway profile forecast {anchor.RunwaySurfaceAltitudeFt}/{anchor.AltitudeFt} -> {projected.AltitudeFt}");
        repo.Clear();
        cfg.RunwayLandingCorrectionEnableBit=false;
        cfg.LandingAltitudeInterpolationEnableBit=true;
        repo.SetReferenceAirports([new AirportReference("TEST","Test",35,139,30.48,
            RunwayPoints:[new AirportRunwayPoint(35,139)],LandingSlopeFtPerNm:320)]);
        Add(0,-2,760);
        Add(6,-1.75,0);
        var legacyApproach=At(6)!;
        var forecast=At(15)!;
        Check(forecast.IsPositionEstimated && !forecast.IsGround && forecast.AltitudeFt>100 &&
            forecast.AltitudeFt<legacyApproach.AltitudeFt && forecast.AltitudeFt<=100+1.5*320,
            "Airport-specific descent gradient with NN");
        options.AvoidStaleTargets=false;
        Check(At(16) is { AvoidNewTracking:false, IsPositionEstimated:true },"Optional target exclusion");
        options.PredictionEnableBit=false;
        options.FadeSeconds=0;
        Check(At(17)==null,"Zero duration fade and disabled prediction");
        Console.WriteLine("PASS flight prediction duplicate, delay, NN, fade, recovery, parking, runway height and master OFF");
    }
}
