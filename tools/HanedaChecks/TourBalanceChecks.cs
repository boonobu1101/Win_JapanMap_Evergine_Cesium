using System.IO;
using Win_AirMap.Models;
using Win_JapanMap.Services;
using Win_JapanMap.Settings;

internal static partial class Program
{
    private static void TestTourBalance(string directory)
    {
        var path=Path.Combine(directory,"balance.json");
        File.WriteAllText(path,"{}");
        var legacy=AirportTourSettings.Load(path);
        Check(legacy.TourBalanceEnableBit && legacy.MaxConsecutiveAirports==2 && legacy.MaxConsecutiveAircraft==2 &&
            legacy.AvoidRepeatedCameraEnableBit && legacy.CorrectTourRatioEnableBit,"Tour balance defaults");
        legacy.TourBalanceEnableBit=legacy.AvoidRepeatedCameraEnableBit=legacy.CorrectTourRatioEnableBit=false;
        legacy.MaxConsecutiveAirports=0;
        legacy.MaxConsecutiveAircraft=101;
        legacy.Save(path);
        var saved=AirportTourSettings.Load(path);
        Check(!saved.TourBalanceEnableBit && !saved.AvoidRepeatedCameraEnableBit && !saved.CorrectTourRatioEnableBit &&
            saved.MaxConsecutiveAirports==1 && saved.MaxConsecutiveAircraft==100,"Tour balance save and limits");

        var random=new Random(928);
        var big=new RenderedAircraft { Key="ANA793",TypeCode="B763",GroundSpeedKt=410 };
        var cfg=new AirportTourSettings { AircraftOrbitEnableBit=true, FixedAirportEnableBit=true,
            AirportOrbitEnableBit=true, AirportApproachEnableBit=true };
        cfg.AirportGroup.Weight=30;
        cfg.AircraftGroup.Weight=40;
        var history=new TourHistory();
        TourSelection Pick() => TourSelection.Draw(cfg,random,true,true,big,null,history)
            ?? throw new InvalidOperationException("No camera selected");
        bool? previous=null;
        int airports=0, run=0;
        const int count=21000;
        for(int i=0;i<count;i++)
        {
            var pick=Pick();
            bool airport=pick.Mode==AirportTourCameraMode.Airport;
            if(airport) airports++;
            run=airport==previous ? run+1 : 1;
            Check(run<=2,"Tour balance consecutive limit");
            previous=airport;
            history.Record(cfg,pick);
        }
        Check(Math.Abs(airports-9000)<50,"Tour balance 3:4 ratio "+airports);
        Console.WriteLine($"PASS tour balance 3:4 airport {airports}/{count}, maximum two consecutive stops");

        cfg.MaxConsecutiveAirports=1;
        cfg.MaxConsecutiveAircraft=3;
        cfg.CorrectTourRatioEnableBit=false;
        history=new TourHistory();
        var airportStop=new TourSelection(AirportTourCameraMode.Airport);
        var localStop=new TourSelection(AirportTourCameraMode.AircraftOrbit);
        history.Record(cfg,airportStop);
        for(int i=0;i<50;i++) Check(Pick().Mode!=airportStop.Mode,"Preload must not consume a stop");
        Check(TourSelection.Draw(cfg,random,true,false,null,null,history)==airportStop,"No aircraft despite airport limit");
        history.Record(cfg,localStop);
        history.Record(cfg,localStop);
        Check(Enumerable.Range(0,50).Any(_=>Pick().Mode!=airportStop.Mode),"Aircraft limit should allow third visit");
        history.Record(cfg,localStop);
        for(int i=0;i<50;i++) Check(Pick()==airportStop,"Independent aircraft limit without ratio correction");
        Check(TourSelection.Draw(cfg,random,false,true,null,null,history)==localStop,"Local aircraft only");

        cfg.TourBalanceEnableBit=false;
        var baseline=new Random(123);
        var disabled=new Random(123);
        for(int i=0;i<200;i++)
        {
            var pick=TourSelection.Draw(cfg,disabled,true,true,big,null,history);
            Check(pick==TourSelection.Draw(cfg,baseline,true,true,big,null),"Disabled balance changed random sequence");
            history.Record(cfg,pick!.Value);
        }
        Console.WriteLine("PASS tour balance settings, independent limits, preload, unavailable groups and master OFF");

        cfg.TourBalanceEnableBit=true;
        history=new TourHistory();
        var sun=new SolarFollow(DateTimeOffset.UnixEpoch,true);
        (AirportTourCameraMode,bool,bool,AircraftShotKind?) lastMode=default;
        var modes=new HashSet<(AirportTourCameraMode,bool,bool,AircraftShotKind?)>();
        for(int i=0;i<1000;i++)
        {
            var pick=TourSelection.Draw(cfg,random,false,true,big,sun,history)!.Value;
            var mode=(pick.Mode,pick.Follow.HasValue,pick.Follow?.Sun!=null,pick.Follow?.Shot?.Kind);
            Check(i==0 || mode!=lastMode,"Repeated aircraft camera "+mode);
            modes.Add(mode);
            lastMode=mode;
            history.Record(cfg,pick);
        }
        Check(modes.Count==Enum.GetValues<AircraftShotKind>().Length+4,"Missing aircraft camera");

        AirportFilmMode? lastEntry=null;
        (AirportFilmMode? Film,bool Orbit)? lastStay=null;
        for(int i=0;i<1000;i++)
        {
            var entry=AirportFilmSelection.Approach(cfg,default,random,history);
            var stay=AirportFilmSelection.Stay(cfg,default,random,true,true,history);
            Check(entry!=lastEntry && stay!=lastStay,"Repeated airport camera");
            history.Record(cfg,airportStop,entry,stay);
            lastEntry=entry;
            lastStay=stay;
        }
        foreach(var mode in Enum.GetValues<AirportFilmMode>()) cfg.Film(mode).EnableBit=mode==AirportFilmMode.Bank;
        cfg.AirportOrbitEnableBit=false;
        history.Record(cfg,airportStop,AirportFilmMode.Bank,(null,false));
        Check(AirportFilmSelection.Approach(cfg,default,random,history)==AirportFilmMode.Bank &&
            AirportFilmSelection.Stay(cfg,default,random,true,true,history) is (null,false),"Only one eligible airport camera");
        cfg.Film(AirportFilmMode.Direct).EnableBit=true;
        for(int i=0;i<50;i++) Check(AirportFilmSelection.Approach(cfg,default,random,history)==AirportFilmMode.Direct,
            "Direct approach must replace the only repeated cinematic approach");
        cfg.AvoidRepeatedCameraEnableBit=false;
        Check(Enumerable.Range(0,50).Any(_=>AirportFilmSelection.Approach(cfg,default,random,history)==AirportFilmMode.Bank),
            "Repeat avoidance independently disabled");
        Console.WriteLine("PASS tour balance camera exclusions and sole candidate fallback");
    }
}
