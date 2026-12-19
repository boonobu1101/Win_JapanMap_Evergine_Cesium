using System.Numerics;

namespace CommonGeoRenderer;

// Model axes: X right, Y up, Z nose. W indexes the seven profile colours.
public sealed record AircraftGeometry(Vector4[] Triangles, float Length, float Bottom);

public readonly record struct AircraftPose(string Key, double Longitude, double Latitude,
    double HeightMetres, double TrackDegrees, bool Ground, AircraftGeometry Model, Vector4[] Palette)
{
    public double? RunwayMetres {get;init;}
    public AircraftDecoration? Decoration { get; init; }
    public Vector2 Forward
    {
        get
        {
            var (s,c) = Math.SinCos(TrackDegrees * Math.PI / 180);
            return new((float)s, (float)c);
        }
    }
}
