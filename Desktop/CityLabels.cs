using CommonGeoRenderer.Native;
using System.Globalization;
using System.Numerics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Win_JapanMap;

internal static class CityLabels
{
    private const int Em = 40, Row = 64, AtlasWidth = 2048;
    internal static readonly Lazy<MapPlace[]> All = new(CreateAtlas);

    // Same city artwork as Win Hima Air. The three panes share the CPU atlas.
    private static MapPlace[] CreateAtlas()
    {
        var visual = new DrawingVisual();
        var font = new Typeface(new FontFamily("Yu Gothic UI"), FontStyles.Normal,
            FontWeights.Bold, FontStretches.Normal);
        var culture = CultureInfo.GetCultureInfo("ja-JP");
        var outline = new Pen(new SolidColorBrush(Color.FromArgb(221, 13, 35, 55)), 6)
            { LineJoin = PenLineJoin.Round };
        var cities = new List<Rect>();
        int x = 0, y = 0;
        using (var dc = visual.RenderOpen())
        {
            foreach (var (name, _, _, _) in JapanPlaces.All)
            {
                var text = new FormattedText(name, culture, FlowDirection.LeftToRight, font, Em, Brushes.White, 1);
                var glyphs = text.BuildGeometry(new Point());
                var box = glyphs.Bounds;
                int width = (int)Math.Ceiling(box.Width) + 44;
                if (x + width > AtlasWidth) { x = 0; y += Row; }
                dc.PushTransform(new TranslateTransform(x + 32 - box.Left, y + (Row - box.Height)/2 - box.Top));
                dc.DrawGeometry(null, outline, glyphs);
                dc.DrawGeometry(Brushes.White, null, glyphs);
                dc.Pop();
                dc.DrawEllipse(Brushes.White, outline, new Point(x + 15, y + Row/2), 6, 6);
                cities.Add(new Rect(x,y,width,Row));
                x += width;
            }
        }
        int height = y + Row;
        var bitmap = new RenderTargetBitmap(AtlasWidth, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var pixels = new byte[AtlasWidth * height * 4];
        bitmap.CopyPixels(pixels, AtlasWidth * 4, 0);
        var atlas = new CityAtlas(AtlasWidth, height, pixels);
        return JapanPlaces.All.Select((city,i) =>
        {
            var tile = cities[i];
            var uv = new Vector4((float)tile.X/AtlasWidth,(float)tile.Y/height,
                (float)tile.Width/AtlasWidth,(float)tile.Height/height);
            var priority = city.Tier switch { 0 => PlaceRank.MajorCity, 1 => PlaceRank.RegionalCenter, _ => PlaceRank.City };
            return new MapPlace(city.Name, city.Lat, city.Lon, priority)
            {
                Icon = new CityIcon(atlas,uv,city.Tier)
            };
        }).ToArray();
    }
}
