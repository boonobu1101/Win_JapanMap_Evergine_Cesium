namespace Win_JapanMap.Services;

// A single draw per large-aircraft visit, reused by preload, camera placement and tracking.
internal readonly record struct LargeAircraftFollowPath(int Direction, double Pitch, double Distance, SolarFollow? Sun = null)
{
    internal const double ApproachSeconds = 60;
    internal const double DurationSeconds = ApproachSeconds + 30;

    internal static LargeAircraftFollowPath? Choose(Random random, SolarFollow? sun = null)
    {
        if (sun.HasValue && random.Next(10) < 6)
            return new(0, 0, 500 + random.NextDouble()*200, sun);
        return random.Next(2) == 0 ? null : new(random.Next(9),random.NextDouble()*17,500+random.NextDouble()*200);
    }

    internal (double Distance, double Pitch, double Yaw) Sample(double elapsed, double track)
    {
        double t = Math.Clamp(elapsed / ApproachSeconds, 0, 1);
        double pitch = double.Lerp(75, Pitch, t*t*(3-2*t));
        double range = LargeAircraftOrbitPath.Travel(100_000, Distance, t);
        // The renderer measures yaw from south towards east. Direction zero is ahead of the nose.
        return (range, pitch, (180 - track - Direction*40) * Math.PI / 180);
    }
}
