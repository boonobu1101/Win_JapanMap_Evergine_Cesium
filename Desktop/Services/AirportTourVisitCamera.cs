using Win_AirMap.Models;
using Win_AirMap.Services;
using Win_JapanMap.Aircraft;
using Win_JapanMap.Settings;

namespace Win_JapanMap.Services;

internal static class TourWeights
{
    // An unavailable option contributes no tickets to this draw.
    internal static T? Draw<T>(Random random, (T Mode, int Weight) first,
        (T Mode, int Weight) second, (T Mode, int Weight) third, (T Mode, int Weight) fourth = default) where T : struct, Enum
    {
        int total = first.Weight + second.Weight + third.Weight + fourth.Weight;
        if (total == 0) return null;
        int ticket = random.Next(total);
        if (ticket < first.Weight) return first.Mode;
        if (ticket < first.Weight + second.Weight) return second.Mode;
        return ticket < total - fourth.Weight ? third.Mode : fourth.Mode;
    }
}

internal enum AirportTourCameraMode { FixedAirport, AirportOrbit, AircraftOrbit, LargeAircraftOrbit }

internal sealed record AirportTourVisitCamera(
    AirportTourCameraMode Mode, RenderedAircraft? Aircraft = null, double? OrbitSpeedDegPerSecond = null)
{
    internal static bool HasAirportCamera(AirportTourSettings settings)
        => settings.FixedAirportEnableBit || settings.AirportOrbitEnableBit;

    internal static AirportTourVisitCamera? Select(
        AirportTourSettings settings, RenderedAircraft? target, Random random,
        RenderedAircraft? largeAircraft = null, bool airportAvailable = true)
    {
        var selected = TourWeights.Draw(random,
            (AirportTourCameraMode.FixedAirport, airportAvailable && settings.FixedAirportEnableBit ? settings.FixedAirportWeight : 0),
            (AirportTourCameraMode.AirportOrbit, airportAvailable && settings.AirportOrbitEnableBit ? settings.AirportOrbitWeight : 0),
            (AirportTourCameraMode.AircraftOrbit, airportAvailable && settings.AircraftOrbitEnableBit && target != null ? settings.AircraftOrbitWeight : 0),
            (AirportTourCameraMode.LargeAircraftOrbit, settings.LargeAircraftOrbitEnableBit && largeAircraft != null ? settings.LargeAircraftOrbitWeight : 0));
        if (selected is not { } mode) return null;
        return mode switch
        {
            AirportTourCameraMode.AirportOrbit => new(mode, OrbitSpeedDegPerSecond: settings.AirportOrbitSpeedDegPerSecond),
            AirportTourCameraMode.AircraftOrbit => new(mode, target, settings.AircraftOrbitSpeedDegPerSecond),
            AirportTourCameraMode.LargeAircraftOrbit => new(mode, largeAircraft, settings.LargeAircraftOrbitSpeedDegPerSecond),
            _ => new(mode)
        };
    }

    internal static IReadOnlyDictionary<string, RenderedAircraft> FindOrbitTargets(
        IReadOnlyList<RenderedAircraft> aircraft, bool showGround, double maxAgeSeconds, bool showUnrelatedFlights,
        bool preferDeparture = false)
    {
        var candidates = Candidates(aircraft,showGround,maxAgeSeconds,showUnrelatedFlights);
        return candidates.OrderByDescending(item => preferDeparture ? !item.IsArrival : item.IsArrival)
            .ThenBy(item => item.RunwayDistance)
            .ThenBy(item => item.Aircraft.Key, StringComparer.OrdinalIgnoreCase)
            .DistinctBy(item => item.Code, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(item => item.Code, item => item.Aircraft, StringComparer.OrdinalIgnoreCase);
    }

    internal static (RenderedAircraft? Arrival, RenderedAircraft? Departure) AtAirport(
        string code, IReadOnlyList<RenderedAircraft> aircraft, bool showGround, double maxAgeSeconds, bool showUnrelatedFlights)
    {
        RenderedAircraft? arrival=null, departure=null;
        foreach(var item in Candidates(aircraft,showGround,maxAgeSeconds,showUnrelatedFlights)
            .Where(item=>item.Code==code).OrderBy(item=>item.RunwayDistance)
            .ThenBy(item=>item.Aircraft.Key,StringComparer.OrdinalIgnoreCase))
        {
            if (item.IsArrival) arrival ??= item.Aircraft;
            else departure ??= item.Aircraft;
        }
        return (arrival,departure);
    }

    private static IEnumerable<(string Code, RenderedAircraft Aircraft, bool IsArrival, double RunwayDistance)> Candidates(
        IReadOnlyList<RenderedAircraft> aircraft, bool showGround, double maxAgeSeconds, bool showUnrelatedFlights)
    {
        foreach (var plane in aircraft)
        {
            if (plane.DisplayState is not (AircraftDisplayState.FinalApproach or AircraftDisplayState.LandingRoll
                    or AircraftDisplayState.TakeoffRoll or AircraftDisplayState.ClimbOut)
                || string.IsNullOrWhiteSpace(plane.Key)
                || !double.IsFinite(plane.Lat) || !double.IsFinite(plane.Lon)
                || !plane.IsFresh(maxAgeSeconds)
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
            yield return (airport.Code, plane,
                plane.DisplayState is AircraftDisplayState.FinalApproach or AircraftDisplayState.LandingRoll,
                runwayDistance);
        }
    }
}
