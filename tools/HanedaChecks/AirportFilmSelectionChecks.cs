using Win_JapanMap.Services;
using Win_JapanMap.Settings;
using static Win_JapanMap.Settings.AirportFilmMode;

internal static partial class Program
{
    private static void TestAirportFilmSelection()
    {
        var cfg=new AirportTourSettings { AirportApproachEnableBit=true, AirportFilmPriorityEnableBit=false,
            FixedAirportEnableBit=true,AirportOrbitEnableBit=true,FixedAirportWeight=2,AirportOrbitWeight=6 };
        var sky=new AirportFilmEnvironment(Cloudy:true,SeaBearing:145,CityBearing:20,Terminal:(130,20));
        var random=new Random(18631);
        var cross=new int[11,9];
        int direct=0, overhead=0, stays=0, orbits=0;
        for (int i=0;i<100000;i++)
        {
            var entry=AirportFilmSelection.Approach(cfg,sky,random);
            var (stay,orbit)=AirportFilmSelection.Stay(cfg,sky,random,true,true);
            if (orbit) orbits++;
            if (entry==Direct) direct++;
            if (entry==Overhead) overhead++;
            if (stay!=null) stays++;
            cross[(int)entry,stay is {} s ? 1+s-RunwayAlong : 0]++;
        }
        for (int i=0;i<11;i++)
        {
            int films=0;
            for (int j=1;j<=8;j++)
            {
                Check(cross[i,j]>200,"Independent airport approach/stay pairs");
                films+=cross[i,j];
            }
            Check(Math.Abs(films-cross[i,0])<.06*(films+cross[i,0]),"Stay independent of entry");
        }
        Check(Math.Abs(direct-25000)<600 && Math.Abs(overhead-25000)<600 && Math.Abs(stays-50000)<600,
            "Airport entry and stay shares");
        Check(Math.Abs(orbits-37500)<650,"Airport fixed/orbit and film weights in one draw");
        cfg.FixedAirportEnableBit=cfg.AirportOrbitEnableBit=false;
        foreach (var mode in Enum.GetValues<AirportFilmMode>()) cfg.Film(mode).EnableBit=false;
        cfg.Film(Cloud).EnableBit=true;
        cfg.Film(Departure).EnableBit=true;
        Check(AirportFilmSelection.Approach(cfg,default,random)==Direct &&
            AirportFilmSelection.Stay(cfg,default,random,true,false).Film==null,"Missing weather and departure fallback");
        Check(AirportFilmSelection.Approach(cfg,sky,random)==Cloud &&
            AirportFilmSelection.Stay(cfg,sky,random,true,true).Film==Departure,"Eligible weather and departure");
        cfg.Film(Landing).EnableBit=true;
        cfg.Film(Landing).Weight=3;
        cfg.Film(LowOrbit).EnableBit=true;
        cfg.AirportFilmPriorityEnableBit=true;
        var night=sky with { Night=true, Rain=true };
        int land=0, low=0;
        for (int i=0;i<10000;i++)
        {
            if (AirportFilmSelection.Approach(cfg,night,random)==Landing) land++;
            if (AirportFilmSelection.Stay(cfg,night,random,true,true).Film==LowOrbit) low++;
        }
        Check(land is >7200 and <7800 && low is >4700 and <5300,"Weather and custom weights");
        cfg.AirportCinematicStayEnableBit=false;
        cfg.AirportApproachEnableBit=false;
        Check(AirportFilmSelection.Approach(cfg,sky,random)==Direct &&
            AirportFilmSelection.Stay(cfg,sky,random,true,true).Film==null,"Disabled airport films");
        var shot = new AirportTourPlanner(random).PlanManualShot(AirportTourPlanner.Airports.First(),cfg);
        cfg.AirportApproachEnableBit=true;
        cfg.Film(Direct).EnableBit=false;
        foreach (var airport in AirportTourPlanner.Airports)
        foreach (int count in new[]{0,1,2,3,4})
        {
            var visit=shot with { Airport=airport, AircraftCount=count };
            var close=AirportEntry.RegionalDirect(visit,cfg,random);
            if (AirportTourPlanner.MajorAirportCodes.Contains(airport.Code) || count>3)
                Check(close==null,"Preserve major and busy airport approach");
            else
                Check(close is { Mode: Direct, Seconds: 0 } && close.Sample(0)==close.Sample(1) &&
                    Math.Abs(close.StartView.Distance-close.Framing.Destination.Distance)<.001,
                    "Regional airport direct preload and first frame");
        }
        Console.WriteLine("PASS regional direct airport entry 0-3 aircraft, normal at 4 or major airport");
        foreach (var mode in Enum.GetValues<AirportFilmMode>().Where(m=>m<=Bank))
        {
            var entry=new AirportEntry(shot,mode,sky,cfg,random);
            var p=entry.Sample(0);
            Check(p==entry.Sample(0) && AirportEntry.MapFor(shot.Airport,p)==entry.StartView &&
                entry.Sample(1).Distance==entry.Framing.Destination.Distance, "Preload and endpoint");
            Check(entry.Seconds==(mode==Direct?0:mode==Landing?80:60),"Approach timing");
        }
        Console.WriteLine($"PASS airport draws direct={direct} overhead={overhead} new={100000-direct-overhead} stay={stays}/100000, 88 combinations");
    }
}
