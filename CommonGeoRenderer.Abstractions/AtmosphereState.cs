using System.Numerics;

namespace CommonGeoRenderer;

/// <summary>Optical and lighting parameters in the renderer's east, north, up coordinates.</summary>
public readonly record struct AtmosphereState(
    float SunElevationDegrees, float SunAzimuthDegrees, Vector3 SunDirection, Vector3 Sunlight,
    Vector3 AmbientLight, Vector3 RayleighScattering, float MieScattering, float MieAnisotropy,
    float CameraHeightMetres, float Density, float Twilight, Vector3 HazeColor, bool Enabled)
{
    public const float PlanetRadiusMetres = 6_371_000;
    public const float RayleighScaleHeightMetres = 8_000;
    public const float MieScaleHeightMetres = 1_200;

    public static AtmosphereState Resolve(DateTimeOffset instant, double latitude, double longitude,
        float cameraHeightMetres, Vector3 hazeColor, bool enabled)
    {
        var (elevation, horizontal) = FlightLighting.Sun(instant, latitude, longitude);
        return FromSun(elevation, horizontal, cameraHeightMetres, hazeColor, enabled);
    }

    public static AtmosphereState FromSun(double elevation, Vector2 horizontal, float cameraHeightMetres,
        Vector3 hazeColor, bool enabled)
    {
        const double radians = Math.PI / 180;
        var direction = Vector3.Normalize(new(horizontal, (float)Math.Sin(elevation * radians)));
        float azimuth = (MathF.Atan2(direction.X, direction.Y) * 180 / MathF.PI + 360) % 360;
        Vector3 rayleigh = new(5.8e-6f, 13.5e-6f, 33.1e-6f);
        const float mie = 3.2e-6f;
        float height = Math.Max(0, cameraHeightMetres);
        float density = MathF.Exp(-height / RayleighScaleHeightMetres);
        Vector3 sunlight = SunColor(direction.Z, rayleigh, mie);
        float twilight = FlightLighting.Smooth((elevation + 16) / 13) *
            (1 - FlightLighting.Smooth((elevation + 1) / 13));
        float day = FlightLighting.Smooth((elevation + 7) / 29);
        var ambient = Vector3.Lerp(new(.72f, .79f, .98f), new(.96f, .98f, 1), day);
        return new((float)elevation, azimuth, direction, sunlight, ambient, rayleigh, mie, .76f,
            height, density, twilight, Vector3.Max(hazeColor, Vector3.Zero), enabled);
    }

    private static Vector3 SunColor(float sine, Vector3 rayleigh, float mie)
    {
        // Beer-Lambert extinction along a spherical, exponentially thinning atmosphere.
        float mu = Math.Max(0, sine);
        float rayleighPath = OpticalPath(mu, RayleighScaleHeightMetres);
        float mieDepth = mie * OpticalPath(mu, MieScaleHeightMetres);
        Vector3 depth = rayleigh * rayleighPath + new Vector3(mieDepth);
        // Compress disc radiance into the SDR target while retaining spectral attenuation.
        var transmitted = new Vector3(MathF.Exp(-depth.X), MathF.Exp(-depth.Y), MathF.Exp(-depth.Z));
        var chroma = Vector3.SquareRoot(transmitted / Math.Max(1e-6f, transmitted.X));
        return Vector3.Lerp(chroma, new(1, .997f, .973f), FlightLighting.Smooth((sine - .11) / .40));
    }

    private static float OpticalPath(float mu, float scaleHeight)
        => 2 * scaleHeight / (MathF.Sqrt(mu * mu + 2 * scaleHeight / PlanetRadiusMetres) + mu);
}
