using System.IO;
using System.Windows.Controls;
using Win_AirMap;
using Win_AirMap.Models;
using Win_AirMap.Services;

internal static partial class Program
{
    private static void TestFlightPredictionUi(SettingsWindow window, AppSettings app, string directory)
    {
        var tab = window.Tabs.Items.OfType<TabItem>().Single(i => i.Header as string == "飛行機補間・予測");
        var panel = (StackPanel)((ScrollViewer)tab.Content).Content;
        var toggles = panel.Children.OfType<CheckBox>().ToDictionary(
            box => box.GetBindingExpression(CheckBox.IsCheckedProperty)!.ParentBinding.Path.Path);
        var entries = panel.Children.OfType<StackPanel>().SelectMany(row => row.Children.OfType<TextBox>())
            .ToDictionary(box => box.GetBindingExpression(TextBox.TextProperty)!.ParentBinding.Path.Path);
        var options = app.FlightPrediction;
        var oldDelay = app.DisplayDelaySeconds;
        app.DisplayDelaySeconds = 20;
        var delay = panel.Children.OfType<TextBlock>().Single(label =>
            label.GetBindingExpression(TextBlock.TextProperty)?.ParentBinding.Path.Path == nameof(app.DisplayDelaySeconds));
        Check(delay.Text.Contains("20") && !entries.ContainsKey(nameof(app.DisplayDelaySeconds)), "Flight prediction read-only delay");
        Check(!options.EnableBit && entries.Values.All(box => !box.IsEnabled) && options.SkipRepeatedFixes &&
            options.PredictionEnableBit && options.AvoidStaleTargets, "Flight prediction legacy defaults");
        void Toggle(string name, bool enable) => toggles[name].SetCurrentValue(CheckBox.IsCheckedProperty, enable);
        void Enter(string name, string value)
        {
            var box = entries[name];
            box.SetCurrentValue(TextBox.TextProperty, value);
            box.GetBindingExpression(TextBox.TextProperty)!.UpdateSource();
        }

        Toggle(nameof(options.EnableBit), true);
        Check(entries.Values.All(box => box.IsEnabled), "Flight prediction master");
        Enter(nameof(options.RepeatMinSpeedKt), "90");
        Enter(nameof(options.CruiseSeconds), "7");
        Enter(nameof(options.ApproachSeconds), "14");
        Enter(nameof(options.ApproachDistanceNm), "8");
        Enter(nameof(options.ApproachHeightFt), "3000");
        Enter(nameof(options.NeuralWeightPercent), "64");
        Enter(nameof(options.RecoverySeconds), "4");
        Enter(nameof(options.FadeSeconds), "6");
        Toggle(nameof(options.SkipRepeatedFixes), false);
        Toggle(nameof(options.PredictionEnableBit), false);
        Toggle(nameof(options.AvoidStaleTargets), false);
        Check(!entries[nameof(options.RepeatMinSpeedKt)].IsEnabled && !entries[nameof(options.NeuralWeightPercent)].IsEnabled &&
            entries[nameof(options.FadeSeconds)].IsEnabled, "Flight prediction sub-options");
        var path = Path.Combine(directory, "flight-prediction.json");
        AppSettingsStore.Save(app, path);
        var saved = AppSettingsStore.Load(path);
        Check(saved.DisplayDelaySeconds == 20 && saved.FlightPrediction is {
            EnableBit: true, SkipRepeatedFixes: false, PredictionEnableBit: false, AvoidStaleTargets: false,
            RepeatMinSpeedKt: 90, CruiseSeconds: 7, ApproachSeconds: 14, ApproachDistanceNm: 8, ApproachHeightFt: 3000,
            NeuralWeightPercent: 64, RecoverySeconds: 4, FadeSeconds: 6 }, "Flight prediction bindings and persistence");
        var limits = new FlightPredictionSettings {
            RepeatMinSpeedKt = double.NaN, CruiseSeconds = -1, ApproachSeconds = 120, NeuralWeightPercent = 120,
            RecoverySeconds = double.PositiveInfinity, FadeSeconds = -1, ApproachDistanceNm = 0, ApproachHeightFt = 99999 };
        Check(limits is { RepeatMinSpeedKt: 80, CruiseSeconds: 0, ApproachSeconds: 30, NeuralWeightPercent: 100,
            RecoverySeconds: 3, FadeSeconds: 0, ApproachDistanceNm: 1, ApproachHeightFt: 10000 }, "Flight prediction limits");
        Toggle(nameof(options.EnableBit), false);
        TestLandingPredictionUi(window, app, directory);
        app.DisplayDelaySeconds = oldDelay;
        Console.WriteLine("PASS flight prediction UI, delay preservation, limits and persistence");
    }

    private static void TestLandingPredictionUi(SettingsWindow window, AppSettings app, string directory)
    {
        var tab = window.Tabs.Items.OfType<TabItem>().Single(i => i.Header as string == "着陸・滑走予測");
        var panel = (StackPanel)((ScrollViewer)tab.Content).Content;
        var toggles = panel.Children.OfType<CheckBox>().ToDictionary(
            box => box.GetBindingExpression(CheckBox.IsCheckedProperty)!.ParentBinding.Path.Path);
        var entries = panel.Children.OfType<StackPanel>().SelectMany(row => row.Children.OfType<TextBox>())
            .ToDictionary(box => box.GetBindingExpression(TextBox.TextProperty)!.ParentBinding.Path.Path);
        var options = app.LandingPrediction;
        Check(!options.EnableBit && options.RolloutEnableBit && entries.Values.All(box => !box.IsEnabled),
            "Landing prediction is opt-in");
        var master = toggles[nameof(options.EnableBit)];
        master.SetCurrentValue(CheckBox.IsCheckedProperty, true);
        Check(options.EnableBit && !app.FlightPrediction.EnableBit && entries.Values.All(box => box.IsEnabled),
            "Landing prediction independent master");
        void Enter(string name, string value)
        {
            var box = entries[name];
            box.SetCurrentValue(TextBox.TextProperty, value);
            box.GetBindingExpression(TextBox.TextProperty)!.UpdateSource();
        }
        Enter(nameof(options.ApproachDistanceNm), "4");
        Enter(nameof(options.ApproachHeightFt), "2200");
        Enter(nameof(options.HeadingToleranceDeg), "13");
        Enter(nameof(options.CrossTrackMeters), "110");
        Enter(nameof(options.MaxSeconds), "90");
        Enter(nameof(options.NeuralWeightPercent), "48");
        Enter(nameof(options.RecoverySeconds), "4");
        Enter(nameof(options.FadeSeconds), "7");
        Enter(nameof(options.DecelerationMps2), "2");
        Enter(nameof(options.EndSpeedKt), "25");
        Enter(nameof(options.RunwayMarginMeters), "140");
        toggles[nameof(options.RolloutEnableBit)].SetCurrentValue(CheckBox.IsCheckedProperty, false);
        Check(!entries[nameof(options.DecelerationMps2)].IsEnabled && !entries[nameof(options.EndSpeedKt)].IsEnabled &&
            !entries[nameof(options.RunwayMarginMeters)].IsEnabled && entries[nameof(options.MaxSeconds)].IsEnabled,
            "Rollout controls independent of approach");
        var path = Path.Combine(directory, "landing-prediction.json");
        AppSettingsStore.Save(app, path);
        var saved = AppSettingsStore.Load(path);
        Check(saved.DisplayDelaySeconds == 20 && !saved.FlightPrediction.EnableBit && saved.LandingPrediction is {
            EnableBit: true, RolloutEnableBit: false, ApproachDistanceNm: 4, ApproachHeightFt: 2200,
            HeadingToleranceDeg: 13, CrossTrackMeters: 110, MaxSeconds: 90, NeuralWeightPercent: 48,
            RecoverySeconds: 4, FadeSeconds: 7, DecelerationMps2: 2, EndSpeedKt: 25, RunwayMarginMeters: 140 },
            "Landing prediction controls and settings round-trip");
        var limited = new LandingPredictionSettings {
            ApproachDistanceNm = 0, ApproachHeightFt = 9999, HeadingToleranceDeg = 0, CrossTrackMeters = 999,
            MaxSeconds = double.NaN, NeuralWeightPercent = 120, RecoverySeconds = -1, FadeSeconds = 88,
            DecelerationMps2 = double.PositiveInfinity, EndSpeedKt = 0, RunwayMarginMeters = 999 };
        Check(limited is { ApproachDistanceNm: .5, ApproachHeightFt: 3000, HeadingToleranceDeg: 2,
            CrossTrackMeters: 200, MaxSeconds: 120, NeuralWeightPercent: 100, RecoverySeconds: 0,
            FadeSeconds: 15, DecelerationMps2: 1.5, EndSpeedKt: 5, RunwayMarginMeters: 300 },
            "Landing prediction limits");
        File.WriteAllText(path, """{"DisplayDelaySeconds":20,"LandingPrediction":null}""");
        Check(AppSettingsStore.Load(path).LandingPrediction is { EnableBit: false, RolloutEnableBit: true,
            ApproachDistanceNm: 3, ApproachHeightFt: 1500, HeadingToleranceDeg: 15, CrossTrackMeters: 150,
            MaxSeconds: 120, NeuralWeightPercent: 100, RecoverySeconds: 5, FadeSeconds: 5,
            DecelerationMps2: 1.5, EndSpeedKt: 30, RunwayMarginMeters: 100 }, "Null landing settings use defaults");
        master.SetCurrentValue(CheckBox.IsCheckedProperty, false);
        Console.WriteLine("PASS landing and rollout prediction UI, independent settings, defaults, limits and persistence");
    }
}
