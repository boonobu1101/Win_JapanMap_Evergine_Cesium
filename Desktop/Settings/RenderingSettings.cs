using System.IO;
using System.Text.Json;
using Win_AirMap.Infrastructure;

namespace Win_JapanMap.Settings;

internal sealed class RenderingSettings : ObservableObject
{
    private bool _himawariClouds;
    private int _himawariOpacity = 65;
    private bool _himawariWeather;
    private bool _himawariAnimation;
    private int _himawariStrength = 100;
    public bool HimawariPrecipitationEnableBit
    {
        get => _himawariWeather;
        set => SetProperty(ref _himawariWeather, value);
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
    private bool _atmosphere;
    public bool AtmosphereEnableBit { get => _atmosphere; set => SetProperty(ref _atmosphere, value); }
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

    public static RenderingSettings Load(string path)
        => File.Exists(path) ? JsonSerializer.Deserialize<RenderingSettings>(File.ReadAllText(path)) ?? new() : new();

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(this));
        File.Move(path + ".tmp", path, overwrite: true);
    }
}
