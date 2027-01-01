#if GEO_PREVIEW
using CommonGeoRenderer;
using Win_JapanMap.Services;
using CommonGeoRenderer.Native;
using CommonGeoRenderer.Wpf;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Win_JapanMap;

internal sealed partial class GeoPane : UserControl
{
    private readonly TileRenderer renderer = new();
    private GeoTiles tiles;
    private readonly TextBlock status = new() { Width = 768, TextWrapping = TextWrapping.Wrap };
    private readonly TextBox location = new() { Width = 200, Text = "35.360,138.727" };
    private TerrainView view = new(138.727, 35.36, 12);
    private TerrainView? displayed;
    private CancellationTokenSource? pending;
    private float yaw = .25f, tilt = .8f, scale = 1;
    private bool initialized, closed;

    private readonly EsriBasemapSessionService sessions = new();
    private readonly CancellationTokenSource lifetime = new();
    private readonly TextBlock attribution = new() { Width = 768, TextWrapping = TextWrapping.Wrap };
    private bool useEsri;
    private long revision;
    private int uploads;
    private bool sessionReady, queued, refreshing;
    private string key = "";

    private readonly Window owner;
    private readonly RenderHost viewport;
    internal GeoPane(Window owner, bool smoke, bool photo, bool esri, bool aircraft, GeoRole role, bool multi)
    {
        this.owner = owner;
        this.role = role;
        this.multi = multi;
        tiles = new(photo) { IncludeNightAtlas = aircraft || Environment.GetCommandLineArgs().Contains("--aircraft-frame") };
        renderer.Rasterize = RasterizeGlyph;
        if (aircraft)
        {
            view = new(139.78,35.55,checkLive ? 8 : 11);
            location.Text = "35.55,139.78";
            aircraftStatus.Text = "羽田周辺　航空機データ待機中";
        }
        useEsri = esri;
        attribution.Text = esri ? "Powered by Esri　標高：国土地理院（加工）"
            : $"出典：国土地理院（{(photo ? "全国最新写真" : "標準地図")}・標高タイルを加工）";
        Focusable = true;
        var host = viewport = new RenderHost(renderer) { Width = 768, Height = 768 };
        var go = new Button { Content = " 移動 " };
        var home = new Button { Content = " 全国 " };
        if (multi) BuildPane(host, go, home);
        else
        {
            var bar = new StackPanel { Orientation = Orientation.Horizontal, Children = {
                new TextBlock { Text = "緯度,経度 " }, location, go, home,
                new TextBlock { Text = "　WASD 移動　矢印 回転・仰角　PgUp / PgDn ズーム　± 標高" } } };
            Content = new StackPanel { Children = { bar, host, attribution, status, aircraftStatus,
                new TextBlock { Text = "夜景：NASA Black Marble 2016・© OpenStreetMap contributors・空港図を加工（night-lights.LICENSE.txt）",
                    Visibility = aircraft ? Visibility.Visible : Visibility.Collapsed }
            } };
        }
        owner.Closed += (_, _) => { closed = true; StopAircraftFrames(); lifetime.Cancel(); sessions.Dispose(); pending?.Cancel(); host.Dispose(); tiles.Dispose(); };
        go.Click += (_, _) => Jump();
        home.Click += (_, _) => { follow.IsChecked=false; ground=default; renderer.LookUp=0; tilt=1.54f; Navigate(new(137, 34, 4)); PinpViewChanged?.Invoke(); };
        PreviewKeyDown += MoveCamera;
        host.MouseInput+=MapMouse;
        PreviewMouseWheel += (_, e) =>
        {
            if (owner is GeoPreview { IsFixedTourActive: true }) ManualMapInput?.Invoke();
            follow.IsChecked=false;
            Zoom(Math.Sign(e.Delta) * .5);
        };
        sessions.StatusChanged += (_,_)=>{if(useEsri) SessionChanged(smoke);};
        owner.ContentRendered += (_,_)=>InitializeView();
        IsVisibleChanged+=(_,_)=>{
            if(!owner.IsLoaded || !IsVisible)return;
            UpdatePlaceLabels();
            if(initialized && displayed==null && pending==null)Navigate(view);
            else Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(InitializeView));
        };
        host.Loaded+=(_,_)=>InitializeView();
        host.SizeChanged+=(_,_)=>InitializeView();
        async void InitializeView()
        {
            if (initialized || closed || !IsVisible || host.Handle==0) return;
            initialized = true;
            try
            {
                if(role==GeoRole.Wide && multi)
                {
                    renderer.Initialize(host.Handle,DesktopApp.RenderWidth,DesktopApp.RenderHeight);
                    renderer.Aspect=(float)(ActualWidth/Math.Max(1,ActualHeight));
                }
                else renderer.Initialize(host.Handle,768);
                if (useEsri)
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(DesktopApp.SettingsPath));
                    key = doc.RootElement.GetProperty("EsriApiKey").GetString()?.Trim() ?? "";
                    

                    sessions.Configure(true, key);
                    if (smoke) await CheckTimeoutAsync();
                }
                else if (smoke) await SmokeAsync();
                else Navigate(view);
            }
            catch (Exception ex)
            {
                if (closed) return;
                status.Text = ex.Message;
                if (smoke) Finish(ex.ToString(), 1);
            }
        }
    }

    private async Task CheckTimeoutAsync()
    {
        try { await Task.Delay(TimeSpan.FromSeconds(90), lifetime.Token); }
        catch (OperationCanceledException) { return; }
        if (!closed) Finish("Esri smoke timeout", 1);
    }

    private void Jump()
    {
        follow.IsChecked = false;
        var values = location.Text.Split(',');
        if (values.Length != 2 || !double.TryParse(values[0], out double lat) || !double.TryParse(values[1], out double lon)
            || !(lat >= 19 && lat <= 47 && lon >= 120 && lon <= 155))
        {
            status.Text = "緯度19～47、経度120～155で指定してください";
            return;
        }
        Focusable = true;
        Focus();
        Navigate(new(lon, lat, view.Zoom)); PinpViewChanged?.Invoke();
    }

    private async void SessionChanged(bool smoke)
    {
        if (closed) return;
        status.Text = sessions.StatusText;
        var session = sessions.Session;
        if (session == null)
        {
            sessionReady = false;
            pending?.Cancel();
            return;
        }
        if (revision == session.Revision) return;
        revision = session.Revision;
        sessionReady = false;
        pending?.Cancel();
        try
        {
            var credit = await tiles.CreditsAsync(session, lifetime.Token);
            if (closed || !useEsri || session != sessions.Session) return;
            attribution.Text = "Powered by Esri　" + credit + "　標高：国土地理院（加工）";
            tiles.SetSession(session);
            sessionReady = true;
            displayed = null;
            if (smoke) await SmokeAsync();
            else Navigate(view);
        }
        catch (Exception)
        {
            if (closed || !useEsri || session != sessions.Session) return;
            revision = 0;
            status.Text = "Esri 出典取得または描画に失敗しました。Rで再試行";
            if (smoke) Finish(status.Text, 1);
        }
    }

    private CancellationTokenSource? detailRequest,coverageRequest;
    private async void EnsureCoverage()
    {
        if(closed || !IsVisible || displayed==null || renderer.CoverageReady || coverageRequest!=null)return;
        using var request=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        coverageRequest=request;
        try{
            string[] names=["city","regional","airports","local"];
            for(int i=0;i<names.Length;i++){
                var bitmap=await Task.Run(()=>{
                    var file=Path.Combine(AppContext.BaseDirectory,"JapanMap","night-coverage-"+names[i]+".png");
                    using var input=File.OpenRead(file);
                    var frame=System.Windows.Media.Imaging.BitmapFrame.Create(input);
                    var format=i==3?System.Windows.Media.PixelFormats.Bgra32:System.Windows.Media.PixelFormats.Gray8;
                    var converted=new System.Windows.Media.Imaging.FormatConvertedBitmap(frame,format,null,0);
                    int stride=converted.PixelWidth*(i==3?4:1);
                    byte[] bytes=new byte[stride*converted.PixelHeight];
                    converted.CopyPixels(bytes,stride,0);
                    return (bytes,converted.PixelWidth,converted.PixelHeight);
                },request.Token);
                if(request.IsCancellationRequested || closed || displayed==null)return;
                renderer.SetCoverage(i,bitmap.bytes,bitmap.PixelWidth,bitmap.PixelHeight);
            }
            DesktopApp.Log($"Night coverage ready={renderer.CoverageReady}");
            drawPending=true;
            Subscribe();
        }catch(OperationCanceledException){}
        catch(Exception ex){DesktopApp.Log("night coverage "+ex.GetType().Name);}
        finally{if(coverageRequest==request)coverageRequest=null;}
    }
    private async void LoadDetail(TerrainView target,int version)
    {
        detailRequest?.Cancel();
        if(!DesktopApp.FineMap || target.Level<8)return;
        using var request=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        detailRequest=request;
        var source=tiles;
        try{
            await Task.Delay(850,request.Token);
            var layer=await Task.Run(()=>source.Detail(target,request.Token),request.Token);
            if(request.IsCancellationRequested || closed || source!=tiles || version!=uploads ||
               displayed?.Camera!=target.Camera || layer.Loaded==0)return;
            renderer.Refine(layer.Data,layer.X,layer.Y);
            drawPending=true;
            Subscribe();
            DesktopApp.Log($"detail z={target.Level+2} loaded={layer.Loaded}/64");
        }catch(OperationCanceledException){}
        catch(Exception ex){DesktopApp.Log("detail "+ex.GetType().Name);}
        finally{if(detailRequest==request)detailRequest=null;}
    }

    private async void Navigate(TerrainView next, bool trackingFlight = false)
    {
        if (closed) return;
        view = next.Clamp();
        // Switch to the prepared observation before the first frame of the new view.
        UpdateClouds();
        if(displayed?.Camera!=view.Camera)detailRequest?.Cancel();
        if (!initialized) return;
        if (useEsri && !sessionReady) return;
        queued = true;
        // Do not present the previous terrain with the new camera and cloud layer
        // just before a prepared map is uploaded, or draw an unchanged map twice.
        bool preparedView = preloadedFrame != null && preloadSource == tiles && preloadView?.Camera == view.Camera;
        if (!preparedView && (pending != null || displayed?.Camera != view.Camera)) Draw();
        if (pending != null)
        {
            // A completed tour frame takes priority over an older in-flight map load.
            if (preparedView) pending.Cancel();
            return;
        }
        while (queued && !closed && (!useEsri || sessionReady))
        {
            queued = false;
            using var request = new CancellationTokenSource();
            pending = request;
            var target = view;
            // TrackFlight only calls Navigate when no request is pending. A
            // newly queued destination must still consume its prepared frame.
            bool keepPreload = trackingFlight;
            trackingFlight = false;
            try
            {
                if (displayed?.Camera == target.Camera)
                {
                    displayed = target;
                    Draw();
                    status.Text = $"{target.Latitude:F5}, {target.Longitude:F5}  z{target.Level}  距離 {target.Distance/1000:F1} km";
                    continue;
                }
                status.Text = $"取得中 {target.Latitude:F5}, {target.Longitude:F5}  z{target.Level}";
                var resident = renderer.ResidentScenery(DesktopApp.Rendering.BuildingCullingEnableBit);
                var pavement = renderer.CachedPavement;
                var prepared=!keepPreload && preloadSource==tiles && preloadView?.Camera==target.Camera ? preloadedFrame : null;
                var detail=prepared!=null?preloadedDetail:null;
                if (!keepPreload) CancelPreload();
                var frame = prepared ?? await Task.Run(() => tiles.LoadAsync(target, request.Token,resident,pavement), request.Token);
                if (closed || request.IsCancellationRequested) continue;
                var (east, north) = TerrainExtent.Offset(target, view);
                if (queued && (Math.Abs(target.Level-view.Level) > 1 || Math.Max(Math.Abs(east),Math.Abs(north)) > 640))
                    continue;
                renderer.Upload(frame.Mesh, frame.Pixels);
                if(prepared!=null)DesktopApp.Log($"Tour upload preloaded camera={target.Camera} detail={detail?.Loaded??0}/64 mapsMissing={frame.MapsMissing} demMissing={frame.DemMissing}");

                bool firstMap = displayed == null;
                displayed = target;
                if (firstMap) UpdateClouds();
                uploads++;
                UpdatePlaceLabels();
                if(role==GeoRole.Wide){
                    if (renderer.Ground is {} grid) LoadCity(target,uploads,grid);
                    if(detail is {Loaded:>0} refined)renderer.Refine(refined.Data,refined.X,refined.Y);
                    else LoadDetail(target,uploads);
                }
                refreshing = false;
                Draw();
                status.Text = $"{target.Latitude:F5}, {target.Longitude:F5}  z{target.Level}  DEM {frame.Mesh.Min:F0}～{frame.Mesh.Max:F0} m  欠損 地図{frame.MapsMissing} 標高{frame.DemMissing}";
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested) { }
            catch (UnauthorizedAccessException) when (useEsri && !refreshing && !closed)
            {
                refreshing = true;
                sessionReady = false;
                sessions.Configure(false, "");
                sessions.Configure(true, key);
            }
            catch (Exception ex)
            {
                if (!request.IsCancellationRequested)
                    status.Text = useEsri ? "Esri 地図取得失敗（Rで再試行）" : $"取得・描画失敗（Rで再試行） {ex.Message}";
            }
            finally { pending = null; }
        }
    }

    private void Draw(bool verify = false, double? timestamp = null)
    {
        if (closed || !IsVisible || displayed is not { } current) return;
        if(showingPlaces!=ShowPlaces)UpdatePlaceLabels();
        if(renderer.Style.Night && !renderer.CoverageReady)EnsureCoverage();
        var (east, north) = TerrainExtent.Offset(current, view);
        int limit = current.Level == 4 ? 400 : 960;
        east = Math.Clamp(east, -limit, limit);
        north = Math.Clamp(north, -limit, limit);
        // A delayed terrain LOD must not hold the descending camera and then snap it forward.
        float distance = largeOrbitDistance ?? airportFilmDistance ?? Math.Clamp(view.Distance, current.Distance * .5f, current.Distance * 1.5f);
        float lookUp = renderer.LookUp;
        float? focus = renderer.FocusHeight;
        var pose = ground.Resolve(distance, tilt, lookUp);
        var offset = renderer.CameraOffset;
        try
        {
            if (ground.Steps > 0 && renderer.Ground is {} points)
            {
                float centre = ground.Focus(points, pose, east, north, yaw, scale);
                pose = pose.ForProjection(ref centre);
                renderer.LookUp = pose.Tilt + pose.Pitch;
                renderer.FocusHeight = centre;
            }
            if (airportFilmDistance.HasValue && renderer.Ground is {} mesh)
            {
                // Clamp the actual eye against the mesh in this frame, including during a tile swap.
                float surface=GroundCamera.SurfaceHeight(mesh,pose.Radius,east,north,yaw,scale,offset.X,offset.Y);
                float floor=surface + 22 - pose.Height - mesh.Elevation(MiddlePoint)*scale;
                if (offset.Z<floor) renderer.CameraOffset=offset with { Z=floor };
            }
            if (!verify && timestamp.HasValue && !checkLive)
                renderer.QueueDraw(yaw, pose.Tilt, pose.Distance, scale, east, north, timestamp.Value);
            else
                renderer.Draw(yaw, pose.Tilt, pose.Distance, scale, verify, east, north, timestamp ?? Now);
        }
        finally
        {
            // QueueDraw captures both values synchronously with its camera matrix.
            renderer.LookUp = lookUp;
            renderer.FocusHeight = focus;
            renderer.CameraOffset = offset;
        }
    }
    internal void SetScreenOverlays(IReadOnlyList<ScreenOverlay> overlays)
    {
        if (renderer.ScreenOverlays.Count == 0 && overlays.Count == 0) return;
        renderer.ScreenOverlays = overlays;
        drawPending = true;
        Subscribe();
    }
    internal Action<double>? ChangeScale;
    internal void ReloadTerrain(){
        if(closed || !initialized)return;
        CancelPreload();
        cityRequest?.Cancel();detailRequest?.Cancel();pending?.Cancel();
        displayed=null;
        if(IsVisible)Navigate(view);
    }
    internal Action? ManualMapInput;
    private int mouseButton,mouseX,mouseY;
    private double mousePanX,mousePanY;
    private double lastMouseFetch;
    private void MapMouse(int message,int x,int y)
    {
        if(message==0x20a){ManualMapInput?.Invoke();follow.IsChecked=false;if(!(owner as GeoPreview)?.IsTourActive == true)Orbit=false;Zoom(Math.Sign(x)*.5);return;}
        if(message is 0x201 or 0x204 or 0x207)
        {ManualMapInput?.Invoke();mouseButton=message;mouseX=x;mouseY=y;mousePanX=mousePanY=0;follow.IsChecked=false;if(!(owner as GeoPreview)?.IsTourActive == true)Orbit=false;return;}
        if(message is 0x202 or 0x205 or 0x208 or 0x215)
        {if(mouseButton!=0){mouseButton=0;Navigate(view);PinpViewChanged?.Invoke();}return;}
        if(message!=0x200 || mouseButton==0)return;
        int dx=x-mouseX,dy=y-mouseY;mouseX=x;mouseY=y;
        if(mouseButton==0x204)
        {
            double factor=Math.Max(CameraPose.Distance,view.Resolution*80)/Math.Max(1,viewport.ActualHeight)/view.Resolution;
            mousePanX-=factor*(dx*Math.Cos(yaw)+dy*Math.Sin(yaw));
            mousePanY+=factor*(-dy*Math.Cos(yaw)+dx*Math.Sin(yaw));
            int east=(int)mousePanX,south=(int)mousePanY;
            mousePanX-=east;mousePanY-=south;
            view=view.Pan(east,south).Clamp();
            if(Now-lastMouseFetch>.5 && pending==null){lastMouseFetch=Now;Navigate(view);}
        }
        else {yaw+=dx*.004f;AdjustPitch(dy*.004f);}
        drawPending=true;Subscribe();
    }
    private void Zoom(double delta)
    {
        var next = ground.Zoom(view, delta);
        ground = next.Camera;
        if (view == next.View) Draw();
        else Navigate(next.View);
    }

    private void MoveCamera(object sender, KeyEventArgs e)
    {
        if (location.IsKeyboardFocused)
        {
            if (e.Key == Key.Enter) Jump();
            return;
        }
        if (e.Key is Key.W or Key.S or Key.D or Key.A or Key.Left or Key.Right or Key.Up or Key.Down or Key.PageUp or Key.PageDown)
        {
            if (owner is GeoPreview { IsFixedTourActive: true }) ManualMapInput?.Invoke();
            follow.IsChecked=false;
        }
        e.Handled = true;
        void Pan(int east, int south)
        {
            Navigate(view.Pan(east,south));
            PinpViewChanged?.Invoke();
        }
        switch (e.Key)
        {
            case Key.W: Pan(0,-24); return;
            case Key.S: Pan(0,24); return;
            case Key.A: Pan(-24,0); return;
            case Key.D: Pan(24,0); return;
            case Key.R: if (useEsri && !sessionReady) SessionChanged(false); else Navigate(view); return;
            case Key.Left: yaw -= .1f; break;
            case Key.Right: yaw += .1f; break;
            case Key.Up: AdjustPitch(.05f); break;
            case Key.Down: AdjustPitch(-.05f); break;
            case Key.PageUp: Zoom(.5); return;
            case Key.PageDown: Zoom(-.5); return;
            case Key.Add: case Key.OemPlus: if(ChangeScale!=null)ChangeScale(.2);else scale=Math.Min(5,scale+.2f); break;
            case Key.Subtract: case Key.OemMinus: if(ChangeScale!=null)ChangeScale(-.2);else scale=Math.Max(.2f,scale-.2f); break;
            default: e.Handled = false; return;
        }
        Draw();
    }
    private async Task SmokeAsync()
    {
        using var request = new CancellationTokenSource();
        pending = request;
        try
        {
            var args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, "--aircraft-frame");
            if (index >= 0) await VerifyAircraftAsync(args[index+1], request.Token);
            else await VerifyAsync(request.Token);
        }
        finally { pending = null; }
    }

    private async Task VerifyAsync(CancellationToken token)
    {
        var lines = new List<string>();
        var hashes = new List<uint>();
        int edges = 0;
        foreach (var next in new TerrainView[] { view, view.Pan(24,0), new(141.35,43.06,11),
                     new(127.68,26.21,12), new(139.76,35.68,14), new(139.76,35.68,13), new(137,34,4), view })
        {
            var frame = await Task.Run(() => tiles.LoadAsync(next, token));
            token.ThrowIfCancellationRequested();
            renderer.Upload(frame.Mesh, frame.Pixels);
            int count = renderer.Draw(yaw, next.Level == 4 ? 1.54f : tilt, next.Distance, 1, true);
            string line = $"{next.Latitude:F4},{next.Longitude:F4} z{next.Level} {frame.Mesh.Min:F1}..{frame.Mesh.Max:F1} coverage={count} hash={renderer.ColorSignature:X8} missing={frame.MapsMissing}/{frame.DemMissing}";
            if (count < 10000 || frame.Mesh.Max <= 0 || (next == view && frame.Mesh.Max < 3700))
                throw new InvalidDataException(line);
            hashes.Add(renderer.ColorSignature);
            lines.Add(line);
            if (lines.Count == 1)
            {
                foreach (float angle in new[] { 0f, .7854f, 1.5708f, 3.1416f })
                {
                    int covered = renderer.Draw(angle, .15f, next.Distance, 1, true, 192, -96);
                    edges += renderer.EdgePixels;
                    if (covered < 10000) throw new InvalidDataException("Oblique terrain missing");
                }
            }
        }
        if (edges == 0) throw new InvalidDataException("No edge pixels sampled");
        if (lines[0] != lines[^1] || hashes[0] == hashes[1])
            throw new InvalidDataException("Camera replay failed");
        pending = null;
        if (!useEsri)
        {
            int first = uploads;
            for (int i = 0; i < 24; i++)
            {
                Navigate(view.Pan(24, 0));
                await Task.Delay(40, token);
            }
            int during = uploads - first;
            for (int i = 0; i < 400 && pending != null; i++) await Task.Delay(50, token);
            if (during == 0 || displayed != view || pending != null)
                throw new InvalidDataException($"Move failed {during} {status.Text}");
            lines.Add($"Moving uploads={during}, latest={displayed == view}");
        }
        lines.Add($"Verified edge pixels={edges}");
        Finish("Present OK\n" + string.Join("\n", lines), 0);
    }

    private static void Finish(string text, int code)
    {
        File.WriteAllText(Path.Combine(Path.GetTempPath(), $"GeoSmoke-{Environment.ProcessId}.log"), text);
        Application.Current.Shutdown(code);
    }
}
#endif
