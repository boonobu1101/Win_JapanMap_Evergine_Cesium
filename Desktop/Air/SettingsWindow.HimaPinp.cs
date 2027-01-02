using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using Microsoft.Win32;
using Win_AirMap.Models;

namespace Win_AirMap;

public partial class SettingsWindow
{
    internal TextBlock HimaPinpStatus { get; } = new() { TextWrapping = TextWrapping.Wrap };

    private void ConfigureHimaPinp(StackPanel panel, HimaPinpSettings pinp, Action<string> heading, Action<string> note)
    {
        var labelStyle = (Style)FindResource("SettingLabel");
        var inputStyle = (Style)FindResource("SettingBox");
        heading("ひまわりの立体地図");
        var enabled = new CheckBox { Content = "画面の右下で雲の動きを再生する" };
        enabled.SetBinding(CheckBox.IsCheckedProperty, new Binding(nameof(pinp.EnableBit)) { Source = pinp, Mode = BindingMode.TwoWay });
        panel.Children.Add(enabled);
        note("画面が切り替わるたびに、表示中の地点を中心に北を上にして再生します。白縁の赤い点が現在の表示地点です。3画面では右端の地図が対象です。");
        note("飛行機の追尾中は雲を消し、飛行高度に合わせた赤い軌跡と飛行機マーク、地表までの白線を表示します。録画から最大24時間分を補い、軌跡に合わせて地図の縮尺を調整します。");
        HimaPinpStatus.Style = labelStyle;
        panel.Children.Add(HimaPinpStatus);

        var inputs = new List<TextBox>();
        TextBox Entry(string property, string label, string hint, double width = 100)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock { Text = label, Style = labelStyle, Width = 135 });
            var box = new TextBox { Style = inputStyle, Width = width, ToolTip = "Enter またはフォーカス移動で反映" };
            var binding = box.SetBinding(TextBox.TextProperty, new Binding(property)
            {
                Source = pinp, Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.Explicit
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
            row.Children.Add(box);
            row.Children.Add(new TextBlock { Text = hint, Style = labelStyle, Margin = new Thickness(12, 0, 0, 0) });
            panel.Children.Add(row);
            return box;
        }
        // The title-bar close button can leave focus in an uncommitted field.
        Closing += (_, _) =>
        {
            foreach (var input in inputs)
                if (input.IsFocused) input.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        };

        heading("サイズと視点");
        Entry(nameof(pinp.Width), "幅", "160～1280 px");
        Entry(nameof(pinp.Height), "高さ", "90～720 px");
        Entry(nameof(pinp.Depression), "俯角", "18～90°（90°で真上から）");
        Entry(nameof(pinp.DistanceKm), "中心までの距離", "100～4000 km");

        heading("再生と自動非表示");
        Entry(nameof(pinp.Minutes), "さかのぼる時間", "10～1440 分（保存済みの最新の観測時刻が基準）");
        Entry(nameof(pinp.Fps), "再生速度", "0.5～12 コマ／秒");
        Entry(nameof(pinp.DisplaySeconds), "表示時間", "0～3600 秒（0 で常時表示）");
        note("古い観測から順に繰り返します。画像が60枚または合計64 MiBを超える場合は、最初と最後のコマを残して均等に間引きます。");

        heading("Win Hima Air の観測データ");
        var root = Entry(nameof(pinp.Root), "参照フォルダー", "", 450);
        var browse = new Button { Content = "参照…" };
        browse.Click += (_, _) =>
        {
            var dialog = new OpenFolderDialog { Title = "frames と history のあるフォルダーを選択" };
            if (dialog.ShowDialog(this) == true) pinp.Root = dialog.FolderName;
        };
        ((StackPanel)root.Parent).Children.Add(browse);
        note(@"frames と history のあるフォルダーを指定してください。空欄の場合は D:\_codex\Win_Hima_Air を参照します。");
    }
}
