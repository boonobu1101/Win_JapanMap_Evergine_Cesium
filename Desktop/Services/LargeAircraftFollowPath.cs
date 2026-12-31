namespace Win_JapanMap.Services;

// A single draw per large-aircraft visit, reused by preload, camera placement and tracking.
internal readonly record struct LargeAircraftFollowPath(int Direction, double Pitch, double Distance, SolarFollow? Sun = null, LargeAircraftShot? Shot = null)
{
    internal const double ApproachSeconds = 60;
    internal const double DurationSeconds = ApproachSeconds + 30;

    internal double TotalSeconds => Shot?.TotalSeconds ?? DurationSeconds;

    internal static LargeAircraftFollowPath? Choose(Random random, SolarFollow? sun = null,
        int cinematicPercent = 0, double speedKt = 0, double sideDistance = 12000)
    {
        if (sun.HasValue && random.Next(10) < 6)
            return Solar(random,sun.Value);
        if (cinematicPercent > 0 && random.Next(100) < cinematicPercent)
            return Cinematic(random,speedKt,sideDistance);
        return random.Next(2) == 0 ? null : Fixed(random);
    }

    internal static LargeAircraftFollowPath Solar(Random random, SolarFollow sun) =>
        new(0,0,500+random.NextDouble()*200,sun);

    internal static LargeAircraftFollowPath Fixed(Random random) =>
        new(random.Next(9),random.NextDouble()*17,500+random.NextDouble()*200);

    internal static LargeAircraftFollowPath Cinematic(Random random, double speedKt, double sideDistance,
        AircraftShotKind? requested = null)
    {
        var shot = LargeAircraftShot.Choose(random, speedKt, sideDistance, requested);
        return new(0, shot.StartPitch, shot.StartDistance, Shot: shot);
    }

    internal (double Distance, double Pitch, double Yaw) Sample(double elapsed, double track)
    {
        if (Shot is {} shot) return shot.Sample(elapsed, track);
        double t = Math.Clamp(elapsed / ApproachSeconds, 0, 1);
        double pitch = double.Lerp(75, Pitch, t*t*(3-2*t));
        double range = LargeAircraftOrbitPath.Travel(100_000, Distance, t);
        // The renderer measures yaw from south towards east. Direction zero is ahead of the nose.
        return (range, pitch, (180 - track - Direction*40) * Math.PI / 180);
    }
}
