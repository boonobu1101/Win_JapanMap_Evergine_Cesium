using System.Numerics;

namespace CommonGeoRenderer;

public readonly record struct TrailPoint(double Longitude, double Latitude, double Metres, bool Ground, Vector4 Colour);
public interface ITrail
{
    // Nonzero versions identify immutable coordinates and ground flags across
    // frames. They must be unique within the implementing type. Colour may vary.
    long PositionVersion => 0;
    int Count { get; }
    TrailPoint this[int index] { get; }
}
public sealed record AircraftDecoration(string Label, Vector4 Colour, ITrail? History, ITrail? Pattern,
    Vector4 LightLayout, uint Phase, float Opacity, bool LabelOnly, int PrimaryRows = 1);
public readonly record struct GlyphBitmap(byte[] Alpha, float Advance);
// Independent horizontal and vertical fades in local east/north/up metres.
public readonly record struct HazeDistances(float HorizontalStart, float HorizontalEnd, float VerticalStart, float VerticalEnd)
{
    public float Transmission(Vector3 delta)
    {
        float horizontal = new Vector2(delta.X, delta.Y).Length();
        float h = FlightLighting.Smooth((horizontal - HorizontalStart) / (HorizontalEnd - HorizontalStart));
        float v = FlightLighting.Smooth((MathF.Abs(delta.Z) - VerticalStart) / (VerticalEnd - VerticalStart));
        return 1 - MathF.Max(h, v);
    }
}

public sealed record FlightStyle
{
    public bool AircraftHeadlights {get;init;}
    public bool AircraftCabinLights {get;init;}
    public bool AircraftGear {get;init;}
    public bool AirlineLivery {get;init;}
    public bool Atmosphere {get;init;}
    public const int MaximumStarCount = 8000;
    public const int DefaultStarCount = 3500;
    public bool StarrySky {get;init;}
    public int StarCount {get;init;} = DefaultStarCount;
    public bool TaxiwayLights {get;init;}
    public bool BuildingCulling {get;init;}
    public bool CacheBackground {get;init;}
    public bool AdaptivePreload {get;init;}
    public float TaxiwaySpread {get;init;}=1.25f;
    public float TaxiwayDimming {get;init;}
    // Zero keeps native sampling. 100 enables filtering at native resolution.
    public int MapQualityPercent {get;init;}
    public float AircraftSize {get;init;}=1;
    public float GroundSize {get;init;}=1;
    public float FarPixels {get;init;}=19;
    public bool BatchGroundLights {get;init;}=true;
    public Vector2 TerrainHaze {get;init;} = new(300000,465000);
    public HazeDistances Haze {get;init;} = new(23000,167000,210000,1500000);
    public bool BuildingWindows {get;init;}=true;
    public bool GroundShadows {get;init;}=true;
    public bool HighPrecisionModels {get;init;}=true;
    public bool AltitudeLines {get;init;}
    public float AltitudeScale {get;init;}=1;
    public float TerrainScale {get;init;}=1;
    public bool Imagery {get;init;}=true;
    public float Temperature {get;init;}
    public float Tint {get;init;}
    public bool Labels { get; init; }
    public bool StableLabels { get; init; } = true;
    public bool Trails { get; init; }
    public bool Lights { get; init; }
    public bool Models { get; init; } = true;
    public bool Ground { get; init; } = true;
    public bool Readable { get; init; } = true;
    public float Font { get; init; } = 13;
    public float GeographicFont { get; init; } = 13;
    public int GeographicLabelLimit { get; init; } = 100;
    public float TrailWidth { get; init; } = 1;
    public float TrailBrightness { get; init; } = 1;
    public float Departure { get; init; } = .65f;
    public float Landing { get; init; } = .65f;
    public float Taxi { get; init; } = .65f;
    public bool Amd { get; init; }
    public bool Night { get; init; }
    public bool ForceNight { get; init; }
    public bool Auto { get; init; }
    public Vector3 Sky { get; init; } = new(.45f,.65f,.85f);
    public float Brightness { get; init; } = 1;
    public float DaySky { get; init; } = 1;
    public float NightSky { get; init; } = .12f;
    public float Gain { get; init; } = 1;
    public float MinGain { get; init; } = .55f;
    public float Contrast { get; init; } = 1;
    public float Saturation { get; init; } = 1;
    public float Gamma { get; init; } = 1;
    public float Darkness { get; init; } = .5f;
    public float City { get; init; } = 1.5f;
    public float Airport { get; init; } = 1;
    public float CitySpread { get; init; } = 1.6f;
    public float AirportSpread { get; init; } = 1.25f;
    public float Dimming { get; init; }
}

public static class FlightLighting
{
    public static uint Phase(string key)
    {
        uint hash = 2166136261;
        foreach (char c in key) hash = unchecked((hash ^ c) * 16777619);
        return hash % 16;
    }

    public static int Flashes(double seconds)
    {
        var ms = (long)Math.Round(seconds * 1000);
        int mask = 0;
        for (int i = 0; i < 4; i++)
        {
            long strobe = (ms + i*250) % 1000;
            if (strobe < 70 || strobe >= 140 && strobe < 210) mask |= 1 << i;
            if ((ms + i*300) % 1200 < 190) mask |= 16 << i;
        }
        return mask;
    }

    public static double Elevation(DateTimeOffset instant, double lat, double lon)
        =>Sun(instant,lat,lon).Elevation;

    public static (double Elevation,Vector2 Direction) Sun(DateTimeOffset instant,double lat,double lon)
    {
        var utc = instant.UtcDateTime;
        double hours = utc.TimeOfDay.TotalHours;
        double g = Math.Tau / 365 * (utc.DayOfYear - 1 + (hours - 12) / 24);
        double eq = 229.18 * (.000075 + .001868*Math.Cos(g) - .032077*Math.Sin(g)
            - .014615*Math.Cos(2*g) - .040849*Math.Sin(2*g));
        double dec = .006918 - .399912*Math.Cos(g) + .070257*Math.Sin(g)
            - .006758*Math.Cos(2*g) + .000907*Math.Sin(2*g)
            - .002697*Math.Cos(3*g) + .00148*Math.Sin(3*g);
        double angle = (hours*15 + eq/4 + lon - 180) * Math.PI / 180;
        double p = lat * Math.PI / 180;
        var direction=new Vector2((float)(-Math.Cos(dec)*Math.Sin(angle)),
            (float)(Math.Cos(p)*Math.Sin(dec)-Math.Sin(p)*Math.Cos(dec)*Math.Cos(angle)));
        return (Math.Asin(Math.Clamp(Math.Sin(p)*Math.Sin(dec)+Math.Cos(p)*Math.Cos(dec)*Math.Cos(angle),-1,1))*180/Math.PI,direction);
    }

    public static float Smooth(double value)
    {
        float t = (float)Math.Clamp(value, 0, 1);
        return t*t*(3-2*t);
    }
}
