using System.Windows;
using Vector2 = System.Numerics.Vector2;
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
        double highest = 0;
        foreach (var point in info.Track)
        {
            Include(point.Lat, point.Lon);
            if (!point.IsGround && point.AltitudeFt is > 0 and < 100000)
                highest = Math.Max(highest, point.AltitudeFt.Value);
        }
        Airport(info.Origin);
        Airport(info.Destination);
        Airport(info.Alternate);

        static bool Inside(View view, System.Numerics.Vector2? point, int margin) =>
            point is {} p && p.X >= 15 + margin && p.X <= view.Width - 15 - margin &&
            p.Y >= 26 + margin && p.Y <= view.Height - 21 - margin;
        bool Fits(View view, int margin)
        {
            var camera = Projection(view);
            if (highest > 0 && view.Height >= 160 &&
                (!Inside(view, TrackPoint(camera,north,west,highest,false),margin) ||
                 !Inside(view, TrackPoint(camera,north,east,highest,false),margin))) return false;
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

    // Give the entire trail the same height scale as the aircraft, even on a wide map.
    private static Vector2? TrackPoint(HimaRenderer.GroundProjection camera, double lat, double lon,
        double? altitudeFt, bool ground)
    {
        if (ground || altitudeFt is not (> 0 and < 100000)) return camera.Project(lat,lon);
        double feet = altitudeFt.Value;
        float lift = (float)(Math.Min(18,feet*.036) + Math.Max(0,feet-500)*.0004);
        return camera.Project(lat,lon,feet*.0003048,lift);
    }

    // Both the line and the locator use the same camera, including while a new map loads.
    private static Vector2 FlightPoint(View view, HimaRenderer.GroundProjection camera,
        RenderedAircraft plane, Vector2 ground)
    {
        if (TrackPoint(camera,plane.Lat,plane.Lon,plane.AltitudeFt,plane.IsGround) is not {} air || air == ground)
            return ground;
        const float margin = 14;
        if (ground.Y <= margin || ground.X < margin || ground.X > view.Width - margin) return ground;
        if (air.Y < margin) air = Vector2.Lerp(ground,air,(ground.Y-margin)/(ground.Y-air.Y));
        air.X = Math.Clamp(air.X,margin,view.Width-margin);
        return air;
    }

    private readonly ScreenOverlay?[] aircraftIcons = new ScreenOverlay?[72];

    private ScreenOverlay AircraftIcon(RenderedAircraft plane, HimaRenderer.GroundProjection camera)
    {
        // Project a short horizontal course into the tilted map, independent of climb rate.
        double lat = plane.Lat, lon = plane.Lon;
        if (plane.TrackDeg is {} course && double.IsFinite(course))
        {
            var (east,north) = Math.SinCos(course * Math.PI / 180);
            lat += north * .05;
            lon += east * .05 / Math.Max(.01,Math.Cos(plane.Lat * Math.PI / 180));
        }
        else
        {
            var points = focus?.Track ?? plane.GeoTrackPoints;
            for (int i = points.Count-1; i >= 0; i--)
            {
                var p = points[i];
                if (Math.Abs(p.Lat-plane.Lat)+Math.Abs(p.Lon-plane.Lon) < .0001) continue;
                lat += plane.Lat-p.Lat;
                lon += plane.Lon-p.Lon;
                break;
            }
        }
        int index = 0;
        if (camera.Project(plane.Lat,plane.Lon) is {} a && camera.Project(lat,lon) is {} b && a != b)
            index = ((int)Math.Round(Math.Atan2(b.X-a.X,a.Y-b.Y)*36/Math.PI)+72)%72;
        if (aircraftIcons[index] is {} cached) return cached;

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new RotateTransform(index*5,14,14));
            var shape = Geometry.Parse("M14,2 Q15.6,2 15.6,6 L15.6,10 25,15 25,17 15.6,14.5 15,21 18,23 18,25 14,24 10,25 10,23 13,21 12.4,14.5 3,17 3,15 12.4,10 12.4,6 Q12.4,2 14,2 Z");
            dc.DrawGeometry(null,new Pen(Brushes.Black,3.5){ LineJoin=PenLineJoin.Round },shape);
            dc.DrawGeometry(Brushes.Crimson,new Pen(Brushes.White,1.5){ LineJoin=PenLineJoin.Round },shape);
            dc.Pop();
        }
        return aircraftIcons[index] = Rasterize(visual,new RenderTargetBitmap(28,28,96,96,PixelFormats.Pbgra32));
    }

    // The dispatcher can reuse its scratch surface. Submitted overlay pixels stay immutable.
    private RenderTargetBitmap? trailSurface;
    internal ScreenOverlay? DrawTrail(View view, RenderedAircraft plane, SpecialFlightInfo? special)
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
            void AppendPoint(Vector2? projected, bool endpoint = false)
            {
                if (projected is not {} point)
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
                AppendPoint(TrackPoint(camera,sample.Lat,sample.Lon,sample.AltitudeFt,sample.IsGround));
                previousTime = sample.Time;
            }
            AppendPoint(air, endpoint: true);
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
        if (trailSurface?.PixelWidth != view.Width || trailSurface.PixelHeight != view.Height)
            trailSurface = new RenderTargetBitmap(view.Width,view.Height,96,96,PixelFormats.Pbgra32);
        else trailSurface.Clear();
        return Rasterize(visual,trailSurface);
    }

    private static ScreenOverlay Rasterize(DrawingVisual visual, RenderTargetBitmap bitmap)
    {
        int width = bitmap.PixelWidth, height = bitmap.PixelHeight;
        bitmap.Render(visual);
        var pixels = new byte[width*height*4];
        bitmap.CopyPixels(pixels,width*4,0);
        return new(pixels,width,height,0,0,1,1);
    }
}
