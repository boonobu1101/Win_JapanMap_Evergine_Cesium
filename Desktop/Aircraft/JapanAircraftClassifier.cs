using System.Text.Json;
using Win_AirMap.Models;
using Win_AirMap.Services;

namespace Win_JapanMap.Aircraft;

internal enum AircraftObjectClassification { Unknown, Airplane, Government, Military, GroundObject, OtherAircraft, AirportVehicle }

internal static class JapanAircraftClassifier
{
    private sealed record Identity(string Icao, string Classification, string[] Registrations, string[] Categories);
    private sealed record Catalog(Identity[] Identities);
    private static readonly Dictionary<string, Identity> HistoricalIdentities = LoadCatalog();
    // Only dedicated military types; civil/military dual-use business jets are
    // classified by identity instead of hiding every aircraft of the same type.
    private static readonly HashSet<string> MilitaryTypes = new(StringComparer.Ordinal)
    { "C130", "C30J", "C17", "C5M", "KC2", "K35R", "P1", "P8", "R135", "E767", "V22", "US2" };

    // Keep airport vehicles in the ground traffic stream. Fixed transponders
    // take precedence even if another feed has supplied a vehicle type.
    internal static AircraftObjectClassification SurfaceKind(string? category, string? typeCode,
        string? flight, string? registration, string? address, bool ground)
    {
        var cat = category?.Trim().ToUpperInvariant();
        var type = AircraftVisibilityPreFilter.Normalize(typeCode);
        if (cat is "C3" or "C4" or "C5" or "18" or "19" or "20" || type == "TWR" ||
            string.Equals(registration?.Trim(), "TWR", StringComparison.OrdinalIgnoreCase))
            return AircraftObjectClassification.GroundObject;
        if (cat is "C1" or "C2" or "16" or "17" || type is "GRND" or "GND" or "VEH")
            return AircraftObjectClassification.AirportVehicle;

        // Missing codes occur between polls. Never reclassify an identified
        // aircraft or a generic TEST callsign solely by its name.
        if (!ground || type.Length != 0 || cat is not (null or "" or "A0" or "C0" or "0" or "1"))
            return AircraftObjectClassification.Unknown;
        var reg = AircraftVisibilityPreFilter.Normalize(registration);
        if (reg is "GND" or "GRND" or "VEH") return AircraftObjectClassification.AirportVehicle;
        if (reg.Length != 0) return AircraftObjectClassification.Unknown;
        var id = address?.Trim() ?? "";
        if (IsGroundVehicleFlight(AircraftVisibilityPreFilter.Normalize(flight)) ||
            IsIcao(id) && HistoricalIdentities.TryGetValue(id, out var known) &&
            known.Classification == "GroundObject" && known.Categories.Contains("C2"))
            return AircraftObjectClassification.AirportVehicle;
        return AircraftObjectClassification.Unknown;
    }

    internal static AircraftObjectClassification SurfaceKind(RenderedAircraft aircraft) =>
        aircraft.SurfaceKind ?? SurfaceKind(aircraft.Category, aircraft.TypeCode, aircraft.Flight, aircraft.Reg,
            string.IsNullOrWhiteSpace(aircraft.ICAO) ? aircraft.Key : aircraft.ICAO, aircraft.IsGround);

    internal static AircraftObjectClassification Classify(RenderedAircraft aircraft)
    {
        var surface = SurfaceKind(aircraft);
        if (surface != AircraftObjectClassification.Unknown) return surface;
        var category = aircraft.Category?.Trim().ToUpperInvariant() ?? "";
        var type = AircraftVisibilityPreFilter.Normalize(aircraft.TypeCode);
        var flight = AircraftVisibilityPreFilter.Normalize(aircraft.Flight);
        var reg = AircraftVisibilityPreFilter.Normalize(aircraft.Reg);
        if (IsGovernment(flight, reg)) return AircraftObjectClassification.Government;
        if (aircraft.IsMilitary == true || MilitaryTypes.Contains(type)
            || IsMilitaryFlight(flight) || (reg.Length == 6 && HasOnlyDigits(reg)))
            return AircraftObjectClassification.Military;

        // Never interpret FR24's per-flight IDs as transponder ICAO addresses.
        var icao = aircraft.ICAO?.Trim() ?? "";
        if (!IsIcao(icao)) icao = aircraft.Key?.Trim() ?? "";
        if (IsIcao(icao) && HistoricalIdentities.TryGetValue(icao, out var known)
            // A new registration can mean an address was reassigned. Current
            // explicit civil identity wins over an old historical association.
            && (reg.Length == 0 || known.Registrations.Any(r => AircraftVisibilityPreFilter.Normalize(r) == reg)))
            return Enum.Parse<AircraftObjectClassification>(known.Classification);

        if (category is "A7" or "8" or "B1" or "B2" or "B3" or "B4" or "B6" or "B7"
            or "9" or "10" or "11" or "12" or "14" or "15")
            return AircraftObjectClassification.OtherAircraft;
        return type.Length > 0 || category is "A1" or "A2" or "A3" or "A4" or "A5" or "A6"
            or "2" or "3" or "4" or "5" or "6" or "7"
            ? AircraftObjectClassification.Airplane : AircraftObjectClassification.Unknown;
    }

    internal static bool ShouldShow(RenderedAircraft aircraft)
        => Classify(aircraft) is AircraftObjectClassification.Airplane
            or AircraftObjectClassification.Government or AircraftObjectClassification.Unknown
            or AircraftObjectClassification.AirportVehicle;

    private static bool IsMilitaryFlight(string flight)
    {
        if (flight == "JF203") return true;
        // Check only the fixed prefix lengths, followed by a decimal digit.
        for (var length = 3; length <= 8 && length < flight.Length; length++)
        {
            if (char.IsDigit(flight[length]) && flight.AsSpan(0, length) is
                "KANTO" or "CNV" or "CRVN" or "RCH" or "TATRA" or "PLUTO" or "NINJA" or "M0JO" or "MOJO"
                or "BLCAT" or "TORI" or "CKSTR" or "COSMO" or "C0SMO" or "FENIX" or "STLAS" or "DANDY"
                or "OLIVE" or "COBRA" or "FORTS" or "HARGR" or "MATBA" or "ELGAR" or "MRIET" or "UHAUL"
                or "SUMO" or "EUROC0PT" or "JGR" or "JFS" or "JFA" or "JFZ" or "SAM") return true;
        }
        return false;
    }

    private static bool IsGroundVehicleFlight(string flight)
    {
        // These vehicle names were observed with C2 in the source recordings.
        var prefixLength = flight.StartsWith("SISETU", StringComparison.Ordinal) ? 6
            : flight.StartsWith("DENKI", StringComparison.Ordinal) || flight.StartsWith("UNJYO", StringComparison.Ordinal) ? 5 : 0;
        return prefixLength > 0 && flight.Length > prefixLength && HasOnlyDigits(flight.AsSpan(prefixLength));
    }

    private static bool HasOnlyDigits(ReadOnlySpan<char> value)
    {
        foreach (var character in value)
            if (!char.IsDigit(character)) return false;
        return true;
    }

    private static bool IsGovernment(string flight, string reg)
    {
        if (flight == "JF203" || reg == "581218") return false;
        return reg is "801111" or "801112" || flight.StartsWith("CYGNUS", StringComparison.Ordinal)
            || flight.StartsWith("JAF", StringComparison.Ordinal)
            || (flight.StartsWith("JF", StringComparison.Ordinal) && flight.Length > 2 && char.IsAsciiDigit(flight[2]));
    }

    private static bool IsIcao(string value)
        => value.Length == 6 && value.All(char.IsAsciiHexDigit);

    private static Dictionary<string, Identity> LoadCatalog()
    {
        using var stream = typeof(JapanAircraftClassifier).Assembly.GetManifestResourceStream("Win_JapanMap.Data.aircraft-classification.json")
            ?? throw new InvalidOperationException("航空機分類データがありません。");
        return JsonSerializer.Deserialize<Catalog>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!
            .Identities.ToDictionary(a => a.Icao, StringComparer.OrdinalIgnoreCase);
    }
}
