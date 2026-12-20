using Win_AirMap.Models;
using Win_AirMap.Services;
using Win_JapanMap.Aircraft;
using Win_JapanMap.Settings;

namespace Win_JapanMap.Services;

internal enum AirportTourCameraMode { FixedAirport, AirportOrbit, AircraftOrbit }

internal sealed record AirportTourVisitCamera(
    AirportTourCameraMode Mode, RenderedAircraft? Aircraft = null, double? OrbitSpeedDegPerSecond = null)
{
    internal static bool HasAirportCamera(AirportTourSettings settings)
        => settings.FixedAirportEnableBit || settings.AirportOrbitEnableBit;

    internal static AirportTourVisitCamera? Select(
        AirportTourSettings settings, RenderedAircraft? target, Random random)
    {
        var modes = new List<AirportTourCameraMode>(3);
        if (settings.FixedAirportEnableBit) modes.Add(AirportTourCameraMode.FixedAirport);
        if (settings.AirportOrbitEnableBit) modes.Add(AirportTourCameraMode.AirportOrbit);
        if (settings.AircraftOrbitEnableBit && target is not null) modes.Add(AirportTourCameraMode.AircraftOrbit);
        if (modes.Count == 0) return null;
        var mode = modes[random.Next(modes.Count)];
        return mode switch
        {
            AirportTourCameraMode.AirportOrbit => new(mode, OrbitSpeedDegPerSecond: settings.AirportOrbitSpeedDegPerSecond),
            AirportTourCameraMode.AircraftOrbit => new(mode, target, settings.AircraftOrbitSpeedDegPerSecond),
            _ => new(mode)
        };
    }

    internal static IReadOnlyDictionary<string, RenderedAircraft> FindOrbitTargets(
        IReadOnlyList<RenderedAircraft> aircraft, bool showGround, double maxAgeSeconds, bool showUnrelatedFlights,
        bool preferDeparture = false)
    {
        var candidates = new List<(string Code, RenderedAircraft Aircraft, bool IsArrival, double RunwayDistance)>();
        foreach (var plane in aircraft)
        {
            if (plane.DisplayState is not (AircraftDisplayState.FinalApproach or AircraftDisplayState.LandingRoll
                    or AircraftDisplayState.TakeoffRoll or AircraftDisplayState.ClimbOut)
                || string.IsNullOrWhiteSpace(plane.Key)
                || !double.IsFinite(plane.Lat) || !double.IsFinite(plane.Lon)
                || !double.IsFinite(plane.AgeSeconds) || plane.AgeSeconds > maxAgeSeconds
                || (plane.IsGround && !showGround)
                || !JapanAircraftClassifier.ShouldShow(plane)
                || !JapanFlightVisibility.ShouldShow(plane, showUnrelatedFlights)) continue;

            // The repository classifies the phase relative to the nearest
            // reference airport. Use the same airport to avoid crossing tours.
            var airport = AirportTourPlanner.Airports.MinBy(item =>
                GeoMath.DistanceNm(item.Latitude, item.Longitude, plane.Lat, plane.Lon))!;
            if (GeoMath.DistanceNm(airport.Latitude, airport.Longitude, plane.Lat, plane.Lon) > 16) continue;
            var runwayDistance = AirportTourPlanner.GetRunwayFraming(airport).Min(point =>
                GeoMath.DistanceNm(point.Latitude, point.Longitude, plane.Lat, plane.Lon));
            var eligible = plane.DisplayState switch
            {
                // WidePinP accepts a final approach within three minutes and
                // limits departures to the runway and its immediate vicinity.
                AircraftDisplayState.FinalApproach => !plane.IsGround
                    && plane.GroundSpeedKt is >= 40 and <= 230 && runwayDistance <= plane.GroundSpeedKt / 20,
                AircraftDisplayState.LandingRoll => plane.IsGround && plane.GroundSpeedKt is >= 40 && runwayDistance <= 2,
                AircraftDisplayState.TakeoffRoll => plane.GroundSpeedKt is >= 45 && runwayDistance <= 2,
                AircraftDisplayState.ClimbOut => !plane.IsGround && runwayDistance <= 4.5
                    && plane.AltitudeFt - airport.ElevationMeters / 0.3048 is >= 0 and <= 4_000,
                _ => false
            };
            if (!eligible) continue;
            candidates.Add((airport.Code, plane,
                plane.DisplayState is AircraftDisplayState.FinalApproach or AircraftDisplayState.LandingRoll,
                runwayDistance));
        }

        return candidates.OrderByDescending(item => preferDeparture ? !item.IsArrival : item.IsArrival)
            .ThenBy(item => item.RunwayDistance)
            .ThenBy(item => item.Aircraft.Key, StringComparer.OrdinalIgnoreCase)
            .DistinctBy(item => item.Code, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(item => item.Code, item => item.Aircraft, StringComparer.OrdinalIgnoreCase);
    }
}
