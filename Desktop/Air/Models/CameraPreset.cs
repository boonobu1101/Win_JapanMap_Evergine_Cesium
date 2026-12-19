namespace Win_AirMap.Models;

public static class CameraPreset
{
    public const string C1 = "C1";
    public const string HanedaWide = "HanedaWide";
    public const string HanedaTerminal3 = "HanedaTerminal3";
    public const string TokyoWide = "TokyoWide";
    public const string TokyoStation = "TokyoStation";
    public const string Shinjuku = "Shinjuku";
    public const string Shibuya = "Shibuya";
    public const string Yokohama = "Yokohama";
    public const string Nagoya = "Nagoya";
    public const string Osaka = "Osaka";
    public const string Kyoto = "Kyoto";

    public static readonly string[] Presets =
    [
        C1,
        HanedaWide,
        HanedaTerminal3,
        TokyoWide,
        TokyoStation,
        Shinjuku,
        Shibuya,
        Yokohama,
        Nagoya,
        Osaka,
        Kyoto
    ];

    public static string Normalize(string? value)
        => Presets.FirstOrDefault(preset => string.Equals(preset, value?.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? HanedaWide;
}
