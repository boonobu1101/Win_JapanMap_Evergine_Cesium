using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;

namespace PinpEngine;

// Offline fallback when the recorder's satellite basemap is missing.
// The same Natural Earth outline as the desktop locator, in geographic UVs.
internal static class OutlineMap
{
    internal static readonly float[] Region = [118, 17, 158, 51];
    private static readonly Lazy<RasterCache.Raster> Shared = new(() =>
    {
        var task = new Task<RasterCache.Raster>(Create);
        var thread = new Thread(() => task.RunSynchronously(TaskScheduler.Default)) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return task.GetAwaiter().GetResult();
    });

    internal static RasterCache.Raster Image => Shared.Value;

    private static RasterCache.Raster Create()
    {
        using var input = typeof(OutlineMap).Assembly.GetManifestResourceStream("PinpEngine.Outline")!;
        var outline = Geometry.Parse(XElement.Load(input).Elements().Single().Value);
        const int scale = 48;
        int width = (int)(Region[2] - Region[0]) * scale, height = (int)(Region[3] - Region[1]) * scale;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new MatrixTransform(scale / 9d, 0, 0, scale / 11d,
                (122.2 - Region[0]) * scale, (Region[3] - 46.2) * scale));
            dc.DrawGeometry(Brushes.White, null, outline);
            dc.Pop();
        }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var pixels = new byte[width * height * 4];
        bitmap.CopyPixels(pixels, width * 4, 0);
        // Cloud.hlsl uses alpha as land coverage, even with clouds disabled.
        for (int i = 0; i < pixels.Length; i += 4)
        {
            int land = pixels[i + 3];
            pixels[i] = (byte)(12 + land * 58 / 255);
            pixels[i + 1] = (byte)(40 + land * 73 / 255);
            pixels[i + 2] = (byte)(67 + land * 19 / 255);
        }
        return new(width, height, pixels);
    }
}
