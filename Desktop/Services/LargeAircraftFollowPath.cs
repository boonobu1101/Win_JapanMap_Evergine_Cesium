using Win_JapanMap.Settings;

namespace Win_JapanMap.Services;

// A single draw per large-aircraft visit, reused by preload, camera placement and tracking.
internal readonly record struct LargeAircraftFollowPath(int Direction, double Pitch, double Distance, SolarFollow? Sun = null, LargeAircraftShot? Shot = null)
{
    internal const double ApproachSeconds = 60;
    internal const double DurationSeconds = ApproachSeconds + 30;

    internal double ApproachDuration { get; private init; } = ApproachSeconds;
    private double TrackingSeconds { get; init; }
    private double OriginalSeconds => (Shot?.TotalSeconds ?? DurationSeconds) - ApproachSeconds;
    internal double TotalSeconds => ApproachDuration + (TrackingSeconds > 0 ? TrackingSeconds : OriginalSeconds);

    // Freeze durations at entry. A setting edit must not move an active camera.
    internal LargeAircraftFollowPath WithTiming(AirportTourSettings settings) => this with
    {
        ApproachDuration = settings.LargeAircraftFollowApproachSeconds,
        TrackingSeconds = Shot != null ? settings.LargeAircraftShotSeconds :
            Sun.HasValue ? settings.LargeAircraftSolarSeconds : settings.LargeAircraftFixedSeconds
    };

    // Keep all keyframes, including the end of the approach, on the source timeline.
    internal double PathTime(double elapsed)
    {
        if (elapsed < ApproachDuration) return elapsed * (ApproachSeconds / ApproachDuration);
        double scale = TrackingSeconds > 0 ? OriginalSeconds / TrackingSeconds : 1;
        return ApproachSeconds + (elapsed - ApproachDuration) * scale;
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

    internal (double Distance, double Pitch, double Yaw) Sample(double elapsed, double track, AircraftZoom? zoom = null)
    {
        elapsed = PathTime(elapsed);
        if (Shot is {} shot)
        {
            // A fixed geographic anchor can only be passed if it is close enough.
            // Shorten its lead for short flybys, keeping the anchor stationary.
            double lead = TrackingSeconds > 0 ? Math.Min(1, TrackingSeconds / OriginalSeconds) : 1;
            return shot.Sample(elapsed, track, lead, zoom);
        }
        double t = Math.Clamp(elapsed / ApproachSeconds, 0, 1);
        double pitch = double.Lerp(75, Pitch, t*t*(3-2*t));
        double range = LargeAircraftOrbitPath.Travel(zoom?.Start ?? 100_000, Distance, t);
        // The renderer measures yaw from south towards east. Direction zero is ahead of the nose.
        return (range, pitch, (180 - track - Direction*40) * Math.PI / 180);
    }
}
