using System.Net;
using System.Text.RegularExpressions;

namespace Win_AirMap.Services;

public sealed class FlightAwareFlightDetailParser
{
    public FlightAwareAircraftIdentity ParseAircraftIdentity(string html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return FlightAwareAircraftIdentity.Empty;
        }

        var registration = FirstNormalizedRegistration(
            ExtractJsonValue(html, "tail"),
            ExtractJsonValue(html, "registration"),
            ExtractDataAttribute(html, "reg"),
            ExtractRegistrationLink(html));
        var icaoHex = FirstNormalizedIcaoHex(
            ExtractJsonValue(html, "hexid"),
            ExtractJsonValue(html, "hex"),
            ExtractJsonValue(html, "icao24"),
            ExtractDataAttribute(html, "hexid"),
            ExtractDataAttribute(html, "hex"));

        return new FlightAwareAircraftIdentity(registration, icaoHex);
    }

    private static string FirstNormalizedRegistration(params string[] values)
    {
        foreach (var value in values)
        {
            var normalized = AircraftIdentityNormalizer.NormalizeRegistration(value);
            if (IsLikelyRegistration(normalized))
            {
                return normalized;
            }
        }

        return "";
    }

    private static bool IsLikelyRegistration(string value)
    {
        return value.Length is >= 2 and <= 12;
    }

    private static string FirstNormalizedIcaoHex(params string[] values)
    {
        foreach (var value in values)
        {
            var normalized = AircraftIdentityNormalizer.NormalizeIcaoHex(value);
            if (normalized.Length > 0)
            {
                return normalized;
            }
        }

        return "";
    }

    private static string ExtractJsonValue(string html, string key)
    {
        var match = Regex.Match(
            html,
            $@"""{Regex.Escape(key)}""\s*:\s*""(?<value>[^""]+)""",
            RegexOptions.IgnoreCase | RegexOptions.Singleline);
        return match.Success ? WebUtility.HtmlDecode(match.Groups["value"].Value) : "";
    }

    private static string ExtractDataAttribute(string html, string name)
    {
        var match = Regex.Match(
            html,
            $@"data-{Regex.Escape(name)}\s*=\s*[""'](?<value>[^""']+)[""']",
            RegexOptions.IgnoreCase | RegexOptions.Singleline);
        return match.Success ? WebUtility.HtmlDecode(match.Groups["value"].Value) : "";
    }

    private static string ExtractRegistrationLink(string html)
    {
        var match = Regex.Match(
            html,
            @"""registration""\s*:\s*""/live/flight/(?<value>[^/""']+)/history/",
            RegexOptions.IgnoreCase | RegexOptions.Singleline);
        return match.Success ? WebUtility.HtmlDecode(match.Groups["value"].Value) : "";
    }
}

public sealed record FlightAwareAircraftIdentity(string Registration, string IcaoHex)
{
    public static FlightAwareAircraftIdentity Empty { get; } = new("", "");

    public bool HasIdentity => Registration.Length > 0 || IcaoHex.Length > 0;
}
