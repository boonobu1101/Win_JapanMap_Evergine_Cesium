namespace CommonGeoRenderer;

public readonly record struct GeoCamera(double Longitude, double Latitude, int Zoom)
{
    public (int X, int Y) Tile()
    {
        if (!double.IsFinite(Longitude) || Math.Abs(Longitude) > 180 ||
            !double.IsFinite(Latitude) || Math.Abs(Latitude) > 85.05112878 || Zoom is < 0 or > 18)
            throw new ArgumentOutOfRangeException(nameof(GeoCamera));
        var n = 1 << Zoom;
        var y = Math.Asinh(Math.Tan(Latitude * Math.PI / 180));
        return (Math.Clamp((int)((Longitude + 180) / 360 * n), 0, n - 1),
                Math.Clamp((int)((1 - y / Math.PI) * n / 2), 0, n - 1));
    }
}

public interface IGeoMapRenderer : IDisposable
{
    void Initialize(nint hwnd, uint size);
    void Present(byte[] rgba);
    void UpdateAircraft(AircraftPose[] snapshot);
    void TransitionAircraft(AircraftPose[] snapshot, double seconds, double interval);
}
