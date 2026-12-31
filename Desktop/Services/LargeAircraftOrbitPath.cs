namespace Win_JapanMap.Services;

internal static class LargeAircraftOrbitPath
{
    private const double LegSeconds = 30;
    internal static double Duration(double approachSeconds, double staySeconds) =>
        Math.Max(staySeconds, approachSeconds + 4 * LegSeconds);

    // Smooth in log distance to keep the apparent zoom gradual near the aircraft.
    internal static double Travel(double from, double to, double fraction)
    {
        if (fraction <= 0) return from;
        if (fraction >= 1) return to;
        double blend = fraction * fraction * (3 - 2 * fraction);
        return from * Math.Pow(to / from, blend);
    }

    internal static (double Distance, double Pitch, double Yaw) Sample(
        double elapsed, double track, double distance, double speed, double approachSeconds)
    {
        double t = approachSeconds > 0 ? Math.Clamp(elapsed / approachSeconds, 0, 1) : 1;
        double blend = t * t * (3 - 2 * t);
        double startDistance = Math.Max(100_000, 4 * distance);
        // Interpolate logarithmically so a constant change in zoom gives a steady apparent scale.
        double range = Travel(startDistance, distance, t);
        double pitch = 75 - 70 * blend;
        double orbitSeconds = Math.Max(0, elapsed - approachSeconds);
        if (orbitSeconds > 0)
        {
            // Only the first inward leg starts from the configured side view.
            double phase = orbitSeconds % (2 * LegSeconds);
            range = phase < LegSeconds
                ? Travel(orbitSeconds < LegSeconds ? distance : 6000, 500, phase / LegSeconds)
                : Travel(500, 6000, (phase - LegSeconds) / LegSeconds);
        }
        double rotation = speed * orbitSeconds;
        return (range, pitch, (90 - track - rotation) * Math.PI / 180);
    }
}
