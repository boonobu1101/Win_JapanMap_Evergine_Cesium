using System.IO;
using System.Text.Json;
using Win_AirMap.Infrastructure;

namespace Win_JapanMap.Settings;

internal sealed class HanedaScenerySettings : ObservableObject
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HighResolution3DMapEnableBit {get;set;}=true;
    private bool _hanedaDetail, _hanedaPavement, _mapQuality;
    private int _ssaaPercent = 150;
    public bool HanedaDetailEnableBit { get => _hanedaDetail; set => SetProperty(ref _hanedaDetail, value); }
    public bool HanedaPavementEnableBit { get => _hanedaPavement; set => SetProperty(ref _hanedaPavement, value); }
    public bool MapQualityEnableBit { get => _mapQuality; set => SetProperty(ref _mapQuality, value); }
    public int SsaaPercent
    {
        get => _ssaaPercent;
        set => SetProperty(ref _ssaaPercent, value is 100 or 125 or 150 or 200 ? value : 150);
    }
    private bool _wardCache;
    public bool WardCacheEnableBit { get => _wardCache; set => SetProperty(ref _wardCache, value); }
    private bool _wardThrottle;
    public bool WardThrottleEnableBit { get => _wardThrottle; set => SetProperty(ref _wardThrottle, value); }
    private bool _sceneryStagger;
    private bool _aviationLightBatch;
    public bool AviationLightBatchEnableBit { get => _aviationLightBatch; set => SetProperty(ref _aviationLightBatch, value); }
    public bool SceneryStaggerEnableBit { get => _sceneryStagger; set => SetProperty(ref _sceneryStagger, value); }
    private bool _narita=true, _kansai=true, _doubleHeight=true;
    public bool DoubleHeightEnableBit { get => _doubleHeight; set => SetProperty(ref _doubleHeight, value); }
    public bool NaritaEnableBit { get => _narita; set => SetProperty(ref _narita, value); }
    public bool KansaiEnableBit { get => _kansai; set => SetProperty(ref _kansai, value); }
    private bool _jonan=true, _ota=true, _shinagawa=true, _tokyo=true, _kawasaki=true;
    private bool _kisarazu=true, _aquaLine=true;
    public bool KisarazuEnableBit { get => _kisarazu; set => SetProperty(ref _kisarazu, value); }
    public bool AquaLineEnableBit { get => _aquaLine; set => SetProperty(ref _aquaLine, value); }
    public bool KawasakiEnableBit { get => _kawasaki; set => SetProperty(ref _kawasaki, value); }
    public bool ShinagawaEnableBit { get => _shinagawa; set => SetProperty(ref _shinagawa, value); }
    public bool TokyoEnableBit { get => _tokyo; set => SetProperty(ref _tokyo, value); }
    public bool JonanEnableBit { get => _jonan; set => SetProperty(ref _jonan, value); }
    public bool OtaEnableBit { get => _ota; set => SetProperty(ref _ota, value); }
    private bool _enabled=true, _shadows=true;
    private bool _terminals = true, _towers = true, _bridges = true, _central = true;
    private bool _service = true, _tanks = true, _lighting = true;

    public bool EnableBit { get => _enabled; set => SetProperty(ref _enabled, value); }
    public bool Terminals { get => _terminals; set => SetProperty(ref _terminals, value); }
    public bool Towers { get => _towers; set => SetProperty(ref _towers, value); }
    public bool Bridges { get => _bridges; set => SetProperty(ref _bridges, value); }
    public bool Central { get => _central; set => SetProperty(ref _central, value); }
    public bool Service { get => _service; set => SetProperty(ref _service, value); }
    public bool Tanks { get => _tanks; set => SetProperty(ref _tanks, value); }
    public bool Lighting { get => _lighting; set => SetProperty(ref _lighting, value); }
    public bool Shadows { get => _shadows; set => SetProperty(ref _shadows, value); }

    public static HanedaScenerySettings Load(string path)
        => File.Exists(path) ? JsonSerializer.Deserialize<HanedaScenerySettings>(File.ReadAllText(path)) ?? new() : new();

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(this));
        File.Move(path + ".tmp", path, overwrite: true);
    }
}
