using System.IO;
using System.Windows;
using System.Windows.Controls;
using Win_AirMap;
using Win_JapanMap.Settings;

internal static partial class Program
{
    private static void TestAirportFilmSettings(SettingsWindow window, AirportTourSettings tour, string directory)
    {
        string path = Path.Combine(directory, "airport-film.json");
        File.WriteAllText(path, """{"AirportApproachEnableBit":true}""");
        var legacy = AirportTourSettings.Load(path);
        Check(legacy.AirportApproachEnableBit && legacy.AirportCinematicApproachEnableBit &&
            legacy.AirportCinematicStayEnableBit && legacy.AirportFilmPriorityEnableBit &&
            legacy.AirportFilmApproachSeconds == 60 && legacy.AirportFilmSpeed == 1 &&
            legacy.AirportFilmApproachWeight == 2 && legacy.AirportFilmStayPercent == 50,
            "Airport film defaults and legacy approach switch");
        var page = window.Tabs.Items.OfType<TabItem>().Single(t => t.Header as string == "空港演出");
        var panel = (StackPanel)((ScrollViewer)page.Content).Content;
        var rows = panel.Children.OfType<StackPanel>().ToArray();
        var tests = rows.SelectMany(r => r.Children.OfType<Button>()).ToDictionary(b => (AirportFilmMode)b.Tag);
        var modes = Enum.GetValues<AirportFilmMode>();
        Check(tests.Count == 19 && modes.All(tests.ContainsKey), "Preview for every approach and stay");
        var boxes = rows.SelectMany(r => r.Children.OfType<TextBox>()).ToArray();
        var code = boxes.Single(b => b.GetBindingExpression(TextBox.TextProperty) == null);
        void SetNumber(string key, string text)
        {
            var box = boxes.Single(b => b.GetBindingExpression(TextBox.TextProperty)?.ParentBinding.Path.Path == key);
            box.SetCurrentValue(TextBox.TextProperty, text);
            box.GetBindingExpression(TextBox.TextProperty)!.UpdateSource();
        }
        SetNumber(nameof(tour.AirportFilmApproachSeconds), "85");
        SetNumber(nameof(tour.AirportFilmSpeed), "2");
        SetNumber(nameof(tour.AirportFilmStayPercent), "68");
        var switches = panel.Children.OfType<CheckBox>().ToDictionary(
            b => b.GetBindingExpression(CheckBox.IsCheckedProperty)!.ParentBinding.Path.Path);
        var group = rows.Single(r => r.Children.OfType<CheckBox>().Any() && !r.Children.OfType<Button>().Any());
        group.Children.OfType<ComboBox>().Single().SetCurrentValue(ComboBox.SelectedItemProperty, 7);
        group.Children.OfType<CheckBox>().Single().SetCurrentValue(CheckBox.IsCheckedProperty, false);
        Check(!tour.AirportCinematicApproachEnableBit && tour.AirportCinematicStayEnableBit, "Independent approach toggle");
        switches[nameof(tour.AirportCinematicStayEnableBit)].SetCurrentValue(CheckBox.IsCheckedProperty, false);
        switches[nameof(tour.AirportFilmPriorityEnableBit)].SetCurrentValue(CheckBox.IsCheckedProperty, false);
        var requests = new List<(string, AirportFilmMode)>();
        void OnTest(string airport, AirportFilmMode mode) => requests.Add((airport, mode));
        window.AirportFilmTestRequested += OnTest;
        foreach (var mode in modes)
        {
            var button = tests[mode];
            var row = (StackPanel)button.Parent;
            var enabled = row.Children.OfType<CheckBox>().Single();
            var weight = row.Children.OfType<ComboBox>().Single();
            Check(enabled.IsChecked == true && weight.IsEnabled && (int)weight.SelectedItem == 1, "Initial film weights");
            weight.SetCurrentValue(ComboBox.SelectedItemProperty, 5 + (int)mode);
            enabled.SetCurrentValue(CheckBox.IsCheckedProperty, false);
            Check(!weight.IsEnabled && button.IsEnabled && !tour.Film(mode).EnableBit, "Preview outside random selection");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            code.Text = "rjtt";
        }
        Check(requests.SequenceEqual(modes.Select((mode, i) => (i == 0 ? "" : "RJTT", mode))), "Airport preview dispatch");
        tour.Save(path);
        var saved = AirportTourSettings.Load(path);
        Check(!saved.AirportCinematicApproachEnableBit && !saved.AirportCinematicStayEnableBit &&
            !saved.AirportFilmPriorityEnableBit && saved.AirportFilmApproachSeconds == 85 &&
            saved.AirportFilmSpeed == 2 && saved.AirportFilmApproachWeight == 7 && saved.AirportFilmStayPercent == 68 &&
            modes.All(m => !saved.Film(m).EnableBit && saved.Film(m).Weight == 5 + (int)m), "Airport film round trip");
        File.WriteAllText(path, """{"AirportFilmStayPercent":-4,"AirportFilmSpeed":12,"AirportFilmApproachSeconds":0,"AirportFilms":{"Sea":{"Weight":500},"Landing":null,"Unknown":{}}}""");
        var sparse = AirportTourSettings.Load(path);
        Check(sparse.AirportFilmStayPercent == 0 && sparse.AirportFilmSpeed == 2 && sparse.AirportFilmApproachSeconds == 10 &&
            sparse.Film(AirportFilmMode.Sea).Weight == 100 && sparse.Film(AirportFilmMode.Landing).EnableBit &&
            sparse.Film(AirportFilmMode.Slide).Weight == 1, "Airport film limits and sparse profile");
        window.AirportFilmTestRequested -= OnTest;
        foreach (var mode in modes)
        {
            tour.Film(mode).EnableBit = true;
            tour.Film(mode).Weight = 1;
        }
        tour.AirportCinematicApproachEnableBit = tour.AirportCinematicStayEnableBit = tour.AirportFilmPriorityEnableBit = true;
        tour.AirportFilmApproachWeight = 2;
        tour.AirportFilmApproachSeconds = 60;
        tour.AirportFilmSpeed = 1;
        tour.AirportFilmStayPercent = 50;
        Console.WriteLine("PASS airport film UI, 19 test buttons, independent settings and saved profiles");
    }
}
