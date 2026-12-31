using System.Windows;
using System.Windows.Controls;
using Win_AirMap;
using Win_AirMap.Models;
using Win_JapanMap.Services;

internal static partial class Program
{
    private static void TestAircraftPreviewButtons(SettingsWindow window)
    {
        var tab=window.Tabs.Items.OfType<TabItem>().Single(i=>i.Header as string=="飛行機 Orbit");
        var panel=(StackPanel)((ScrollViewer)tab.Content).Content;
        var target=panel.Children.OfType<Panel>().SelectMany(p=>p.Children.OfType<ComboBox>()).Single();
        var distance=panel.Children.OfType<TextBox>().First();
        var buttons=panel.Children.OfType<Panel>().SelectMany(p=>p.Children.OfType<Button>())
            .ToDictionary(b=>b.Content.ToString()!);
        void Click(string name) => buttons[name].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static RenderedAircraft Plane(string reg, string type="B763", double age=0) => new() {
            Key="flight-"+reg, Reg=reg, Flight="ANA793", ScheduleFlightNumber="NH793", TypeCode=type,
            GroundSpeedKt=410, TrackDeg=255, AltitudeFt=31000, Lat=35.55, Lon=139.78, PositionAgeSeconds=age };
        var plane=Plane("JA123A");
        RenderedAircraft[] traffic=[Plane("JA999A","B738"),Plane("JA555A",age:61),plane];
        foreach(var key in new[]{"","ana 793","NH-793","ja-123a"})
            Check(Win_JapanMap.GeoPreview.FindPreviewTarget(traffic,key,60)==(plane,null),"Preview aircraft "+key);
        var ambiguous=Win_JapanMap.GeoPreview.FindPreviewTarget([..traffic,Plane("JA456A")],"ANA793",60);
        Check(ambiguous.Plane==null && ambiguous.Error!=null &&
            Win_JapanMap.GeoPreview.FindPreviewTarget(traffic,"JA999A",60).Plane==null &&
            Win_JapanMap.GeoPreview.FindPreviewTarget(traffic,"JA555A",60).Plane==null,
            "Ambiguous, small and stale requests must not switch to another aircraft");
        int refreshes=0;
        window.OrbitFlightChoices=()=>{refreshes++;return AircraftPreviewChoice.From(traffic,60);};
        target.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        Check(target.IsEditable && target.Items.Count==1 && target.Text=="" &&
            target.Items[0].ToString()!.Contains("ANA793   B763   JA123A"),"Initial large aircraft list");
        var random=new Random(793);
        var requests=new List<(string Target,AircraftPreview Preview)>();
        window.AircraftPreviewRequested+=(target,preview)=>requests.Add((target,preview));
        LargeAircraftFollowPath? Select(string label, AircraftPreviewMode mode,string? expected=null)
        {
            requests.Clear();
            Click(label);
            Check(requests.Count==1 && requests[0].Target==(expected??target.Text) && requests[0].Preview.Mode==mode,
                "Aircraft preview request "+label);
            return requests[0].Preview.CreatePath(plane,DateTimeOffset.UnixEpoch,12000,random);
        }

        Check(Select("朝日テスト",AircraftPreviewMode.Sunrise)?.Sun?.Rising==true,"Automatic dawn target");
        Check(Select("側面 Orbit（接近・離脱）",AircraftPreviewMode.Orbit)==null,"Side orbit");
        target.SelectedIndex=0;
        var duplicate=Plane("JA012B");
        traffic=[duplicate,plane];
        target.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        Check(refreshes==1 && target.Items.Count==1,"Keep the list stable between refreshes");
        Click("更新");
        Check(refreshes==2 && target.Items.Count==2 && target.SelectedIndex==1,"Refresh and retain by aircraft key");
        Check(Select("夕日テスト",AircraftPreviewMode.Sunset,plane.Key)?.Sun?.Rising==false,"Explicit dusk target");
        Click("通常旋回");
        target.SelectedIndex=0;
        Select("追い越し撮影",AircraftPreviewMode.Cinematic,duplicate.Key);
        traffic=[plane];
        Click("更新");
        Check(target.Items.Count==1 && target.SelectedIndex==-1 && target.Text.EndsWith("JA012B（対象外）"),
            "A vanished aircraft must not silently select another");
        Select("側面 Orbit（接近・離脱）",AircraftPreviewMode.Orbit,duplicate.Key);
        traffic=[plane,duplicate];
        Click("更新");
        Check(target.SelectedIndex==0 && target.Text.EndsWith("JA012B"),"Reselect a returning aircraft");
        target.Text="NH-793";
        Select("真上からの追尾",AircraftPreviewMode.Cinematic,"NH-793");
        traffic=[];
        Click("更新");
        Check(refreshes==5 && target.Items.Count==0 && target.Text=="NH-793","Keep typed text on empty refresh");
        Select("真上からの追尾",AircraftPreviewMode.Cinematic,"NH-793");
        Console.WriteLine("PASS Orbit flight picker refresh, filtering, duplicate flight, missing target and manual entry");
        // These fields govern the original manual orbit only.
        distance.Text="";
        var fixedPath=Select("固定追尾（9方向）",AircraftPreviewMode.Fixed)!.Value;
        Check(fixedPath.Direction is >=0 and <9 && fixedPath.TotalSeconds==90 &&
            fixedPath.Sample(60,255)==fixedPath.Sample(90,255),"Fixed tracking holds for 30 seconds");
        Check(Select("おまかせ（下の15種類）",AircraftPreviewMode.Cinematic)?.Shot!=null,"Random cinematic shot");

        string[] names=["上を回り込む","下を回り込む","前を回り込む","後ろを回り込む","斜め旋回","波打つ旋回",
            "自由旋回","追い越し撮影","正面すれ違い","真上からの追尾","下からの見上げ","後方追尾",
            "螺旋降下 Orbit","定点通過撮影","引き離し撮影"];
        var kinds=Enum.GetValues<AircraftShotKind>();
        Check(names.Length==kinds.Length,"Missing manual camera");
        for(int i=0;i<kinds.Length;i++)
        {
            target.Text=i%2==0 ? "" : "ANA793";
            var follow=Select(names[i],AircraftPreviewMode.Cinematic)!.Value;
            var shot=follow.Shot!;
            int duration=kinds[i] switch
            {
                AircraftShotKind.Flyby=>150, <=AircraftShotKind.Diagonal=>240, _=>210
            };
            Check(shot.Kind==kinds[i] && follow.Sun==null && follow.TotalSeconds==duration &&
                follow.Sample(0,255).Pitch==75 && follow.Sample(60,255).Distance==shot.StartDistance &&
                follow.Sample(duration,255)==shot.Sample(duration,255), "Manual approach and duration "+names[i]);
        }
        Click("Stop");
        Console.WriteLine("PASS flight Orbit buttons, auto and explicit targets, 15 shots, random, side, fixed, sunrise and sunset");
    }
}
