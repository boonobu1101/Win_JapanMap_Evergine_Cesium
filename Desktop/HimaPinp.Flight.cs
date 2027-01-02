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

    private static HimaRenderer.GroundProjection Projection(View view) =>
        new(view.Lat, view.Lon, view.Depression, view.Distance, view.Width, view.Height);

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

        static bool Inside(View view, System.Numerics.Vector2? point, int margin) =>
            point is {} p && p.X >= 10 + margin && p.X <= view.Width - 10 - margin &&
            p.Y >= 26 + margin && p.Y <= view.Height - 21 - margin;
        bool Fits(View view, int margin)
        {
            var camera = Projection(view);
            return Inside(view, camera.Project(south, west), margin) && Inside(view, camera.Project(south, east), margin) &&
                   Inside(view, camera.Project(north, west), margin) && Inside(view, camera.Project(north, east), margin);
        }

        var route = aircraft with { Lat = (south + north) / 2, Lon = (west + east) / 2, Distance = 100 };
        while (route.Distance < 4000 && !Fits(route, 8))
            route = route with { Distance = Math.Min(4000, route.Distance * 1.2) };
        // Reuse the background between fixes until the route reaches the inner
        // margin, or an old section of history expires and we can zoom in.
        if (previous is {} old && old.Distance <= route.Distance * 1.4 && Fits(old, 0)) return old;
        if (Inside(route, Projection(route).Project(aircraft.Lat, aircraft.Lon), 0)) return route;
        // Very narrow insets may not fit the whole route even at maximum distance.
        if (previous is { Distance: 4000 } wide && Inside(wide, Projection(wide).Project(aircraft.Lat, aircraft.Lon), 0)) return wide;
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

    // Both the line and the locator use the same camera, including while a new map loads.
    private static System.Numerics.Vector2 FlightPoint(View view, HimaRenderer.GroundProjection camera,
        RenderedAircraft plane, System.Numerics.Vector2 ground)
    {
        if (plane.IsGround || plane.AltitudeFt is not > 0 ||
            camera.Project(plane.Lat, plane.Lon, plane.AltitudeFt.Value * .0003048) is not {} air)
            return ground;

        // Keep the stem visible beyond the 11 px locator on regional and overhead maps.
        if (ground.Y - air.Y < 18) air = ground - new System.Numerics.Vector2(0,18);
        const float margin = 9;
        if (ground.Y <= margin || ground.X < margin || ground.X > view.Width - margin) return ground;
        if (air.Y < margin) air = System.Numerics.Vector2.Lerp(ground,air,(ground.Y-margin)/(ground.Y-air.Y));
        air.X = Math.Clamp(air.X,margin,view.Width-margin);
        return air;
    }

    private static ScreenOverlay? DrawTrail(View view, RenderedAircraft plane, SpecialFlightInfo? special)
    {
        var track = special?.Track ?? plane.GeoTrackPoints;
        var camera = Projection(view);
        var ground = camera.Project(plane.Lat,plane.Lon);
        var air = ground is {} foot ? FlightPoint(view,camera,plane,foot) : ground;
        if (track.Count == 0 && special == null && air == ground) return null;
        var path = new StreamGeometry();
        using (var context = path.Open())
        {
            bool connected = false;
            Point last = default;
            void AppendPoint(double lat, double lon, bool endpoint = false)
            {
                if (!double.IsFinite(lat) || !double.IsFinite(lon) ||
                    camera.Project(lat, lon) is not {} point)
                {
                    connected = false;
                    return;
                }
                var p = new Point(point.X, point.Y);
                // Decimate in pixels so zoomed-in turns keep their shape.
                if (connected && !endpoint && (p-last).LengthSquared < .5) return;
                last = p;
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
            AppendPoint(plane.Lat, plane.Lon, endpoint: true);
        }
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen())
        {
            var pen = new Pen(Brushes.Red, Math.Clamp(view.Height / 100d, 2, 5))
                { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            drawing.DrawGeometry(null, pen, path);
            if (ground is {} g && air is {} a && a != g)
            {
                var start = new Point(a.X,a.Y);
                var end = new Point(g.X,g.Y);
                drawing.DrawLine(new Pen(Brushes.Black,4),start,end);
                drawing.DrawLine(new Pen(Brushes.White,2),start,end);
            }
            if (special != null)
            {
                var outline = new Pen(Brushes.Black, 1);
                void Mark(TourAirport? airport, Brush color, double radius)
                {
                    if (airport != null && camera.Project(airport.Latitude, airport.Longitude) is {} p)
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
