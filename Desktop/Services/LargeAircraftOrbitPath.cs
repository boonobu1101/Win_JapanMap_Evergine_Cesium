namespace Win_JapanMap.Services;

internal static class LargeAircraftOrbitPath
{
    // Range is the slant distance to the tracked aircraft, not altitude above sea level.
    // The camera uses radians for yaw, while track, pitch and orbit rate use degrees.
    internal static (double Distance, double Pitch, double Yaw) Sample(
        double elapsed, double track, double distance, double speed, double approachSeconds)
    {
        double t = approachSeconds > 0 ? Math.Clamp(elapsed / approachSeconds, 0, 1) : 1;
        double blend = t * t * (3 - 2 * t);
        double startDistance = Math.Max(100_000, 4 * distance);
        // Interpolate logarithmically so a constant change in zoom gives a steady apparent scale.
        double range = distance * Math.Pow(startDistance / distance, 1 - blend);
        double pitch = 75 - 70 * blend;

        // At the aircraft's right wing the eye offset is (cos(track), -sin(track)).
        // Start circling only after reaching the side; integrate a smooth speed ramp.
        const double rampSeconds = 2;
        double orbitSeconds = Math.Max(0, elapsed - approachSeconds);
        double u = Math.Min(1, orbitSeconds / rampSeconds);
        double rotation = speed * (orbitSeconds >= rampSeconds
            ? orbitSeconds - rampSeconds / 2
            : rampSeconds * u * u * u * (1 - .5 * u));
        return (range, pitch, (90 - track - rotation) * Math.PI / 180);
    }
}
