using System.IO;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Win_AirMap;
using Win_JapanMap.Settings;

internal static partial class Program
{
    private static void TestFixedCameraTour(SettingsWindow window, FixedCameraTourSettings settings, string directory)
    {
        var page = window.Tabs.Items.OfType<TabItem>().Single(i => i.Header as string == "固定カメラ巡回");
        var panel = (StackPanel)((ScrollViewer)page.Content).Content;
        var enabled = panel.Children.OfType<CheckBox>().First();
        var roundTrip = panel.Children.OfType<CheckBox>().Last();
        var grid = panel.Children.OfType<UniformGrid>().Single();
        var cells = grid.Children.OfType<StackPanel>().ToDictionary(c => (string)c.Tag);
        Check(grid.Columns == 5 && cells.Count == 30 && !cells["B1"].IsEnabled && cells["C2"].IsEnabled,
            "Fixed camera availability");
        static int Lookup(int slot) => slot switch { 0 => 0, 1 => 1, 2 => 2, 11 => 3, _ => -1 };
        string path = Path.Combine(directory, "fixed-camera-tour.json");
        Check(!FixedCameraTourSettings.Load(path).EnableBit && enabled.IsChecked == false && roundTrip.IsChecked == true &&
            settings.BuildRoute(Lookup).Select(s => s.Label).SequenceEqual(["A1", "A2", "A3", "A2"]),
            "Fixed tour opt-in defaults and turnarounds");
        void Select(string label, bool selected) =>
            cells[label].Children.OfType<CheckBox>().Single().SetCurrentValue(ToggleButton.IsCheckedProperty, selected);
        enabled.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
        Check(settings.EnableBit, "Fixed tour toggle");
        Select("A2", false);
        Select("A3", false);
        Check(!enabled.IsEnabled && !settings.EnableBit && settings.BuildRoute(Lookup).Length == 0,
            "Fewer than two available cameras");
        Select("C2", true);
        Check(enabled.IsEnabled && settings.BuildRoute(Lookup).Length == 2, "Two-camera turnaround");
        Select("A3", true);
        enabled.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
        roundTrip.SetCurrentValue(ToggleButton.IsCheckedProperty, false);
        cells["C2"].Children.OfType<TextBox>().Single().SetCurrentValue(TextBox.TextProperty, "47");
        var slider = panel.Children.OfType<StackPanel>().SelectMany(row => row.Children.OfType<Slider>()).Single();
        slider.SetCurrentValue(Slider.ValueProperty, 0d);
        settings.Save(path);
        var loaded = FixedCameraTourSettings.Load(path);
        var route = loaded.BuildRoute(Lookup);
        Check(loaded.EnableBit && !loaded.RoundTripEnableBit && loaded.FadeSeconds == 0 &&
            route.Select(s => s.Camera).SequenceEqual([0, 2, 3]) &&
            route.Select(s => s.StaySeconds).SequenceEqual([30, 30, 47]), "Fixed camera timing and sparse slot mapping");
        Check(loaded.BuildRoute(i => i == 11 ? -1 : Lookup(i)).Length == 2, "Deleted camera skipped");
        File.WriteAllText(path, """{"Stops":[{"Label":"C2","EnableBit":true,"StaySeconds":0},{"Label":"A1","EnableBit":true,"StaySeconds":9000},null,{"Label":"X4"}]}""");
        var sparse = FixedCameraTourSettings.Load(path);
        Check(sparse.Stops.Count == 30 && sparse.BuildRoute(Lookup).Select(s => s.StaySeconds).SequenceEqual([3600, 1]),
            "Missing and invalid fixed camera entries");
        File.WriteAllText(path, "{");
        Check(!FixedCameraTourSettings.Load(path).EnableBit, "Corrupt fixed camera file");
        Console.WriteLine("PASS fixed camera tab, sparse bookmarks, round trip, cycle, hold times and persistence");
    }
}
