using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Win_JapanMap.Settings;

namespace Win_AirMap;

public partial class SettingsWindow
{
    // The candidate pool depends on the future destination and live traffic.
    // Preview the configured ratios, without consuming a random draw.
    private sealed class CameraShares(AirportTourSettings tour)
    {
        private enum Pool { Approach, EntryFilm, Stay, Major, Aircraft }
        private enum Period { Normal, Dawn, Dusk }
        private Period period;
        private sealed record Row(CheckBox Check, ComboBox Weight, TextBlock Share, Pool Pool,
            object Source, AirportFilmMode? Film);
        private readonly List<Row> rows = [];

        internal void Add(StackPanel panel, CheckBox check, ComboBox picker, string key,
            object source, AirportFilmMode? film, bool aircraft)
        {
            var pool = aircraft ? Pool.Aircraft : film switch
            {
                AirportFilmMode.Direct or AirportFilmMode.Overhead => Pool.Approach,
                <= AirportFilmMode.Bank => Pool.EntryFilm,
                not null => Pool.Stay,
                _ => key switch
                {
                    nameof(tour.AirportFilmApproachWeight) => Pool.Approach,
                    nameof(tour.FixedAirportWeight) or nameof(tour.AirportOrbitWeight) => Pool.Stay,
                    _ => Pool.Major
                }
            };
            var text = new TextBlock { Width=68, TextAlignment=TextAlignment.Right,
                VerticalAlignment=VerticalAlignment.Center, FontWeight=FontWeights.SemiBold,
                Tag="CameraShare", ToolTip="この抽選枠内での基準選択率" };
            panel.Children.Add(text);
            rows.Add(new(check,picker,text,pool,source,film));
            check.Checked+=(_,_)=>Refresh();
            check.Unchecked+=(_,_)=>Refresh();
            picker.SelectionChanged+=(_,_)=>Refresh();
        }

        internal StackPanel PeriodPicker()
        {
            var panel = new StackPanel { Orientation=Orientation.Horizontal, Margin=new Thickness(0,5,0,5),
                ToolTip="対象機がいる場合の選択率を確認できます。実際の抽選条件は変わりません。" };
            panel.Children.Add(new TextBlock { Text="選択率の確認（対象機あり）", Foreground=Brushes.White });
            foreach (var (value,title) in new[]{(Period.Normal,"通常"),(Period.Dawn,"朝日"),(Period.Dusk,"夕日")})
            {
                var button=new RadioButton { Content=title, IsChecked=value==period,
                    Foreground=Brushes.White, Margin=new Thickness(14,0,0,0) };
                button.Checked+=(_,_)=>{ period=value; Refresh(); };
                panel.Children.Add(button);
            }
            return panel;
        }

        internal void TourChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(tour.AirportApproachEnableBit) or nameof(tour.AirportCinematicStayEnableBit))
                Refresh();
        }

        private int Weight(Row row)
        {
            if (row.Check.IsChecked != true || row.Weight.SelectedItem is not int value) return 0;
            if (row.Pool==Pool.Stay && row.Film.HasValue && !tour.AirportCinematicStayEnableBit) return 0;
            if (row.Source==tour.Sunrise && period!=Period.Dawn ||
                row.Source==tour.Sunset && period!=Period.Dusk) return 0;
            return value;
        }

        internal void Refresh()
        {
            int[] weights=new int[rows.Count];
            int[] totals=new int[(int)Pool.Aircraft+1];
            for (int i=0;i<rows.Count;i++)
                totals[(int)rows[i].Pool]+=weights[i]=Weight(rows[i]);

            int group=rows.FindIndex(r=>r.Pool==Pool.Approach && r.Film==null);
            if (group>=0 && totals[(int)Pool.EntryFilm]==0)
            {
                totals[(int)Pool.Approach]-=weights[group];
                weights[group]=0;
            }
            for (int i=0;i<rows.Count;i++)
            {
                var row=rows[i];
                int total=totals[(int)row.Pool];
                double percent=total==0 ? 0 : 100d*weights[i]/total;
                if (row.Pool==Pool.EntryFilm && (!tour.AirportApproachEnableBit || group<0 || weights[group]==0))
                    percent=0;
                if (row.Pool==Pool.Approach && (!tour.AirportApproachEnableBit || total==0))
                    percent=row.Film==AirportFilmMode.Direct ? 100 : 0;
                row.Share.Text=$"{percent:0.##}％";
                row.Share.Foreground=percent>0 ? Brushes.LightSkyBlue : Brushes.LightSlateGray;
            }
        }
    }
}
