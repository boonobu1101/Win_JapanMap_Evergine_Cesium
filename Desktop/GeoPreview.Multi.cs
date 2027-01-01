#if GEO_PREVIEW
using CommonGeoRenderer;
using System.IO;
using CommonGeoRenderer.Wpf;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Win_AirMap.Models;
using Win_JapanMap.Aircraft;
using Win_JapanMap.Services;

namespace Win_JapanMap;

internal enum GeoRole { Wide, Detail, Airport }

internal sealed partial class GeoPreview : Window
{
    private readonly UniformGrid views = new() { Rows=1, Columns=3 };
    private readonly GeoPane wide;
    private readonly GeoPane? detail, airport;
    private readonly GeoAircraftAdapter shared = new(), local = new();
    private sealed record Snapshot(IReadOnlyList<RenderedAircraft> Frame, bool WideTypes, FlightStyle Wide,
        bool AirportTypes, FlightStyle Airport);
    private Snapshot? pending;
    private bool busy, closed;
    private double firstBatch = -1;
    private bool checkMulti = Environment.GetCommandLineArgs().Contains("--geo-live-check");

    public GeoPreview(bool smoke, bool photo, bool esri, bool aircraft = false, bool multi = false)
    {
        Title = "日本全国  Evergine DX11";
        wide = new(this,smoke && !multi,photo,esri,aircraft,GeoRole.Wide,multi);
        if (!multi)
        {
            SizeToContent = SizeToContent.WidthAndHeight;
            ResizeMode = ResizeMode.NoResize;
            Content = wide;
            return;
        }
        Title += "    Wide  /  Detail  /  Airport";
        MinWidth = Math.Min(1040,SystemParameters.WorkArea.Width);
        MinHeight = Math.Min(540,SystemParameters.WorkArea.Height);
        Width = Math.Min(1800,SystemParameters.WorkArea.Width * .96);
        Height = Math.Min(Width/3 + 345,SystemParameters.WorkArea.Height * .95);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        WindowStartupLocation=WindowStartupLocation.Manual;Left=0;Top=0;
        detail = new(this,false,photo,esri,true,GeoRole.Detail,true);
        airport = new(this,false,photo,esri,true,GeoRole.Airport,true);
        views.Children.Add(wide);
        views.Children.Add(detail);
        views.Children.Add(airport);
        var body = new DockPanel();
        body.Children.Add(views);
        Content = body;
        if (smoke) ContentRendered += async (_,_) => await VerifyMultiAsync();
        Closed += (_,_) => { closed=true; pending=null; };
    }

    private async Task VerifyMultiAsync()
    {
        var lines = new List<string>();
        int code = 0;
        try
        {
            var args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args,"--aircraft-frame");
            if (index < 0) throw new ArgumentException("--aircraft-frame が必要です");
            var frame = await Task.Run(()=>GeoPane.ReadFrames(args[index+1]).First());
            var options = new AircraftDisplayOptions();
            var app = new AppSettings();
            GeoPane[] panes = [wide,detail!,airport!];
            QueueAircraft(frame,options,app);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            while (busy || panes.Any(p=>!p.Ready)) await Task.Delay(50,timeout.Token);
            uint[] Capture() => panes.Select(p=>p.Capture(lines)).ToArray();
            var original = Capture();
            if (original.Distinct().Count()!=3) throw new InvalidDataException("Duplicate view");
            for (int i=0;i<panes.Length;i++)
            {
                panes[i].ProbeTurn(.35f);
                var changed = Capture();
                for (int j=0;j<panes.Length;j++)
                    if ((changed[j]!=original[j]) != (i==j)) throw new InvalidDataException($"Camera isolation {i}/{j}");
                original = changed;
            }
            QueueAircraft([],options,app);
            while (busy) await Task.Delay(50,timeout.Token);
            foreach (var pane in panes) pane.Capture(lines,true);
            lines.Add("OK independent cameras and shared clear");
        }
        catch (Exception ex) { lines.Add(ex.ToString()); code=1; }
        File.WriteAllLines(Path.Combine(Path.GetTempPath(),$"GeoMulti-{Environment.ProcessId}.log"),lines);
        Application.Current.Shutdown(code);
    }

    internal void FollowTour(AirportTourShot shot) => detail?.FollowTour(shot);

    internal static bool UseWideLayers(AircraftDisplayOptions options)
    {
        var a = options.Airport;
        return !options.AirportViewEnableBit && !a.ShowModelsEnableBit && !a.ShowLabelsEnableBit &&
               !a.ShowTrailsEnableBit && !a.AviationLightsEnableBit;
    }

    internal void QueueAircraft(IReadOnlyList<RenderedAircraft> frame, AircraftDisplayOptions options, AppSettings app)
    {
        if (closed) return;
        var style = GeoAircraftAdapter.Style(options,app);
        if (airport == null)
        {
            wide.QueueAircraft(frame,options.Wide.TypeSpecificModelsEnableBit,style);
            return;
        }
        bool useWide = UseWideLayers(options);
        airport.UseWideIndicator(useWide);
        var localStyle = GeoAircraftAdapter.Style(options,app,true);
        if (useWide)
            localStyle = localStyle with
            {
                Ground=style.Ground, Models=style.Models, Labels=style.Labels, StableLabels=style.StableLabels,
                Trails=style.Trails, Lights=style.Lights
            };
        pending = new(frame,options.Wide.TypeSpecificModelsEnableBit,style,
            (useWide ? options.Wide : options.Airport).TypeSpecificModelsEnableBit,localStyle);
        if (!busy) _ = PumpAsync();
    }

    // One bounded input stream. No camera can advance to a later snapshot during conversion.
    private async Task PumpAsync()
    {
        busy = true;
        try
        {
            while (!closed && pending is { } next)
            {
                pending = null;
                int revision = generation;
                var start = GeoPane.Now;
                bool needLocal=airport!.IsVisible;
                bool needWide=wide.IsVisible || detail!.IsVisible;
                if (!needWide && !needLocal) continue;
                bool common=next.WideTypes == next.AirportTypes && next.Wide == next.Airport;
                var pair = await Task.Run(() =>
                {
                    var poses = needWide || common ? shared.ConvertFrame(next.Frame,next.WideTypes,next.Wide) : null;
                    var ground = !needLocal || common ? poses : local.ConvertFrame(next.Frame,next.AirportTypes,next.Airport);
                    return (poses,ground);
                });
                if (closed) break;
                if (revision != generation) continue;
                // A tab change while converting needs a snapshot of the newly visible style.
                if ((!needWide && (wide.IsVisible || detail!.IsVisible)) || (!needLocal && airport.IsVisible))
                {
                    pending ??= next;
                    continue;
                }
                double now = GeoPane.Now;
                int count = next.Frame.Count;
                if(wide.IsVisible) wide.Accept(pair.poses!,count,next.Wide,now);
                if(detail!.IsVisible) detail.Accept(pair.poses!,count,next.Wide,now);
                if(airport!.IsVisible) airport.Accept(pair.ground!,count,next.Airport,now);
                if (firstBatch < 0 && count > 0) firstBatch = now;
                if (checkMulti && count > 0 && now-firstBatch >= 8 && wide.Ready && detail.Ready && airport.Ready)
                {
                    var lines = new List<string>();
                    foreach (var pane in new[] {wide,detail,airport}) pane.Capture(lines, timestamp:now);
                    File.WriteAllLines(Path.Combine(Path.GetTempPath(),$"GeoMultiLive-{Environment.ProcessId}.log"),lines);
                    checkMulti=false;
                }
                double delay = 1d/12 - (GeoPane.Now-start);
                if (delay > 0) await Task.Delay(TimeSpan.FromSeconds(delay));
            }
        }
        catch (Exception ex) { Title = "航空機変換失敗 " + ex.Message; }
        finally { busy=false; }
    }
}

internal sealed partial class GeoPane
{
    // A hidden pane can still hold poses from the previous recording.
    internal void ClearAircraft()
    {
        if (sourceCount != 0) Accept([], 0, renderer.Style, Now);
    }

    internal bool Ready => displayed != null && pending == null && receivedFrames > 0;
    internal void ProbeTurn(float delta) => yaw+=delta;
    internal uint Capture(List<string> lines, bool empty=false, double? timestamp=null)
    {
        Draw(true,timestamp ?? 100);
        var host = viewport;
        lines.Add($"{role} {host.ActualWidth:F0}x{host.ActualHeight:F0} z{view.Zoom} source={sourceCount} instances={renderer.AircraftInstances} pixels={renderer.AircraftPixels} labels={renderer.Labels} trails={renderer.Segments} lights={renderer.Lights} hash={renderer.ColorSignature:X8}");
        if (timestamp.HasValue) return renderer.ColorSignature;
        if (host.ActualWidth < 100 || host.Handle == 0 || (renderer.AircraftPixels == 0) != empty ||
            empty && (renderer.AircraftInstances + renderer.Labels + renderer.Lights + renderer.Segments != 0))
            throw new InvalidDataException(lines.Last());
        return renderer.ColorSignature;
    }

    private readonly TextBlock linked = new() { Text="航空機設定：Wide", Visibility=Visibility.Collapsed };
    internal void UseWideIndicator(bool on) => linked.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
    private readonly GeoRole role;
    private readonly bool multi;
    private readonly CheckBox follow = new() { Content="ツアー追従", VerticalAlignment=VerticalAlignment.Center };
    private AirportTourShot? latest;

    internal static TerrainView Initial(GeoRole role) => role switch
    {
        GeoRole.Wide => new(137,36,5),
        GeoRole.Detail => new(139.78,35.55,9),
        _ => new(139.78,35.55,12)
    };

    private void BuildPane(RenderHost host, Button go, Button home)
    {
        if(role==GeoRole.Wide)
        {
            host.Width=host.Height=double.NaN;
            Content=host;
            SizeChanged+=(_,_)=>{if(ActualHeight>0 && ActualWidth>0){renderer.Aspect=(float)(ActualWidth/ActualHeight);Draw();}};
            return;
        }
        var panel = new StackPanel();
        Content = panel;
        panel.Margin = new Thickness(6);
        status.Width = attribution.Width = double.NaN;
        aircraftStatus.TextWrapping = TextWrapping.Wrap;
        aircraftStatus.Text = "航空機データ待機中";
        location.Width = 135;
        var select = new Button { Content=role.ToString(), FontSize=16, FontWeight=FontWeights.SemiBold,
            Padding=new Thickness(10,3,10,3), Margin=new Thickness(0,0,8,0) };
        select.Click += (_,_) => Focus();
        IsKeyboardFocusWithinChanged += (_,_) => select.Background = IsKeyboardFocusWithin
            ? Brushes.LightSkyBlue : SystemColors.ControlBrush;
        var reset = new Button { Content=" 初期位置 " };
        var bar = new WrapPanel { Children={select,location,go,home,reset} };
        if (role is GeoRole.Detail or GeoRole.Airport)
        {
            follow.IsChecked=true;
            follow.Checked += (_,_) => { if (latest != null) FollowTour(latest); };
            bar.Children.Add(follow);
        }
        var airports = new ComboBox { Width=130, ToolTip="空港を選択", MaxDropDownHeight=350, IsTextSearchEnabled=true,
            ItemsSource=AirportTourPlanner.Airports, DisplayMemberPath="Name" };
        airports.SelectionChanged += (_,_) =>
        {
            if (airports.SelectedItem is not TourAirport a) return;
            follow.IsChecked=false;
            SetCenter(new(a.Longitude,a.Latitude,Initial(role).Zoom));
            airports.SelectedIndex=-1;
        };
        var controls = new WrapPanel { Margin=new Thickness(0,4,0,4), Children={new TextBlock { Text="空港 ", VerticalAlignment=VerticalAlignment.Center },airports} };
        void ActionButton(string text, Action action)
        {
            var button = new Button { Content=text, MinWidth=30, Padding=new Thickness(4,1,4,1) };
            button.Click += (_,_) => { Focus(); follow.IsChecked=false; action(); };
            controls.Children.Add(button);
        }
        ActionButton("＋",()=>Zoom(.5));
        ActionButton("－",()=>Zoom(-.5));
        ActionButton("↶",()=>{ yaw-=.15f; Draw(); });
        ActionButton("↷",()=>{ yaw+=.15f; Draw(); });
        ActionButton("俯瞰",()=>SetAerial());
        ActionButton("斜め",()=>SetAerial(.55f));
        ActionButton("水平",()=>SetGroundAngle(0));
        ActionButton("見上げ",()=>SetGroundAngle(30));
        panel.Children.Add(bar);
        panel.Children.Add(controls);
        AddCameraControls(panel);
        panel.Children.Add(host);
        panel.Children.Add(status);
        panel.Children.Add(linked);
        panel.Children.Add(aircraftStatus);
        panel.Children.Add(attribution);
        void Resize() => host.Width = host.Height = Math.Max(1,Math.Min(ActualWidth-12,ActualHeight-248));
        SizeChanged += (_,_)=>Resize();
        void Reset()
        {
            follow.IsChecked=false;
            ground=default;
            renderer.LookUp=0;
            yaw=0;
            tilt=role == GeoRole.Wide ? 1.54f : role == GeoRole.Detail ? 1.1f : .65f;
            scale=renderer.Style.TerrainScale;
            SetCenter(Initial(role));
        }
        reset.Click += (_,_)=>Reset();
        Reset();
        follow.IsChecked=role is GeoRole.Detail or GeoRole.Airport;
    }

    private void SetCenter(TerrainView target)
    {
        location.Text=$"{target.Latitude:F5},{target.Longitude:F5}";
        Navigate(target);
        PinpViewChanged?.Invoke();
    }

    internal void FollowTour(AirportTourShot shot)
    {
        latest=shot;
        if (follow.IsChecked != true) return;
        var camera = TourCamera(shot);
        ground=default;
        renderer.LookUp=0;
        yaw = camera.Yaw;
        tilt = camera.Tilt;
        SetCenter(camera.View);
    }

    internal static (TerrainView View,float Yaw,float Tilt) TourCamera(AirportTourShot shot)
    {
        float yaw=-(float)(shot.HeadingDeg*Math.PI/180);
        float tilt=Math.Clamp((float)(Math.Abs(shot.PitchDeg)*Math.PI/180),.15f,1.54f);
        var center=new TerrainView(shot.Airport.Longitude,shot.Airport.Latitude,9);
        double distance=shot.CameraDistanceMeters ?? shot.CameraHeightMeters/Math.Sin(tilt);
        var zoom=9+Math.Log2(center.Distance/Math.Max(1,distance));
        return ((center with { Zoom=Math.Clamp(zoom,8,14) }).Clamp(),yaw,tilt);
    }
}
#endif
