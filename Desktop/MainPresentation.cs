using System.Runtime.InteropServices;
using System.Windows.Interop;
using CommonGeoRenderer;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Win_JapanMap.Services;
using Win_AirMap.Models;
using Win_AirMap.ViewModels;
using ScreenOverlay=CommonGeoRenderer.Native.ScreenOverlay;
using WPath=System.Windows.Shapes.Path;

namespace Win_JapanMap;

internal sealed partial class GeoPreview
{
    private readonly ComboBox airports=new(){Width=174,DisplayMemberPath="Name",ItemsSource=AirportTourPlanner.Airports};
    private readonly TextBlock metrics=new(){Foreground=Brushes.White,FontSize=11,VerticalAlignment=VerticalAlignment.Center};
    private readonly TextBlock upcoming=new(){Foreground=Brushes.White,FontSize=10,VerticalAlignment=VerticalAlignment.Center};
    private readonly TextBlock clockText=Caption(22), airportName=Caption(34),english=Caption(17),credit=Caption(11);
    private const int LocatorMargin=12;
    private Point? locatorPoint;
    private readonly DispatcherTimer orbitTimer=new(){Interval=TimeSpan.FromMilliseconds(40)};
    private readonly ComboBox mode=new(){Width=108,MaxDropDownHeight=420};
    private bool selecting,playingViews;
    private sealed class CameraTrack(GeoPane pane,int[] sequence,int start)
    {
        public readonly GeoPane Pane=pane;
        public readonly int[] Sequence=sequence;
        public int Index=Math.Max(0,Array.IndexOf(sequence,start));
        public int Step=1;
    }
    private readonly List<CameraTrack> playbackTracks=[];
    private static string PlaybackPath=>Path.Combine(DesktopApp.Root,"view-playback.json");
    private sealed record Playback(bool Active,bool Row,int Start);
    private Playback playback=new(false,false,0);
    private void StorePlayback()=>File.WriteAllText(PlaybackPath,System.Text.Json.JsonSerializer.Serialize(playback with{Active=playingViews}));
    private void ShowBookmark(int index){
        StopPlaneOrbit();
        if(wide.IsVisible || !IsLoaded)wide.ShowSaved(index);
        airportName.Text=wide.CameraNames[index];
        english.Text="";
        planned=null;
        TickLabels();
    }
    private void PlayViews(int start,bool row){
        var route=wide.CameraSequence(start,row);
        if(route.Length==0){MessageBox.Show(this,"先に「操作」から現在の視点を保存してください。","保存視点");return;}
        tour.EnableBit=false;
        StopPlaneOrbit();resumeAirportTour=false;
        playingViews=true;
        playback=new(true,row,start);
        playbackTracks.Clear();
        var slot=wide.CameraSlot(start);
        foreach(var pane in new[]{wide,detail!,airport!}){
            if(!pane.IsVisible && pane!=wide)continue;
            int at=pane==wide?start:pane.IndexOfSlot(slot);
            if(at<0 && row)continue;
            at=Math.Max(0,at);
            var seq=pane==wide?route:pane.CameraSequence(at,row);
            if(seq.Length==0)continue;
            var track=new CameraTrack(pane,seq,at);
            playbackTracks.Add(track);
            if(pane==wide)ShowBookmark(seq[track.Index]);else pane.ShowSaved(seq[track.Index]);
        }
        playingViews=playbackTracks.Any(t=>t.Sequence.Length>1);
        legStart=GeoPane.Now;
        legSeconds=vm.Settings.ViewpointPlaybackSeconds;
    }
    private void StopViews(){
        StopFixedTour();
        StopOtherViews();
    }
    private void StopOtherViews(){
        playingViews=tour.EnableBit=wide.Orbit=false;planned=null;StopPlaneOrbit();resumeAirportTour=false;preloadCycle=-1;tourTransition?.Cancel();wide.CancelPreload();
    }
    private double legStart,legSeconds;
    private void AdvanceView(double now)
    {
        if(!playingViews || WindowState==WindowState.Minimized || now<legStart)return;
        double elapsed=now-legStart;
        foreach(var track in playbackTracks){
            if(track.Sequence.Length<2 || !track.Pane.IsVisible)continue;
            int next=track.Index+track.Step;
            if(next<0 || next>=track.Sequence.Length){
                track.Step=-track.Step;
                next=track.Index+track.Step;
            }
            if(elapsed<legSeconds){
                track.Pane.InterpolateView(track.Sequence[track.Index],track.Sequence[next],
                    elapsed/legSeconds,vm.Settings.ViewpointMovePitchDownDeg);
            }else{
                track.Index=next;
                if(track.Pane==wide)ShowBookmark(track.Sequence[next]);
                else track.Pane.ShowSaved(track.Sequence[next]);
            }
        }
        if(elapsed<legSeconds)return;
        legStart=now+vm.Settings.ViewpointPlaybackHoldSeconds;
        legSeconds=vm.Settings.ViewpointPlaybackSeconds;
    }
    internal bool IsTourActive => tour?.EnableBit == true;
    private double orbitTime;
    internal sealed record TourStop(AirportTourShot? Shot, AirportTourVisitCamera? Camera = null, LargeAircraftFollowPath? Follow = null)
    {
        // Roll once per visit, before any preload. A deferred visit keeps this decision.
        internal bool Approach { get; private init; }
        internal static TourStop ForAirport(AirportTourShot shot, bool enabled, Random random, AirportTourVisitCamera? camera = null)
            => new(shot, camera) { Approach = enabled && random.Next(2) == 0 };
        public RenderedAircraft? Large => Camera?.Mode==AirportTourCameraMode.LargeAircraftOrbit ? Camera.Aircraft : null;
    }
    private TourStop? planned;
    private static TextBlock Caption(double size)=>new(){FontSize=size,Foreground=Brushes.White,FontWeight=FontWeights.SemiBold,HorizontalAlignment=HorizontalAlignment.Right,Effect=new System.Windows.Media.Effects.DropShadowEffect{BlurRadius=4,ShadowDepth=1}};
    private void SetupMain()
    {
        var dock=(DockPanel)Content;
        dock.Background=Brushes.Black;
        var bar=new DockPanel{Height=DesktopApp.Extra>0?DesktopApp.Extra:24,Background=new SolidColorBrush(Color.FromRgb(14,23,27)),LastChildFill=true};
        DockPanel.SetDock(bar,Dock.Top);
        dock.Children.Insert(0,bar);
        var left=new StackPanel{Orientation=Orientation.Horizontal};
        var right=new StackPanel{Orientation=Orientation.Horizontal};
        DockPanel.SetDock(right,Dock.Right);
        bar.Children.Add(left);bar.Children.Add(right);
        var title=Caption(15);title.Text="AirMap  (1画面)";title.HorizontalAlignment=HorizontalAlignment.Left;title.Margin=new Thickness(10,1,0,0);
        bar.Children.Add(title);
        Button Add(Panel p,string name,Action fn,double width=0){
            var b=new Button{Content=name,Margin=new Thickness(2,1,2,1),Padding=new Thickness(3,0,3,0),MinWidth=width};
            b.Click+=(_,_)=>fn();p.Children.Add(b);return b;
        }
        void Label(Panel p,string name){var t=Caption(11);t.Text=name;t.VerticalAlignment=VerticalAlignment.Center;t.Margin=new Thickness(6,0,3,0);p.Children.Add(t);}
        var menu=new ContextMenu();
        void Item(string name,Action action){var m=new MenuItem{Header=name};m.Click+=(_,_)=>action();menu.Items.Add(m);}
        Item("航空機・地図設定",Settings);Item("記録ファイルを選択",Browse);
        Item("記録フォルダーを選択",()=>Folder(vm.SetDataPlaybackFile));
        Item("過去データを再生",async ()=>{await Stop();if(!stopping)vm.PlayDataCommand.Execute(null);});
        foreach(var label in new[]{"Manual","空港巡回","保存視点","3画面","Detail","Airport","固定カメラ巡回"})mode.Items.Add(label);
        int bookmarkStart=mode.Items.Count;
        foreach(var name in wide.CameraNames)mode.Items.Add(name);
        mode.SelectedIndex=tour.EnableBit?1:0;
        Item("現在の視点を保存",()=>{wide.SaveCamera();mode.Items.Add(wide.CameraNames[^1]);});
        void ManualAngle(Action<GeoPane> set)
        {
            StopViews();
            if(mode.SelectedIndex is not (3 or 4 or 5)) mode.SelectedIndex=0;
            set(mode.SelectedIndex switch { 4=>detail!, 5=>airport!, _=>wide });
            TickLabels();
        }
        Item("地上 2 m から水平（0°）",()=>ManualAngle(p=>p.SetGroundAngle(0)));
        Item("地上 2 m から見上げ（+30°）",()=>ManualAngle(p=>p.SetGroundAngle(30)));
        Item("俯瞰に戻る",()=>ManualAngle(p=>p.SetAerial()));
        Item("空港旋回 切替",()=>tour.AirportOrbitEnableBit=!tour.AirportOrbitEnableBit);
        Item("日本位置図 切替",()=>options.AirportLocationMapEnableBit=!options.AirportLocationMapEnableBit);
        foreach(var n in new[]{"夜景オフ","夜景自動","強制夜間"})Item(n,()=>{vm.Settings.NightLightingEnableBit=n!="夜景オフ";vm.Settings.NightLightingForceNightEnableBit=n=="強制夜間";RefreshScene();});
        var gear=Add(left,"⚙",Settings,34);gear.ContextMenu=menu;
        Add(left,"Start",async ()=>await StartLive(),72);
        Add(left,"Stop",async ()=>await Stop(),72);
        Label(left,"空港");left.Children.Add(airports);
        airports.SelectionChanged+=(_,_)=>{
            if(selecting||airports.SelectedItem is not TourAirport a)return;
            planned=null;
            ShowShot(planner.PlanManualShot(a,tour));
        };
        Add(left,"別角度",()=>{if(lastAirport!=null)ShowShot(planner.PlanManualShot(lastAirport,tour));});
        Add(left,"操作 ▾",()=>menu.IsOpen=true);
        Label(right,"地図");
        string[] sources=["航空写真","Esri","標準地図","Bing"];
        bool restoreBing=DesktopApp.Map=="Bing";
        if(restoreBing)DesktopApp.Map="航空写真";
        var maps=new ComboBox{Width=178,ItemsSource=new[]{"国土地理院（写真地図）","Esri（ArcGIS Location Platform）","国土地理院（標準地図）","衛星写真（Bing）"},SelectedIndex=Array.IndexOf(sources,DesktopApp.Map)};
        bool reverting=false;
        maps.SelectionChanged+=async (_,_)=>{
            if(reverting||maps.SelectedIndex<0)return;
            string selected=sources[maps.SelectedIndex];
            BingImagery? bing=null;
            if(selected=="Bing"){
                maps.IsEnabled=false;
                try{
                    bing=await BingImagery.Open(vm.Settings.CesiumIonToken,CancellationToken.None);
                    if(closed || stopping)return;
                }catch(Exception){
                    if(closed || stopping)return;
                    reverting=true;maps.SelectedIndex=Array.IndexOf(sources,DesktopApp.Map);reverting=false;
                    MessageBox.Show(this,"Bing 衛星写真を取得できません。地図・昼夜設定の Cesium ion トークンと利用権限、接続を確認してください。現在の地図を維持します。","地図");
                    return;
                }finally{maps.IsEnabled=true;}
            }
            DesktopApp.Map=selected;
            vm.Settings.BackgroundImagery=selected switch{"Bing"=>CesiumMapSettings.BingImagery,
                "Esri"=>CesiumMapSettings.EsriWorldImageryProvider,_=>CesiumMapSettings.GsiImagery};
            File.WriteAllText(DesktopApp.MapFile,selected);
            foreach(var p in new[]{wide,detail!,airport!})p.ChangeMap(selected,vm.Settings.EsriApiKey??"",bing);
        };
        if(restoreBing)ContentRendered+=(_,_)=>maps.SelectedIndex=3;
        right.Children.Add(maps);
        var sizes=new ComboBox{Width=76,ItemsSource=new[]{"1440p","1080p","2160p"},SelectedItem=$"{DesktopApp.RenderHeight}p"};
        sizes.SelectionChanged+=(_,_)=>{if(sizes.SelectedItem is string text && uint.TryParse(text.TrimEnd('p'),out var h))ApplyResolution(h);};
        right.Children.Add(sizes);
        Label(right,"View");right.Children.Add(mode);
        var seconds=new TextBox{Text=vm.Settings.ViewpointPlaybackSeconds.ToString("0"),Width=42,TextAlignment=TextAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center};
        var duration=new StackPanel{Orientation=Orientation.Horizontal};
        duration.Children.Add(seconds);Label(duration,"s");
        right.Children.Add(duration);
        right.Children.Add(fixedStatus);
        void Layout(int index){
            views.Columns=index==3?3:1;
            for(int i=0;i<3;i++)views.Children[i].Visibility=index==3 || i==(index is 4 or 5?index-3:0)?Visibility.Visible:Visibility.Collapsed;
            title.Text=index==3?"AirMap  (3画面)":"AirMap  (1画面)";
            RefreshScene();
        }
        void BindSeconds(){
            bool fixedMode=mode.SelectedIndex==FixedMode;
            duration.Visibility=fixedMode?Visibility.Collapsed:Visibility.Visible;
            fixedStatus.Visibility=fixedMode?Visibility.Visible:Visibility.Collapsed;
            if(fixedMode)return;
            bool airportMode=mode.SelectedIndex==1;
            seconds.ToolTip=airportMode?"空港ごとの滞在時間（秒）":"保存視点間の移動時間（秒）";
            seconds.SetBinding(TextBox.TextProperty,new System.Windows.Data.Binding(airportMode?"StaySeconds":"ViewpointPlaybackSeconds"){
                Source=airportMode?tour:vm.Settings,Mode=System.Windows.Data.BindingMode.TwoWay});
        }
        mode.SelectionChanged+=(_,_)=>{
            BindSeconds();
            int selected=mode.SelectedIndex;
            Layout(selected);
            if(selected>=bookmarkStart){StopViews();ShowBookmark(selected-bookmarkStart);}
            else if(selected==0)StopViews();
            else if(selected!=FixedMode)StopFixedTour();
        };
        Layout(0);
        BindSeconds();
        Add(right,"ViewStart",()=>{
            int selected=mode.SelectedIndex;
            if(selected==FixedMode){StartFixedTour(restart:true);return;}
            if(selected!=1){PlayViews(Math.Max(0,selected-bookmarkStart),false);return;}
            playingViews=false;
            tour.EnableBit=true;
            planned=null;cycle=0;preloadCycle=-1;
            nextTour=DateTime.MinValue;
            wide.Orbit=tour.AirportOrbitEnableBit;
            NextAirport();
        });
        var rowButton=Add(right,"PlayRow",()=>PlayViews(Math.Max(0,mode.SelectedIndex-bookmarkStart),true));
        rowButton.IsEnabled=mode.SelectedIndex>=bookmarkStart;
        mode.SelectionChanged+=(_,_)=>rowButton.IsEnabled=mode.SelectedIndex>=bookmarkStart;
        Add(right,"ViewStop",StopViews);
        Add(right,"次空港",()=>NextAirport());
        Add(right,"主要空港",()=>{
            var list=AirportTourPlanner.Airports.Where(a=>AirportTourPlanner.MajorAirportCodes.Contains(a.Code)).ToList();
            if(list.Count>0)ShowShot(planner.PlanManualShot(list[(list.IndexOf(lastAirport!)+1)%list.Count],tour));
        });
        right.Children.Add(metrics);right.Children.Add(upcoming);
        bar.SizeChanged+=(_,_)=>{
            upcoming.Visibility=ActualWidth>=2000?Visibility.Visible:Visibility.Collapsed;
            metrics.Visibility=ActualWidth>=1650?Visibility.Visible:Visibility.Collapsed;
            title.Visibility=ActualWidth>=1560?Visibility.Visible:Visibility.Collapsed;
            left.LayoutTransform=right.LayoutTransform=new ScaleTransform(Math.Min(1,ActualWidth/1350),Math.Min(1,ActualWidth/1350));
        };
        wide.ManualMapInput=()=>{CancelAirportApproach();if(!tour.EnableBit){StopViews();if(mode.SelectedIndex is not (0 or 3))mode.SelectedIndex=0;}};
        SetupOverlay();
        SourceInitialized+=(_,_)=>{ ((HwndSource)PresentationSource.FromVisual(this)).AddHook(ExtendWindowTrackSize); ApplyResolution(DesktopApp.RenderHeight); };
        var first=AirportTourPlanner.NextSpecifiedAirport(tour.AirportCodes,null)??AirportTourPlanner.Airports.First(a=>a.Code=="RJTT");
        ShowShot(first.Code=="RJTT"?new(first,0,-20.9,5228,0,false,10215):planner.PlanManualShot(first,tour));
        if(fixedTour.EnableBit){
            // The render host can begin loading terrain before the window's Loaded event.
            wide.ShowSaved(fixedRoute[0].Camera);
            Loaded+=(_,_)=>{if(fixedTour.EnableBit)StartFixedTour();};
        }else if(!tour.EnableBit && File.Exists(PlaybackPath)){
            try{
                var config=System.Text.Json.JsonSerializer.Deserialize<Playback>(File.ReadAllText(PlaybackPath));
                if(config is {Active:true} && config.Start>=0 && config.Start<wide.CameraNames.Length){
                    mode.SelectedIndex=bookmarkStart+config.Start;
                    PlayViews(config.Start,config.Row);
                }
            }catch(System.Text.Json.JsonException){DesktopApp.Log("view-playback.json format");}
        }
        orbitTimer.Tick+=(_,_)=>{
            double now=GeoPane.Now;
            if(!solarTesting)AdvanceView(now);

        };
        wide.BeforeOrbitFrame = now =>
        {
            double delta = orbitTime > 0 ? Math.Clamp(now - orbitTime, 0, .2) : 0;
            orbitTime = now;
            if (tourCameraLocked) return false;
            if (arrival != null) { AdvanceAirportApproach(now); return true; }
            if (orbitKey != null) { TickPlaneOrbit(now, delta); return true; }
            if (wide.Orbit && tour.AirportOrbitEnableBit && !playingViews)
            {
                wide.Turn(delta * tour.AirportOrbitSpeedDegPerSecond);
                return true;
            }
            return false;
        };
        wide.EnsureOrbitFrames();
        orbitTimer.Start();Closed+=(_,_)=>orbitTimer.Stop();
    }

    private int _windowWidthPixels, _windowHeightPixels;
    private nint ExtendWindowTrackSize(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        const int getMinMaxInfo = 0x0024;
        if (message != getMinMaxInfo || lParam == 0 || _windowWidthPixels == 0) return 0;

        // Let WPF apply its usual constraints while allowing a preset larger than the current monitor.
        var limits = Marshal.PtrToStructure<WindowTrackLimits>(lParam);
        limits.MaxTrackWidth = Math.Max(limits.MaxTrackWidth, _windowWidthPixels);
        limits.MaxTrackHeight = Math.Max(limits.MaxTrackHeight, _windowHeightPixels);
        Marshal.StructureToPtr(limits, lParam, false);
        return 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowTrackLimits
    {
        public int ReservedX, ReservedY;
        public int MaxWidth, MaxHeight;
        public int MaxX, MaxY;
        public int MinTrackWidth, MinTrackHeight;
        public int MaxTrackWidth, MaxTrackHeight;
    }

    private void ApplyResolution(uint h)
    {
        WindowState=WindowState.Normal;
        var dpi=VisualTreeHelper.GetDpi(this);
        var client=(FrameworkElement)Content;
        double frameW=client.ActualWidth>0?Math.Max(0,ActualWidth-client.ActualWidth):16;
        double frameH=client.ActualHeight>0?Math.Max(0,ActualHeight-client.ActualHeight):39;
        _windowWidthPixels=(int)Math.Ceiling(h*16/9+frameW*dpi.DpiScaleX);
        _windowHeightPixels=(int)Math.Ceiling(h+DesktopApp.Extra+frameH*dpi.DpiScaleY);
        Width=h*16/9/dpi.DpiScaleX+frameW;
        Height=(h+DesktopApp.Extra)/dpi.DpiScaleY+frameH;
        if(h==DesktopApp.RenderHeight)return;
        DesktopApp.RenderHeight=h;
        var config=System.Text.Json.Nodes.JsonNode.Parse(File.Exists(DesktopApp.ResolutionPath)?File.ReadAllText(DesktopApp.ResolutionPath):"{}")!;
        config["Height"]=h;
        File.WriteAllText(DesktopApp.ResolutionPath,config.ToJsonString());
        wide.ResizeRenderer();
    }

    internal static ScreenOverlay RasterizeOverlay(FrameworkElement layer,int w,int h)
    {
        layer.Arrange(new Rect(0,0,w,h));
        layer.UpdateLayout();
        var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
        bitmap.Render(layer);
        var pixels=new byte[w*h*4];
        bitmap.CopyPixels(pixels,w*4,0);
        return new(pixels,w,h,0,0,1,1);
    }

    internal static Point? LocatorPoint(TourAirport? airport,string? key,RenderedAircraft? tracked)
    {
        if(key!=null && (tracked==null || tracked.Key!=key))return null;
        if(key==null && airport==null)return null;
        double lon=key!=null ? tracked!.Lon : airport!.Longitude;
        double lat=key!=null ? tracked!.Lat : airport!.Latitude;
        if(!double.IsFinite(lon+lat) || Math.Abs(lon)>180 || Math.Abs(lat)>90)return null;
        // Same projection as Data/japan-outline.xaml.
        return new((lon-122.2)*9,(46.2-lat)*11);
    }

    internal static (ScreenOverlay Map, ScreenOverlay Dot) PositionLocator(
        ScreenOverlay map,ScreenOverlay dot,Point point,Size viewport)
    {
        // Fit offshore flights without pinning the dot to a false location.
        const double margin=LocatorMargin;
        double left=Math.Min(0,point.X), top=Math.Min(0,point.Y);
        double w=map.Width-2*margin, h=map.Height-2*margin;
        double scale=Math.Min(w/(Math.Max(w,point.X)-left),h/(Math.Max(h,point.Y)-top));
        double x=margin-(margin+left)*scale, y=viewport.Height-map.Height+margin-(margin+top)*scale;
        return (map with {X=(float)(x/viewport.Width),Y=(float)(y/viewport.Height),
                    W=(float)(map.Width*scale/viewport.Width),H=(float)(map.Height*scale/viewport.Height)},
            dot with {X=(float)((x+(point.X+margin)*scale-dot.Width*.5)/viewport.Width),
                      Y=(float)((y+(point.Y+margin)*scale-dot.Height*.5)/viewport.Height),
                      W=(float)(dot.Width/viewport.Width),H=(float)(dot.Height/viewport.Height)});
    }

    internal static (ScreenOverlay Map, ScreenOverlay Dot) CreateLocatorOverlays()
    {
        const int width=296+2*LocatorMargin, height=252+2*LocatorMargin;
        var locator=new Canvas { Width=296, Height=252, Margin=new Thickness(LocatorMargin) };
        var resource=new ResourceDictionary{Source=new Uri("/Win_JapanMap_Evergine_Cesium;component/Data/japan-outline.xaml",UriKind.Relative)};
        locator.Children.Add(new WPath{Data=(Geometry)resource["JapanOutline"],Fill=Brushes.AliceBlue,Stroke=Brushes.DarkSlateGray,StrokeThickness=.8});
        // Keep the outline and dot as separate immutable textures. A moving
        // aircraft only changes viewport coordinates, even outside the inset.
        var marker=new System.Windows.Shapes.Ellipse
            {Width=11,Height=11,Stroke=Brushes.White,StrokeThickness=1.5,Fill=Brushes.Crimson};
        var layer=new Grid { Children = { locator } };
        layer.Measure(new Size(width,height));
        marker.Measure(new Size(11,11));
        return (RasterizeOverlay(layer,width,height),RasterizeOverlay(marker,11,11));
    }

    internal static string CreditLine(string map, string weather)
    {
        // Provider credits can contain explicit line breaks, even with NoWrap.
        string text = string.IsNullOrWhiteSpace(weather) ? map : $"{map} · {weather}";
        return string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    internal static Viewbox CreditLayer(TextBlock label)
    {
        label.TextWrapping=TextWrapping.NoWrap;
        label.Background=new SolidColorBrush(Color.FromArgb(190,10,18,20));
        label.Padding=new Thickness(3,0,3,0);
        // Preserve the complete attribution. Only shrink if the pane is narrow.
        return new Viewbox { Child=label, Stretch=Stretch.Uniform, StretchDirection=StretchDirection.DownOnly,
            HorizontalAlignment=HorizontalAlignment.Right, VerticalAlignment=VerticalAlignment.Bottom };
    }

    private void SetupOverlay()
    {
        var (outline,marker)=CreateLocatorOverlays();
        english.TextAlignment=TextAlignment.Right;
        var caption=new StackPanel{Margin=new Thickness(0,40,48,0),VerticalAlignment=VerticalAlignment.Top,Children={clockText,airportName,english}};
        var layers = new FrameworkElement[] { new Grid { Children = { caption } }, CreditLayer(credit) };
        // An overlay can outlive the UI tick on the render worker. Reuse immutable pixels,
        // never write into a buffer already handed to the renderer.
        var cache=new (Size Size, string Text, string Title, string Detail, ScreenOverlay? Image)[layers.Length];
        void Place()
        {
            var target = views.Children.OfType<GeoPane>().FirstOrDefault(p => p.Visibility == Visibility.Visible && p.IsVisible);
            foreach (var pane in views.Children.OfType<GeoPane>())
                if (pane != target) pane.SetScreenOverlays([]);
            if (target is null || target.ActualWidth < 1 || target.ActualHeight < 1) return;
            double width = target.ActualWidth, height = target.ActualHeight;
            var overlays = new List<ScreenOverlay>(layers.Length+2);
            var size = new Size(width,height);
            for (int i = 0; i < layers.Length; i++)
            {
                var layer = layers[i];
                string text=i==0 ? clockText.Text : credit.Text;
                string title=i==0 ? airportName.Text : "", detail=i==0 ? english.Text : "";
                ref var entry=ref cache[i];
                if(entry.Size!=size || entry.Text!=text || entry.Title!=title || entry.Detail!=detail)
                {
                    entry=(size,text,title,detail,null);
                    layer.Measure(size);
                    int w=(int)Math.Ceiling(layer.DesiredSize.Width), h=(int)Math.Ceiling(layer.DesiredSize.Height);
                    if(w<=0 || h<=0)continue;
                    entry.Image=RasterizeOverlay(layer,w,h) with {
                        X=(float)(Math.Max(0,width-w)/width), Y=(float)(i==0?0:Math.Max(0,height-h)/height),
                        W=(float)(w/width), H=(float)(h/height) };
                }
                if(entry.Image is {} image)overlays.Add(image);
            }
            if(locatorPoint is {} point)
            {
                var (map,dot)=PositionLocator(outline,marker,point,size);
                overlays.Add(map);
                overlays.Add(dot);
            }
            target.SetScreenOverlays(overlays);
        }
        refreshScreenOverlays = Place;
        foreach (var pane in views.Children.OfType<GeoPane>())
        {
            pane.SizeChanged += (_,_) => Place();
            pane.IsVisibleChanged += (_,_) => Place();
        }
    }
    private Action? refreshScreenOverlays;
    private void ShowShot(AirportTourShot shot) =>
        ShowAirportStop(TourStop.ForAirport(shot, tour.AirportApproachEnableBit, Random.Shared));

    private void ShowAirportStop(TourStop stop)
    {
        var shot=stop.Shot!;
        var selected=stop.Camera;
        LeaveFixedTour();
        StopPlaneOrbit();
        lastAirport=shot.Airport;planned=null;playingViews=false;
        UpdateFlightAwareAirportSelection(latestInput, force:true);
        selecting=true;airports.SelectedItem=lastAirport;selecting=false;
        airportName.Text=lastAirport.Name;english.Text=lastAirport.EnglishName;
        bool descend=stop.Approach && tour.AirportApproachEnableBit && !fixedTour.EnableBit;
        var path=AirportApproachPath.For(shot);
        if(descend)arrival=new(shot,selected,path);
        wide.ShowAirport(path,descend);
        detail!.FollowTour(shot);
        airport!.FollowTour(shot);
        if(!descend)BeginAirportStay(shot,selected);
        TickLabels();
    }

    private sealed record AirportArrival(AirportTourShot Shot, AirportTourVisitCamera? Camera, AirportApproachPath Path)
    {
        internal double? WaitingSince;
        internal double? Started;
    }
    private AirportArrival? arrival;

    private void CancelAirportApproach()
    {
        if(arrival==null)return;
        arrival=null;
        wide.EndAirportApproach();
    }

    private void AdvanceAirportApproach(double now)
    {
        if(arrival is not {} active)return;
        // Do not spend the descent on the previous airport while the initial map loads.
        // Bound the wait so a missing tile cannot stall the tour indefinitely.
        if(active.Started==null)
        {
            active.WaitingSince??=now;
            if(tour.AirportApproachEnableBit && !wide.AirportMapReady && now-active.WaitingSince.Value<30)return;
            active.Started=now;
        }
        double elapsed=tour.AirportApproachEnableBit ? now-active.Started.Value : AirportApproachPath.Seconds;
        wide.ApplyAirportApproach(active.Path,elapsed);
        if(elapsed<AirportApproachPath.Seconds)return;
        CancelAirportApproach();
        BeginAirportStay(active.Shot,active.Camera);
    }

    private void BeginAirportStay(AirportTourShot shot, AirportTourVisitCamera? selected)
    {
        nextTour=DateTime.Now.AddSeconds(Math.Max(1,AirportTourPlanner.StayDurationSeconds(tour.StaySeconds,shot)));
        if(tour.EnableBit)
        {
            GetOrbitTargets().TryGetValue(shot.Airport.Code,out var target);
            // Recheck the selected aircraft after preloading and the optional descent.
            var camera=selected;
            if(camera==null || camera.Mode==AirportTourCameraMode.AircraftOrbit && camera.Aircraft?.Key!=target?.Key)
                camera=AirportTourVisitCamera.Select(tour,target,Random.Shared);
            wide.Orbit=camera?.Mode==AirportTourCameraMode.AirportOrbit;
            if(camera?.Mode==AirportTourCameraMode.AircraftOrbit && target!=null)
            {
                planeTourCount++;
                StartPlaneOrbit(target,2500,18,camera.OrbitSpeedDegPerSecond??tour.AircraftOrbitSpeedDegPerSecond,"通常旋回",true);
            }
        }
    }
    private void TickLabels(){
        var tracked=orbitKey==null ? null : CurrentFlight(orbitKey);
        if(largeOrbitActive && tracked!=null)
        {
            airportName.Text=FlightName(tracked);
            english.Text=LargeFlightCaption(tracked,vm.DestinationName(tracked));
        }
        clockText.Text=DateTime.Now.ToString("yyyy/MM/dd HH:mm:ss");
        locatorPoint=options.AirportLocationMapEnableBit && fixedRun==null
            ? LocatorPoint(lastAirport,orbitKey,tracked) : null;
        UpdateFixedStatus();
        metrics.Text=wide.Metrics;
        upcoming.Text=planned?.Large is {} large ? "  次の大型機 "+FlightName(large) :
            planned?.Shot is {} shot ? "  次の空港 "+shot.Airport.Name :tour.EnableBit?"  次の空港: 未選定（切替約15秒前に選定）":"";
        credit.Text=CreditLine(wide.Credit,CloudCredit(compact:true));
        refreshScreenOverlays?.Invoke();
        info.Text=vm.StatusText;
    }
    private int preloadCycle=-1;
    private void TickMain(){
        UpdateCloudLayers();
        TickLabels();
        wide.UpdatePlaceLabels();
        detail?.UpdatePlaceLabels();
        airport?.UpdatePlaceLabels();
        wide.UpdateSolarTime(vm.IsDataPlaying?vm.DataPlaybackTime:null);
        if(solarTesting)
        {
            if(GeoPane.Now-orbitStarted>=LargeAircraftFollowPath.DurationSeconds)FinishSolarTest();
            return;
        }
        if(arrival!=null || !tour.EnableBit || playingViews || tourTransition!=null)return;
        if(DateTime.Now>=nextTour)NextAirport();
        else if(planned==null && DateTime.Now>=nextTour.AddSeconds(-15))
        {
            planned=PlanNext();
            if(planned!=null && tour.PreloadEnableBit && preloadCycle!=cycle)
            {preloadCycle=cycle;PreloadStop(planned);}
        }
    }
}
internal sealed partial class GeoPane
{
    internal void ResizeRenderer()
    {
        if(!initialized)return;
        cityRequest?.Cancel();
        detailRequest?.Cancel();
        coverageRequest?.Cancel();
        renderer.Dispose();
        renderer.Initialize(viewport.Handle,DesktopApp.RenderWidth,DesktopApp.RenderHeight);
        cloudLayer?.Rebind();
        displayed=null;pending?.Cancel();Navigate(view);
    }
    internal bool Orbit;
    internal string Metrics
    {
        get
        {
            var pose=CameraPose;
            string angle = Math.Abs(pose.Pitch)<.0008f ? "水平 0°" :
                $"{(pose.Pitch>0?"仰角":"俯角")} {Math.Abs(pose.Pitch)*180/Math.PI:F1}°";
            return $"  高度 {pose.Height:N0}m / 距離 {Math.Max(0,pose.Radius):N0}m / {angle}";
        }
    }
    internal string Credit=>(useEsri && !sessionReady?sessions.StatusText:attribution.Text)+" · PLATEAU（国交省） · NASA Black Marble · © OpenStreetMap contributors";
    internal void Turn(double degrees){yaw-=(float)(degrees*Math.PI/180);if(displayed==null)Draw();else{drawPending=true;Subscribe();}}
    internal bool AirportMapReady=>displayed?.Camera==view.Camera;
    private bool airportDescending;
    internal void ShowAirport(AirportApproachPath path,bool descend)
    {
        Orbit=true;
        ground=default;
        airportDescending=descend;
        var pose=path.Sample(descend ? 0 : AirportApproachPath.Seconds);
        yaw=path.Yaw;
        tilt=pose.Tilt;
        renderer.LookUp=pose.LookUp;
        SetCenter(pose.View);
    }

    internal void ApplyAirportApproach(AirportApproachPath path,double elapsed)
    {
        var pose=path.Sample(elapsed);
        tilt=pose.Tilt;
        renderer.LookUp=pose.LookUp;
        view=pose.View;
        // Advance the pose every frame, but fetch terrain only at zoom-level changes.
        if(elapsed>=AirportApproachPath.Seconds || (pending==null && displayed?.Level!=view.Level))
            Navigate(view,trackingFlight:true);
    }

    internal void EndAirportApproach()=>airportDescending=false;
    internal string[] CameraNames=>saved.Items.Cast<Bookmark>().Select(b=>b.Name).ToArray();
    internal int CameraSlot(int i)=>((Bookmark)saved.Items[i]).Slot;
    internal int IndexOfSlot(int slot)=>slot<0?-1:Array.FindIndex(saved.Items.Cast<Bookmark>().ToArray(),b=>b.Slot==slot);
    internal int[] CameraSequence(int start,bool row){
        int count=saved.Items.Count;
        if(count==0)return [];
        var first=(Bookmark)saved.Items[start%count];
        return Enumerable.Range(0,count).Where(i=>{
            if(!row)return true;
            int slot=((Bookmark)saved.Items[i]).Slot;
            return first.Slot<0?slot<0:slot>=0 && slot/ViewpointGrid.AngleVariantCount==first.Slot/ViewpointGrid.AngleVariantCount;
        }).ToArray();
    }
    private double lastLegFetch;
    internal void InterpolateView(int from,int to,double fraction,double pitchDownDeg)
    {
        var a=(Bookmark)saved.Items[from];
        var b=(Bookmark)saved.Items[to];
        double t=fraction*fraction*(3-2*fraction);
        double arch=4*t*(1-t);
        double Mix(double x,double y)=>x+(y-x)*t;
        yaw=(float)(a.Yaw+Math.IEEERemainder(b.Yaw-a.Yaw,Math.Tau)*t);
        tilt=(float)Math.Clamp(Mix(a.Tilt,b.Tilt)+pitchDownDeg*arch*Math.PI/180,.1,1.55);
        renderer.LookUp=(float)Mix(a.LookUp,b.LookUp);
        double span=Math.Max(Math.Abs(a.View.Longitude-b.View.Longitude)*90000,Math.Abs(a.View.Latitude-b.View.Latitude)*111000);
        // Interpolate zoom beyond the last tile level as a continuous camera
        // distance. Two angles at the same spot must not fly back to 4 km.
        float rangeA = a.Ground.Resolve(a.View.Distance,a.Tilt,a.LookUp).Distance;
        float rangeB = b.Ground.Resolve(b.View.Distance,b.Tilt,b.LookUp).Distance;
        double pullback=Math.Max(0,Math.Log2(Math.Max(1,span)/Math.Max(rangeA,rangeB)));
        double zoom=Mix(a.View.Zoom+a.Ground.Steps,b.View.Zoom+b.Ground.Steps)-arch*pullback;
        ground=zoom<=14 ? default : new(zoom-14, (float)(Mix(a.Ground.SkyPitch,b.Ground.SkyPitch)-pitchDownDeg*arch*Math.PI/180));
        var target=new TerrainView(Mix(a.View.Longitude,b.View.Longitude),Mix(a.View.Latitude,b.View.Latitude),
            zoom).Clamp();
        // Move between uploads using the resident terrain. Bound tile requests while in transit.
        if(displayed is {} current && Now-lastLegFetch>=.55 && pending==null){
            var (east,north)=TerrainExtent.Offset(current,target);
            if(current.Level!=target.Level || Math.Max(Math.Abs(east),Math.Abs(north))>=128){
                lastLegFetch=Now;
                Navigate(target);
                return;
            }
        }
        view=target;
        drawPending=true;
        Subscribe();
    }
    internal void SaveCamera(){
        var b=new Bookmark($"{DateTime.Now:MM/dd HH:mm:ss}",view,yaw,tilt,scale,renderer.LookUp,Ground:ground);
        bookmarks.Add(b);saved.Items.Add(b);saved.SelectedItem=b;
        File.WriteAllText(CameraPath,System.Text.Json.JsonSerializer.Serialize(bookmarks));
    }
    internal void ShowSaved(int index){
        if(saved.Items.Count==0)return;
        saved.SelectedIndex=index%saved.Items.Count;
        var b=(Bookmark)saved.SelectedItem;
        ground=b.Ground;
        Orbit=false;renderer.LookUp=b.LookUp;yaw=b.Yaw;tilt=b.Tilt;scale=renderer.Style.TerrainScale;SetCenter(b.View);
    }
    internal void ChangeMap(string selected,string apiKey,BingImagery? bing=null){
        if(closed)return;
        pending?.Cancel();
        cityRequest?.Cancel();
        detailRequest?.Cancel();
        CancelPreload();
        useEsri=false;
        sessions.Configure(false,key);
        sessionReady=false;revision=0;displayed=null;
        var before=tiles;
        tiles=new(selected=="航空写真"){IncludeNightAtlas=true,Bing=bing};
        before.Dispose();
        useEsri=selected=="Esri";
        attribution.Text=bing!=null?bing.Credit+"　標高：国土地理院":useEsri?"Powered by Esri":$"出典：国土地理院（{selected}・標高タイルを加工）";
        if(!initialized)return;
        if(useEsri){key=apiKey.Trim();sessions.Configure(true,key);}
        else Navigate(view);
    }
}
