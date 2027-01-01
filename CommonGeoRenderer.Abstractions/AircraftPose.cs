using System.Numerics;

namespace CommonGeoRenderer;

// All instances in one scene share the same BGRA atlas. The offset is in texels.
public sealed record AircraftPaintAtlas(byte[] Pixels, int Width, int Height)
{
    // A file-backed atlas has no resident pixel array. Keep in-memory sources
    // available to callers that supply their own pixels.
    public string? BgraPath { get; private init; }
    public static AircraftPaintAtlas FromBgraFile(string path, int width, int height) =>
        new([], width, height) { BgraPath = path };
}
public sealed record AircraftLivery(AircraftPaintAtlas Atlas, Vector2 Offset);

// Triangle-list range of the blades only. Hub XY and radius use the same
// local units as Triangles. The spinner, intake and nacelle remain stationary.
public readonly record struct AircraftPropeller(int Start, int End, Vector2 Hub, float Radius, int BladeCount);

// Model axes: X right, Y up, Z nose. W indexes the seven profile colours or 7 for fan metal.
public sealed record AircraftGeometry(Vector4[] Triangles, float Length, float Bottom)
{
    // Length is in mesh units. Keep the original display scale for uncalibrated types.
    public const float DefaultLengthMetres = 58f;
    public float LengthMetres { get; init; } = DefaultLengthMetres;
    // Height of the cabin axis above the mesh origin, as a fraction of length.
    // Used only to centre close tracking shots of calibrated aircraft.
    public float CabinAxisRatio { get; init; }
    // Exhaust centres in the same model coordinates as Triangles, before instance scaling.
    public Vector3[] Exhausts { get; init; } = [];
    public AircraftPropeller[] Propellers { get; init; } = [];
    // Optional per-vertex coordinates relative to the aircraft's livery tile.
    // Zero denotes an untextured surface (windows, lights, engines, etc.).
    public Vector2[]? PaintTexels { get; init; }
    // Starboard navigation light in model axes, as a fraction of fuselage length.
    public Vector3? WingLampRatio { get; init; }
    // Starboard leading edge and nose-gear lens in the same coordinate system.
    public Vector3? LandingLampRatio { get; init; }
    public Vector3? TaxiLampRatio { get; init; }
    // Airport vehicles have a single amber roof beacon in place of wing lights.
    public Vector3? RoofBeaconRatio { get; init; }
    // Triangle-list offsets for cabin glazing only. The cockpit and intakes stay dark.
    public (int Start, int End, int Stride) CabinWindows { get; init; }
}

public enum AircraftForwardLight { Off, Taxi, Landing }

public readonly record struct AircraftPose(string Key, double Longitude, double Latitude,
    double HeightMetres, double TrackDegrees, bool Ground, AircraftGeometry Model, Vector4[] Palette)
{
    // A missing fix fades the entire aircraft, independently of cloud and label styling.
    public float PositionOpacity { get; init; } = 1;
    public AircraftLivery? Livery { get; init; }
    public double? GroundOffset {get;init;}
    public double? RunwayMetres {get;init;}
    public AircraftDecoration? Decoration { get; init; }
    public AircraftForwardLight ForwardLight { get; init; }
    // ADS-B does not report engine RPM. Ground speed distinguishes taxi from parking.
    public bool Taxiing { get; init; }
    public Vector2 Forward
    {
        get
        {
            var (s,c) = Math.SinCos(TrackDegrees * Math.PI / 180);
            return new((float)s, (float)c);
        }
    }
}
