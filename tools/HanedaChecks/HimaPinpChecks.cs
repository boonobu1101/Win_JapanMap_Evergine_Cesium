using System.Diagnostics;
using System.IO;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using CommonGeoRenderer;
using CommonGeoRenderer.Native;
using PinpEngine;
using Win_AirMap;
using Win_AirMap.Models;
using Win_AirMap.Services;
using Win_JapanMap;
using Win_JapanMap.Services;

internal static partial class Program
{
    private static void TestPinpSettings(SettingsWindow window, AppSettings app, string directory)
    {
        var tab = window.Tabs.Items.OfType<TabItem>().Single(i => i.Header as string == "ひまわりPinP");
        var panel = (StackPanel)((ScrollViewer)tab.Content).Content;
        var flag = panel.Children.OfType<CheckBox>().Single();
        var settings = app.HimaPinp;
        Check(!settings.EnableBit && flag.IsChecked == false, "PinP legacy default");
        flag.SetCurrentValue(CheckBox.IsCheckedProperty, true);
        var inputs = panel.Children.OfType<StackPanel>().SelectMany(row => row.Children.OfType<TextBox>())
            .ToDictionary(box => box.GetBindingExpression(TextBox.TextProperty)!.ParentBinding.Path.Path);
        void Set(string field, string value)
        {
            var box = inputs[field];
            box.SetCurrentValue(TextBox.TextProperty, value);
            box.GetBindingExpression(TextBox.TextProperty)!.UpdateSource();
        }
        Set("Width", "888"); Set("Height", "444"); Set("Minutes", "240"); Set("Fps", "5");
        Set("Depression", "41"); Set("DistanceKm", "950"); Set("DisplaySeconds", "0"); Set("Root", directory);
        var path = Path.Combine(directory, "pinp.json");
        AppSettingsStore.Save(app, path);
        Check(AppSettingsStore.Load(path).HimaPinp is { EnableBit: true, Width: 888, Height: 444,
            Minutes: 240, Fps: 5, Depression: 41, DistanceKm: 950, DisplaySeconds: 0 } saved &&
            saved.Root == directory, "PinP bindings and persistence");
        flag.SetCurrentValue(CheckBox.IsCheckedProperty, false);
        Check(!settings.EnableBit, "PinP toggle off");
        var times = Enumerable.Range(0,145).Select(i => DateTimeOffset.UnixEpoch.AddMinutes(i*10)).ToArray();
        foreach (int width in new[]{160,480,1280})
        {
            int height = width*9/16;
            var sample = HimaPinp.Sample(times,width,height);
            Check(sample[0] == times[0] && sample[^1] == times[^1] && sample.Length <= 60 &&
                sample.Length*width*height*4 <= 64*1024*1024 && sample.Distinct().Count() == sample.Length,
                "PinP timeline budget");
        }
        Console.WriteLine("PASS PinP tab, independent settings round-trip and bounded time sampling");
    }

    private static void TestPinpPlayback(string directory)
    {
        var pump = new DispatcherFrame();
        Exception? failure = null;
        Dispatcher.CurrentDispatcher.BeginInvoke(new Action(async () =>
        {
            try { await CheckPinpAsync(directory); }
            catch (Exception ex) { failure = ex; }
            finally { pump.Continue = false; }
        }));
        Dispatcher.PushFrame(pump);
        if (failure != null) throw new InvalidOperationException("PinP playback", failure);
    }

    private static async Task CheckPinpAsync(string directory)
    {
        var settings = new HimaPinpSettings { EnableBit = true, DisplaySeconds = 0, Root = directory };
        var seen = new List<DateTimeOffset>();
        var layers = new List<ScreenOverlay>();
        var marker = GeoPreview.CreateLocatorOverlays().Dot;
        HimaPinp? player = null;
        void OnFrame()
        {
            layers.Clear();
            player!.Append(layers, marker, 640,360,18);
            if (player.VisibleTime is {} t) seen.Add(t);
        }
        using var playback = player = new(OnFrame);
        async Task Until(Func<bool> ready, int timeout = 30000)
        {
            var started = Stopwatch.StartNew();
            while (!ready() && started.ElapsedMilliseconds < timeout) await Task.Delay(15);
            Check(ready(), $"PinP timeout {player.Status} after {seen.Count} frames");
        }
        player.Start(settings,35.55,139.78);
        await Until(() => player.Status.Contains("ありません"), 3000);
        Check(layers.Count == 0, "PinP empty folder should be invisible");
        var inbound = new RenderedAircraft { Key = "A", Lat = 35.55, Lon = 139.78,
            GeoTrackPoints = [new(35.55,139.60,9000,false), new(35.55,139.70,8900,false)] };
        player.Start(settings, inbound.Lat, inbound.Lon, aircraft: inbound);
        await Until(() => layers.Count == 5);
        var map = layers[0];
        var line = layers[1];
        static bool Red(ScreenOverlay layer, int x, int y)
        {
            int i = (y * layer.Width + x) * 4;
            return layer.Pixels[i] == 0 && layer.Pixels[i+1] == 0 &&
                layer.Pixels[i+2] > 220 && layer.Pixels[i+3] > 220;
        }
        bool Raised(ScreenOverlay layer) => Red(layer,200,114) && !Red(layer,200,135);
        var eastIcon = layers[^1];
        Check(player.Visible && player.VisibleTime == null && Raised(line) &&
            !Red(line,280,135) && eastIcon.Width == 28 && !ReferenceEquals(marker.Pixels,eastIcon.Pixels),
            "PinP raised trail and aircraft icon without observations");
        void Turn(double course)
        {
            var turned = new RenderedAircraft { Key = inbound.Key, Lat = inbound.Lat, Lon = inbound.Lon,
                GeoTrackPoints = inbound.GeoTrackPoints, TrackDeg = course };
            player.Follow(settings,turned.Lat,turned.Lon,turned);
            OnFrame();
        }
        Turn(0);
        Check(!layers[^1].Pixels.SequenceEqual(eastIcon.Pixels) && ReferenceEquals(line.Pixels,layers[1].Pixels),
            "PinP turn rotates only the aircraft");
        Turn(90);
        Check(ReferenceEquals(eastIcon.Pixels,layers[^1].Pixels),"PinP heading cache and track fallback");
        var groundY = layers[^1].Y;
        void FollowAltitude(double feet, bool onGround = false)
        {
            var atHeight = new RenderedAircraft { Key = inbound.Key, Lat = inbound.Lat, Lon = inbound.Lon,
                GeoTrackPoints = inbound.GeoTrackPoints, AltitudeFt = feet, IsGround = onGround };
            player.Follow(settings,atHeight.Lat,atHeight.Lon,atHeight);
            OnFrame();
        }
        FollowAltitude(35000);
        int stem = (125 * layers[1].Width + 240) * 4;
        Check(ReferenceEquals(map.Pixels,layers[0].Pixels) && (groundY-layers[^1].Y)*360 > 25 &&
            layers[1].Pixels.Skip(stem).Take(4).All(value=>value==255) && Raised(layers[1]),
            "PinP white vertical line reaches ground under airborne marker");
        FollowAltitude(500);
        Check(Math.Abs((groundY-layers[^1].Y)*360-18)<.01,"PinP short line remains visible");
        FollowAltitude(500,true);
        Check(layers[^1].Y == groundY && layers[1].Pixels.SequenceEqual(line.Pixels),
            "PinP ground contact clears line even at nonzero airport elevation");
        Console.WriteLine("PASS PinP altitude marker, vertical line, low altitude and touchdown");
        var advanced = new RenderedAircraft { Key = "A", Lat = 35.55, Lon = 139.83,
            GeoTrackPoints = inbound.GeoTrackPoints };
        player.Follow(settings,advanced.Lat,advanced.Lon,advanced);
        OnFrame();
        Check(ReferenceEquals(map.Pixels,layers[0].Pixels) && (Red(layers[1],250,132) || Red(layers[1],250,133)),
            "PinP extends trail to current position on cached map");
        // The long path is unrelated to the short, ordinary history above.
        var route = new SpecialFlightInfo("目的地変更の可能性", 1, "test",
            Enumerable.Range(0,361).Select(i => new RenderedTrackPoint(35.55, 134.78 + i / 72d,
                9000, false, Time: DateTime.UnixEpoch.AddSeconds(i * 10))).ToArray(),
            new("A","","","",35.55,134.78,0), new("B","","","",37.2,140.0,0),
            new("C","","","",34.8,138.1,0));
        var standard = new HimaPinp.View(directory,inbound.Lat,inbound.Lon,settings.Depression,100,
            settings.Width,settings.Height);
        var climb = new RenderedAircraft { Lat = inbound.Lat, Lon = inbound.Lon, AltitudeFt = 9000,
            GeoTrackPoints = [new(35.55,139.38,500,true), new(35.55,139.48,9000,false),
                new(35.55,139.58,35000,false), new(35.55,139.68,9000,false)] };
        var profile = player.DrawTrail(standard,climb,null)!;
        bool NearRed(int x,int y) => Enumerable.Range(y-2,5).Any(row=>Red(profile,x,row));
        Check(NearRed(115,135) && NearRed(146,114) && NearRed(175,102) && NearRed(208,114) &&
            NearRed(235,114) && !NearRed(175,135),"PinP climb, cruise, descent and link to aircraft");
        Console.WriteLine("PASS PinP raised climb and descent, aircraft rotation and icon reuse");
        var fitted = HimaPinp.FitFlightMap(standard, route);
        Check(fitted.Distance > 100 && HimaPinp.FitFlightMap(standard with { Lon = 139.81 }, route, fitted) == fitted,
            "PinP fits the long route and holds the background between fixes");
        player.Follow(settings,inbound.Lat,inbound.Lon,inbound,route);
        await Until(() => layers.Count == 5 && !ReferenceEquals(map.Pixels,layers[0].Pixels));
        var regional = layers[0];
        var longTrail = layers[1];
        bool HasColor(double lat, double lon, byte r, byte g, byte b, int lift = 0)
        {
            if (HimaRenderer.ProjectGround(fitted.Lat, fitted.Lon, fitted.Depression, fitted.Distance,
                fitted.Width, fitted.Height, lat, lon) is not {} p) return false;
            int i = (((int)p.Y-lift) * fitted.Width + (int)p.X) * 4;
            return i >= 0 && i + 3 < longTrail.Pixels.Length && longTrail.Pixels[i] == b &&
                longTrail.Pixels[i + 1] == g && longTrail.Pixels[i + 2] == r && longTrail.Pixels[i + 3] == 255;
        }
        Check(HasColor(35.55,135.5,255,0,0,21) && !HasColor(35.55,135.5,255,0,0) && HasColor(35.55,134.78,30,144,255) &&
            HasColor(37.2,140.0,255,255,255) && HasColor(34.8,138.1,255,255,0),
            "PinP shows a 60-minute red path, origin, destination and alternate");
        player.Follow(settings,inbound.Lat,inbound.Lon,inbound);
        await Until(() => layers.Count == 5 && !ReferenceEquals(regional.Pixels,layers[0].Pixels));
        Check(Raised(layers[1]) && layers[1].Pixels.SequenceEqual(line.Pixels),
            "PinP restores ordinary 100 km view and track after special status clears");
        Console.WriteLine("PASS PinP long track, fitted view, airport markers and return to standard view");
        var other = new RenderedAircraft { Key = "B", Lat = 35.55, Lon = 139.78 };
        player.Start(settings,other.Lat,other.Lon,aircraft: other);
        Check(layers.Count == 0, "PinP previous aircraft cleared immediately");
        await Until(() => layers.Count == 4);
        Check(player.VisibleTime == null && layers[^1].Width == 28,
            "PinP no fabricated history");
        Console.WriteLine("PASS PinP cloud-free fallback, red track, movement and aircraft switch");
        settings.Root = "";
        var times = HimaRenderer.Discover(HimaRenderer.DefaultRoot,settings.Minutes);
        Check(times.Length > 1, "PinP needs local Win Hima Air observations");
        player.Start(settings,inbound.Lat,inbound.Lon,aircraft: inbound);
        await Until(() => layers.Count == 5);
        Check(Raised(layers[1]) && player.VisibleTime == null, "PinP map with recorder present");
        var aircraftLayers = layers.ToArray();
        settings.DistanceKm = 100;
        player.Start(settings,inbound.Lat,inbound.Lon);
        await Until(() => seen.Count > 0);
        Check(layers.Count == 4 && !layers[0].Pixels.SequenceEqual(aircraftLayers[0].Pixels),
            "PinP weather returns at identical camera after selection");
        seen.Clear();
        settings.DistanceKm = 1200;
        var watch = Stopwatch.StartNew();
        player.Start(settings,35.55,139.78);
        await Until(() => seen.Count == 1);
        var first = layers.ToArray();
        long initial = watch.ElapsedMilliseconds;
        Check(first.Length == 4 && first[0].Width == 480 && first[0].Height == 270 &&
            Math.Abs(first[0].X*640 - 150) < .01 && Math.Abs(first[0].Y*360 - 62) < .01, "PinP bottom right");
        static double CenterX(ScreenOverlay image) => image.X + image.W / 2;
        static double CenterY(ScreenOverlay image) => image.Y + image.H / 2;
        Check(ReferenceEquals(first[3].Pixels,marker.Pixels) &&
            Math.Abs(CenterX(first[3])-CenterX(first[0]))<1e-6 &&
            Math.Abs(CenterY(first[3])-CenterY(first[0]))<1e-6,"PinP locator centered");
        var scaled = new List<ScreenOverlay>();
        player.Append(scaled,marker,300,200,30);
        Check(Math.Abs(CenterX(scaled[3])-CenterX(scaled[0]))<1e-6 &&
            Math.Abs(CenterY(scaled[3])-CenterY(scaled[0]))<1e-6,"PinP scaled locator");
        player.Follow(settings,35.62,139.86);
        var moved = new List<ScreenOverlay>();
        player.Append(moved,marker,640,360,18);
        Check(moved.Count==4 && moved.Take(3).SequenceEqual(first.Take(3)) &&
            ReferenceEquals(moved[3].Pixels,marker.Pixels) && moved[3].X>first[3].X && moved[3].Y<first[3].Y &&
            seen.Count==1,"PinP marker moves northeast without replacing frame or resetting playback");
        player.Follow(settings,35.55,139.78);
        Console.WriteLine("PASS PinP center, resize and moving marker with unchanged frame and marker pixels");
        await Until(() => seen.Count > times.Length);
        Check(seen.Take(times.Length).SequenceEqual(times) && seen[times.Length] == times[0] &&
            ReferenceEquals(first[0].Pixels,layers[0].Pixels), "PinP chronology and reuse");
        Console.WriteLine($"PASS PinP {times.Length} observations, first {initial} ms, loop {watch.ElapsedMilliseconds} ms");
        await Until(() => seen.Count > times.Length + 1);
        var second = layers.ToArray();
        Check(!first[0].Pixels.SequenceEqual(second[0].Pixels), "Different satellite frames");
        TestPinpComposite(first, second, aircraftLayers);
        // With an active camera track a center change must not rewind the timeline.
        var previous = player.VisibleTime;
        var count = seen.Count;
        player.Follow(settings, 43.06, 141.35);
        Check(player.VisibleTime == previous, "No blank during continuous follow");
        await Until(() => seen.Count > count);
        Check(player.VisibleTime == times[(Array.IndexOf(times,previous!.Value) + 1) % times.Length],
            "PinP moving target chronology");
        settings.DisplaySeconds = 2;
        watch.Restart();
        seen.Clear();
        player.Start(settings, 43.06,141.35);
        player.Start(settings, 33.59,130.4);
        Check(layers.Count == 0, "Stale view");
        await Until(() => seen.Count > 0, 3000);
        // The active recorder may have added an observation during the previous loop.
        var refreshed = HimaRenderer.Discover(HimaRenderer.DefaultRoot,settings.Minutes);
        Check((seen[0] == times[0] || seen[0] == refreshed[0]) && !first[0].Pixels.SequenceEqual(layers[0].Pixels),
            $"Recentered PinP {seen[0]:O} expected {times[0]:O} or {refreshed[0]:O}");
        Console.WriteLine($"PASS PinP moving timeline, changed location first frame {watch.ElapsedMilliseconds} ms");
        player.Follow(settings, 34.7,135.5);
        await Until(() => !player.Active, 3000);
        Check(watch.ElapsedMilliseconds is >= 1980 and < 2700, "PinP follow must not extend expiry");
        Check(layers.Count == 0, "Expired PinP");
        player.Start(settings, 33.59,130.4);
        await Until(() => layers.Count > 0);
        settings.EnableBit = false;
        player.Start(settings, 33.59,130.4);
        await Task.Delay(300);
        Check(!player.Active && layers.Count == 0, "PinP disabled");
        Console.WriteLine("PASS PinP empty folder, recenter, cancellation, expiry, restart and disable");
    }

    private static void TestPinpComposite(ScreenOverlay[] first, ScreenOverlay[] second, ScreenOverlay[] aircraftLayers)
    {
        using var surface = new HwndSource(new HwndSourceParameters("PinPCheck",640,360) { WindowStyle=0 });
        using var renderer = new TileRenderer();
        renderer.Initialize(surface.Handle,640,360);
        renderer.SolarTime = DateTimeOffset.UnixEpoch;
        const int width = TerrainExtent.Width;
        var mesh = TerrainMesh.Build(new TerrainView(139.78,35.55,14),new float[width*width],width,default);
        renderer.Upload(mesh,Enumerable.Repeat((byte)125,width*width*4).ToArray());
        uint Draw(ScreenOverlay[] overlays)
        {
            renderer.ScreenOverlays = overlays;
            return renderer.CaptureResolved(.28f,.8f,4800,1);
        }
        var original = Draw([]);
        Check(Draw(aircraftLayers) != Draw([aircraftLayers[0], .. aircraftLayers[2..]]),
            "PinP red trail visible in DX11 composite");
        var a = Draw(first);
        Check(a != Draw(first[..3]), "PinP marker visible in DX11 composite");
        var b = Draw(second);
        Check(original != a && a != b && a == Draw(first) && original == Draw([]), "PinP DX11 composition");
        Console.WriteLine("PASS PinP DX11 overlay changes and restores the original image");
    }
}
