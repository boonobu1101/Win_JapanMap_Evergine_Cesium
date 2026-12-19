using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using Win_AirMap.Models;

namespace Win_AirMap.Services;

public sealed partial class FlightAwareAirportScheduleParser
{
    public AirportScheduleSnapshot Parse(string html, DateTime now)
        => Parse(html, now, "RJTT");

    public AirportScheduleSnapshot Parse(string html, DateTime now, string airportCode)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            throw new ScheduleFetchException("parse error: empty FlightAware page");
        }

        var entries = new List<AirportScheduleEntry>();
        var normalizedAirportCode = NormalizeAirportCode(airportCode);
        entries.AddRange(ParseBoard(html, "arrivals", AirportScheduleDirection.Arrival, now, normalizedAirportCode));
        entries.AddRange(ParseBoard(html, "enroute", AirportScheduleDirection.Arrival, now, normalizedAirportCode));
        entries.AddRange(ParseBoard(html, "departures", AirportScheduleDirection.Departure, now, normalizedAirportCode));
        entries = entries
            .DistinctBy(entry => new
            {
                entry.FlightNumber,
                entry.Origin,
                entry.Destination,
                entry.Direction,
                entry.ScheduledTime,
                entry.EstimatedTime,
                entry.ActualTime
            })
            .ToList();

        if (entries.Count == 0)
        {
            throw new ScheduleFetchException("parse error: no arrivals/departures rows");
        }

        return new AirportScheduleSnapshot(
            entries,
            now,
            false,
            $"FlightAware OK: ARR {entries.Count(e => e.Direction == AirportScheduleDirection.Arrival)}, DEP {entries.Count(e => e.Direction == AirportScheduleDirection.Departure)}");
    }

    private static IEnumerable<AirportScheduleEntry> ParseBoard(
        string html,
        string boardType,
        AirportScheduleDirection direction,
        DateTime now,
        string airportCode)
    {
        var tableMatch = Regex.Match(
            html,
            $@"<table\b[^>]*data-type\s*=\s*[""']{Regex.Escape(boardType)}[""'][^>]*>(?<table>.*?)</table>",
            RegexOptions.IgnoreCase | RegexOptions.Singleline);
        if (!tableMatch.Success)
        {
            yield break;
        }

        foreach (Match rowMatch in RowRegex().Matches(tableMatch.Groups["table"].Value))
        {
            var rowHtml = rowMatch.Groups["row"].Value;
            var cells = CellRegex()
                .Matches(rowHtml)
                .Cast<Match>()
                .Select(match => match.Groups["cell"].Value)
                .ToArray();
            if (cells.Length < 4)
            {
                continue;
            }

            var flightNumber = ExtractFlightNumber(cells[0]);
            if (flightNumber.Length == 0)
            {
                continue;
            }

            var history = ExtractHistory(rowHtml);
            var route = ExtractRouteFromHistory(history, direction);
            var routeCellCode = ExtractAirportCode(cells[2]);
            var origin = direction == AirportScheduleDirection.Arrival
                ? FirstNonBlank(routeCellCode, route.Origin)
                : airportCode;
            var destination = direction == AirportScheduleDirection.Arrival
                ? airportCode
                : FirstNonBlank(routeCellCode, route.Destination);
            var times = cells
                .Skip(3)
                .Select(cell => ParseTime(cell, history.Date, now))
                .Where(time => time is not null)
                .Select(time => time!.Value)
                .ToArray();
            var scheduled = times.Length > 0 ? times[0] : (DateTime?)null;
            var estimated = times.Length > 1 ? times[^1] : scheduled;
            DateTime? actual = times.Length > 2 ? times[^1] : null;
            var airline = ExtractAirlineTitle(cells[0]);
            var type = StripHtml(cells[1]);
            var entry = new AirportScheduleEntry(
                flightNumber,
                airline,
                origin,
                destination,
                scheduled,
                estimated,
                actual,
                "",
                type,
                direction,
                now)
            {
                MatchKeys = FlightNumberNormalizer.BuildMatchKeys(flightNumber),
                DetailUrl = history.DetailUrl
            };
            yield return entry;
        }
    }

    private static string ExtractFlightNumber(string cell)
    {
        var match = Regex.Match(cell, @"/live/flight/(?<flight>[A-Z0-9]+)", RegexOptions.IgnoreCase);
        if (match.Success)
        {
            return match.Groups["flight"].Value.ToUpperInvariant();
        }

        return FlightNumberNormalizer.Normalize(StripHtml(cell));
    }

    private static (string Text, DateTime? Date, string DetailUrl) ExtractHistory(string rowHtml)
    {
        var urlMatch = Regex.Match(rowHtml, @"href\s*=\s*[""'](?<url>/live/flight/[^""']+/history/(?<date>\d{8})/[^""']+)[""']", RegexOptions.IgnoreCase);
        var match = urlMatch.Success
            ? urlMatch
            : Regex.Match(rowHtml, @"/history/(?<date>\d{8})/", RegexOptions.IgnoreCase);
        if (!match.Success)
        {
            return ("", null, "");
        }

        if (DateTime.TryParseExact(match.Groups["date"].Value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return (rowHtml, date, urlMatch.Success ? WebUtility.HtmlDecode(urlMatch.Groups["url"].Value) : "");
        }

        return (rowHtml, null, urlMatch.Success ? WebUtility.HtmlDecode(urlMatch.Groups["url"].Value) : "");
    }

    private static (string Origin, string Destination) ExtractRouteFromHistory((string Text, DateTime? Date, string DetailUrl) history, AirportScheduleDirection direction)
    {
        var match = Regex.Match(history.Text, @"/history/\d{8}/[^/]+/(?<origin>[A-Z0-9]{3,4})/(?<destination>[A-Z0-9]{3,4})", RegexOptions.IgnoreCase);
        if (!match.Success)
        {
            return ("", "");
        }

        return (match.Groups["origin"].Value.ToUpperInvariant(), match.Groups["destination"].Value.ToUpperInvariant());
    }

    private static string ExtractAirportCode(string cell)
    {
        var textMatch = Regex.Match(cell, @"<a\b[^>]*href\s*=\s*[""']/live/airport/[A-Z0-9]{3,4}[""'][^>]*>\s*(?<code>[A-Z0-9]{3})\s*</a>", RegexOptions.IgnoreCase);
        if (textMatch.Success)
        {
            return textMatch.Groups["code"].Value.ToUpperInvariant();
        }

        var match = Regex.Match(cell, @"/live/airport/(?<code>[A-Z0-9]{3,4})", RegexOptions.IgnoreCase);
        return match.Success ? match.Groups["code"].Value.ToUpperInvariant() : "";
    }

    private static string ExtractAirlineTitle(string cell)
    {
        var match = Regex.Match(cell, @"title\s*=\s*[""'](?<title>[^""']+)[""']", RegexOptions.IgnoreCase);
        if (!match.Success)
        {
            return "";
        }

        var title = WebUtility.HtmlDecode(match.Groups["title"].Value);
        var quoteIndex = title.IndexOf('"');
        return (quoteIndex > 0 ? title[..quoteIndex] : title).Trim();
    }

    private static DateTime? ParseTime(string cell, DateTime? dateFromHistory, DateTime now)
    {
        var text = StripHtml(cell).Replace('\u00a0', ' ');
        var match = Regex.Match(text, @"(?<hour>\d{1,2}):(?<minute>\d{2})\s*(?<ampm>[ap])?", RegexOptions.IgnoreCase);
        if (!match.Success)
        {
            return null;
        }

        var hour = int.Parse(match.Groups["hour"].Value, CultureInfo.InvariantCulture);
        var minute = int.Parse(match.Groups["minute"].Value, CultureInfo.InvariantCulture);
        var ampm = match.Groups["ampm"].Value.ToLowerInvariant();
        if (ampm == "p" && hour < 12)
        {
            hour += 12;
        }
        else if (ampm == "a" && hour == 12)
        {
            hour = 0;
        }

        var date = (dateFromHistory ?? now).Date;
        var parsed = date.AddHours(hour).AddMinutes(minute);
        while ((parsed - now).TotalHours > 12)
        {
            parsed = parsed.AddDays(-1);
        }
        while ((now - parsed).TotalHours > 12)
        {
            parsed = parsed.AddDays(1);
        }

        return parsed;
    }

    private static string StripHtml(string html)
    {
        var withoutTags = Regex.Replace(html, "<.*?>", " ", RegexOptions.Singleline);
        var decoded = WebUtility.HtmlDecode(withoutTags);
        return Regex.Replace(decoded, @"\s+", " ").Trim();
    }

    private static string FirstNonBlank(params string[] values)
    {
        return values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? "";
    }

    private static string NormalizeAirportCode(string airportCode)
    {
        var normalized = (airportCode ?? "").Trim().ToUpperInvariant();
        if (normalized.Length is < 3 or > 4 || normalized.Any(character => !char.IsAsciiLetterOrDigit(character)))
        {
            throw new ScheduleFetchException("parse error: invalid airport code");
        }

        return normalized;
    }

    [GeneratedRegex(@"<tr\b[^>]*class\s*=\s*[""'][^""']*smallrow[^""']*[""'][^>]*>(?<row>.*?)</tr>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex RowRegex();

    [GeneratedRegex(@"<td\b[^>]*>(?<cell>.*?)</td>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex CellRegex();
}
