using System.IO;
using Win_AirMap.Models;
using Win_AirMap.Services;

internal static partial class Program
{
    private static void TestLandingPrediction(string directory)
    {
        var cfg = new AppSettings { EnableInterpolation=true, DisplayDelaySeconds=20, ShowGround=true,
            MaxAgeSeconds=120, EnableFlightAwareScheduleFilter=false };
        var options = cfg.LandingPrediction;
        var start = new DateTime(2027,1,1,10,0,0,DateTimeKind.Local);
        var repo = new AircraftRepository(new TrajectoryPatternStore(Path.Combine(directory, "landing-check.csv")));
        var threshold = new LandingRunwayThreshold("36", 35,139,100) { GlideSlopeDeg=3, CrossingHeightFt=52 };
        var end = new LandingRunwayThreshold("18",35.025,139,120);
        repo.SetReferenceAirports([new AirportReference("TEST","Test",35,139,30.48)
            { LandingRunways=[new LandingRunway(45,threshold,end)] }]);
        void Add(double seconds,double along,double alt,double speed=150,bool ground=false,
            double heading=0,double rate=-800,double lon=139)
        {
            var stamp=start.AddSeconds(seconds);
            repo.MergeRange([new AircraftUpdate { Key="L1", Flight="ANA123", Source="FR24", TypeCode="B788",
                Lat=35+along/60,Lon=lon,TrackDeg=heading, GroundSpeedKt=speed, AltitudeFt=alt,
                VRateFtMin=rate, IsGround=ground, PositionTime=stamp, DataTime=stamp }],cfg,stamp);
        }
        void Approach(double heading=0,double lon=139)
        {
            repo.Clear();
            for (int i=0;i<=4;i++) Add(i*6,-2+i*.25,790-i*80,heading:heading,lon:lon);
        }
        RenderedAircraft? At(double t) => repo.BuildRenderedSnapshot(cfg,start.AddSeconds(t+20)).SingleOrDefault();
        Approach();
        Check(!options.EnableBit && !At(64)!.IsPositionEstimated,"Legacy gap, master off");
        options.EnableBit=true;
        Check(!cfg.FlightPrediction.EnableBit && !At(24)!.IsPositionEstimated,"Observation at delayed timestamp");
        var first = At(26)!;
        Check(first is { IsLandingForecast:true, IsGround:false, IsPositionEstimated:true, AvoidNewTracking:true }
            && first.AltitudeFt is > 400 and < 470 && first.Lat>35-1d/60,"Standalone NN approach");
        double last=first.Lat, priorSpeed=double.MaxValue;
        bool landed=false, faded=false, slowed=false;
        for (int n=27;n<125;n++)
        {
            if (At(n) is not {} aircraft) break;
            Check(aircraft.Lat>=last-1e-10 && aircraft.Lat<end.Latitude && aircraft.AltitudeFt>=aircraft.RunwaySurfaceAltitudeFt,
                "Forward motion, runway edge and surface");
            if (aircraft.IsGround)
            {
                Check(aircraft.Lat>=35+.24/60 && aircraft.AltitudeFt==aircraft.RunwaySurfaceAltitudeFt &&
                    aircraft.GroundSpeedKt<=priorSpeed+.001 && aircraft.VRateFtMin==0,"Ground roll follows sloped runway");
                landed=true;
                priorSpeed=aircraft.GroundSpeedKt!.Value;
                slowed |= priorSpeed<60;
            }
            else Check(!landed,"No second liftoff without observation");
            last=aircraft.Lat;
            faded |= aircraft.PositionOpacity<1;
        }
        Check(landed && slowed && faded && At(118)==null,"Touchdown, braking and fade");
        options.EnableBit=false;
        Check(At(70) is {IsGround:false,IsPositionEstimated:false} raw && Math.Abs(raw.Lat-(35-1d/60))<1e-7,
            "No prediction written to observations");
        options.EnableBit=true;
        options.NeuralWeightPercent=0;
        var simple=At(26)!;
        Check(Math.Abs(simple.Lat-first.Lat)>1e-9 && Math.Abs(simple.Lat-(35-(1-150d*2/3600)/60))<1e-8,
            "NN influence and constant velocity control");
        options.RolloutEnableBit=false;
        Check(At(54) is {IsGround:true} && At(61)==null,"Contact only without rollout");
        options.RolloutEnableBit=true;
        options.MaxSeconds=10;
        Check(At(36) is {IsGround:false,PositionOpacity:<1} && At(40)==null,"Time cap before touchdown");
        options.MaxSeconds=120;
        options.ApproachDistanceNm=.5;
        Check(!At(40)!.IsPositionEstimated,"Distance gate");
        options.ApproachDistanceNm=3;
        options.ApproachHeightFt=200;
        Check(!At(40)!.IsPositionEstimated,"Height gate");
        options.ApproachHeightFt=1500;
        Approach(23);
        Check(!At(40)!.IsPositionEstimated,"Heading gate");
        Approach(lon:139.003);
        Check(!At(40)!.IsPositionEstimated,"Cross-track gate");
        repo.Clear();
        for(int i=0;i<4;i++) Add(i*6,.1+i*.18,100,60+i*20,true,rate:0);
        Check(!At(29)!.IsPositionEstimated,"No rollout from accelerating departure");

        Approach();
        Add(30,-1,470); Add(36,-1,470);
        Check(At(55) is {IsGround:true,IsLandingForecast:true},"Repeated frames do not restart approach");
        Add(61,.5,108,120,true,rate:0);
        Check(At(56) is {IsGround:true,IsLandingForecast:true},"Do not rewind on early receipt");
        Add(67,.7,110,100,true,rate:0);
        Check(At(60) is {IsGround:true} && At(61)!.IsPositionEstimated && !At(66)!.IsPositionEstimated,
            "Five second recovery to actual ground fix");
        Approach();
        At(38);
        Add(47,-.2,850,rate:1300);
        Check(At(39) is {IsGround:false,IsLandingForecast:false} && At(47) is {IsGround:false,IsPositionEstimated:false},
            "Observed go-around overrides prediction");
        Approach();
        cfg.MaxAgeSeconds=30;
        Check(At(55) is {IsGround:true,IsLandingForecast:true},"Prediction can outlive raw display TTL");
        Approach(23);
        Check(At(55)==null,"Unmatched stale target stays hidden");
        cfg.MaxAgeSeconds=120;
        Approach();
        Add(36,-.50,310); Add(48,0,150); Add(56,.32,105,125,true,rate:0);
        Check(At(62) is {IsGround:true,IsLandingForecast:true,GroundSpeedKt:<125},"Gap starts on runway");
        cfg.ShowGround=false;
        Check(At(63)==null,"Respect ground visibility");
        var path = new RunwayLandingPath(threshold, new LandingRunwayThreshold("18",35.01,139,110),45,320,"TST");
        var shortField = new LandingAnchor(path,-2000,150,150,6,77);
        var bounded = new LandingPredictionSettings { RunwayMarginMeters=180, DecelerationMps2=.6,
            NeuralWeightPercent=0, EndSpeedKt=25 };
        var trajectory = shortField.Motion([0,0,0],bounded);
        var stop = trajectory.At(170);
        Check(Math.Abs(stop.Along-(shortField.Length-180)) < .001 &&
            Math.Abs(stop.Speed / FlightNetwork.MetresPerKnot-25) < .001, "Short field braking and end margin");
        bounded.NeuralWeightPercent=100;
        var longPath = new RunwayLandingPath(threshold,end,45,320,"TST");
        var longField = shortField with { Path=longPath };
        var gentle = longField.Motion([0,0,0],bounded);
        bounded.DecelerationMps2=3;
        Check(longField.Motion([0,0,0],bounded).EndTime<gentle.EndTime,"Brake setting applies at full NN mix");
        Console.WriteLine("PASS standalone landing NN, profile, rollout, delay, recovery, go-around, opt-out and expiry");
    }
}
