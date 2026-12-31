using Win_AirMap.Models;

namespace Win_JapanMap.Services;

// Snapshot only the picker text and identity. The aircraft is resolved again at playback.
internal sealed record AircraftPreviewChoice(string Key, string Label)
{
    internal static AircraftPreviewChoice[] From(IEnumerable<RenderedAircraft> aircraft, double maxAgeSeconds) =>
        aircraft.Where(a=>LargeAircraftSelector.IsEligible(a,maxAgeSeconds))
            .Select(a=>
            {
                string flight=string.IsNullOrWhiteSpace(a.Flight) ? a.ScheduleFlightNumber : a.Flight;
                string reg=string.IsNullOrWhiteSpace(a.Reg) ? a.Key : a.Reg;
                return new AircraftPreviewChoice(a.Key,$"{flight}   {a.TypeCode}   {reg}".Trim());
            })
            .OrderBy(a=>a.Label,StringComparer.OrdinalIgnoreCase)
            .ToArray();

    public override string ToString() => Label;
}

internal enum AircraftPreviewMode { Orbit, Fixed, Cinematic, Sunrise, Sunset }

// The user chooses the shot, independently of the automatic tour's weights.
// A null follow path is the existing side approach with a distance-changing orbit.
internal readonly record struct AircraftPreview(AircraftPreviewMode Mode, AircraftShotKind? Shot = null)
{
    internal LargeAircraftFollowPath? CreatePath(RenderedAircraft aircraft, DateTimeOffset time,
        double sideDistance, Random random) => Mode switch
    {
        AircraftPreviewMode.Orbit => null,
        AircraftPreviewMode.Fixed => LargeAircraftFollowPath.Fixed(random),
        AircraftPreviewMode.Cinematic => LargeAircraftFollowPath.Cinematic(random,
            aircraft.GroundSpeedKt ?? 0, sideDistance, Shot),
        AircraftPreviewMode.Sunrise or AircraftPreviewMode.Sunset =>
            LargeAircraftFollowPath.Solar(random, SolarFollow.Preview(time, aircraft.Lat, aircraft.Lon,
                (aircraft.AltitudeFt ?? 0)*.3048, Mode == AircraftPreviewMode.Sunrise)),
        _ => throw new ArgumentOutOfRangeException(nameof(Mode))
    };
}
