using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using Win_AirMap.Models;
using Win_JapanMap.Settings;

namespace Win_AirMap;

public partial class SettingsWindow
{
    private void AddFixedCameraControls(StackPanel panel, FixedCameraTourSettings tour, IReadOnlyList<string> labels)
    {
        var labelStyle = (Style)FindResource("SettingLabel");
        var boxStyle = (Style)FindResource("SettingBox");
        TextBlock Hint(string text) => new() { Style = labelStyle, Text = text, TextWrapping = TextWrapping.Wrap };
        static Binding Edit(object source, string property) => new(property)
        {
            Source = source, Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged
        };

        var enabled = new CheckBox { Content = "固定カメラ巡回を有効にする（次回起動時も適用）" };
        enabled.SetBinding(CheckBox.IsCheckedProperty, Edit(tour, nameof(tour.EnableBit)));
        panel.Children.Add(enabled);
        panel.Children.Add(Hint("設定を閉じると反映します。空港巡回と同時には使用できません。"));

        var roundTrip = new CheckBox
        {
            Content = "最後のカメラで折り返す（オフのときは先頭に戻る）", Margin = new Thickness(0, 14, 0, 6)
        };
        roundTrip.SetBinding(CheckBox.IsCheckedProperty, Edit(tour, nameof(tour.RoundTripEnableBit)));
        panel.Children.Add(roundTrip);
        var fade = new Slider
        {
            Minimum = 0, Maximum = 5, TickFrequency = 0.1, IsSnapToTickEnabled = true,
            Width = 210, VerticalAlignment = VerticalAlignment.Center
        };
        fade.SetBinding(Slider.ValueProperty, Edit(tour, nameof(tour.FadeSeconds)));
        var seconds = Hint("");
        seconds.Width = 54;
        seconds.TextAlignment = TextAlignment.Right;
        seconds.SetBinding(TextBlock.TextProperty, new Binding(nameof(fade.Value)) { Source = fade, StringFormat = "{0:F1} 秒" });
        panel.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children = { Hint("フェードアウト・インの時間（各）"), fade, seconds, Hint("0 秒で即時切替") }
        });

        panel.Children.Add(new TextBlock { Style = (Style)FindResource("PanelHeader"), Text = "カメラの選択と表示時間（1～3600 秒）" });
        var grid = new UniformGrid { Columns = ViewpointGrid.AngleVariantCount };
        var choices = new List<CheckBox>();
        foreach (var stop in tour.Stops)
        {
            var cell = new StackPanel
            {
                Orientation = Orientation.Horizontal, Tag = stop.Label, Margin = new Thickness(0, 3, 0, 3),
                IsEnabled = labels.Contains(stop.Label)
            };
            grid.Children.Add(cell);
            var check = new CheckBox { Content = stop.Label, Width = 46, Margin = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
            cell.Children.Add(check);
            if (!cell.IsEnabled)
            {
                cell.Children.Add(Hint("未登録"));
                continue;
            }
            check.SetBinding(CheckBox.IsCheckedProperty, Edit(stop, nameof(stop.EnableBit)));
            choices.Add(check);
            var box = new TextBox
            {
                Style = boxStyle, Width = 54, MinWidth = 0, TextAlignment = TextAlignment.Right,
                VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 3, 4, 3),
                ToolTip = $"{stop.Label} の表示時間（1～3600 秒）"
            };
            box.SetBinding(TextBox.TextProperty, Edit(stop, nameof(stop.StaySeconds)));
            box.LostKeyboardFocus += (_, _) => box.GetBindingExpression(TextBox.TextProperty)?.UpdateTarget();
            cell.Children.Add(box);
            cell.Children.Add(Hint("秒"));
        }
        panel.Children.Add(grid);
        var order = Hint("");
        panel.Children.Add(order);

        void UpdateOrder(object? sender, RoutedEventArgs? args)
        {
            var selected = choices.Where(c => c.IsChecked == true).Select(c => (string)c.Content).ToArray();
            enabled.IsEnabled = selected.Length >= 2;
            if (!enabled.IsEnabled)
            {
                tour.EnableBit = false;
                order.Text = choices.Count < 2 ? "保存済みの Wide カメラが2台以上必要です。" : "巡回するカメラを2台以上選んでください。";
                return;
            }
            var path = roundTrip.IsChecked == true ? selected.Concat(selected.Skip(1).SkipLast(1).Reverse()) : selected;
            order.Text = $"巡回順（{selected.Length} 台）　{string.Join(" → ", path.Append(selected[0]))} → …";
        }
        foreach (var choice in choices.Append(roundTrip))
        {
            choice.Checked += UpdateOrder;
            choice.Unchecked += UpdateOrder;
        }
        UpdateOrder(null, null);
    }
}
