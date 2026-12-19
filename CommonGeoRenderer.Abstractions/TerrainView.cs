namespace CommonGeoRenderer;

public readonly record struct TerrainView(double Longitude, double Latitude, double Zoom)
{
    public const int Size = 768;
    public int Level => (int)Math.Round(Zoom);
    public GeoCamera Camera => new(Longitude, Latitude, Level);
    public double Resolution => 40075016.68558 * Math.Cos(Latitude * Math.PI / 180) / (256 * (1 << Level));
    public float Distance => (float)(Resolution * 600 * Math.Pow(2, Level - Zoom));

    public TerrainView Clamp()
    {
        if (!double.IsFinite(Longitude + Latitude + Zoom)) throw new ArgumentOutOfRangeException();
        return new(Math.Clamp(Longitude, 120, 155), Math.Clamp(Latitude, 19, 47), Math.Clamp(Zoom, 4, 14));
    }

    public (int Left, int Top) Origin()
    {
        var n = 256 << Level;
        return ((int)Math.Round((Longitude + 180) / 360 * n) - Size / 2,
            (int)Math.Round((1 - Math.Asinh(Math.Tan(Latitude * Math.PI / 180)) / Math.PI) * n / 2) - Size / 2);
    }

    public TerrainView Pan(int east, int south)
    {
        double n = 256 << Level;
        double mercator = Math.Asinh(Math.Tan(Latitude * Math.PI / 180)) - south * 2 * Math.PI / n;
        double lat = Math.Atan(Math.Sinh(mercator)) * 180 / Math.PI;
        return new TerrainView(Longitude + east * 360 / n, south == 0 ? Latitude : lat, Zoom).Clamp();
    }

    public static float Elevation(byte r, byte g, byte b)
    {
        int value = (r << 16) | (g << 8) | b;
        if (value == 0x800000) return 0;
        return (value >= 0x800000 ? value - 0x1000000 : value) / 100f;
    }
}
