using Win_JapanMap.Settings;

namespace Win_JapanMap.Services;

// Resolve the camera once, before either speculative loading or a preview.
// Every sample (including a seek backwards) uses the same distance keyframes.
internal sealed class LargeAircraftView
{
    internal LargeAircraftFollowPath? Follow { get; }
    internal double SideDistance { get; }
    internal double Rate { get; }
    internal double ApproachSeconds { get; }
    internal double TotalSeconds { get; }
    private readonly double orbitSeconds;
    private readonly AircraftZoom zoom;

    internal LargeAircraftView(AirportTourSettings settings, LargeAircraftFollowPath? follow, Random random)
    {
        Follow = follow?.WithTiming(settings);
        SideDistance = settings.LargeAircraftOrbitDistanceMeters;
        Rate = settings.LargeAircraftOrbitSpeedDegPerSecond;
        orbitSeconds = settings.LargeAircraftOrbitSeconds;
        ApproachSeconds = Follow?.ApproachDuration ?? settings.LargeAircraftApproachSeconds;
        TotalSeconds = Follow?.TotalSeconds ?? LargeAircraftOrbitPath.Duration(ApproachSeconds, settings.StaySeconds, orbitSeconds);

        // Use the actual end of the approach, including a time-scaled flyby.
        double target = Follow?.Sample(ApproachSeconds, 0).Distance ?? SideDistance;
        double far = Follow.HasValue ? 100_000 : LargeAircraftOrbitPath.MaximumStart(SideDistance);
        double near = Math.Max(2_000, target * 1.25);
        // Uniform in log distance gives short approaches as much room as broad ones.
        double start = near * Math.Pow(far / near, random.NextDouble());
        int returns = Follow switch
        {
            null => orbitSeconds > 0 ? 2 : (int)Math.Ceiling((TotalSeconds - ApproachSeconds) / 60),
            { Shot.Kind: <= AircraftShotKind.Free } => 2,
            { Shot.Kind: AircraftShotKind.Overtake or AircraftShotKind.HeadOn } => 1,
            _ => 0
        };
        var distances = new double[returns];
        for (int i = 0; i < returns; i++)
            distances[i] = Follow.HasValue ? double.Lerp(650, 1200, random.NextDouble())
                : double.Lerp(1200, 4500, random.NextDouble());
        zoom = new(start, distances);
    }

    internal (double Distance, double Pitch, double Yaw) Sample(double elapsed, double track) =>
        Follow?.Sample(elapsed, track, zoom) ??
        LargeAircraftOrbitPath.Sample(elapsed, track, SideDistance, Rate, ApproachSeconds, orbitSeconds, zoom);
}

internal sealed class AircraftZoom(double start, double[] retreats)
{
    internal double Start => start;
    internal double Retreat(int cycle) => retreats[Math.Min(cycle, retreats.Length - 1)];
}
