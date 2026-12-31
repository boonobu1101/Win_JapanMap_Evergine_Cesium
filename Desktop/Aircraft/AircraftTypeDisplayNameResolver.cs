// Ported from Win_AirMap 4a22780.
namespace Win_JapanMap.Aircraft;

/// <summary>
/// Converts ICAO aircraft type designators into names that are easier to
/// recognize on aircraft labels. Unknown designators are preserved.
/// </summary>
public static class AircraftTypeDisplayNameResolver
{
    public const int MaximumDisplayNameLength = 12;

    private static readonly IReadOnlyDictionary<string, string> DisplayNameByTypeCode =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // Airbus
            ["A306"] = "A300-600",
            ["A318"] = "A318",
            ["A319"] = "A319-100",
            ["A19N"] = "A319neo",
            ["A320"] = "A320-200",
            ["A20N"] = "A320neo",
            ["A321"] = "A321-200",
            ["A21N"] = "A321neo",
            ["A332"] = "A330-200",
            ["A333"] = "A330-300",
            ["A338"] = "A330-800neo",
            ["A339"] = "A330-900neo",
            ["A359"] = "A350-900",
            ["A35K"] = "A350-1000",
            ["A388"] = "A380-800",

            // Boeing
            ["B732"] = "B737-200",
            ["B736"] = "B737-600",
            ["B737"] = "B737-700",
            ["B738"] = "B737-800",
            ["B739"] = "B737-900",
            ["B37M"] = "B737 MAX 7",
            ["B38M"] = "B737 MAX 8",
            ["B39M"] = "B737 MAX 9",
            ["B3XM"] = "B737 MAX 10",
            ["B744"] = "B747-400",
            ["B748"] = "B747-8",
            ["BLCF"] = "Dreamlifter",
            ["B752"] = "B757-200",
            ["B753"] = "B757-300",
            ["B762"] = "B767-200",
            ["B763"] = "B767-300",
            ["B764"] = "B767-400",
            ["B772"] = "B777-200ER",
            ["B773"] = "B777-300",
            ["B77L"] = "B777F",
            ["B77W"] = "B777-300ER",
            ["B778"] = "B777-8",
            ["B779"] = "B777-9",
            ["B788"] = "B787-8",
            ["B789"] = "B787-9",
            ["B78X"] = "B787-10",

            // Regional and turboprop aircraft
            ["AT46"] = "ATR 42-600",
            ["AT76"] = "ATR 72-600",
            ["DH8C"] = "DHC-8-300",
            ["DH8D"] = "DHC-8-400",
            ["E170"] = "E170",
            ["E75S"] = "E175",
            ["E75L"] = "E175",
            ["E175"] = "E175",
            ["E190"] = "E190",
            ["E195"] = "E195",

            // Business and general aviation
            ["B190"] = "Beech 1900",
            ["B350"] = "King Air 350",
            ["BE20"] = "King Air 200",
            ["C172"] = "Cessna 172",
            ["C208"] = "Caravan",
            ["C25A"] = "Citation CJ2",
            ["C25C"] = "Citation CJ4",
            ["C510"] = "Mustang",
            ["C560"] = "Citation V",
            ["C68A"] = "Latitude",
            ["CL60"] = "Challenger",
            ["D228"] = "Dornier 228",
            ["DA40"] = "DA40",
            ["F2TH"] = "Falcon 2000",
            ["GLEX"] = "Global 6000",
            ["GL7T"] = "Global 7500",
            ["GLF4"] = "G-IV",
            ["GLF6"] = "G650ER",
            ["HDJT"] = "HondaJet",
            ["PC24"] = "PC-24",

            // Military and government aircraft commonly seen around Japan
            ["C130"] = "C-130",
            ["C30J"] = "C-2",
            ["C5M"] = "C-5M",
            ["KC2"] = "KC-767",
            ["P1"] = "P-1"
        };

    public static IReadOnlyDictionary<string, string> Mappings => DisplayNameByTypeCode;

    public static string Resolve(string? typeCode)
    {
        var normalized = (typeCode ?? "").Trim().ToUpperInvariant();
        if (normalized.Length == 0)
        {
            return "";
        }

        if (DisplayNameByTypeCode.TryGetValue(normalized, out var displayName))
        {
            return displayName;
        }

        return AircraftType3DModelResolver.IsHelicopterType(normalized)
            ? AircraftType3DModelResolver.ResolveHelicopterName(normalized)
            : normalized;
    }
}
