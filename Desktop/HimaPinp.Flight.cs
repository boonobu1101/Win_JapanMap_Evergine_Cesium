using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommonGeoRenderer.Native;
using PinpEngine;
using Win_AirMap.Models;
using Win_JapanMap.Services;

namespace Win_JapanMap;

internal sealed partial class HimaPinp
{
    private RenderedAircraft? flight;
    private ScreenOverlay? trail;
    private SpecialFlightInfo? focus;

    // Leave room for the stamp, credit and locator at both ends of the route.
    // Use the renderer's projection because the tilted map foreshortens the far side.
    internal static View FitFlightMap(View aircraft, SpecialFlightInfo info, View? previous = null)
    {
        double south = aircraft.Lat, north = south, west = aircraft.Lon, east = west;
        void Include(double lat, double lon)
        {
            if (!double.IsFinite(lat) || !double.IsFinite(lon)) return;
            south = Math.Min(south, lat);
            north = Math.Max(north, lat);
            west = Math.Min(west, lon);
            east = Math.Max(east, lon);
        }
        void Airport(TourAirport? airport)
        {
            if (airport != null) Include(airport.Latitude, airport.Longitude);
        }
        foreach (var point in info.Track) Include(point.Lat, point.Lon);
        Airport(info.Origin);
        Airport(info.Destination);
        Airport(info.Alternate);

        static bool Inside(View view, double lat, double lon, int margin)
        {
            return HimaRenderer.ProjectGround(view.Lat, view.Lon, view.Depression, view.Distance,
                view.Width, view.Height, lat, lon) is {} p &&
                p.X >= 10 + margin && p.X <= view.Width - 10 - margin &&
                p.Y >= 26 + margin && p.Y <= view.Height - 21 - margin;
        }
        bool Fits(View view, int margin) =>
            Inside(view, south, west, margin) && Inside(view, south, east, margin) &&
            Inside(view, north, west, margin) && Inside(view, north, east, margin);

        var route = aircraft with { Lat = (south + north) / 2, Lon = (west + east) / 2, Distance = 100 };
        while (route.Distance < 4000 && !Fits(route, 8))
            route = route with { Distance = Math.Min(4000, route.Distance * 1.2) };
        // Reuse the background between fixes until the route reaches the inner
        // margin, or an old section of history expires and we can zoom in.
        if (previous is {} old && old.Distance <= route.Distance * 1.4 && Fits(old, 0)) return old;
        if (Inside(route, aircraft.Lat, aircraft.Lon, 0)) return route;
        // Very narrow insets may not fit the whole route even at maximum distance.
        if (previous is { Distance: 4000 } wide && Inside(wide, aircraft.Lat, aircraft.Lon, 0)) return wide;
        return aircraft with { Distance = 4000 };
    }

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
        trail = DrawTrail(view, flight, focus);
        Status = $"飛行軌跡   {name}";
        Show(frame);
    }

    private static ScreenOverlay? DrawTrail(View view, RenderedAircraft plane, SpecialFlightInfo? special)
    {
        var track = special?.Track ?? plane.GeoTrackPoints;
        if (track.Count == 0 && special == null) return null;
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
            DateTime? previousTime = null;
            foreach (var sample in track)
            {
                if (special != null && sample.Time - previousTime > TimeSpan.FromMinutes(1)) connected = false;
                AppendPoint(sample.Lat, sample.Lon);
                previousTime = sample.Time;
            }
            AppendPoint(plane.Lat, plane.Lon);
        }
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen())
        {
            var pen = new Pen(Brushes.Red, Math.Clamp(view.Height / 100d, 2, 5))
                { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            drawing.DrawGeometry(null, pen, path);
            if (special != null)
            {
                var outline = new Pen(Brushes.Black, 1);
                void Mark(TourAirport? airport, Brush color, double radius)
                {
                    if (airport != null && HimaRenderer.ProjectGround(view.Lat, view.Lon, view.Depression,
                        view.Distance, view.Width, view.Height, airport.Latitude, airport.Longitude) is {} p)
                        drawing.DrawEllipse(color, outline, new Point(p.X, p.Y), radius, radius);
                }
                // A return to origin shows both colours as concentric circles.
                Mark(special.Origin, Brushes.DodgerBlue, 6);
                Mark(special.Destination, Brushes.White, 5);
                Mark(special.Alternate, Brushes.Yellow, 4);
            }
        }
        var bitmap = new RenderTargetBitmap(view.Width, view.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var pixels = new byte[view.Width * view.Height * 4];
        bitmap.CopyPixels(pixels, view.Width * 4, 0);
        return new(pixels, view.Width, view.Height, 0, 0, 1, 1);
    }
}
