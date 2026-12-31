// Aircraft classification from Win_AirMap_Evergine a5bfb23, retaining the FR24 fallback.
using System.Text.RegularExpressions;
using Win_AirMap.Models;
using Win_AirMap.Services;

namespace Win_JapanMap.Aircraft;

public static class AircraftType3DModelResolver
{
    public const string LegacyShapeKey = "legacy";
    // Preserve the original stand-in for types without their own four-engine mesh.
    internal const string LegacyWidebodyKey = "legacy-widebody";
    public const string GenericAirlinerShapeKey = "generic-airliner";

    private static readonly IReadOnlyDictionary<string, string> ShapeByTypeCode =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["B738"] = "b737-800",
            ["B737"] = "b737-800",
            ["B739"] = "b737-800",
            ["B38M"] = "b737-max8",
            ["B39M"] = "b737-max8",
            ["A320"] = "a320ceo",
            ["A20N"] = "a320neo",
            ["A321"] = "a321ceo",
            ["A21N"] = "a321neo",
            ["E190"] = "e190",
            ["DH8D"] = "e190",
            ["B763"] = "b767-300er",
            ["A306"] = "b767-300er",
            ["A333"] = "a330-300",
            ["A332"] = "a330-300",
            ["A339"] = "a330-300",
            // The orbit selector also accepts family-only reports. Use one
            // representative mesh without rewriting the received type or label.
            ["A350"] = "a350-900",
            ["B777"] = "b777-300er",
            ["B787"] = "b787-9",
            ["A359"] = "a350-900",
            ["A35K"] = "a350-1000",
            ["B772"] = "b777-200",
            ["B773"] = "b777-300",
            ["B77L"] = "b777f",
            ["B77W"] = "b777-300er",
            ["B744"] = LegacyWidebodyKey,
            ["B748"] = LegacyWidebodyKey,
            ["A388"] = LegacyWidebodyKey,
            ["BLCF"] = LegacyWidebodyKey,
            ["B788"] = "b787-8",
            ["B789"] = "b787-9",
            ["B78X"] = "b787-10",
            ["HDJT"] = "global-6000",
            ["D228"] = "global-6000",
            ["GL7T"] = "global-6000",
            ["GLEX"] = "global-6000",
            ["C25C"] = "global-6000",
            ["C172"] = "global-6000",
            ["C208"] = "global-6000",
            ["C25A"] = "global-6000",
            ["C510"] = "global-6000",
            ["CL60"] = "global-6000",
            ["DA40"] = "global-6000",
            ["GLF4"] = "global-6000",
            ["GLF6"] = "global-6000",
            ["PC24"] = "global-6000"
        };

    private static readonly IReadOnlyDictionary<string, string> HelicopterNames =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["AS50"] = "H125",
            ["AS65"] = "AS365",
            ["EC25"] = "H225",
            ["EC35"] = "H135",
            ["EC45"] = "H145",
            ["B505"] = "Bell 505",
            ["B430"] = "Bell 430",
            ["B407"] = "Bell 407",
            ["B06"] = "Bell 206",
            ["A139"] = "AW139",
            ["AW139"] = "AW139",
            ["AW109"] = "AW109",
            ["R22"] = "R22",
            ["R44"] = "R44",
            ["R66"] = "R66",
            ["S76"] = "S-76",
            ["BK17"] = "BK117",
            ["H60"] = "H-60"
        };

    private static readonly HashSet<string> PreserveLegacyTypeCodes =
    [
        "C30J",
        "P1",
        "BE20",
        "B190",
        "C130",
        "C68A",
        "KC2",
        "B350",
        "B762",
        "C560",
        "C5M"
    ];

    private static readonly Regex MilitaryOrGovernmentFlightRegex = new(
        @"^(?:JF|JAF|CYGNUS|KANTO|CNV|CRVN|RCH|TATRA|PLUTO|NINJA|M0JO|BLCAT|TORI|CKSTR)",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase,
        Regex.InfiniteMatchTimeout);

    private static readonly Regex JapanMilitaryRegistrationRegex = new(
        @"^\d{2}-\d{4}$",
        RegexOptions.CultureInvariant,
        Regex.InfiniteMatchTimeout);

    public static string ResolveShapeKey(string? typeCode)
    {
        var normalized = Normalize(typeCode);
        return ShapeByTypeCode.TryGetValue(normalized, out var shapeKey)
            ? shapeKey
            : LegacyShapeKey;
    }

    public static bool IsHelicopterType(string? typeCode)
        => HelicopterNames.ContainsKey(Normalize(typeCode));

    internal static AircraftRenderingPresentation ResolvePresentation(
        string? typeCode,
        string? flight,
        string? registration,
        string? companyText,
        bool isGround,
        bool enableTypeSpecific3DModels,
        bool forceShow,
        bool useGenericAirlinerWhenTypeMissing = false)
    {
        var legacyAirlineType = AirlineClassifier.Classify(flight, companyText, isGround);
        if (!enableTypeSpecific3DModels)
        {
            return new AircraftRenderingPresentation(
                legacyAirlineType,
                AircraftMeshFactory.GetProfile(legacyAirlineType, isGround),
                AircraftMeshFactory.GetModelKey(legacyAirlineType, isGround),
                LegacyShapeKey,
                UsesTypeSpecific3DModel: false,
                IsHelicopterLabelOnly: false);
        }

        var isHelicopterLabelOnly = IsHelicopterType(typeCode);
        var preserveLegacyFixedWing = ShouldPreserveLegacyFixedWing(
            typeCode, flight, registration, forceShow, out var modelType);
        var aircraftShapeKey = !isHelicopterLabelOnly && !preserveLegacyFixedWing
            ? ResolveShapeKey(modelType)
            : LegacyShapeKey;
        // FR24's relay feed has no type code. Keep the type unknown, but use the
        // ported parametric airliner mesh instead of the old arrow-shaped model.
        var usesGenericAirliner3DModel = useGenericAirlinerWhenTypeMissing
            && string.IsNullOrWhiteSpace(typeCode) && !isHelicopterLabelOnly && !preserveLegacyFixedWing;
        if (usesGenericAirliner3DModel) aircraftShapeKey = GenericAirlinerShapeKey;
        var usesTypeSpecific3DModel = !string.Equals(
            aircraftShapeKey,
            LegacyShapeKey,
            StringComparison.Ordinal) && !usesGenericAirliner3DModel;
        var usesAirliner3DModel = usesTypeSpecific3DModel || usesGenericAirliner3DModel;
        var airlineType = usesAirliner3DModel
            ? AirlineClassifier.Classify(flight, companyText, isGround: false)
            : legacyAirlineType;
        var visualProfile = usesAirliner3DModel
            ? AircraftVisualProfileFactory.Create(airlineType)
            : AircraftMeshFactory.GetProfile(airlineType, isGround);
        var aircraftModelKey = usesAirliner3DModel
            ? AircraftMeshFactory.GetTypeSpecificModelKey(airlineType, aircraftShapeKey)
            : AircraftMeshFactory.GetModelKey(airlineType, isGround);

        return new AircraftRenderingPresentation(
            airlineType,
            visualProfile,
            aircraftModelKey,
            aircraftShapeKey,
            usesTypeSpecific3DModel,
            isHelicopterLabelOnly,
            usesGenericAirliner3DModel);
    }

    public static IReadOnlyDictionary<string, string> HelicopterDisplayNames => HelicopterNames;

    public static string ResolveHelicopterName(string? typeCode)
    {
        var normalized = Normalize(typeCode);
        return HelicopterNames.TryGetValue(normalized, out var name)
            ? name
            : normalized;
    }

    public static bool ShouldPreserveLegacyFixedWing(
        string? typeCode,
        string? flight,
        string? registration,
        bool forceShow)
        => ShouldPreserveLegacyFixedWing(typeCode, flight, registration, forceShow, out _);

    private static bool ShouldPreserveLegacyFixedWing(
        string? typeCode, string? flight, string? registration, bool forceShow, out string modelType)
    {
        modelType = Normalize(typeCode);
        // Only override a reported 777 for the Japanese government aircraft.
        if (modelType is "B772" or "B773" or "B77L" or "B77W" or "B778" or "B779"
                or "B777" or "777" or "77W" or "B777300ER" or "777300ER" or "BOEING777300ER" or "BOEING777"
            && !Normalize(flight).StartsWith("JAFL", StringComparison.Ordinal)
            && JapanGovernmentAircraftPolicy.IsGovernmentAircraft(flight, registration))
        {
            modelType = "B77W";
            return false;
        }

        if (forceShow)
        {
            return true;
        }

        if (PreserveLegacyTypeCodes.Contains(modelType))
        {
            return true;
        }

        var normalizedFlight = Normalize(flight);
        var normalizedRegistration = (registration ?? "").Trim().ToUpperInvariant();
        return MilitaryOrGovernmentFlightRegex.IsMatch(normalizedFlight)
            || JapanMilitaryRegistrationRegex.IsMatch(normalizedRegistration)
            || normalizedRegistration is "169792" or "JA008G";
    }

    private static string Normalize(string? value)
        => AircraftVisibilityPreFilter.Normalize(value);
}

internal sealed record AircraftRenderingPresentation(
    AirlineType AirlineType,
    AircraftVisualProfile VisualProfile,
    string AircraftModelKey,
    string AircraftShapeKey,
    bool UsesTypeSpecific3DModel,
    bool IsHelicopterLabelOnly,
    bool UsesGenericAirliner3DModel = false)
{
    public bool UsesAirliner3DModel => UsesTypeSpecific3DModel || UsesGenericAirliner3DModel;
}
