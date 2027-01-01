using System.Text.Json;
using Win_AirMap.Models;

namespace Win_JapanMap.Aircraft;

internal static class JapanFlightVisibility
{
    private sealed record AirportCountries(string[] Japan, string[] Foreign);
    private static readonly AirportCountries Countries = LoadCountries();
    private static readonly HashSet<string> JapaneseCodes = new(Countries.Japan, StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> ForeignCodes = new(Countries.Foreign, StringComparer.OrdinalIgnoreCase);

    private static AirportCountries LoadCountries()
    {
        using var stream = typeof(JapanFlightVisibility).Assembly
            .GetManifestResourceStream("Win_JapanMap.Data.airport-country-codes.json")
            ?? throw new InvalidOperationException("空港国別コードデータがありません。");
        return JsonSerializer.Deserialize<AirportCountries>(stream)!;
    }

    internal static bool ShouldShow(RenderedAircraft aircraft, bool showFlightsUnrelatedToJapanEnableBit)
    {
        if (showFlightsUnrelatedToJapanEnableBit) return true;
        var origin = aircraft.OriginAirportCode?.Trim() ?? "";
        var destination = string.IsNullOrWhiteSpace(aircraft.DivertedToAirportCode)
            ? aircraft.DestinationAirportCode?.Trim() ?? "" : aircraft.DivertedToAirportCode.Trim();
        if (JapaneseCodes.Contains(origin) || JapaneseCodes.Contains(destination)) return true;
        // Missing, obsolete or unrecognised route codes cannot prove that both
        // endpoints are overseas. Keep these aircraft instead of guessing by
        // operator, registration, altitude or current position.
        return !ForeignCodes.Contains(origin) || !ForeignCodes.Contains(destination);
    }

    internal static IReadOnlyList<RenderedAircraft> Filter(IReadOnlyList<RenderedAircraft> aircraft, bool enableBit)
        => enableBit ? aircraft : aircraft.Where(a => ShouldShow(a, false)).ToArray();

    internal static IReadOnlyList<RenderedAircraft> FilterVisibleAircraft(IReadOnlyList<RenderedAircraft> aircraft, bool enableBit)
        => aircraft.Where(a => Visible(a, enableBit)).ToArray();

    private static bool Visible(RenderedAircraft aircraft, bool showForeign)
        => JapanAircraftClassifier.ShouldShow(aircraft) && ShouldShow(aircraft, showForeign);

    // Receive serializes live and replay frames. Cache only the decision, never
    // an aircraft, its position or its history. Every result uses the current rows.
    internal sealed class FrameFilter
    {
        private const int Limit = 4096;
        private readonly Dictionary<string, (Identity Inputs, bool Show)> decisions = new(StringComparer.Ordinal);
        private int generation;
        private bool showForeign;

        // All inputs to JapanAircraftClassifier and the country filter except
        // Key (the dictionary key). Both lookup catalogues are embedded resources.
        private readonly record struct Identity(string Icao, string Flight, string Reg, string Type, string Category,
            bool? Military, bool Ground, AircraftObjectClassification? Surface, string Origin, string Destination, string Diverted);

        internal IReadOnlyList<RenderedAircraft> Filter(IReadOnlyList<RenderedAircraft> aircraft,
            bool includeForeign, int sourceGeneration)
        {
            if (generation != sourceGeneration || showForeign != includeForeign || aircraft.Count == 0)
            {
                decisions.Clear();
                generation = sourceGeneration;
                showForeign = includeForeign;
            }
            if (aircraft.Count > Limit) return FilterVisibleAircraft(aircraft, includeForeign);

            // Published frames are read-only. Allocate a filtered result only
            // when the first excluded row forces us to split from the input.
            List<RenderedAircraft>? result = null;
            for (int i = 0; i < aircraft.Count; i++)
            {
                var row = aircraft[i];
                if (Keep(row)) result?.Add(row);
                else if (result == null)
                {
                    result = new(aircraft.Count - 1);
                    for (int j = 0; j < i; j++) result.Add(aircraft[j]);
                }
            }
            return result ?? aircraft;
        }

        private bool Keep(RenderedAircraft a)
        {
            if (string.IsNullOrEmpty(a.Key)) return Visible(a, showForeign);
            var inputs = new Identity(a.ICAO, a.Flight, a.Reg, a.TypeCode, a.Category,
                a.IsMilitary, a.IsGround, a.SurfaceKind, a.OriginAirportCode, a.DestinationAirportCode, a.DivertedToAirportCode);
            bool found = decisions.TryGetValue(a.Key, out var previous);
            if (found && previous.Inputs == inputs) return previous.Show;
            if (!found && decisions.Count == Limit) decisions.Clear();
            bool show = Visible(a, showForeign);
            decisions[a.Key] = (inputs, show);
            return show;
        }
    }
}
