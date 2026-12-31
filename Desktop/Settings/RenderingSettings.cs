using System.IO;
using System.Text.Json;
using Win_AirMap.Infrastructure;

namespace Win_JapanMap.Settings;

internal sealed class RenderingSettings : ObservableObject
{
    private bool _himawariClouds;
    private int _himawariOpacity = 65;
    private bool _himawariWeather;
    private bool _himawariRealisticRain = true;
    private bool _himawariAnimation;
    private int _himawariStrength = 100;
    public bool HimawariPrecipitationEnableBit
    {
        get => _himawariWeather;
        set => SetProperty(ref _himawariWeather, value);
    }
    public bool HimawariRealisticRainEnableBit
    {
        get => _himawariRealisticRain;
        set => SetProperty(ref _himawariRealisticRain, value);
    }
    public bool HimawariAnimationEnableBit
    {
        get => _himawariAnimation;
        set => SetProperty(ref _himawariAnimation, value);
    }
    public int HimawariWeatherStrengthPercent
    {
        get => _himawariStrength;
        set => SetProperty(ref _himawariStrength, Math.Clamp(value, 10, 200));
    }
    public bool HimawariCloudsEnableBit
    {
        get => _himawariClouds;
        set => SetProperty(ref _himawariClouds, value);
    }
    public int HimawariOpacityPercent
    {
        get => _himawariOpacity;
        set => SetProperty(ref _himawariOpacity, Math.Clamp(value, 1, 100));
    }
    private bool _aircraftHeadlights;
    public bool AircraftHeadlightsEnableBit { get => _aircraftHeadlights; set => SetProperty(ref _aircraftHeadlights, value); }
    private bool _aircraftCabinLights;
    public bool AircraftCabinLightsEnableBit { get => _aircraftCabinLights; set => SetProperty(ref _aircraftCabinLights, value); }
    private bool _aircraftGear;
    public bool AircraftGearEnableBit { get => _aircraftGear; set => SetProperty(ref _aircraftGear, value); }
    private bool _airlineLivery;
    public bool AirlineLiveryEnableBit { get => _airlineLivery; set => SetProperty(ref _airlineLivery, value); }
    public const int DistanceLimit = 10000;
    private int _terrainStart = 300, _terrainEnd = 465;
    public int HazeTerrainStartKm
    {
        get => _terrainStart;
        set {
            int km = Math.Clamp(value, 0, DistanceLimit - 1);
            if (km >= _terrainEnd) HazeTerrainEndKm = km + 1;
            SetProperty(ref _terrainStart, km);
        }
    }
    public int HazeTerrainEndKm
    {
        get => _terrainEnd;
        set {
            int km = Math.Clamp(value, 1, DistanceLimit);
            if (km <= _terrainStart) HazeTerrainStartKm = km - 1;
            SetProperty(ref _terrainEnd, km);
        }
    }
    [System.Text.Json.Serialization.JsonIgnore]
    public System.Numerics.Vector2 TerrainHaze => new(_terrainStart*1000f, _terrainEnd*1000f);

    private int _hs = 23, _he = 167, _vs = 210, _ve = 1500;
    public int HazeHorizontalStartKm
    {
        get => _hs;
        set {
            int km = Math.Clamp(value, 0, DistanceLimit - 1);
            if (km >= _he) HazeHorizontalEndKm = km + 1;
            SetProperty(ref _hs, km);
        }
    }
    public int HazeHorizontalEndKm
    {
        get => _he;
        set {
            int km = Math.Clamp(value, 1, DistanceLimit);
            if (km <= _hs) HazeHorizontalStartKm = km - 1;
            SetProperty(ref _he, km);
        }
    }
    public int HazeVerticalStartKm
    {
        get => _vs;
        set {
            int km = Math.Clamp(value, 0, DistanceLimit - 1);
            if (km >= _ve) HazeVerticalEndKm = km + 1;
            SetProperty(ref _vs, km);
        }
    }
    public int HazeVerticalEndKm
    {
        get => _ve;
        set {
            int km = Math.Clamp(value, 1, DistanceLimit);
            if (km <= _vs) HazeVerticalStartKm = km - 1;
            SetProperty(ref _ve, km);
        }
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public CommonGeoRenderer.HazeDistances Haze => new(_hs*1000f, _he*1000f, _vs*1000f, _ve*1000f);

    private bool _atmosphere;
    public bool AtmosphereEnableBit { get => _atmosphere; set => SetProperty(ref _atmosphere, value); }
    private bool _starrySky;
    private int _starCount = CommonGeoRenderer.FlightStyle.DefaultStarCount;
    public bool StarrySkyEnableBit { get => _starrySky; set => SetProperty(ref _starrySky, value); }
    public int StarCount
    {
        get => _starCount;
        set => SetProperty(ref _starCount, Math.Clamp(value, 0, CommonGeoRenderer.FlightStyle.MaximumStarCount));
    }
    private bool _taxiwayLights;
    public bool TaxiwayLightsEnableBit { get => _taxiwayLights; set => SetProperty(ref _taxiwayLights, value); }
    private bool _buildingCulling;
    public bool BuildingCullingEnableBit { get => _buildingCulling; set => SetProperty(ref _buildingCulling, value); }
    private bool _cacheBackground;
    public bool CacheBackgroundEnableBit { get => _cacheBackground; set => SetProperty(ref _cacheBackground, value); }
    private bool _adaptivePreload;
    public bool AdaptivePreloadEnableBit { get => _adaptivePreload; set => SetProperty(ref _adaptivePreload, value); }

    private int _taxiwaySpread = 125, _taxiwayDimming;
    public int TaxiwaySpreadPercent
    {
        get => _taxiwaySpread;
        set => SetProperty(ref _taxiwaySpread, Math.Clamp(value, 50, 250));
    }
    public int TaxiwayDimmingPercent
    {
        get => _taxiwayDimming;
        set => SetProperty(ref _taxiwayDimming, Math.Clamp(value, 0, 200));
    }

    public static RenderingSettings Load(string path, Win_AirMap.Models.AppSettings? app = null)
    {
        using var json = JsonDocument.Parse(File.Exists(path) ? File.ReadAllText(path) : "{}");
        var root = json.RootElement;
        var settings = root.Deserialize<RenderingSettings>() ?? new();
        if (app != null && root.ValueKind == JsonValueKind.Object && !root.TryGetProperty(nameof(HazeHorizontalStartKm), out _))
        {
            double Scale(string name, double fallback) => root.TryGetProperty(name, out var v)
                && v.TryGetDouble(out double n) && n is >= .1 and <= 10 ? n : fallback;
            double h = Scale("HazeHorizontalScale", 3), v = Scale("HazeVerticalScale", 1d/3);
            double end = app.AircraftFadeEndKm, start = Math.Min(app.AircraftFadeStartKm, end-1);
            settings.HazeHorizontalEndKm = (int)Math.Round(end/h);
            settings.HazeHorizontalStartKm = Math.Min(settings.HazeHorizontalEndKm-1,(int)Math.Round(start/h));
            settings.HazeVerticalEndKm = (int)Math.Round(end/v);
            settings.HazeVerticalStartKm = Math.Min(settings.HazeVerticalEndKm-1,(int)Math.Round(start/v));
        }
        if (root.ValueKind == JsonValueKind.Object && !root.TryGetProperty(nameof(HazeTerrainStartKm), out _)
            && root.TryGetProperty(nameof(HazeHorizontalStartKm), out _))
        {
            settings.HazeTerrainEndKm = settings.HazeHorizontalEndKm;
            settings.HazeTerrainStartKm = settings.HazeHorizontalStartKm;
        }
        return settings;
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(this));
        File.Move(path + ".tmp", path, overwrite: true);
    }
}
