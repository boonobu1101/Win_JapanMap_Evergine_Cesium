using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using CommonGeoRenderer;
using CommonGeoRenderer.Native;
using Win_AirMap;
using Win_AirMap.ViewModels;
using Win_JapanMap;
using Win_JapanMap.Aircraft;
using Win_JapanMap.Settings;

internal static partial class Program
{
    private static void Check(bool result, string name)
    {
        if (!result) throw new InvalidOperationException(name);
    }

    [STAThread]
    public static void Main(string[] args)
    {
        var folder = Directory.CreateTempSubdirectory("HanedaChecks-");
        try
        {
            if (args is ["--puddle-preview", var closeUp]) { ExportRainPreview(closeUp,true); return; }
            if (args is ["--rain-preview", var output]) { ExportRainPreview(output); return; }
            if (args is ["--render-checks"]) { TestStars(); TestLabelLayout(); TestQueuedFrames(); return; }
            if (args is ["--stars"]) { TestStars(); return; }
            if (args is ["--cloud-horizon"]) { TestCloudHorizon(); return; }
            if (args is ["--replay-tour", var recording]) { TestReplayTour(recording); return; }
            if (args is ["--tour-clouds", var name]) { TestCloudSwitches(name); return; }
            TestPositionFreshness(folder.FullName);
            TestPlaybackLifecycle(folder.FullName);
            TestCreditLine();
            TestGroundCamera();
            if (args is ["--himawari", var pipe])
            {
                TestSettings(folder.FullName);
                TestCloudLink(pipe);
                TestWeatherLink(pipe);
                return;
            }
            TestSettings(folder.FullName);
            TestSeaAtlas();
            TestExhausts();
            TestContrailSettings();
            TestTrackedFlightEffects();
            TestSolarPalette();
            HorizonChecks.Run();
            TestFallingWeather();
            TestRealisticRain();
            TestPuddleReflection();
            TestSwitchResources();
            TestStaticCloudFrames();
            TestStars();
            TestCloudHorizon();
            TestCitySkyline(folder.FullName);
            TestLayers();
            TestPreloadAsync().GetAwaiter().GetResult();
            TestAircraft();
            TestLabelLayout();
            TestQueuedFrames();
        }
        finally { folder.Delete(recursive: true); }
    }

    private static void TestSettings(string directory)
    {
        string path = Path.Combine(directory, "haneda-scenery.json");
        File.WriteAllText(path, """{"EnableBit":false,"DoubleHeightEnableBit":false}""");
        var settings = HanedaScenerySettings.Load(path);
        Check(!settings.HanedaDetailEnableBit && !settings.HanedaPavementEnableBit && !settings.MapQualityEnableBit,
            "Legacy profile unexpectedly enables new rendering");
        var vm = new MainViewModel(Dispatcher.CurrentDispatcher, Path.Combine(directory, "settings.json"));
        var window = new SettingsWindow(vm);
        var aircraft = new AircraftDisplayOptions();
        var rendering = RenderingSettings.Load(Path.Combine(directory,"rendering.json"));
        var fixedTour = new FixedCameraTourSettings();
        var airportTour = new AirportTourSettings();
        window.Configure(aircraft,airportTour,settings,new(),rendering,(_,_,_,_,_)=>{},()=>{},fixedTour,["A1","A2","A3","C2"]);
        var orbitTab=window.Tabs.Items.OfType<TabItem>().Single(i=>i.Header as string=="飛行機 Orbit");
        var orbitPanel=(StackPanel)((ScrollViewer)orbitTab.Content).Content;
        var testButtons=orbitPanel.Children.OfType<StackPanel>().SelectMany(row=>row.Children.OfType<Button>())
            .ToDictionary(b=>b.Content.ToString()!);
        var requests=new List<(string,bool)>();
        window.SolarTestRequested+=(target,rising)=>requests.Add((target,rising));
        testButtons["朝日テスト"].RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
        orbitPanel.Children.OfType<TextBox>().First().Text="ANA793";
        testButtons["夕日テスト"].RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));
        Check(requests.SequenceEqual(new[]{("",true),("ANA793",false)}),"Solar preview auto and specified aircraft");
        Console.WriteLine("PASS solar preview buttons");
        TestTourWeights(window, airportTour, directory);
        TestAirportFilmSettings(window, airportTour, directory);
        TestAirportFilmPaths();
        TestAirportFilmEnvironment();
        TestAirportFilmSelection();
        vm.SetReferenceAirports([new("RJTT","東京国際空港",35.55,139.78,6,"HND")]);
        var diverted=new Win_AirMap.Models.RenderedAircraft { TypeCode="B763", DestinationAirportCode="OIT",
            DivertedToAirportCode="HND", AltitudeFt=31875, GroundSpeedKt=374 };
        var caption=Win_JapanMap.GeoPreview.LargeFlightCaption(diverted,vm.DestinationName(diverted));
        Check(caption=="B763   行先 羽田\n高度 31,875 ft   速度 374 kt","Large flight diversion and telemetry");
        var recorded=new Win_AirMap.Models.RenderedAircraft { ScheduleRouteText="羽田→大分" };
        Check(Win_JapanMap.GeoPreview.LargeFlightCaption(recorded,vm.DestinationName(recorded))==
            "行先 大分\n高度 —   速度 —","Large flight recorded destination and missing data");
        Console.WriteLine("PASS large flight caption");
        TestLargeOrbit();
        TestLargeFollow();
        TestFixedCameraTour(window, fixedTour, directory);
        TestRenderingOptions(window, rendering, directory);
        TestStarSettings(window, rendering, directory);
        TestCloudSettings(window, rendering, directory);
        var page = window.Tabs.Items.OfType<TabItem>().Single(i => i.Header as string == "高精細3D");
        var panel = (StackPanel)((ScrollViewer)page.Content).Content;
        var flags = panel.Children.OfType<CheckBox>().ToDictionary(
            c => c.GetBindingExpression(CheckBox.IsCheckedProperty)!.ParentBinding.Path.Path);
        var combo = panel.Children.OfType<StackPanel>().SelectMany(row => row.Children.OfType<ComboBox>()).Single();
        Check(!combo.IsEnabled && (int)combo.SelectedValue == 150, "Initial SSAA selection");
        flags[nameof(settings.HanedaDetailEnableBit)].SetCurrentValue(CheckBox.IsCheckedProperty, true);
        Check(settings.HanedaDetailEnableBit && !settings.HanedaPavementEnableBit && !settings.EnableBit, "Detail isolation");
        flags[nameof(settings.HanedaPavementEnableBit)].SetCurrentValue(CheckBox.IsCheckedProperty, true);
        flags[nameof(settings.MapQualityEnableBit)].SetCurrentValue(CheckBox.IsCheckedProperty, true);
        Check(combo.IsEnabled, "SSAA selection unavailable");
        foreach (int percent in new[] { 100,125,150,200 })
        {
            combo.SetCurrentValue(ComboBox.SelectedValueProperty, percent);
            settings.Save(path);
            DesktopApp.Scenery = HanedaScenerySettings.Load(path);
            var saved = DesktopApp.Scenery;
            Check(saved.HanedaPavementEnableBit && saved.HanedaDetailEnableBit && saved.MapQualityEnableBit &&
                saved.SsaaPercent == percent && !saved.EnableBit && !saved.DoubleHeightEnableBit, "Profile round trip");
            foreach (bool airport in new[] { false,true })
                Check(GeoAircraftAdapter.Style(aircraft, vm.Settings, airport).MapQualityPercent == percent, "Style mapping");
        }
        DesktopApp.Scenery.MapQualityEnableBit = false;
        Check(GeoAircraftAdapter.Style(aircraft,vm.Settings).MapQualityPercent == 0, "Quality disabled");
        DesktopApp.Scenery = new();
        window.Close();
        Console.WriteLine("PASS WPF bindings, legacy defaults, independent flags and four SSAA levels");
    }

    private static void TestLayers()
    {
        const int width = TerrainExtent.Width;
        var view = new TerrainView(139.78,35.55,14);
        var mesh = TerrainMesh.Build(view, new float[width*width], width, default);
        var pixels = Enumerable.Repeat((byte)125,width*width*4).ToArray();
        var options = new HanedaScenerySettings();
        // An invisible native surface exercises the actual DX11 swap chain.
        using var surface = new HwndSource(new HwndSourceParameters("HanedaChecks",640,360) { WindowStyle=0 });
        using var renderer = new TileRenderer();
        renderer.Initialize(surface.Handle,640,360);
        renderer.SolarTime = new DateTimeOffset(2026,6,1,3,0,0,TimeSpan.Zero);
        var hashes = new Dictionary<(bool detail,bool pavement,bool night),uint>();
        foreach (var (detail,pavement) in new[] { (false,false),(true,false),(false,true),(true,true),(true,true),(false,false) })
        {
            options.HanedaDetailEnableBit = detail;
            options.HanedaPavementEnableBit = pavement;
            var frame = AirportAssets.Attach(mesh,options,default,renderer.ResidentScenery(),renderer.CachedPavement);
            Check(frame.Scenery.Any(p=>p.Id.StartsWith("haneda-terminal-detail#")) == detail, "Terminal mesh");
            Check(frame.Scenery.Any(p=>p.SceneLocal) == pavement && (frame.Pavement != null) == pavement, "Airfield");
            renderer.Upload(frame,pixels);
            Check((renderer.CachedPavement != null) == pavement, "GPU pavement lifetime");
            foreach (bool night in new[] { false,true })
            {
                renderer.Style = new() { Night=night, ForceNight=night };
                renderer.Draw(.28f,.8f,4800,1,true);
                var key = (detail,pavement,night);
                if (hashes.TryGetValue(key,out var previous)) Check(renderer.ColorSignature == previous, "Resident or restored frame");
                hashes[key] = renderer.ColorSignature;
                // Verification uses native alpha IDs. Exercise SSAA separately in presentation mode.
                foreach (int q in new[] {100,125,150,200,0})
                {
                    renderer.Style = renderer.Style with { MapQualityPercent=q };
                    renderer.Draw(.28f,.8f,4800,1,false);
                }
            }
        }
        Check(hashes.Values.Distinct().Count()==8, "Day/night or layer rendered identically");
        options.HanedaDetailEnableBit = options.HanedaPavementEnableBit = true;
        options.EnableBit = false;
        var independent = AirportAssets.Attach(mesh,options,default);
        Check(independent.Pavement != null && independent.Scenery.Any(p=>p.Id.Contains("haneda-terminals.glb")), "Independent layers");
        TestGalleryEnds(independent, options.DoubleHeightEnableBit);
        TestRendering(renderer,independent,pixels);
        foreach (var away in new[] { new TerrainView(140.39,35.77,14), new(135.24,34.43,14), new(139.78,35.55,8) })
        {
            var other = AirportAssets.Attach(mesh with { View=away },options,default);
            Check(other.Pavement == null && !other.Scenery.Any(p=>p.SceneLocal || p.Id.StartsWith("haneda-terminal-detail#")), "Area isolation");
        }
        Console.WriteLine("PASS DX11 Haneda layers, day/night, resident reload, OFF restoration and geographic isolation");
        TestRegionalLighting(renderer);
        TestPlaceLabels(renderer);
        HorizonChecks.Render(renderer);
    }
}
