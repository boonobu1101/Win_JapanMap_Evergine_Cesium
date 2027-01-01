using System.Globalization;
using System.Numerics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PinpEngine;

internal static class PlaceLabels
{
    private const int Em = 24, Row = 40, AtlasWidth = 2048;
    private sealed record City(Vector3 Normal, int Tier, Rect Tile);

    private sealed record Atlas(byte[] Pixels, int Height, List<City> Cities);
    // WPF requires STA for offscreen text rasterization. The D3D worker may be
    // an arbitrary pool thread; only transfer plain pixels and value types.
    private static readonly Lazy<Atlas> Shared = new(() =>
    {
        var task = new Task<Atlas>(CreateAtlas);
        var thread = new Thread(() => task.RunSynchronously(TaskScheduler.Default)) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return task.GetAwaiter().GetResult();
    });

    // Rasterize the Japanese names once. Only the visible quads change during navigation.
    private static Atlas CreateAtlas()
    {
        var visual = new DrawingVisual();
        var font = new Typeface(new FontFamily("Yu Gothic UI"), FontStyles.Normal,
            FontWeights.Bold, FontStretches.Normal);
        var culture = CultureInfo.GetCultureInfo("ja-JP");
        var outline = new Pen(new SolidColorBrush(Color.FromArgb(221, 13, 35, 55)), 4)
            { LineJoin = PenLineJoin.Round };
        var cities = new List<City>();
        int x = 0, y = 0;
        using (var dc = visual.RenderOpen())
        {
            foreach (var (name, lon, lat, tier) in Win_JapanMap.JapanPlaces.All)
            {
                var text = new FormattedText(name, culture, FlowDirection.LeftToRight, font, Em, Brushes.White, 1);
                var glyphs = text.BuildGeometry(new Point());
                var box = glyphs.Bounds;
                int width = (int)Math.Ceiling(box.Width) + 27;
                if (x + width > AtlasWidth) { x = 0; y += Row; }
                dc.PushTransform(new TranslateTransform(x + 19 - box.Left, y + (Row - box.Height)/2 - box.Top));
                dc.DrawGeometry(null, outline, glyphs);
                dc.DrawGeometry(Brushes.White, null, glyphs);
                dc.Pop();
                dc.DrawEllipse(Brushes.White, outline, new Point(x + 9, y + Row/2), 4, 4);
                double a = lon * Math.PI / 180, b = lat * Math.PI / 180;
                var normal = new Vector3((float)(Math.Cos(a)*Math.Cos(b)),
                    (float)(Math.Sin(a)*Math.Cos(b)), (float)Math.Sin(b));
                cities.Add(new(normal, tier, new Rect(x, y, width, Row)));
                x += width;
            }
        }
        int height = y + Row;
        var bitmap = new RenderTargetBitmap(AtlasWidth, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var pixels = new byte[AtlasWidth * height * 4];
        bitmap.CopyPixels(pixels, AtlasWidth * 4, 0);
        return new(pixels, height, cities);
    }

    internal sealed record Layout(int Width, int Height, byte[] Pixels, Vector4[] Rects, int Count);

    internal static Layout? Project(float distance, Vector4[] camera)
    {
        var atlas = Shared.Value;
        float width = camera[2].W, height = camera[3].W;
        float focal = height / (2 * camera[1].W);
        static Vector3 Axis(Vector4 v) => new(v.X, v.Y, v.Z);
        var eye = Axis(camera[0]);
        float size = Math.Clamp(height / 40, 11, 16);
        int tier = distance > 1450 ? 0 : distance > 620 ? 1 : 2;
        var rects = new Vector4[512];
        int count = 0;
        foreach (var city in atlas.Cities)
        {
            if (city.Tier > tier) continue;
            var delta = 6371 * city.Normal - eye;
            float z = Vector3.Dot(delta, Axis(camera[1]));
            if (z <= 0 || Vector3.Dot(city.Normal, delta) >= 0) continue;
            float cx = width / 2 + focal * Vector3.Dot(delta, Axis(camera[2])) / z;
            float cy = height / 2 - focal * Vector3.Dot(delta, Axis(camera[3])) / z;
            var tile = city.Tile;
            float s = size * (1 - city.Tier * 0.075f) / Em;
            float w = (float)tile.Width * s, h = Row * s;
            float x = cx - 9*s, y = cy - h/2;
            if (x < 0 || y < 0 || x+w > width || y+h > height) continue;
            bool overlap = false;
            for (int i = 0; i < count; i++)
            {
                var r = rects[2*i];
                if (x < r.X+r.Z && r.X < x+w && y < r.Y+r.W && r.Y < y+h)
                { overlap = true; break; }
            }
            if (overlap) continue;
            rects[2*count] = new(x, y, w, h);
            rects[2*count+1] = new((float)tile.X/AtlasWidth, (float)tile.Y/atlas.Height,
                (float)tile.Width/AtlasWidth, (float)tile.Height/atlas.Height);
            if (++count == rects.Length/2) break;
        }
        return count == 0 ? null : new(AtlasWidth, atlas.Height, atlas.Pixels, rects, count);
    }
}
