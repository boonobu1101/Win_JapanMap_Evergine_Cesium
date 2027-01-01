using System.IO.Compression;
using System.Numerics;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PinpEngine;

// Win_Hima_Air's national DEM grid. Read only cached Geospatial Information
// Authority of Japan tiles (https://maps.gsi.go.jp/development/ichiran.html).
// Any unavailable area keeps Blue Marble imagery on the reference sphere.
internal static class Terrain
{
    private const int Left = 53, Top = 22, Tiles = 6, Side = 256 * Tiles;
    private static double Latitude(int row) => Math.Atan(Math.Sinh(Math.PI * (1 - row/32.0))) * 180 / Math.PI;
    private static readonly double North = Latitude(Top), South = Latitude(Top + Tiles);
    internal static readonly Vector4 Bounds = new(Left*360f/64-180, (float)North,
        64f/(360*Tiles), (float)(1/(North-South)));

    // The viewport releases the D3D device between runs. Keep one compressed
    // elevation grid rather than reopening and projecting 36 tiles at each stop.
    private sealed record Mosaic(string Root, long Expires, byte[]? Bytes);
    private static volatile Mosaic? last;

    internal static RasterCache.Raster? Load(string root, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (last is { } cached && cached.Root == root && cached.Expires > Environment.TickCount64)
        {
            if (cached.Bytes == null) return null;
            using var decoder = new DeflateStream(new MemoryStream(cached.Bytes), CompressionMode.Decompress);
            var image = GC.AllocateUninitializedArray<byte>(Side * Side * 4);
            decoder.ReadExactly(image);
            return new(Side, Side, image);
        }

        var grid = ReadTiles(root, token);
        using var output = new MemoryStream();
        if (grid != null)
        {
            using var zip = new DeflateStream(output, CompressionLevel.Fastest, leaveOpen: true);
            zip.Write(grid.Value.Data);
        }
        last = new(root, Environment.TickCount64 + 600_000, grid == null ? null : output.ToArray());
        return grid;
    }

    private static RasterCache.Raster? ReadTiles(string root, CancellationToken token)
    {
        var folder = Path.Combine(root, "cache", "terrain");
        if (!Directory.Exists(folder)) return null;
        var rgb = new byte[256 * 256 * 3];
        int[]? data = null;
        for (int row = 0; row < Tiles; row++)
        for (int col = 0; col < Tiles; col++)
        {
            token.ThrowIfCancellationRequested();
            string path = Path.Combine(folder, $"dem-6-{Left+col}-{Top+row}.png");
            try
            {
                var file = new FileInfo(path);
                if (!file.Exists || file.Length is 0 or > 393216) continue;
                using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                var bitmap = new PngBitmapDecoder(input, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnDemand).Frames[0];
                if (bitmap.PixelWidth != 256 || bitmap.PixelHeight != 256) continue;
                new FormatConvertedBitmap(bitmap, PixelFormats.Rgb24, null, 0).CopyPixels(rgb, 256*3, 0);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or
                FormatException or ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException)
            {
                continue;
            }

            data ??= new int[Side * Side];
            for (int y = 0, p = 0; y < 256; y++)
            for (int x = 0; x < 256; x++, p += 3)
            {
                // RGB is signed centimetres. Water, negative values and missing
                // height (-0x800000) coincide with sea level on the inset.
                int cm = (rgb[p] << 16) | (rgb[p+1] << 8) | rgb[p+2];
                if (cm <= 500000) data[(row*256+y)*Side + col*256+x] = cm;
            }
        }
        if (data == null) return null;

        // Mercator rows -> linear latitude. Store 0..5 km in RG as in Cloud.hlsl.
        byte[] pixels = new byte[Side * Side * 4];
        for (int y = 0; y < Side; y++)
        {
            token.ThrowIfCancellationRequested();
            double latitude = North - (y + 0.5) * (North-South)/Side;
            double source = ((1-Math.Asinh(Math.Tan(latitude*Math.PI/180))/Math.PI)*32-Top)*256-0.5;
            source = Math.Clamp(source, 0, Side-1);
            int a = (int)source * Side, b = Math.Min(a+Side, data.Length-Side);
            float t = (float)(source-(int)source);
            for (int x = 0; x < Side; x++)
            {
                int p = (y * Side + x) * 4;
                float cm = float.Lerp(data[a+x], data[b+x], t);
                int value = (int)MathF.Round(cm * (255f*255/500000));
                pixels[p] = (byte)(value / 255);
                pixels[p+1] = (byte)(value % 255);
                pixels[p+2] = (byte)Math.Min(cm, 255);

            }
        }
        return new(Side, Side, pixels);
    }
}
