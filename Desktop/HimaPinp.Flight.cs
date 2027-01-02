using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommonGeoRenderer.Native;
using PinpEngine;
using Win_AirMap.Models;

namespace Win_JapanMap;

internal sealed partial class HimaPinp
{
    private RenderedAircraft? flight;
    private ScreenOverlay? trail;

    private async Task LoadFlightMap(View view, CancellationToken token)
    {
        var pixels = await Task.Run(() =>
        {
            using var renderer = new HimaRenderer();
            return renderer.RenderMap(view.Lat, view.Lon, view.Depression, view.Distance,
                view.Width, view.Height, token, view.Root);
        }, token);
        token.ThrowIfCancellationRequested();
        if (flight == null) return;
        var name = string.IsNullOrWhiteSpace(flight.Flight) ? flight.Key : flight.Flight;
        var frame = new Frame(default, view, new(pixels, view.Width, view.Height, 0, 0, 1, 1),
            Label($"飛行軌跡   {name}", 14));
        trail = DrawTrail(view, flight);
        Status = $"飛行軌跡   {name}";
        Show(frame);
    }

    private static ScreenOverlay? DrawTrail(View view, RenderedAircraft plane)
    {
        if (plane.GeoTrackPoints.Count == 0) return null;
        var path = new StreamGeometry();
        using (var context = path.Open())
        {
            bool connected = false;
            void AppendPoint(double lat, double lon)
            {
                if (!double.IsFinite(lat) || !double.IsFinite(lon) ||
                    HimaRenderer.ProjectGround(view.Lat, view.Lon, view.Depression, view.Distance,
                        view.Width, view.Height, lat, lon) is not {} point)
                {
                    connected = false;
                    return;
                }
                var p = new Point(point.X, point.Y);
                if (connected) context.LineTo(p, true, true);
                else context.BeginFigure(p, false, false);
                connected = true;
            }
            foreach (var sample in plane.GeoTrackPoints) AppendPoint(sample.Lat, sample.Lon);
            AppendPoint(plane.Lat, plane.Lon);
        }
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen())
        {
            var pen = new Pen(Brushes.Red, Math.Clamp(view.Height / 100d, 2, 5))
                { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            drawing.DrawGeometry(null, pen, path);
        }
        var bitmap = new RenderTargetBitmap(view.Width, view.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var pixels = new byte[view.Width * view.Height * 4];
        bitmap.CopyPixels(pixels, view.Width * 4, 0);
        return new(pixels, view.Width, view.Height, 0, 0, 1, 1);
    }
}
