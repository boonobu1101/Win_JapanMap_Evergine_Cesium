using System.IO;
using System.Windows.Controls;
using Win_AirMap;
using Win_AirMap.Models;
using Win_JapanMap.Services;
using Win_JapanMap.Settings;

internal static partial class Program
{
    private static void TestTourWeights(SettingsWindow window, AirportTourSettings tour, string directory)
    {
        var page = window.Tabs.Items.OfType<TabItem>().Single(t => t.Header as string == "視点・空港巡回");
        var panel = (StackPanel)((ScrollViewer)page.Content).Content;
        var rows = panel.Children.OfType<StackPanel>().Where(r=>r.Children.OfType<CheckBox>().Any()).ToArray();
        Check(rows.Length==7 && !tour.LargeAircraftOrbitEnableBit, "Seven weighted camera controls, new mode off");
        foreach (var row in rows)
        {
            var box = row.Children.OfType<CheckBox>().Single();
            var picker = row.Children.OfType<ComboBox>().Single();
            Check((int)picker.SelectedItem==1 && picker.IsEnabled==box.IsChecked,"Default camera weight");
            box.SetCurrentValue(CheckBox.IsCheckedProperty,true);
            Check(picker.IsEnabled,"Camera weight enabled");
        }
        var planner = new AirportTourPlanner(new Random(82));
        var airports = AirportTourPlanner.Airports.Where(a=>a.Code is "RJTT" or "RJAA").ToArray();
        static int View(AirportTourShot shot) => shot.IsMajorAirportOverview ? 0 :
            shot.IsMajorAirportStandardView ? 1 : shot.IsMajorAirportZoom ? 2 : -1;
        Check(Enumerable.Range(0,5).Select(i=>View(planner.PlanSpecifiedShot(airports[0],tour,1,i,true)))
            .SequenceEqual(new[]{-1,0,1,0,2}),"Original equal-weight cycle");
        int[] weights=[1,2,7,10,1,2,7];
        for(int i=0;i<rows.Length;i++)
            rows[i].Children.OfType<ComboBox>().Single().SetCurrentValue(ComboBox.SelectedItemProperty,weights[i]);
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
        Check(original.LargeAircraftApproachSeconds==24 && original.LargeAircraftOrbitSpeedDegPerSecond==2 &&
            !original.LargeAircraftOrbitEnableBit && original.LargeAircraftOrbitWeight==1 &&
            saved.LargeAircraftOrbitEnableBit && saved.LargeAircraftOrbitWeight==10 &&
            saved.LargeAircraftOrbitDistanceMeters==15000 && saved.LargeAircraftApproachSeconds==16 &&
            saved.LargeAircraftOrbitSpeedDegPerSecond==5,"Large orbit configuration");
        var planes=airports.Select(a=>new RenderedAircraft { Key=a.Code, Flight="JAL123",TypeCode="B738",
            Lat=a.Latitude,Lon=a.Longitude,AltitudeFt=700,GroundSpeedKt=150 }).ToArray();
        var random=new Random(22);
        var cameras=new int[3];
        var specified=new int[3];
        var automatic=new int[3];
        for(int i=0;i<5000;i++)
        {
            var camera=AirportTourVisitCamera.Select(saved,planes[0],random)!;
            cameras[(int)camera.Mode]++;
            Check(AirportTourVisitCamera.Select(saved,null,random)!.Mode!=AirportTourCameraMode.AircraftOrbit,
                "No tracking without a target");
            int slot=i%5;
            int direct=View(planner.PlanSpecifiedShot(airports[0],saved,1,slot,true));
            int auto=View(planner.Next(planes,false,enableMajorAirportOverview:true,
                enableMajorAirportStandardView:true,zoomSettings:saved)!);
            if(slot==0) Check(direct==-1 && auto==-1,"Non-major slot preserved");
            else { specified[direct]++; automatic[auto]++; }
        }
        foreach(var counts in new[]{cameras,specified,automatic})
        {
            for(int i=0;i<3;i++)
                Check(Math.Abs((double)counts[i]/counts.Sum()-new[]{.1,.2,.7}[i])<.035,"Weighted selection ratio");
            Console.WriteLine($"PASS tour weights 1:2:7 -> {string.Join("/",counts)}");
        }
        var big=new RenderedAircraft { Key="ANA793",TypeCode="B763" };
        int largeCount=0;
        for(int i=0;i<10000;i++)
        {
            var camera=AirportTourVisitCamera.Select(saved,planes[0],random,big)!;
            if(camera.Mode!=AirportTourCameraMode.LargeAircraftOrbit) continue;
            Check(camera.Aircraft==big && camera.OrbitSpeedDegPerSecond==5,"Large orbit resolved camera");
            largeCount++;
        }
        Check(Math.Abs(largeCount-5000)<200,"Large orbit weight against other modes");
        Check(AirportTourVisitCamera.Select(saved,null,random,big,false)?.Aircraft==big,"Standalone large orbit");
        Console.WriteLine($"PASS large orbit weight 10/20: {largeCount}/10000");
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
        saved.AirportOrbitEnableBit=saved.FixedAirportEnableBit=false;
        Check(AirportTourVisitCamera.Select(saved,null,random)==null &&
            AirportTourVisitCamera.Select(saved,planes[0],random)?.Aircraft==planes[0],"Aircraft-only cameras");
        Console.WriteLine("PASS tour weights legacy defaults, exclusions and regional slots");
    }
}
