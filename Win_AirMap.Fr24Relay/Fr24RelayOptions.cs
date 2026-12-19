namespace Win_AirMap.Fr24Relay;

public sealed class Fr24RelayOptions
{
    public string ListenUrl { get; init; } = "http://127.0.0.1:8789";
    public string TargetUrl { get; init; } = "https://www.flightradar24.com/35.46,139.96/10";
    public string ChromeProfilePath { get; init; } = @"D:\_codex\Win_AirMap\Fr24Relay\ChromeProfile";
    public int CdpPort { get; init; } = 9222;
    public bool LaunchChrome { get; init; } = true;
    public bool NavigateTarget { get; init; } = true;
    public int ReloadWhenStaleSeconds { get; init; } = 180;
    public int WindowWidth { get; init; }
    public int WindowHeight { get; init; }
    public int? WindowLeft { get; init; }
    public int? WindowTop { get; init; }

    public static Fr24RelayOptions FromArgs(string[] args)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var arg in args)
        {
            if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                continue;
            }

            var index = arg.IndexOf('=', StringComparison.Ordinal);
            if (index < 0)
            {
                values[arg[2..]] = "true";
            }
            else
            {
                values[arg[2..index]] = arg[(index + 1)..];
            }
        }

        var options = new Fr24RelayOptions();
        return new Fr24RelayOptions
        {
            ListenUrl = Get(values, "listen", options.ListenUrl),
            TargetUrl = Get(values, "target", options.TargetUrl),
            ChromeProfilePath = Get(values, "profile", options.ChromeProfilePath),
            CdpPort = GetInt(values, "cdp-port", options.CdpPort),
            LaunchChrome = GetBool(values, "launch-chrome", !values.ContainsKey("no-launch-chrome") && options.LaunchChrome),
            NavigateTarget = GetBool(values, "navigate", options.NavigateTarget),
            ReloadWhenStaleSeconds = GetInt(values, "reload-when-stale-seconds", options.ReloadWhenStaleSeconds),
            WindowWidth = GetInt(values, "window-width", 0),
            WindowHeight = GetInt(values, "window-height", 0),
            WindowLeft = GetNullableInt(values, "window-left"),
            WindowTop = GetNullableInt(values, "window-top")
        };
    }

    private static string Get(IReadOnlyDictionary<string, string> values, string key, string fallback)
        => values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : fallback;

    private static int GetInt(IReadOnlyDictionary<string, string> values, string key, int fallback)
        => values.TryGetValue(key, out var value) && int.TryParse(value, out var parsed) ? parsed : fallback;

    private static int? GetNullableInt(IReadOnlyDictionary<string, string> values, string key)
        => values.TryGetValue(key, out var value) && int.TryParse(value, out var parsed) ? parsed : null;

    private static bool GetBool(IReadOnlyDictionary<string, string> values, string key, bool fallback)
    {
        if (!values.TryGetValue(key, out var value))
        {
            return fallback;
        }

        return value.Equals("true", StringComparison.OrdinalIgnoreCase) ||
               value.Equals("1", StringComparison.OrdinalIgnoreCase) ||
               value.Equals("yes", StringComparison.OrdinalIgnoreCase) ||
               value.Equals("on", StringComparison.OrdinalIgnoreCase);
    }
}
