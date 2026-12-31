using CommonGeoRenderer;

namespace Win_JapanMap.Services;

// Wide uses horizontal distance and a framing offset to leave room above the airport.
internal readonly record struct AirportApproachPath(TerrainView Destination, float Yaw, float Tilt, float LookUp)
{
    internal const double Seconds = 60;

    internal static AirportApproachPath For(AirportTourShot shot)
    {
        float pitch = Math.Clamp((float)(Math.Abs(shot.PitchDeg)*Math.PI/180), .10f, 1.5f);
        float lookUp = (float)Math.Atan(Math.Tan(Math.PI/6)*9/16/3);
        float tilt = Math.Min(1.55f, pitch + lookUp);
        var center = new TerrainView(shot.Airport.Longitude, shot.Airport.Latitude, 9);
        double horizontal = shot.CameraDistanceMeters ?? shot.CameraHeightMeters/Math.Tan(pitch);
        double range = Math.Max(1, horizontal/Math.Cos(tilt));
        var destination = (center with { Zoom=9+Math.Log2(center.Distance/range) }).Clamp();
        return new(destination, -(float)(shot.HeadingDeg*Math.PI/180), tilt, lookUp);
    }

    internal (TerrainView View, float Tilt, float LookUp) Sample(double elapsed)
    {
        if (elapsed >= Seconds) return (Destination, Tilt, LookUp);
        double t = Math.Clamp(elapsed/Seconds, 0, 1);
        double blend = t*t*(3-2*t);
        // Zoom is logarithmic. Interpolating it keeps close-up arrivals gradual.
        double distance = Math.Max(100_000, Destination.Distance*2);
        double start = Math.Max(4, Destination.Zoom-Math.Log2(distance/Destination.Distance));
        var view = Destination with { Zoom=double.Lerp(start, Destination.Zoom, blend) };
        return (view, float.Lerp(75*MathF.PI/180, Tilt, (float)blend), LookUp*(float)blend);
    }
}
