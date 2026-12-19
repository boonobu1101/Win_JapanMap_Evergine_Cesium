#if GEO_PREVIEW
using CommonGeoRenderer;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Win_JapanMap;

internal sealed partial class GeoPane
{
    private static readonly Typeface LabelFace = new(new FontFamily("Segoe UI, Yu Gothic UI"),
        FontStyles.Normal,FontWeights.SemiBold,FontStretches.Normal);

    private static GlyphBitmap RasterizeGlyph(char ch)
    {
        var glyph = new FormattedText((char.IsSurrogate(ch) ? '□' : ch).ToString(), CultureInfo.GetCultureInfo("ja-JP"),
            FlowDirection.LeftToRight,LabelFace,22,Brushes.White,1);
        var visual = new DrawingVisual();
        using (var dc=visual.RenderOpen()) dc.DrawText(glyph,new Point(3,1));
        var bitmap = new RenderTargetBitmap(32,32,96,96,PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var bgra = new byte[4096];
        bitmap.CopyPixels(bgra,128,0);
        var alpha = new byte[1024];
        for (int i=0;i<alpha.Length;i++) alpha[i]=bgra[4*i+3];
        return new(alpha,(float)glyph.WidthIncludingTrailingWhitespace);
    }
}
#endif
