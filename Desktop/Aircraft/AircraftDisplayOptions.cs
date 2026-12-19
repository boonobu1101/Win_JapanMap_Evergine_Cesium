using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Win_AirMap.Models;

namespace Win_JapanMap.Aircraft;

public sealed class AircraftDisplayOptions : INotifyPropertyChanged
{
    private bool _readableLabelsEnableBit = true;
    private bool _officialAirportLabelsEnableBit = true;
    private bool _efficientUpdatesEnableBit = true;
    private bool _wideAircraftEffectBatchEnableBit;
    private bool _wideAircraftGpuTrailsEnableBit;
    private bool _wideAircraftSmoothUpdatesEnableBit;
    private bool _airportViewEnableBit = true;
    private bool _airportLocationMapEnableBit;
    private bool _showFlightsUnrelatedToJapanEnableBit;
    private string _groundLoadReductionStage = "";
    private int _groundLoadReductionAircraftCountThreshold = 30;

    [JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
    public AircraftViewDisplayOptions Wide { get; } = new() { ShowGroundEnableBit = false };
    [JsonObjectCreationHandling(JsonObjectCreationHandling.Populate)]
    public AircraftViewDisplayOptions Airport { get; } = new() { AltitudeLinesEnableBit = false };

    public AircraftDisplayOptions()
    {
        Wide.PropertyChanged += (_, e) => PropertyChanged?.Invoke(this, new($"Wide.{e.PropertyName}"));
        Airport.PropertyChanged += (_, e) => PropertyChanged?.Invoke(this, new($"Airport.{e.PropertyName}"));
    }

    // Compatibility for callers of the old shared options. New controls bind to the view profiles.
    [JsonIgnore]
    public bool TypeSpecificModelsEnableBit { get => Wide.TypeSpecificModelsEnableBit; set { Wide.TypeSpecificModelsEnableBit = value; Airport.TypeSpecificModelsEnableBit = value; } }
    [JsonIgnore]
    public bool HighPrecisionPolygonsEnableBit { get => Wide.HighPrecisionPolygonsEnableBit; set { Wide.HighPrecisionPolygonsEnableBit = value; Airport.HighPrecisionPolygonsEnableBit = value; } }
    [JsonIgnore]
    public bool AviationLightsEnableBit { get => Wide.AviationLightsEnableBit; set { Wide.AviationLightsEnableBit = value; Airport.AviationLightsEnableBit = value; } }
    public bool ReadableLabelsEnableBit { get => _readableLabelsEnableBit; set => Set(ref _readableLabelsEnableBit, value); }
    public bool OfficialAirportLabelsEnableBit { get => _officialAirportLabelsEnableBit; set => Set(ref _officialAirportLabelsEnableBit, value); }
    [JsonIgnore]
    public bool StableLabelsEnableBit { get => Wide.StableLabelsEnableBit; set { Wide.StableLabelsEnableBit = value; Airport.StableLabelsEnableBit = value; } }
    public bool EfficientUpdatesEnableBit { get => _efficientUpdatesEnableBit; set => Set(ref _efficientUpdatesEnableBit, value); }
    public bool WideAircraftEffectBatchEnableBit { get => _wideAircraftEffectBatchEnableBit; set => Set(ref _wideAircraftEffectBatchEnableBit, value); }
    public bool WideAircraftGpuTrailsEnableBit { get => _wideAircraftGpuTrailsEnableBit; set => Set(ref _wideAircraftGpuTrailsEnableBit, value); }
    public bool WideAircraftSmoothUpdatesEnableBit { get => _wideAircraftSmoothUpdatesEnableBit; set => Set(ref _wideAircraftSmoothUpdatesEnableBit, value); }
    public bool AirportViewEnableBit { get => _airportViewEnableBit; set => Set(ref _airportViewEnableBit, value); }
    public bool AirportLocationMapEnableBit
    {
        get => _airportLocationMapEnableBit;
        set => Set(ref _airportLocationMapEnableBit, value);
    }
    public string GroundLoadReductionStage
    {
        get => _groundLoadReductionStage;
        set => Set(ref _groundLoadReductionStage, NormalizeGroundLoadReductionStage(value));
    }
    public int GroundLoadReductionAircraftCountThreshold
    {
        get => _groundLoadReductionAircraftCountThreshold;
        set => Set(ref _groundLoadReductionAircraftCountThreshold, Math.Clamp(value, 1, 1000));
    }
    public bool ShowFlightsUnrelatedToJapanEnableBit
    {
        get => _showFlightsUnrelatedToJapanEnableBit;
        set => Set(ref _showFlightsUnrelatedToJapanEnableBit, value);
    }

    // Retain data requested by either view; each renderer applies its own visibility.
    public void ApplySharedDataRequirements(AppSettings settings)
    {
        settings.ShowTrails = Wide.ShowTrailsEnableBit || (AirportViewEnableBit && Airport.ShowTrailsEnableBit);
        settings.ShowGround = Wide.ShowGroundEnableBit || (AirportViewEnableBit && Airport.ShowGroundEnableBit);
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    internal static string NormalizeGroundLoadReductionStage(string? value)
    {
        var normalized = value?.Trim() ?? "";
        return normalized is "1/4" or "2/4" or "3/4" or "4/4" ? normalized : "";
    }

    public static AircraftDisplayOptions Load(string path, AppSettings? airSettings = null, string? legacyAirMapPath = null)
    {
        var result = new AircraftDisplayOptions();
        using var saved = ReadDocument(path);
        // Only read AirMap when a profile needs initial migration. Saved view profiles win on later starts.
        var needsMigration = saved is null || !saved.RootElement.TryGetProperty(nameof(Wide), out _)
            || !saved.RootElement.TryGetProperty(nameof(Airport), out _);
        using var legacy = needsMigration && legacyAirMapPath is not null ? ReadDocument(legacyAirMapPath) : null;
        bool Read(string name, bool fallback) => legacy is not null && legacy.RootElement.TryGetProperty(name, out var value)
            && value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : fallback;
        bool Shared(string name, bool fallback) => saved is not null && saved.RootElement.TryGetProperty(name, out var value)
            && value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : fallback;
        foreach (var (name, profile) in new[] { (nameof(Wide), result.Wide), (nameof(Airport), result.Airport) })
        {
            profile.ShowModelsEnableBit = airSettings?.ShowAircraft3DModels ?? Read("ShowAircraft3DModels", true);
            profile.ShowGroundEnableBit = name == nameof(Airport) && (airSettings?.ShowGround ?? Read("ShowGround", true));
            profile.ShowLabelsEnableBit = airSettings?.ShowLabels ?? Read("ShowLabels", true);
            profile.ShowTrailsEnableBit = airSettings?.ShowTrails ?? Read("ShowTrails", true);
            profile.TypeSpecificModelsEnableBit = Shared(nameof(TypeSpecificModelsEnableBit), Read("EnableAircraftTypeSpecific3DModels", true));
            profile.HighPrecisionPolygonsEnableBit = Shared(nameof(HighPrecisionPolygonsEnableBit), Read("EnableHighPrecisionAircraftPolygons", true));
            profile.AviationLightsEnableBit = Shared(nameof(AviationLightsEnableBit), Read("EnableAircraftAviationLights", true));
            profile.StableLabelsEnableBit = Shared(nameof(StableLabelsEnableBit), true);
            profile.GroundShadowsEnableBit = name == nameof(Airport) || Read("EnableWideAircraftGroundShadows", true);
            profile.AltitudeLinesEnableBit = name == nameof(Wide) && Read("EnableWideAircraftAltitudeLines", true);
            if (saved is not null && saved.RootElement.TryGetProperty(name, out var scoped))
            {
                if (scoped.ValueKind != JsonValueKind.Object) throw new JsonException($"Invalid aircraft profile: {name}");
                foreach (var property in typeof(AircraftViewDisplayOptions).GetProperties())
                    if (scoped.TryGetProperty(property.Name, out var value))
                    {
                        if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                            throw new JsonException($"Invalid aircraft setting: {name}.{property.Name}");
                        property.SetValue(profile, value.GetBoolean());
                    }
            }
        }
        result.ReadableLabelsEnableBit = Shared(nameof(ReadableLabelsEnableBit), true);
        result.OfficialAirportLabelsEnableBit = Shared(nameof(OfficialAirportLabelsEnableBit), true);
        result.EfficientUpdatesEnableBit = Shared(nameof(EfficientUpdatesEnableBit), true);
        result.WideAircraftEffectBatchEnableBit = Shared(nameof(WideAircraftEffectBatchEnableBit), false);
        result.WideAircraftGpuTrailsEnableBit = Shared(nameof(WideAircraftGpuTrailsEnableBit), false);
        result.WideAircraftSmoothUpdatesEnableBit = Shared(nameof(WideAircraftSmoothUpdatesEnableBit), false);
        result.AirportViewEnableBit = Shared(nameof(AirportViewEnableBit), true);
        result.AirportLocationMapEnableBit = Shared(nameof(AirportLocationMapEnableBit), false);
        result.ShowFlightsUnrelatedToJapanEnableBit = Shared(nameof(ShowFlightsUnrelatedToJapanEnableBit), false);
        if (saved is not null && saved.RootElement.TryGetProperty(nameof(GroundLoadReductionStage), out var stage)
            && stage.ValueKind == JsonValueKind.String)
            result.GroundLoadReductionStage = stage.GetString() ?? "";
        if (saved is not null && saved.RootElement.TryGetProperty(nameof(GroundLoadReductionAircraftCountThreshold), out var threshold)
            && threshold.TryGetInt32(out var thresholdValue))
            result.GroundLoadReductionAircraftCountThreshold = thresholdValue;
        return result;
    }

    private static JsonDocument? ReadDocument(string path)
    {
        if (!File.Exists(path)) return null;
        var document = JsonDocument.Parse(File.ReadAllText(path));
        if (document.RootElement.ValueKind == JsonValueKind.Object) return document;
        var isNull = document.RootElement.ValueKind == JsonValueKind.Null;
        document.Dispose();
        if (!isNull) throw new JsonException("Aircraft settings must be a JSON object.");
        return null;
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temporary, path, overwrite: true);
    }
}
