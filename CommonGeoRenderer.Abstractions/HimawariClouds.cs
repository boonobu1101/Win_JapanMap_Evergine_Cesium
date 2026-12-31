namespace CommonGeoRenderer;

/// <summary>
/// A geographic rectangle in degrees, sampled at pixel centres, north-west first.
/// RGBA8 encodes cloud top (0–20 km), thickness (0–12 km), brightness and density.
/// For a weather-only request Rgba is empty and cloud opacity must be zero.
/// Optional co-registered Weather RGBA8 stores rain and snow intensity followed by
/// eastward and northward wind components (128 is calm, 4 units per m/s).
/// The producer must not mutate the array after publication.
/// </summary>
public sealed record HimawariClouds(double West, double South, double East, double North,
    int Width, int Height, byte[] Rgba, DateTimeOffset ObservedAt, byte[]? Weather = null)
{
    // Same observation, lower resolution. The primary patch remains authoritative
    // for nearby clouds, weather, wind and the point readout.
    public HimawariClouds? Distant { get; init; }
}
