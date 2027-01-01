using CommonGeoRenderer;
using Win_JapanMap.Settings;

namespace Win_JapanMap.Services;

// One prepared entry per visit, also used for retries and the first map frame.
internal sealed class AirportEntry
{
    internal AirportTourShot Shot { get; }
    internal AirportFilmMode Mode { get; }
    internal AirportApproachPath Framing { get; }
    internal double Seconds { get; }
    internal TerrainView StartView => MapFor(Shot.Airport, Sample(0));
    private readonly AirportFilmPath? path;

    // Decide once at tour selection so preload, retries and the first frame agree.
    // A null entry leaves the usual weather-dependent approach draw pending.
    internal static AirportEntry? RegionalDirect(AirportTourShot shot, AirportTourSettings settings, Random random) =>
        shot.AircraftCount <= 3 && !AirportTourPlanner.MajorAirportCodes.Contains(shot.Airport.Code)
            ? new(shot, AirportFilmMode.Direct, default, settings, random)
            : null;

    internal AirportEntry(AirportTourShot shot, AirportFilmMode mode, AirportFilmEnvironment environment,
        AirportTourSettings settings, Random random)
    {
        Shot = shot;
        Mode = mode;
        Framing = AirportApproachPath.For(shot);
        if (mode == AirportFilmMode.Direct) return;
        Seconds = settings.AirportFilmApproachSeconds / settings.AirportFilmSpeed;
        if (mode == AirportFilmMode.Landing) Seconds *= 4d/3; // Threshold, then fly over and pull up.
        if (mode != AirportFilmMode.Overhead) path = new(shot,mode,environment,random);
    }

    internal AirportFilmPose Sample(double progress)
    {
        if (path != null) return path.Sample(progress);
        var pose = Framing.Sample(Mode == AirportFilmMode.Direct ? AirportApproachPath.Seconds :
            progress * AirportApproachPath.Seconds);
        return new(0,0,0,pose.View.Distance,Framing.Yaw,pose.Tilt,pose.LookUp);
    }

    internal static TerrainView MapFor(TourAirport airport, AirportFilmPose pose)
    {
        var center = new TerrainView(airport.Longitude,airport.Latitude,9);
        // The mesh remains centred on the airport. Use a coarser grid for a departing
        // aircraft beyond the inner grid, without changing its actual camera distance.
        double extent = Math.Max(pose.Distance, double.Hypot(pose.East,pose.North) / 3);
        return (center with { Zoom=9+Math.Log2(center.Distance/extent) }).Clamp();
    }
}
