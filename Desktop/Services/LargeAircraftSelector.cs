using CommonGeoRenderer;
using Win_AirMap.Models;
using Win_AirMap.Services;
using Win_JapanMap.Aircraft;

namespace Win_JapanMap.Services;

internal static class LargeAircraftSelector
{
    // Decide by identified wide-body type, independently of the mesh currently
    // in use. Several variants (e.g. B762 and B764) use a generic display model.
    private static bool IsWideBody(string typeCode) =>
        AircraftVisibilityPreFilter.Normalize(typeCode) is
            "B741" or "B742" or "B743" or "B744" or "B748" or "B74R" or "B74S" or "BLCF" or "B747"
            or "B762" or "B763" or "B764" or "B767"
            or "B772" or "B773" or "B77L" or "B77W" or "B778" or "B779" or "B777"
            or "B788" or "B789" or "B78X" or "B787"
            or "A300" or "A306" or "A30B" or "A310"
            or "A330" or "A332" or "A333" or "A338" or "A339"
            or "A340" or "A342" or "A343" or "A345" or "A346"
            or "A350" or "A359" or "A35K" or "A380" or "A388"
            or "DC10" or "MD11" or "IL96" or "IL86" or "L101";

    private static bool IsInMap(RenderedAircraft plane)
    {
        if (!double.IsFinite(plane.Lon + plane.Lat)) return false;
        var view = new TerrainView(plane.Lon, plane.Lat, 9);
        return view == view.Clamp();
    }

    internal static bool IsEligible(RenderedAircraft plane, double maxAgeSeconds, bool allowAnySize = false) =>
        !plane.IsGround && !string.IsNullOrWhiteSpace(plane.Key)
        && plane.PositionOpacity > 0 && double.IsFinite(plane.PositionOpacity)
        && plane.DisplayOpacity > 0 && double.IsFinite(plane.DisplayOpacity)
        && plane.IsFresh(maxAgeSeconds)
        && IsInMap(plane)
        && plane.AltitudeFt is > 0 and < double.PositiveInfinity
        && plane.GroundSpeedKt is > 0 and < double.PositiveInfinity
        && plane.TrackDeg is double track && double.IsFinite(track)
        && (allowAnySize || IsWideBody(plane.TypeCode)) && JapanAircraftClassifier.ShouldShow(plane)
        && (!allowAnySize || JapanAircraftClassifier.SurfaceKind(plane) != AircraftObjectClassification.AirportVehicle);

    internal static RenderedAircraft? Select(IReadOnlyList<RenderedAircraft> aircraft,
        double maxAgeSeconds, string? previousKey, Random random, double? offshoreKm = null)
    {
        RenderedAircraft? selected = null, previous = null;
        int count = 0;
        foreach (var plane in aircraft)
        {
            if (!plane.CanStartTracking || !IsEligible(plane, maxAgeSeconds) ||
                !JapanOutline.Allows(plane, offshoreKm)) continue;
            if (plane.Key == previousKey)
            {
                previous = plane;
                continue;
            }
            // Uniform draw without allocating a list of all eligible aircraft.
            if (random.Next(++count) == 0) selected = plane;
        }
        return selected ?? previous;
    }
}
