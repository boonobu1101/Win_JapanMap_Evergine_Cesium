using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Win_AirMap.Models;

namespace Win_AirMap.Services;

public static class AircraftVisibilityPreFilter
{
    private static readonly ConcurrentDictionary<string, Regex?> RegexCache = new(StringComparer.Ordinal);
    private static long _nextRegexTimeoutLogAt;

    // These fixed patterns match a bounded number of characters.
    private static readonly Regex MilitaryOrGovernmentFlightRegex = new(
        @"^(?:KANTO|CNV|CRVN|RCH|TATRA|PLUTO|NINJA|M0JO|MOJO|BLCAT|TORI|CKSTR|COSMO|C0SMO|FENIX|STLAS|DANDY|OLIVE|COBRA|FORTS|HARGR|MATBA|ELGAR|MRIET|UHAUL|SUMO|EUROC0PT|JGR)",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase,
        Regex.InfiniteMatchTimeout);

    // Only the current list is appended to the default type filter.
    internal static IReadOnlyList<string> FixedWingBlockTypeCodes { get; } = Array.AsReadOnly<string>(
    [
        "C30J", "C130", "C17", "C5M", "KC2", "K35R", "P1", "P8", "R135", "E767", "V22",
        "C525", "E135", "F900", "E35L", "C700", "C680", "H25B", "LJ60",
        "GA5C", "GA6C", "GA7C", "GA8C", "PA27", "SR20", "TBM7", "T206", "DA42", "BE36", "BE58",
        "BT36", "G109", "GLIM", "US2"
    ]);

    // Old JapanMap/AirMap profiles included these civil types automatically.
    // Keep the existing switch semantics for an explicit fixed-wing exclusion.
    internal static IReadOnlyList<string> LegacyCivilBlockTypeCodes { get; } = Array.AsReadOnly<string>(
    [
        "C68A", "B762", "B350", "B190", "BE20", "C560", "D228", "C208", "F2TH", "C510", "DA40", "C25A"
    ]);
    private static readonly HashSet<string> FixedWingBlockTypes =
        new(FixedWingBlockTypeCodes.Concat(LegacyCivilBlockTypeCodes), StringComparer.Ordinal);
    private static readonly Regex MilitaryRegistrationRegex = new(
        @"^\d{6}$",
        RegexOptions.CultureInvariant,
        Regex.InfiniteMatchTimeout);

    // One entry per aircraft, protected by the repository's state lock. Rule
    // edits and identity changes invalidate the result even between polls.
    internal readonly record struct Inputs(string Flight, string Company, string Type, string Icao,
        string Registration, bool Military, bool Wildcards, bool Broad,
        string TypePattern, string Registrations, string StrictPattern, string BroadPattern, string Special);

    internal static AircraftVisibilityPreFilterResult EvaluateSnapshot(
        AircraftState state, string flight, string company, string icao, AppSettings settings)
    {
        var input = new Inputs(flight, company, state.TypeCode, icao, state.Reg,
            settings.GovernmentMilitaryAircraftBlockEnableBit, settings.EnableHelicopterRegistrationWildcardBlock,
            settings.EnableBroadHelicopterBlock, settings.HelicopterTypeCodeRegex,
            settings.HelicopterRegistrationWildcardPatterns, settings.HelicopterBlockRegexStrict,
            settings.HelicopterBlockRegexBroad, settings.SpecialAircraftRegex);
        if (state.FilterInputs != input)
        {
            state.FilterResult = Evaluate(state, flight, company, state.TypeCode, icao, settings);
            state.FilterInputs = input;
        }
        return state.FilterResult;
    }

    public static AircraftVisibilityPreFilterResult Evaluate(
        AircraftState state,
        string flight,
        string companyText,
        string typeCode,
        string icao,
        AppSettings settings)
    {
        var normalizedFlight = Normalize(flight);
        var normalizedRegistration = Normalize(state.Reg);
        // JF203 / 58-1218 is a JASDF tanker, not a government VIP aircraft.
        var isJapanMilitaryException = JapanGovernmentAircraftPolicy.IsNormalizedMilitaryException(normalizedFlight, normalizedRegistration);
        var isJapanGovernmentAircraft = JapanGovernmentAircraftPolicy.IsNormalizedGovernmentAircraft(normalizedFlight, normalizedRegistration);
        var normalizedTypeCode = Normalize(typeCode);
        if (!string.IsNullOrWhiteSpace(normalizedTypeCode)
            && MatchesAny(nameof(settings.HelicopterTypeCodeRegex), settings.HelicopterTypeCodeRegex, [normalizedTypeCode])
            && (!FixedWingBlockTypes.Contains(normalizedTypeCode)
                || (settings.GovernmentMilitaryAircraftBlockEnableBit && !isJapanGovernmentAircraft)))
        {
            return AircraftVisibilityPreFilterResult.Hide;
        }

        if (settings.GovernmentMilitaryAircraftBlockEnableBit
            && !isJapanGovernmentAircraft
            && (isJapanMilitaryException
                || MilitaryOrGovernmentFlightRegex.IsMatch(normalizedFlight)
                || MilitaryRegistrationRegex.IsMatch(normalizedRegistration)))
        {
            return AircraftVisibilityPreFilterResult.Hide;
        }
        if (settings.EnableHelicopterRegistrationWildcardBlock
            && MatchesAnyRegistrationWildcard(settings.HelicopterRegistrationWildcardPatterns, state.Reg))
        {
            return AircraftVisibilityPreFilterResult.Hide;
        }

        var allCandidates = DistinctNonEmptyCandidates(normalizedRegistration, normalizedFlight,
            Normalize(companyText), Normalize(icao), Normalize(state.Key));
        if (MatchesAny(nameof(settings.HelicopterBlockRegexStrict), settings.HelicopterBlockRegexStrict, allCandidates))
        {
            return AircraftVisibilityPreFilterResult.Hide;
        }

        if (settings.EnableBroadHelicopterBlock
            && MatchesAny(nameof(settings.HelicopterBlockRegexBroad), settings.HelicopterBlockRegexBroad, allCandidates))
        {
            return AircraftVisibilityPreFilterResult.Hide;
        }

        if (isJapanGovernmentAircraft || MatchesAny(nameof(settings.SpecialAircraftRegex), settings.SpecialAircraftRegex, allCandidates))
        {
            return AircraftVisibilityPreFilterResult.ForceShow;
        }

        return AircraftVisibilityPreFilterResult.Continue;
    }

    public static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "";
        }

        return value
            .Trim()
            .ToUpperInvariant()
            .Replace(" ", "", StringComparison.Ordinal)
            .Replace("-", "", StringComparison.Ordinal)
            .Replace(".", "", StringComparison.Ordinal)
            .Replace("_", "", StringComparison.Ordinal)
            .Replace("/", "", StringComparison.Ordinal);
    }

    private static IReadOnlyList<string> DistinctNonEmptyCandidates(params string[] values)
    {
        return values
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    private static bool MatchesAny(string rule, string regexPattern, IEnumerable<string> candidates)
    {
        var regex = GetRegex(regexPattern);
        if (regex is null) return false;

        foreach (var candidate in candidates)
        {
            try
            {
                if (regex.IsMatch(candidate)) return true;
            }
            catch (RegexMatchTimeoutException)
            {
                // Keep checking the other fields and rules when one test times out.
                var now = Environment.TickCount64;
                var nextLogAt = Volatile.Read(ref _nextRegexTimeoutLogAt);
                if (now >= nextLogAt
                    && Interlocked.CompareExchange(ref _nextRegexTimeoutLogAt, now + 60_000, nextLogAt) == nextLogAt)
                {
                    System.Diagnostics.Trace.TraceWarning("Aircraft filter regex timeout: {0}, input length {1}.", rule, candidate.Length);
                }
            }
        }
        return false;
    }

    private static bool MatchesAnyRegistrationWildcard(string wildcardPatterns, string? registration)
    {
        var normalizedRegistration = Normalize(registration);
        if (normalizedRegistration.Length == 0)
        {
            return false;
        }

        return SplitWildcardPatterns(wildcardPatterns)
            .Any(pattern => MatchesRegistrationWildcard(pattern, normalizedRegistration));
    }

    private static IEnumerable<string> SplitWildcardPatterns(string? wildcardPatterns)
    {
        if (string.IsNullOrWhiteSpace(wildcardPatterns))
        {
            yield break;
        }

        foreach (var value in wildcardPatterns.Split(
            [';', ',', '\r', '\n', '\t', ' '],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var pattern = NormalizeWildcardPattern(value);
            if (pattern.Length > 0)
            {
                yield return pattern;
            }
        }
    }

    private static string NormalizeWildcardPattern(string value)
    {
        return new string((value ?? "")
            .Trim()
            .ToUpperInvariant()
            .Where(c => char.IsAsciiLetterOrDigit(c) || c is '*' or '?')
            .ToArray());
    }

    private static bool MatchesRegistrationWildcard(string pattern, string normalizedRegistration)
    {
        if (pattern.Length != normalizedRegistration.Length)
        {
            return false;
        }

        for (var i = 0; i < pattern.Length; i++)
        {
            var patternChar = pattern[i];
            if (patternChar is '*' or '?')
            {
                if (!char.IsAsciiLetterOrDigit(normalizedRegistration[i]))
                {
                    return false;
                }

                continue;
            }

            if (patternChar != normalizedRegistration[i])
            {
                return false;
            }
        }

        return true;
    }

    private static Regex? GetRegex(string regexPattern)
    {
        if (string.IsNullOrWhiteSpace(regexPattern))
        {
            return null;
        }

        return RegexCache.GetOrAdd(regexPattern, pattern =>
        {
            try
            {
                return new Regex(
                    pattern,
                    RegexOptions.CultureInvariant | RegexOptions.IgnoreCase,
                    TimeSpan.FromMilliseconds(80));
            }
            catch (ArgumentException)
            {
                return null;
            }
        });
    }
}
