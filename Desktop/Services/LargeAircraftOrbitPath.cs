namespace Win_JapanMap.Services;

internal static class LargeAircraftOrbitPath
{
    private const double LegSeconds = 30;
    internal static double MaximumStart(double distance) => Math.Max(100_000, 4 * distance);
    internal static double Duration(double approachSeconds, double staySeconds, double orbitSeconds = 0) =>
        orbitSeconds > 0 ? approachSeconds + orbitSeconds :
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
        double elapsed, double track, double distance, double speed, double approachSeconds, double orbitSeconds = 120,
        AircraftZoom? zoom = null)
    {
        double t = approachSeconds > 0 ? Math.Clamp(elapsed / approachSeconds, 0, 1) : 1;
        double blend = t * t * (3 - 2 * t);
        double startDistance = zoom?.Start ?? MaximumStart(distance);
        // Interpolate logarithmically so a constant change in zoom gives a steady apparent scale.
        double range = Travel(startDistance, distance, t);
        double pitch = 75 - 70 * blend;
        // Fit both zoom cycles into the requested hold. Zero retains the original cadence.
        double orbitTime = Math.Max(0, elapsed - approachSeconds);
        if (orbitSeconds > 0) orbitTime *= 4 * LegSeconds / orbitSeconds;
        if (orbitTime > 0)
        {
            // Only the first inward leg starts from the configured side view.
            int cycle = (int)(orbitTime / (2 * LegSeconds));
            double phase = orbitTime % (2 * LegSeconds);
            range = phase < LegSeconds
                ? Travel(cycle == 0 ? distance : zoom?.Retreat(cycle - 1) ?? 4500, 800, phase / LegSeconds)
                : Travel(800, zoom?.Retreat(cycle) ?? 4500, (phase - LegSeconds) / LegSeconds);
        }
        double rotation = speed * orbitTime;
        return (range, pitch, (90 - track - rotation) * Math.PI / 180);
    }
}
