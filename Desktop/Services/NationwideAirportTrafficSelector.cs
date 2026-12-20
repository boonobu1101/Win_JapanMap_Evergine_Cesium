using Win_AirMap.Models;
using Win_AirMap.Services;

namespace Win_JapanMap.Services;

internal static class NationwideAirportTrafficSelector
{
    internal const double TrackingRadiusNm = 30;
    internal const double MaximumRelativeAltitudeFt = 12_000;

    internal static IReadOnlyList<string> SelectAirportCodes(
        IReadOnlyList<RenderedAircraft> aircraft,
        IReadOnlyList<TourAirport> airports,
        int maximum = 48)
    {
        var knownCodes = airports.Select(airport => airport.Code)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var scores = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

        foreach (var plane in aircraft)
        {
            AddRouteCode(plane.OriginAirportCode, knownCodes, scores);
            AddRouteCode(plane.DestinationAirportCode, knownCodes, scores);
            AddRouteCode(plane.DivertedToAirportCode, knownCodes, scores);

            TourAirport? nearest = null;
            var nearestDistance = double.MaxValue;
            foreach (var airport in airports)
            {
                var distance = GeoMath.DistanceNm(airport.Latitude, airport.Longitude, plane.Lat, plane.Lon);
                if (distance < nearestDistance)
                {
                    nearest = airport;
                    nearestDistance = distance;
                }
            }

            if (nearest is null || nearestDistance > TrackingRadiusNm) continue;
            var relativeAltitude = plane.AltitudeFt is { } altitude
                ? altitude - nearest.ElevationMeters * 3.280839895
                : 0;
            if (!plane.IsGround && relativeAltitude > MaximumRelativeAltitudeFt) continue;
            scores[nearest.Code] = scores.GetValueOrDefault(nearest.Code)
                + 1 + Math.Max(0, TrackingRadiusNm - nearestDistance) / TrackingRadiusNm;
        }

        return scores
            .OrderByDescending(pair => pair.Value)
            .ThenBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Take(Math.Max(1, maximum))
            .Select(pair => pair.Key)
            .ToArray();
    }

    private static void AddRouteCode(
        string? code,
        IReadOnlySet<string> knownCodes,
        IDictionary<string, double> scores)
    {
        var normalized = (code ?? "").Trim().ToUpperInvariant();
        if (knownCodes.Contains(normalized))
        {
            scores.TryGetValue(normalized, out var current);
            scores[normalized] = current + 0.25;
        }
    }
}
