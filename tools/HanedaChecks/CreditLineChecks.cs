using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Win_JapanMap;

internal static partial class Program
{
    private static void TestCreditLine()
    {
        const string map="Powered by Esri\r\n  Maxar　標高：国土地理院（加工） · PLATEAU（国交省） · NASA Black Marble · © OpenStreetMap contributors";
        const string weather="ひまわり(気象庁・加工) 12/31 19:20 JST 雨 3.5m/s 雲頂7.2km(NOAA)";
        var label=new TextBlock { FontSize=11, Foreground=Brushes.White, FontWeight=FontWeights.SemiBold };
        var layer=GeoPreview.CreditLayer(label);
        int tests=0;
        foreach (var status in new[] { "", weather, weather+"\nD:雲なし / A:地図を準備中" })
        {
            label.Text=GeoPreview.CreditLine(map,status);
            Check(!label.Text.Contains('\r') && !label.Text.Contains('\n') && label.Text.Contains("Esri Maxar")
                && label.Text.EndsWith(status.Length==0 ? "contributors" : status.Split('\n')[^1]),
                "Provider and weather attribution lost or split");
            foreach (int width in new[] {1920,640,1280,3840,960,2560})
            {
                layer.Measure(new Size(width,1080));
                int w=(int)Math.Ceiling(layer.DesiredSize.Width), h=(int)Math.Ceiling(layer.DesiredSize.Height);
                Check(w>0 && w<=width && h>0 && h<=20,"Credit exceeded the pane or wrapped");
                var image=GeoPreview.RasterizeOverlay(layer,w,h);
                var bounds=label.TransformToAncestor(layer).TransformBounds(new Rect(label.RenderSize));
                Check(bounds.Left>=-.01 && bounds.Right<=w+.01 && bounds.Bottom<=h+.01
                    && image.Pixels.Any(b=>b>200),"Attribution clipped or empty after resize");
                tests++;
            }
        }
        Console.WriteLine($"PASS single-line map and weather credits, {tests} layouts from 640 to 3840");
    }
}
