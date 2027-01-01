using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using Win_AirMap.Models;

namespace Win_AirMap;

public partial class SettingsWindow
{
    // Both tabs bind directly to their own settings, including the master checkbox.
    private sealed class PredictionFields
    {
        private readonly StackPanel panel;
        private readonly object prediction;
        private readonly Style labelStyle, inputStyle;
        private readonly List<TextBox> inputs = new();
        private readonly CheckBox master;

        internal PredictionFields(SettingsWindow window, StackPanel panel, AppSettings app, object prediction,
            string enabledKey, string title)
        {
            this.panel = panel;
            this.prediction = prediction;
            labelStyle = (Style)window.FindResource("SettingLabel");
            inputStyle = (Style)window.FindResource("SettingBox");
            master = Toggle(enabledKey, title);
            var delay = new TextBlock { Style = labelStyle };
            delay.SetBinding(TextBlock.TextProperty, new Binding(nameof(app.DisplayDelaySeconds))
            {
                Source = app, Mode = BindingMode.OneWay,
                StringFormat = "現在の表示遅延　{0:0.##} 秒（このタブでは変更しません）"
            });
            panel.Children.Add(delay);
            window.Closing += (_, _) =>
            {
                foreach (var box in inputs)
                    if (box.IsFocused) box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            };
        }

        private CheckBox Toggle(string key, string title)
        {
            var check = new CheckBox { Content = title, Margin = new Thickness(0, 4, 0, 4) };
            check.SetBinding(CheckBox.IsCheckedProperty, new Binding(key) { Source = prediction, Mode = BindingMode.TwoWay });
            panel.Children.Add(check);
            return check;
        }

        internal void Entry(string key, string title, string range, CheckBox? condition = null)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.SetBinding(UIElement.IsEnabledProperty, new Binding(nameof(CheckBox.IsChecked)) { Source = master });
            var box = new TextBox { Style = inputStyle, Width = 92, ToolTip = "Enter またはフォーカス移動で反映" };
            if (condition != null)
                box.SetBinding(UIElement.IsEnabledProperty, new Binding(nameof(CheckBox.IsChecked)) { Source = condition });
            var binding = box.SetBinding(TextBox.TextProperty, new Binding(key)
            {
                Source = prediction, Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.Explicit
            });
            void Commit()
            {
                binding.UpdateSource();
                binding.UpdateTarget();
            }
            box.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter) return;
                Commit();
                e.Handled = true;
            };
            box.LostFocus += (_, _) => Commit();
            inputs.Add(box);
            row.Children.Add(new TextBlock { Style = labelStyle, Text = title, Width = 255 });
            row.Children.Add(box);
            row.Children.Add(new TextBlock { Style = labelStyle, Text = range, Margin = new Thickness(12,0,0,0) });
            panel.Children.Add(row);
        }

        internal CheckBox Option(string key, string title)
        {
            var check = Toggle(key, title);
            check.SetBinding(UIElement.IsEnabledProperty, new Binding(nameof(CheckBox.IsChecked)) { Source = master });
            return check;
        }

    }

    private void ConfigureFlightPrediction(StackPanel panel, AppSettings settings, Action<string> heading, Action<string> note)
    {
        var prediction = settings.FlightPrediction;
        heading("位置情報が途切れたときの表示");
        var form = new PredictionFields(this, panel, settings, prediction, nameof(prediction.EnableBit),
            "飛行機の補間・予測を有効にする（オフで従来の動作）");

        heading("同じ座標の再送");
        var skip = form.Option(nameof(prediction.SkipRepeatedFixes), "飛行中に同じ位置が繰り返し届いたときは、重複を除いて補間する");
        form.Entry(nameof(prediction.RepeatMinSpeedKt), "重複を除く最低速度", "10～300 kt", skip);

        heading("短時間の位置予測");
        var useModel = form.Option(nameof(prediction.PredictionEnableBit), "次の位置情報が届くまで機体の動きを予測する");
        form.Entry(nameof(prediction.CruiseSeconds), "通常飛行の予測上限", "0～30 秒", useModel);
        form.Entry(nameof(prediction.ApproachSeconds), "着陸進入時の予測上限", "0～30 秒", useModel);
        form.Entry(nameof(prediction.ApproachDistanceNm), "進入判定の距離上限", "1～30 NM（海里）", useModel);
        form.Entry(nameof(prediction.ApproachHeightFt), "進入判定の高度上限", "500～10,000 ft（空港標高からの高さ）", useModel);
        form.Entry(nameof(prediction.NeuralWeightPercent), "ニューラルネットワークの補正量", "0～100 ％（0 で速度と進行方向のみ）", useModel);
        note("予測時間は表示時刻が最後の有効位置に達してから数えます。0 秒を指定した区分は予測しません。");

        heading("位置情報の復帰と長い欠測");
        form.Entry(nameof(prediction.RecoverySeconds), "実測位置に戻す時間", "0～15 秒");
        form.Entry(nameof(prediction.FadeSeconds), "フェードアウト時間", "0～15 秒");
        form.Option(nameof(prediction.AvoidStaleTargets), "位置情報が途切れた機体を新たな撮影対象から外す");
        note("予測の上限を過ぎると機体を徐々に消します。データの有効期限に達した場合はそこで表示を終了します。");
    }

    private void ConfigureLandingPrediction(StackPanel panel, AppSettings settings, Action<string> heading, Action<string> note)
    {
        var prediction = settings.LandingPrediction;
        heading("着陸進入中に位置情報が途切れたときの表示");
        var form = new PredictionFields(this, panel, settings, prediction, nameof(prediction.EnableBit),
            "滑走路に沿って着陸を予測する（「飛行機補間・予測」とは別に設定）");
        note("位置補間が有効なときに動作します。滑走を見るには地上機の表示も有効にしてください。");
        note("予測中は機体名に「推定」を表示します。再上昇を検出した場合は着陸予測を終了します。");

        heading("進入と判定する範囲");
        form.Entry(nameof(prediction.ApproachDistanceNm), "滑走路入口までの距離", "0.5～5 NM（海里）");
        form.Entry(nameof(prediction.ApproachHeightFt), "滑走路からの高さ", "200～3,000 ft");
        form.Entry(nameof(prediction.HeadingToleranceDeg), "滑走路と進行方向の角度差", "2～25 度");
        form.Entry(nameof(prediction.CrossTrackMeters), "滑走路中心線からの横ずれ", "20～200 m");

        heading("予測と実測位置への復帰");
        form.Entry(nameof(prediction.MaxSeconds), "予測時間の上限", "10～180 秒");
        form.Entry(nameof(prediction.NeuralWeightPercent), "ニューラルネットワークの補正量", "0～100 ％（0 で補正なし）");
        form.Entry(nameof(prediction.RecoverySeconds), "実測位置に戻す時間", "0～15 秒");
        form.Entry(nameof(prediction.FadeSeconds), "フェードアウト時間", "0～15 秒");

        heading("接地後の滑走");
        var rollout = form.Option(nameof(prediction.RolloutEnableBit), "接地後も滑走路上の減速を予測する");
        form.Entry(nameof(prediction.DecelerationMps2), "基準の減速度", "0.6～3 m/s²（ニューラルネットワークで補正する前の値）", rollout);
        form.Entry(nameof(prediction.EndSpeedKt), "予測を終える速度", "5～60 kt", rollout);
        form.Entry(nameof(prediction.RunwayMarginMeters), "滑走路末端までの余裕", "30～300 m", rollout);
        note("誘導路や駐機場への移動は予測しません。");
    }
}
