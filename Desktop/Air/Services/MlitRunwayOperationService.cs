using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;

namespace Win_AirMap.Services;

public enum MlitLandingRunwayCameraGroup
{
    Unknown,
    Ldg22_23,
    Ldg16L_16R,
    Ldg34L_34R,
    Ldg34R
}

public sealed record MlitRunwayOperation(
    string TimeText,
    DateTime? Time,
    string ApproachProcedure,
    IReadOnlyList<string> LandingRunways,
    IReadOnlyList<string> LandingPhysicalRunways,
    IReadOnlyList<string> DepartureRunways,
    string CourseCode,
    string RawLine);

public sealed class MlitRunwayOperationClient
{
    public const string DefaultUrl = "https://www.ntrack.mlit.go.jp/NtrackTop/show";

    private const string RunwayToken = @"[0-9]{2}[LRC]?";
    private static readonly Regex RowRegex = new(
        $@"(?<time>\d{{4}}/\d{{2}}/\d{{2}}\s+\d{{2}}:\d{{2}})\s+" +
        $@"(?<procedure>.*?)\s+" +
        $@"LDG\s+RWY\s+(?<landing>{RunwayToken}(?:/{RunwayToken})*)\s+" +
        $@"DEP\s+RWY\s+(?<departure>{RunwayToken}(?:/{RunwayToken})*)" +
        @"(?:\s+(?<course_code>[a-z0-9]+))?",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly IReadOnlyDictionary<string, string> RunwayToPhysical = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["16R"] = "A滑走路",
        ["34L"] = "A滑走路",
        ["04"] = "B滑走路",
        ["22"] = "B滑走路",
        ["16L"] = "C滑走路",
        ["34R"] = "C滑走路",
        ["05"] = "D滑走路",
        ["23"] = "D滑走路"
    };

    private readonly HttpClient _httpClient;

    public MlitRunwayOperationClient()
        : this(new HttpClient { Timeout = TimeSpan.FromSeconds(15) })
    {
    }

    public MlitRunwayOperationClient(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<MlitRunwayOperation> FetchCurrentOperationAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, DefaultUrl);
        request.Headers.UserAgent.ParseAdd("haneda-airmap-runway-checker/1.0");
        using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        var html = DecodeContent(bytes, response.Content.Headers.ContentType?.CharSet);
        return ParseHtml(html);
    }

    public static MlitRunwayOperation ParseHtml(string html)
        => ParseText(ExtractText(html))
           ?? throw new InvalidOperationException("LDG RWY を含む運用履歴行が見つかりませんでした。");

    public static MlitRunwayOperation? ParseText(string text)
    {
        var target = text ?? "";
        var historyPosition = target.IndexOf("更新履歴", StringComparison.Ordinal);
        if (historyPosition >= 0)
        {
            target = target[historyPosition..];
        }

        foreach (var line in target.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var match = RowRegex.Match(line);
            if (match.Success)
            {
                return CreateOperation(match, line);
            }
        }

        var flat = Regex.Replace(target, @"\s+", " ");
        var flatMatch = RowRegex.Match(flat);
        return flatMatch.Success ? CreateOperation(flatMatch, flatMatch.Value) : null;
    }

    public static MlitLandingRunwayCameraGroup ClassifyLandingRunways(IEnumerable<string> runways)
    {
        var normalized = runways
            .Select(runway => runway.Trim().ToUpperInvariant())
            .Where(runway => runway.Length > 0)
            .Order(StringComparer.Ordinal)
            .ToArray();
        var key = string.Join("/", normalized);

        return key switch
        {
            "22/23" => MlitLandingRunwayCameraGroup.Ldg22_23,
            "16L/16R" => MlitLandingRunwayCameraGroup.Ldg16L_16R,
            "34L/34R" => MlitLandingRunwayCameraGroup.Ldg34L_34R,
            "34R" => MlitLandingRunwayCameraGroup.Ldg34R,
            _ => MlitLandingRunwayCameraGroup.Unknown
        };
    }

    public static string GetGroupDisplayName(MlitLandingRunwayCameraGroup group)
        => group switch
        {
            MlitLandingRunwayCameraGroup.Ldg22_23 => "LDG RWY 22/23",
            MlitLandingRunwayCameraGroup.Ldg16L_16R => "LDG RWY 16L/16R",
            MlitLandingRunwayCameraGroup.Ldg34L_34R => "LDG RWY 34L/34R",
            MlitLandingRunwayCameraGroup.Ldg34R => "LDG RWY 34R",
            _ => "LDG RWY unknown"
        };

    private static MlitRunwayOperation CreateOperation(Match match, string rawLine)
    {
        var landing = SplitRunways(match.Groups["landing"].Value);
        var departure = SplitRunways(match.Groups["departure"].Value);
        var timeText = match.Groups["time"].Value;
        DateTime? time = DateTime.TryParseExact(
            timeText,
            "yyyy/MM/dd HH:mm",
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeLocal,
            out var parsed)
            ? parsed
            : null;

        return new MlitRunwayOperation(
            timeText,
            time,
            match.Groups["procedure"].Value.Trim(),
            landing,
            landing.Select(runway => RunwayToPhysical.TryGetValue(runway, out var physical) ? physical : "不明").ToArray(),
            departure,
            match.Groups["course_code"].Value.Trim(),
            rawLine.Trim());
    }

    private static string[] SplitRunways(string value)
        => value.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(runway => runway.ToUpperInvariant())
            .ToArray();

    private static string ExtractText(string html)
    {
        var text = Regex.Replace(html ?? "", @"(?is)<(script|style).*?</\1>", "\n");
        text = Regex.Replace(text, @"(?i)<br\s*/?>", "\n");
        text = Regex.Replace(text, @"(?i)</(div|p|tr|li|table|tbody|thead|h[1-6])>", "\n");
        text = Regex.Replace(text, @"<[^>]+>", " ");
        text = WebUtility.HtmlDecode(text);
        text = Regex.Replace(text, @"[ \t\r\f\v]+", " ");
        text = Regex.Replace(text, @" *\n+ *", "\n");
        return text.Trim();
    }

    private static string DecodeContent(byte[] bytes, string? charset)
    {
        if (!string.IsNullOrWhiteSpace(charset))
        {
            try
            {
                return Encoding.GetEncoding(charset.Trim('"')).GetString(bytes);
            }
            catch (ArgumentException)
            {
            }
        }

        try
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.UTF8.GetString(bytes);
        }
    }
}
