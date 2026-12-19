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
        => aircraft.Where(a => JapanAircraftClassifier.ShouldShow(a) && ShouldShow(a, enableBit)).ToArray();
}
