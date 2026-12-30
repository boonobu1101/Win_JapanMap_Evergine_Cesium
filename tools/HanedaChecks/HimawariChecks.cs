using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using CommonGeoRenderer;
using CommonGeoRenderer.Native;
using Himawari.Link;
using Win_AirMap;
using Win_JapanMap;
using Win_JapanMap.Settings;

internal static partial class Program
{
    private static void TestCloudSettings(SettingsWindow window, RenderingSettings settings, string directory)
    {
        var page = window.Tabs.Items.OfType<TabItem>().Single(i => i.Header as string == "ひまわり雲");
        var panel = (StackPanel)((ScrollViewer)page.Content).Content;
        var flags = panel.Children.OfType<CheckBox>().ToDictionary(
            c => c.GetBindingExpression(CheckBox.IsCheckedProperty)!.ParentBinding.Path.Path);
        var sliders = panel.Children.OfType<StackPanel>().SelectMany(p => p.Children.OfType<Slider>())
            .ToDictionary(c => c.GetBindingExpression(Slider.ValueProperty)!.ParentBinding.Path.Path);
        var box = flags[nameof(settings.HimawariCloudsEnableBit)];
        var slider = sliders[nameof(settings.HimawariOpacityPercent)];
        var weather = flags[nameof(settings.HimawariPrecipitationEnableBit)];
        var animation = flags[nameof(settings.HimawariAnimationEnableBit)];
        var strength = sliders[nameof(settings.HimawariWeatherStrengthPercent)];
        Check(box.IsChecked == false && !slider.IsEnabled && slider.Value == 65, "Cloud defaults");
        Check(weather.IsChecked == false && animation.IsChecked == false && !animation.IsEnabled &&
            !strength.IsEnabled && strength.Value == 100, "Weather defaults");
        box.SetCurrentValue(CheckBox.IsCheckedProperty, true);
        slider.SetCurrentValue(Slider.ValueProperty, 78d);
        var file = Path.Combine(directory, "cloud-test.json");
        settings.Save(file);
        Check(slider.IsEnabled && RenderingSettings.Load(file) is { HimawariCloudsEnableBit: true, HimawariOpacityPercent: 78 },
            "Cloud settings persistence");
        box.SetCurrentValue(CheckBox.IsCheckedProperty, false);
        weather.SetCurrentValue(CheckBox.IsCheckedProperty, true);
        animation.SetCurrentValue(CheckBox.IsCheckedProperty, true);
        strength.SetCurrentValue(Slider.ValueProperty, 125d);
        settings.Save(file);
        Check(!slider.IsEnabled && animation.IsEnabled && strength.IsEnabled &&
            RenderingSettings.Load(file) is { HimawariCloudsEnableBit: false, HimawariPrecipitationEnableBit: true,
                HimawariAnimationEnableBit: true, HimawariWeatherStrengthPercent: 125 }, "Independent weather display");
        weather.SetCurrentValue(CheckBox.IsCheckedProperty, false);
        Check(!animation.IsEnabled && !strength.IsEnabled && animation.IsChecked == true, "Weather parent switch");
        animation.SetCurrentValue(CheckBox.IsCheckedProperty, false);
        strength.SetCurrentValue(Slider.ValueProperty, 100d);
        slider.SetCurrentValue(Slider.ValueProperty, 65d);
        Console.WriteLine("PASS independent cloud, precipitation, animation and strength settings");
    }

    // Optional integration mode: the peer runs in a separate process and supplies
    // actual measurements. No settings, map provider or aircraft source is needed.
    private static void TestCloudLink(string pipe)
    {
        var client = new HimawariCloudClient(pipe);
        var point = CloudRegion.Point(139.78,35.55);
        var reply = client.RequestAsync(point, null, default).GetAwaiter().GetResult();
        Check(reply.Status == "ok" && reply.Rgba.Length == 4, $"Haneda point: {reply.Status}");
        var sample = reply.Sample();
        Console.WriteLine($"Haneda {reply.ObservedAt:O} top={sample.TopMetres:F0} m thickness={sample.ThicknessMetres:F0} m density={sample.Density:F3}");
        var again = client.RequestAsync(point, reply.Frame, default).GetAwaiter().GetResult();
        Check(again.Status == "unchanged" && again.Rgba.Length == 0, "Repeated pixels");
        var outside = client.RequestAsync(CloudRegion.Point(0,0), null, default).GetAwaiter().GetResult();
        Check(outside.Status == "outside" && outside.Rgba.Length == 0, "Outside observation");

        var views = new TerrainView[] { new(137,35,5), new(139.78,35.55,10), new(135.24,34.43,12) };
        var queries = views.Select(v => client.RequestAsync(HimawariLayer.RegionFor(v,null), null, default));
        var regions = Task.WhenAll(queries).GetAwaiter().GetResult();
        Check(regions.All(p => p.Status == "ok" && p.Frame == reply.Frame), "Multi-view timestamps");
        var tile = regions[1];
        int x = tile.Region.Width / 2, y = tile.Region.Height / 2;
        double lon = tile.Region.West + (x+.5) / tile.Region.Width * (tile.Region.East-tile.Region.West);
        double lat = tile.Region.North - (y+.5) / tile.Region.Height * (tile.Region.North-tile.Region.South);
        var exact = client.RequestAsync(CloudRegion.Point(lon,lat),null,default).GetAwaiter().GetResult();
        Check(exact.Sample() == tile.Sample(x,y), "Grid and point differ");
        Console.WriteLine($"PASS point/grid and three cameras; payload bytes {string.Join(", ",regions.Select(r=>r.Rgba.Length))}");

        using var window = new HwndSource(new HwndSourceParameters("CloudLink",960,540) { WindowStyle=0 });
        using var renderer = new TileRenderer();
        renderer.Initialize(window.Handle,960,540);
        renderer.SolarTime = new DateTimeOffset(2026,6,1,3,0,0,TimeSpan.Zero);
        const int width = TerrainExtent.Width;
        var pixels = Enumerable.Repeat((byte)95, width * width * 4).ToArray();
        long now = 0;
        int updates = 0, total = 0;
        HimawariClouds? current = null;
        var layer = new HimawariLayer(client,(image,opacity) =>
        {
            updates++;
            current=image;
            renderer.SetHimawariClouds(image,opacity);
        });
        foreach (var v in views)
        {
            renderer.Upload(TerrainMesh.Build(v, new float[width*width],width,default), pixels);
            uint[] Capture()
            {
                renderer.Draw(.1f, v.Level <= 6 ? 1.54f : .45f,v.Distance,1,true);
                return renderer.VerifiedPixels.ToArray();
            }
            var off = Capture();
            void Tick(TerrainView camera, int opacity) =>
                Task.Run(()=>layer.UpdateAsync(camera,opacity,now,default)).GetAwaiter().GetResult();
            Tick(v,65);
            Check(current != null, layer.Caption(v));
            var on = Capture();
            int changed = off.Zip(on).Count(p=>p.First!=p.Second);
            total += changed;
            var before = updates;
            now+=1000;
            Tick(v.Pan(1,1),65);
            now+=61000;
            Tick(v,65);
            Check(updates == before, "Unnecessary upload");
            Tick(v,35);
            Check(updates == before+1, "Opacity not applied");
            Console.WriteLine($"z{v.Level} {layer.Caption(v)} pixels changed={changed}");
            layer.Reset();
            Check(off.SequenceEqual(Capture()),"Cloud OFF changed original scene");
        }
        Check(total > 0, "No clouds visible in entire test set");
        Console.WriteLine("PASS IPC to DirectX, reuse, opacity and exact pixel restoration");
    }
}
