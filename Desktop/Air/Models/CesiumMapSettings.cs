namespace Win_AirMap.Models;

public static class CesiumMapSettings
{
    public const string ExistingImageryProvider = "existing";
    public const string EsriWorldImageryProvider = "esriWorldImagery";
    public const string BingImagery = "bing";
    public const string GsiImagery = "gsi";
    public const string DefaultMode = "default";
    public const string Japan3DMode = "japan3d";
    public const string OsmBuildingsMode = "osmBuildings";
    public const string PlateauUrlMode = "plateauUrl";
    public const string FlatBackgroundMode = "flatBackground";

    public static readonly string[] MapModes =
    [
        DefaultMode,
        Japan3DMode,
        OsmBuildingsMode,
        PlateauUrlMode,
        FlatBackgroundMode
    ];

    public static string NormalizeMapMode(string? value)
        => MapModes.FirstOrDefault(mode => string.Equals(mode, value?.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? DefaultMode;

    public static IReadOnlyList<string> NormalizePlateauTilesetUrls(IEnumerable<string>? urls)
        => urls?
            .Select(url => (url ?? "").Trim())
            .Where(url => url.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray()
            ?? [];
}
