using System.IO;
using System.Reflection;
using System.Text.Json;
using Win_AirMap.Models;

namespace Win_JapanMap.Services;

internal static class LandingAltitudeProfileCatalog
{
    private const double DefaultSlopeFtPerNm = 353.5;
    private static readonly Lazy<LandingAltitudeProfiles> Profiles = new(Load);
    private static readonly Lazy<Dictionary<string, LandingRunway[]>> LandingRunways = new(LoadRunways);

    internal static IReadOnlyList<LandingRunway> RunwaysFor(string airportCode)
        => LandingRunways.Value.TryGetValue(airportCode, out var runways) ? runways : [];

    private static Dictionary<string, LandingRunway[]> LoadRunways()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(
            "Win_JapanMap.Data.landing-runways.json")
            ?? throw new FileNotFoundException("着陸補正用の滑走路データがありません。");
        return JsonSerializer.Deserialize<Dictionary<string, LandingRunway[]>>(stream) ?? [];
    }

    internal static double SlopeFor(string airportCode)
    {
        var profiles = Profiles.Value;
        return profiles.Airports.TryGetValue((airportCode ?? "").Trim(), out var slope)
            && double.IsFinite(slope) && slope is >= 200 and <= 500
                ? slope
                : profiles.GlobalSlopeFtPerNm;
    }

    private static LandingAltitudeProfiles Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(
            "Win_JapanMap.Data.landing-altitude-profiles.json")
            ?? throw new FileNotFoundException("着陸高度プロファイルがありません。");
        var profiles = JsonSerializer.Deserialize<LandingAltitudeProfiles>(stream)
            ?? new LandingAltitudeProfiles();
        if (!double.IsFinite(profiles.GlobalSlopeFtPerNm)
            || profiles.GlobalSlopeFtPerNm is < 200 or > 500)
            profiles.GlobalSlopeFtPerNm = DefaultSlopeFtPerNm;
        profiles.Airports = new Dictionary<string, double>(
            profiles.Airports ?? new Dictionary<string, double>(), StringComparer.OrdinalIgnoreCase);
        return profiles;
    }

    private sealed class LandingAltitudeProfiles
    {
        public double GlobalSlopeFtPerNm { get; set; } = DefaultSlopeFtPerNm;
        public Dictionary<string, double> Airports { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }
}
