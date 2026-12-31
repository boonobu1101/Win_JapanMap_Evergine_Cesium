using System.IO;
using System.Windows.Controls;
using CommonGeoRenderer;
using Win_AirMap;
using Win_JapanMap;
using Win_JapanMap.Aircraft;
using Win_JapanMap.Settings;

internal static partial class Program
{
    private static void TestStarSettings(SettingsWindow window, RenderingSettings rendering, string directory)
    {
        string file = Path.Combine(directory, "star-settings.json");
        File.WriteAllText(file, """{"AtmosphereEnableBit":true}""");
        var legacy = RenderingSettings.Load(file);
        Check(!legacy.StarrySkyEnableBit && legacy.StarCount == 3500 && legacy.AtmosphereEnableBit &&
            new FlightStyle() is { StarrySky:false, StarCount:3500 }, "Star defaults and legacy profile");
        var tab = window.Tabs.Items.OfType<TabItem>().Single(t => t.Header as string == "地図・昼夜");
        var panel = (StackPanel)((ScrollViewer)tab.Content).Content;
        var enabled = panel.Children.OfType<CheckBox>().Single(box =>
            box.GetBindingExpression(CheckBox.IsCheckedProperty)?.ParentBinding.Path.Path == nameof(rendering.StarrySkyEnableBit));
        var slider = panel.Children.OfType<StackPanel>().SelectMany(row => row.Children.OfType<Slider>()).Single(s =>
            s.GetBindingExpression(Slider.ValueProperty)?.ParentBinding.Path.Path == nameof(rendering.StarCount));
        var input = ((StackPanel)slider.Parent).Children.OfType<TextBox>().Single();
        Check(enabled.IsChecked == false && !slider.IsEnabled && !input.IsEnabled &&
            slider.Minimum == 0 && slider.Maximum == 8000 && slider.Value == 3500, "Star controls default off");
        var previous = DesktopApp.Rendering;
        try
        {
            enabled.SetCurrentValue(CheckBox.IsCheckedProperty, true);
            slider.SetCurrentValue(Slider.ValueProperty, 2345d);
            Check(input.IsEnabled && slider.IsEnabled && rendering.StarCount == 2345, "Star count from slider");
            input.SetCurrentValue(TextBox.TextProperty, "6789");
            input.GetBindingExpression(TextBox.TextProperty)!.UpdateSource();
            Check(slider.Value == 6789, "Star count from keyboard");
            rendering.Save(file);
            DesktopApp.Rendering = RenderingSettings.Load(file);
            foreach (bool airport in new[] { false, true })
                Check(GeoAircraftAdapter.Style(new(), new(), airport) is
                    { StarrySky:true, StarCount:6789, Atmosphere:false }, "Star style independent of atmosphere");
            enabled.SetCurrentValue(CheckBox.IsCheckedProperty, false);
            rendering.Save(file);
            Check(!slider.IsEnabled && RenderingSettings.Load(file) is { StarrySkyEnableBit:false, StarCount:6789 },
                "Disabling stars preserves count");
            File.WriteAllText(file, """{"StarCount":999999}""");
            Check(RenderingSettings.Load(file).StarCount == 8000, "Star upper bound");
            rendering.StarCount = -100;
            Check(rendering.StarCount == 0, "Star lower bound");
        }
        finally
        {
            rendering.StarrySkyEnableBit = false;
            rendering.StarCount = FlightStyle.DefaultStarCount;
            DesktopApp.Rendering = previous;
        }
        Console.WriteLine("PASS night sky controls, 0..8000 stars, saved preferences and all camera styles");
    }
}
