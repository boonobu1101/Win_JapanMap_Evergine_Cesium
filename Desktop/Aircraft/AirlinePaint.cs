using System.IO;
using System.Numerics;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommonGeoRenderer;
using Win_AirMap.Models;

namespace Win_JapanMap.Aircraft;

internal sealed record AirlinePaint(AircraftLivery Livery, Vector4 Body, Vector4 Wing, Vector4 Tail, Vector4 Engine)
{
    private static readonly Lazy<Dictionary<AirlineType, AirlinePaint>> Paints = new(Load);

    internal static AirlinePaint? For(AirlineType type) =>
        type is AirlineType.Ground or AirlineType.Generic ? null : Paints.Value.GetValueOrDefault(type);

    private static Dictionary<AirlineType, AirlinePaint> Load()
    {
        const int width = 4096, height = 1536;
        string bgra = Path.Combine(AppContext.BaseDirectory, "Assets", "airline-paint.bgra");
        if (new FileInfo(bgra) is { Exists: true, Length: width * height * 4 })
        {
            using var rows = File.OpenRead(bgra);
            return ReadPaints(AircraftPaintAtlas.FromBgraFile(bgra, width, height), rows);
        }

        // Older asset directories may contain only the PNG.
        string path = Path.Combine(AppContext.BaseDirectory, "Assets", "airline-paint.png");
        if (!File.Exists(path)) return [];
        using var stream = File.OpenRead(path);
        var frame = new PngBitmapDecoder(stream, BitmapCreateOptions.IgnoreColorProfile,
            BitmapCacheOption.OnLoad).Frames[0];
        var image = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        if (image.PixelWidth != width || image.PixelHeight != height) return [];
        var atlas = new AircraftPaintAtlas(new byte[width * height * 4], width, height);
        image.CopyPixels(atlas.Pixels, width * 4, 0);
        using var decoded = new MemoryStream(atlas.Pixels, writable: false);
        return ReadPaints(atlas, decoded);
    }

    private static Dictionary<AirlineType, AirlinePaint> ReadPaints(AircraftPaintAtlas atlas, Stream rows)
    {
        // Colour chips occupy only six scanlines of the full texture.
        var row = new byte[atlas.Width * 4];
        int lastY = -1;
        var paints = new Dictionary<AirlineType, AirlinePaint>();
        foreach (var type in Enum.GetValues<AirlineType>())
        {
            if (type is AirlineType.Generic or AirlineType.Ground) continue;
            int index = (int)type - 1, x = index % 8 * 512, y = index / 8 * 256;
            if (lastY != y)
            {
                rows.Position = (y + 160) * row.Length;
                rows.ReadExactly(row);
                lastY = y;
            }
            // Colour chips are stored next to the fins, outside the sampled regions.
            Vector4 Chip(int n)
            {
                int i = (x + 336 + 32 * n) * 4;
                return new(row[i + 2] / 255f, row[i + 1] / 255f, row[i] / 255f, 1);
            }
            paints[type] = new(new(atlas, new(x, y)), Chip(0), Chip(1), Chip(2), Chip(3));
        }
        return paints;
    }
}
