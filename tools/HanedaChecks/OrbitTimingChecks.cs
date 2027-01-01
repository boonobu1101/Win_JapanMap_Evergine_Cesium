using System.IO;
using System.Windows.Controls;
using Win_AirMap;
using Win_JapanMap;
using Win_JapanMap.Services;
using Win_JapanMap.Settings;

internal static partial class Program
{
    private static void TestOrbitTiming(SettingsWindow window, AirportTourSettings tour, string directory)
    {
        var page=window.Tabs.Items.OfType<TabItem>().Single(i=>i.Header as string=="飛行機 Orbit");
        var panel=(StackPanel)((ScrollViewer)page.Content).Content;
        Check(panel.Children.Contains(window.OrbitModeStatus),"Active mode label");
        var fields=panel.Children.OfType<StackPanel>().SelectMany(p=>p.Children.OfType<TextBox>())
            .Where(b=>b.GetBindingExpression(TextBox.TextProperty)?.ParentBinding.Source==tour)
            .ToDictionary(b=>b.GetBindingExpression(TextBox.TextProperty)!.ParentBinding.Path.Path);
        void Set(string name,int value)
        {
            var box=fields["LargeAircraft"+name+"Seconds"];
            box.SetCurrentValue(TextBox.TextProperty,value.ToString());
            box.GetBindingExpression(TextBox.TextProperty)!.UpdateSource();
        }
        var original=tour.LargeAircraftApproachSeconds;
        Set("Approach",10); Set("FollowApproach",12); Set("Orbit",40);
        Set("Fixed",8); Set("Shot",20); Set("Solar",15);
        string path=Path.Combine(directory,"orbit-time.json");
        tour.Save(path);
        var settings=AirportTourSettings.Load(path);
        Check(settings.LargeAircraftApproachSeconds==10 &&
            LargeAircraftOrbitPath.Duration(10,300,settings.LargeAircraftOrbitSeconds)==50 &&
            LargeAircraftOrbitPath.Sample(20,0,12000,3,10,settings.LargeAircraftOrbitSeconds)==
            LargeAircraftOrbitPath.Sample(40,0,12000,3,10),"Normal orbit retiming");
        var rng=new Random(9);
        var fixedPath=LargeAircraftFollowPath.Fixed(rng).WithTiming(settings);
        Check(fixedPath.TotalSeconds==20 && GeoPreview.OrbitName(fixedPath)=="固定追尾" &&
            GeoPreview.OrbitName(null)=="通常旋回","Fixed timing");
        foreach(bool rising in new[]{true,false})
        {
            var solar=LargeAircraftFollowPath.Solar(rng,new(DateTimeOffset.UtcNow,rising)).WithTiming(settings);
            Check(solar.TotalSeconds==27 && solar.PathTime(12)==60 && solar.PathTime(27)==90 &&
                GeoPreview.OrbitName(solar)==(rising?"朝日追尾":"夕日追尾"),"Sun timing");
        }
        foreach(var kind in Enum.GetValues<AircraftShotKind>())
        {
            var source=LargeAircraftFollowPath.Cinematic(rng,420,12000,kind);
            var shot=source.WithTiming(settings);
            Check(shot.TotalSeconds==32 && shot.PathTime(12)==60 && shot.PathTime(32)==source.TotalSeconds &&
                GeoPreview.OrbitName(shot)==GeoPreview.ShotName(kind) &&
                source.WithTiming(new()).Sample(70,45)==source.Sample(70,45),"Timing "+kind);
        }
        tour.LargeAircraftApproachSeconds=original;
        Set("FollowApproach",60); Set("Orbit",0); Set("Fixed",30); Set("Shot",0); Set("Solar",30);
        Console.WriteLine("PASS Orbit settings, persistence, mode labels and camera timelines");
    }
}
