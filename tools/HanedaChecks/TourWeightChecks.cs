using System.IO;
using System.Windows.Controls;
using Win_AirMap;
using Win_AirMap.Models;
using Win_JapanMap.Services;
using Win_JapanMap.Settings;

internal static partial class Program
{
    private static void TestAirportApproaches(AirportTourSettings tour)
    {
        var planner=new AirportTourPlanner(new Random(724));
        var major=AirportTourPlanner.Airports.Where(a=>AirportTourPlanner.MajorAirportCodes.Contains(a.Code));
        var regional=AirportTourPlanner.Airports.First(a=>!AirportTourPlanner.MajorAirportCodes.Contains(a.Code));
        var decisions=new Random(20261231);
        var legacy = new AirportTourSettings { AirportCinematicApproachEnableBit = false };
        int count=0, approaches=0;
        foreach(var airport in major.Append(regional))
        foreach(int slot in new[]{0,1,2,4})
        {
            var shot=planner.PlanSpecifiedShot(airport,tour,1,slot,true);
            legacy.AirportApproachEnableBit = false;
            Check(AirportFilmSelection.Approach(legacy,default,decisions)==AirportFilmMode.Direct, "Airport approach disabled");
            legacy.AirportApproachEnableBit = true;
            int aerial=0;
            for(int i=0;i<10000;i++)
            {
                if(AirportFilmSelection.Approach(legacy,default,decisions)==AirportFilmMode.Overhead)aerial++;
            }
            Check(aerial is > 4700 and < 5300, $"Airport approach probability {airport.Code} slot {slot}: {aerial}");
            approaches+=aerial;
            var path=AirportApproachPath.For(shot);
            var start=path.Sample(0);
            Check(Math.Abs(start.View.Distance-100000)<1 && Math.Abs(start.Tilt*180/Math.PI-75)<.001 &&
                start.LookUp==0,"Airport aerial start");
            var previous=start;
            for(int frame=1;frame<=3600;frame++)
            {
                var current=path.Sample(frame/60d);
                Check(current.View.Zoom>=previous.View.Zoom && current.View.Zoom-previous.View.Zoom<.005 &&
                    current.View.Longitude==airport.Longitude && current.View.Latitude==airport.Latitude &&
                    Math.Abs(current.Tilt-previous.Tilt)<.001,"Smooth airport descent");
                previous=current;
            }
            float pitch=Math.Clamp((float)(Math.Abs(shot.PitchDeg)*Math.PI/180),.10f,1.5f);
            float offset=(float)Math.Atan(Math.Tan(Math.PI/6)*9/16/3);
            float tilt=Math.Min(1.55f,pitch+offset);
            var centre=new CommonGeoRenderer.TerrainView(airport.Longitude,airport.Latitude,9);
            double range=(shot.CameraDistanceMeters??shot.CameraHeightMeters/Math.Tan(pitch))/Math.Cos(tilt);
            var expected=(centre with {Zoom=9+Math.Log2(centre.Distance/Math.Max(1,range))}).Clamp();
            Check(previous==(expected,tilt,offset) && path.Sample(61)==previous &&
                path.Yaw==-(float)(shot.HeadingDeg*Math.PI/180),"Original airport framing after 60 seconds");
            count++;
        }
        Console.WriteLine($"PASS airport approach selection {approaches}/{count*10000}, each major/regional framing within 47-53%");
        Console.WriteLine($"PASS airport approach {count} major and regional shots, 3600 frames each");
    }

    private static void TestTourWeights(SettingsWindow window, AirportTourSettings tour, string directory)
    {
        StackPanel Page(string title) => (StackPanel)((ScrollViewer)window.Tabs.Items.OfType<TabItem>()
            .Single(t => t.Header as string == title).Content).Content;
        static IEnumerable<StackPanel> Rows(Panel root)
        {
            foreach (var child in root.Children.OfType<Panel>())
            {
                if (child is StackPanel row && row.Children.OfType<CheckBox>().Any() && row.Children.OfType<ComboBox>().Any())
                    yield return row;
                foreach(var item in Rows(child)) yield return item;
            }
        }
        var panel=Page("視点・空港巡回");
        var entrance=Rows(panel).ToArray();
        var airport=Rows(Page("空港演出")).ToArray();
        var flight=Rows(Page("飛行機 Orbit")).ToArray();
        Check(entrance.Length==2 && flight.Length==20, "Two group weights and twenty aircraft weights");
        static void Set(StackPanel[] rows,object source,int weight,string name="Weight")
        {
            var row=rows.Single(r=>{
                var binding=r.Children.OfType<ComboBox>().Single().GetBindingExpression(ComboBox.SelectedItemProperty)?.ParentBinding;
                return binding!=null && binding.Source==source && binding.Path.Path==name;
            });
            var box=row.Children.OfType<CheckBox>().Single();
            var picker=row.Children.OfType<ComboBox>().Single();
            box.SetCurrentValue(CheckBox.IsCheckedProperty,false);
            Check(!picker.IsEnabled,"Disabled camera weight "+name);
            box.SetCurrentValue(CheckBox.IsCheckedProperty,true);
            Check(picker.IsEnabled,"Enabled camera weight "+name);
            picker.SetCurrentValue(ComboBox.SelectedItemProperty,weight);
        }
        Set(entrance,tour.AirportGroup,3);
        Set(entrance,tour.AircraftGroup,7);
        var previous=window.Tabs.SelectedItem;
        foreach(var (row,title) in entrance.Zip(new[]{"空港演出","飛行機 Orbit"}))
        {
            row.Children.OfType<Button>().Single().RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
            Check(window.Tabs.SelectedItem is TabItem tab && tab.Header as string==title,"Group settings shortcut "+title);
        }
        window.Tabs.SelectedItem=previous;
        Set(airport,tour,1,nameof(tour.FixedAirportWeight));
        Set(airport,tour,2,nameof(tour.AirportOrbitWeight));
        Set(airport,tour,1,nameof(tour.MajorAirportOverviewWeight));
        Set(airport,tour,1,nameof(tour.MajorAirportStandardViewWeight));
        Set(airport,tour,1,nameof(tour.MajorAirportZoomWeight));
        Set(flight,tour,7,nameof(tour.AircraftOrbitWeight));
        Set(flight,tour.NormalOrbit,3);
        Set(flight,tour.FixedFollow,4);
        Set(flight,tour.Sunrise,5);
        Set(flight,tour.Sunset,6);
        foreach(var kind in Enum.GetValues<AircraftShotKind>()) Set(flight,tour.Shot(kind),10+(int)kind);
        foreach (var (title,enabled) in new[]{("全カメラの選択を解除",false),("全カメラを選択",true)})
        {
            var button=Page("飛行機 Orbit").Children.OfType<StackPanel>().SelectMany(p=>p.Children.OfType<Button>())
                .Single(b=>b.Content as string==title);
            button.RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
            Check(flight.All(row=>row.Children.OfType<CheckBox>().Single().IsChecked==enabled) &&
                tour.NormalOrbit.Weight==3 && tour.AircraftGroup.Weight==7,"Flight bulk selection preserves weights");
        }
        var planner = new AirportTourPlanner(new Random(82));
        var airports = AirportTourPlanner.Airports.Where(a=>a.Code is "RJTT" or "RJAA").ToArray();
        static int View(AirportTourShot shot) => shot.IsMajorAirportOverview ? 0 :
            shot.IsMajorAirportStandardView ? 1 : shot.IsMajorAirportZoom ? 2 : -1;
        Check(Enumerable.Range(0,5).Select(i=>View(planner.PlanSpecifiedShot(airports[0],tour,1,i,true)))
            .SequenceEqual(new[]{-1,0,1,0,2}),"Original equal-weight cycle");
        var approach=Page("空港演出").Children.OfType<CheckBox>().Single(b=>
            b.GetBindingExpression(CheckBox.IsCheckedProperty)?.ParentBinding.Path.Path==nameof(tour.AirportApproachEnableBit));
        Check(approach.IsChecked==false && !tour.AirportApproachEnableBit,"Airport approach defaults off");
        approach.SetCurrentValue(CheckBox.IsCheckedProperty,true);
        Check(tour.AirportApproachEnableBit,"Airport approach control binding");
        TestAirportApproaches(tour);
        Set(airport,tour,2,nameof(tour.MajorAirportStandardViewWeight));
        Set(airport,tour,7,nameof(tour.MajorAirportZoomWeight));
        tour.LargeAircraftOrbitDistanceMeters=15000;
        tour.LargeAircraftApproachSeconds=16;
        tour.LargeAircraftOrbitSpeedDegPerSecond=5;
        string path=Path.Combine(directory,"airport-tour.json");
        File.WriteAllText(path,"""{"FixedAirportEnableBit":true,"AirportOrbitEnableBit":true}""");
        var original=AirportTourSettings.Load(path);
        Check(original.FixedAirportWeight==1 && original.AirportOrbitWeight==1 && original.AircraftOrbitWeight==1 &&
            original.MajorAirportOverviewWeight==1 && original.MajorAirportStandardViewWeight==1 &&
            original.MajorAirportZoomWeight==1,"Legacy tour weights");
        tour.Save(path);
        var saved=AirportTourSettings.Load(path);
        Check(saved.AirportGroup is {EnableBit:true,Weight:3} && saved.AircraftGroup is {EnableBit:true,Weight:7} &&
            saved.FixedAirportWeight==1 && saved.AirportOrbitWeight==2 && saved.AircraftOrbitWeight==7 &&
            saved.NormalOrbit.Weight==3 && saved.FixedFollow.Weight==4 && saved.Sunrise.Weight==5 && saved.Sunset.Weight==6 &&
            Enum.GetValues<AircraftShotKind>().All(k=>saved.Shot(k).EnableBit && saved.Shot(k).Weight==10+(int)k),
            "Grouped and per-shot weights persisted");
        Check(!original.AirportApproachEnableBit && saved.AirportApproachEnableBit,"Airport approach legacy and saved settings");
        Check(original.LargeAircraftApproachSeconds==60 && original.LargeAircraftOrbitSpeedDegPerSecond==1 &&
            saved.LargeAircraftOrbitDistanceMeters==15000 && saved.LargeAircraftApproachSeconds==16 &&
            saved.LargeAircraftOrbitSpeedDegPerSecond==5,"Large orbit configuration");
        var planes=airports.Select(a=>new RenderedAircraft { Key=a.Code, Flight="JAL123",TypeCode="B738",
            Lat=a.Latitude,Lon=a.Longitude,AltitudeFt=700,GroundSpeedKt=150 }).ToArray();
        var specified=new int[3];
        var automatic=new int[3];
        for(int i=0;i<5000;i++)
        {
            int slot=i%5;
            int direct=View(planner.PlanSpecifiedShot(airports[0],saved,1,slot,true));
            int auto=View(planner.Next(planes,false,enableMajorAirportOverview:true,
                enableMajorAirportStandardView:true,zoomSettings:saved)!);
            if(slot==0) Check(direct==-1 && auto==-1,"Non-major slot preserved");
            else { specified[direct]++; automatic[auto]++; }
        }
        foreach(var counts in new[]{specified,automatic})
        {
            for(int i=0;i<3;i++)
                Check(Math.Abs((double)counts[i]/counts.Sum()-new[]{.1,.2,.7}[i])<.035,"Weighted selection ratio");
            Console.WriteLine($"PASS tour weights 1:2:7 -> {string.Join("/",counts)}");
        }
        TestGroupSelection(saved,path);
        saved.MajorAirportZoomEnableBit=false;
        for(int i=0;i<50;i++)
        {
            var shot=planner.Next(planes,false,enableMajorAirportOverview:true,enableMajorAirportStandardView:true,
                enableMajorAirportPriority:true,priorityRegionalAirportInterval:5,automaticSelectionIndex:i,zoomSettings:saved)!;
            Check(!shot.IsMajorAirportZoom && (i%5!=4 || View(shot)==-1),"Disabled zoom and regional slot");
            Check(!planner.PlanSpecifiedShot(airports[0],saved,1,i,true).IsMajorAirportZoom,"Disabled specified zoom");
        }
        saved.MajorAirportZoomEnableBit=true;
        var ground=airports.Select(a=>new RenderedAircraft { Key=a.Code,Flight="JAL123",TypeCode="B738",
            Lat=a.Latitude,Lon=a.Longitude,AltitudeFt=20,GroundSpeedKt=60,IsGround=true }).ToArray();
        for(int i=0;i<50;i++)
        {
            var shot=planner.Next(ground,false,enableMajorAirportOverview:true,
                enableMajorAirportStandardView:true,zoomSettings:saved)!;
            Check(!shot.IsMajorAirportOverview && (i%5==0 || View(shot)>0),"No eligible overview aircraft");
        }
        Console.WriteLine("PASS tour weights legacy defaults, exclusions and regional slots");
    }

    private static void TestGroupSelection(AirportTourSettings cfg,string path)
    {
        var random=new Random(22);
        var big=new RenderedAircraft { Key="ANA793",TypeCode="B763",GroundSpeedKt=410 };
        var kinds=Enum.GetValues<AircraftShotKind>();
        int CountAirport()
        {
            int count=0;
            for(int i=0;i<20000;i++)
            {
                var pick=TourSelection.Draw(cfg,random,true,true,big,null);
                Check(pick.HasValue,"Empty selection despite candidates");
                if(pick?.Mode==AirportTourCameraMode.Airport) count++;
            }
            Check(Math.Abs(count-6000)<300,"Group ratios must not depend on child weights");
            return count;
        }
        int before=CountAirport();
        foreach(var kind in kinds) cfg.Shot(kind).EnableBit=false;
        cfg.FixedFollow.EnableBit=false;
        cfg.FixedAirportWeight=100;
        int after=CountAirport();
        cfg.AirportGroup.EnableBit=false;
        int local=0;
        for(int i=0;i<10000;i++)
        {
            var pick=TourSelection.Draw(cfg,random,true,true,big,null);
            if(pick?.Mode==AirportTourCameraMode.AircraftOrbit) local++;
            else Check(pick is { Mode: AirportTourCameraMode.LargeAircraftOrbit, Follow:null },"Only normal orbit allowed");
        }
        Check(Math.Abs(local-7000)<250,"Aircraft weights 7:3");
        Check(TourSelection.Draw(cfg,random,true,false,null,null)==null &&
            TourSelection.Draw(cfg,random,true,true,null,null)?.Mode==AirportTourCameraMode.AircraftOrbit,
            "Aircraft group with no large target");
        cfg.NormalOrbit.EnableBit=false;
        foreach(var kind in kinds)
        {
            cfg.Shot(kind).EnableBit=true;
            Check(TourSelection.Draw(cfg,random,false,false,big,null)?.Follow?.Shot?.Kind==kind,"Isolated shot "+kind);
            cfg.Shot(kind).EnableBit=false;
        }
        Check(TourSelection.Draw(cfg,random,true,false,big,null)==null,"No solar mode outside solar window");
        cfg.AirportGroup.EnableBit=true;
        Check(TourSelection.Draw(cfg,random,true,false,big,null)?.Mode==AirportTourCameraMode.Airport,
            "Unavailable aircraft modes excluded from entrance draw");
        cfg.AircraftGroup.EnableBit=false;
        Check(TourSelection.Draw(cfg,random,false,true,big,null)==null,"Do not re-enable a disabled group");
        File.WriteAllText(path,"""{"FixedAirportEnableBit":true,"FixedAirportWeight":3,"AirportOrbitEnableBit":false,"AircraftOrbitEnableBit":true,"AircraftOrbitWeight":7,"LargeAircraftOrbitEnableBit":false,"AirportFilmStayPercent":0}""");
        var legacy=AirportTourSettings.Load(path);
        Check(legacy.AirportGroup.Weight*7==legacy.AircraftGroup.Weight*3 && !legacy.AirportCinematicStayEnableBit &&
            !legacy.NormalOrbit.EnableBit && !legacy.FixedFollow.EnableBit && !legacy.Sunrise.EnableBit && !legacy.Sunset.EnableBit &&
            kinds.All(k=>!legacy.Shot(k).EnableBit),"Legacy disabled choices and group migration");
        File.WriteAllText(path,"""{"FixedAirportEnableBit":true,"AirportOrbitEnableBit":true,"LargeAircraftOrbitEnableBit":true,"LargeAircraftCinematicPercent":100,"AirportFilmStayPercent":100}""");
        var filmsOnly=AirportTourSettings.Load(path);
        Check(filmsOnly.AirportGroup.EnableBit && filmsOnly.AircraftGroup.EnableBit &&
            !filmsOnly.FixedAirportEnableBit && !filmsOnly.AirportOrbitEnableBit &&
            !filmsOnly.NormalOrbit.EnableBit && !filmsOnly.FixedFollow.EnableBit &&
            kinds.All(k=>filmsOnly.Shot(k).EnableBit),"Legacy 100% cinematic selections");
        Console.WriteLine($"PASS group weights 3:7 before/after changing inner weights {before}/{after} of 20000, local {local}/10000");
    }
}
