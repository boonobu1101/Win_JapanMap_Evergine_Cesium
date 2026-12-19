namespace Win_AirMap.Services;

// Identity rules ported from Win_AirMap; shared by live and recorded-data filtering.
internal static class JapanGovernmentAircraftPolicy
{
    internal static bool IsNormalizedMilitaryException(string flight, string registration)
        => flight == "JF203" || registration == "581218";

    internal static bool IsGovernmentAircraft(string? flight, string? registration)
        => IsNormalizedGovernmentAircraft(
            AircraftVisibilityPreFilter.Normalize(flight), AircraftVisibilityPreFilter.Normalize(registration));

    internal static bool IsNormalizedGovernmentAircraft(string flight, string registration)
    {
        if (IsNormalizedMilitaryException(flight, registration)) return false;
        var hasJfSuffix = flight.StartsWith("JF", StringComparison.Ordinal) && flight.Length > 2;
        if (hasJfSuffix && char.IsAsciiLetter(flight[2])) return false;
        return (hasJfSuffix && flight.AsSpan(2).IndexOfAnyExcept("ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789") < 0)
            || flight.StartsWith("JAF", StringComparison.Ordinal)
            || flight.StartsWith("CYGNUS", StringComparison.Ordinal)
            || registration is "801111" or "801112";
    }
}
