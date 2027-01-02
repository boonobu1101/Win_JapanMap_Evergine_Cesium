using System.Windows;
using System.Windows.Media;
using Win_AirMap.Models;

namespace Win_JapanMap.Services;

// The locator and the aircraft picker use the same Japanese mainland and island outlines.
internal static class JapanOutline
{
    private const double XScale = 9, YScale = 11, KmPerDegree = 111.195;
    internal static Point Project(double latitude, double longitude) =>
        new((longitude - 122.2) * XScale, (46.2 - latitude) * YScale);

    private static readonly Lazy<Geometry> Outline = new(() =>
    {
        var resources = new ResourceDictionary
        {
            Source = new Uri("/Win_JapanMap_Evergine_Cesium;component/Data/japan-outline.xaml", UriKind.Relative)
        };
        var shape = (Geometry)resources["JapanOutline"];
        shape.Freeze();
        return shape;
    });
    internal static Geometry Shape => Outline.Value;

    private readonly record struct Ring(Rect Bounds, Point[] Vertices);
    private static readonly Lazy<Ring[]> Rings = new(() =>
        Shape.GetFlattenedPathGeometry().Figures.Select(figure =>
        {
            var points = new List<Point> { figure.StartPoint };
            foreach (var segment in figure.Segments)
            {
                if (segment is PolyLineSegment poly) points.AddRange(poly.Points);
                else if (segment is LineSegment line) points.Add(line.Point);
            }
            var bounds = Rect.Empty;
            foreach (var point in points) bounds.Union(point);
            return new Ring(bounds, points.ToArray());
        }).ToArray());

    // Null means the picker is unrestricted. This is deliberately separate
    // from route visibility, manual targeting and continued tracking.
    internal static bool Allows(RenderedAircraft aircraft, double? offshoreKm) =>
        !offshoreKm.HasValue || IsNearLand(aircraft.Lat, aircraft.Lon, offshoreKm.Value);

    internal static bool IsNearLand(double latitude, double longitude, double offshoreKm)
    {
        if (latitude is not (>= 19 and <= 47) || longitude is not (>= 120 and <= 155)) return false;
        Point p = Project(latitude, longitude);
        // Measure coastline distances in a local tangent plane, accounting for
        // the different map scales and longitude spacing at the aircraft latitude.
        double xKm = KmPerDegree * Math.Cos(latitude * Math.PI / 180) / XScale;
        const double yKm = KmPerDegree / YScale;
        double marginX = offshoreKm / xKm, marginY = offshoreKm / yKm;
        foreach (var ring in Rings.Value)
        {
            var bounds = ring.Bounds;
            if (p.X < bounds.Left - marginX || p.X > bounds.Right + marginX ||
                p.Y < bounds.Top - marginY || p.Y > bounds.Bottom + marginY) continue;

            bool inside = false;
            Point a = ring.Vertices[^1];
            foreach (Point b in ring.Vertices)
            {
                if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < a.X + (b.X-a.X) * (p.Y-a.Y) / (b.Y-a.Y))
                    inside = !inside;

                if (p.Y >= Math.Min(a.Y,b.Y)-marginY && p.Y <= Math.Max(a.Y,b.Y)+marginY &&
                    p.X >= Math.Min(a.X,b.X)-marginX && p.X <= Math.Max(a.X,b.X)+marginX)
                {
                    double dx = (b.X-a.X)*xKm, dy = (b.Y-a.Y)*yKm;
                    double px = (p.X-a.X)*xKm, py = (p.Y-a.Y)*yKm;
                    double lengthSquared = dx*dx + dy*dy;
                    double t = lengthSquared == 0 ? 0 : Math.Clamp((px*dx + py*dy)/lengthSquared, 0, 1);
                    double x = px - t*dx, y = py - t*dy;
                    if (x*x + y*y <= offshoreKm*offshoreKm) return true;
                }
                a = b;
            }
            if (inside) return true;
        }
        return false;
    }
}
