using System.IO;
using System.Text.Json;

namespace Win_JapanMap.Services;

internal sealed class Fr24BrowserStartupSettings
{
    public string TargetUrl { get; set; } = "https://www.flightradar24.com/35.46,139.96/10";
    public int? WindowWidth { get; set; }
    public int? WindowHeight { get; set; }
    public int? WindowLeft { get; set; }
    public int? WindowTop { get; set; }

    internal static string GetPath(string profilePath)
        => Path.Combine(Directory.GetParent(Path.GetFullPath(profilePath))!.FullName, "browser-startup.json");

    internal static Fr24BrowserStartupSettings Load(string profilePath)
    {
        var path = GetPath(profilePath);
        if (!File.Exists(path)) return new();
        var settings = JsonSerializer.Deserialize<Fr24BrowserStartupSettings>(File.ReadAllText(path)) ?? new();
        if (!Uri.TryCreate(settings.TargetUrl, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !string.Equals(uri.Host, "www.flightradar24.com", StringComparison.OrdinalIgnoreCase))
            throw new JsonException("FR24起動URLは https://www.flightradar24.com/ を指定してください。");
        return settings;
    }

    internal IEnumerable<string> BuildArguments()
    {
        yield return $"--target={TargetUrl}";
        if (WindowWidth is >= 320 and <= 32768 && WindowHeight is >= 240 and <= 32768)
        {
            yield return $"--window-width={WindowWidth}";
            yield return $"--window-height={WindowHeight}";
        }
        if (WindowLeft.HasValue && WindowTop.HasValue)
        {
            yield return $"--window-left={WindowLeft}";
            yield return $"--window-top={WindowTop}";
        }
    }
}
