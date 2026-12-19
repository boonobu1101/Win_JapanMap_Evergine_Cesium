using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Win_JapanMap.Aircraft;

public sealed class AircraftViewDisplayOptions : INotifyPropertyChanged
{
    private bool _showModels = true, _typeSpecific = true, _highPrecision = true, _lights = true;
    private bool _shadows = true, _altitudeLines = true, _labels = true, _trails = true, _stableLabels = true;
    private bool _showGround = true;

    public bool ShowModelsEnableBit { get => _showModels; set => Set(ref _showModels, value); }
    public bool ShowGroundEnableBit { get => _showGround; set => Set(ref _showGround, value); }
    public bool TypeSpecificModelsEnableBit { get => _typeSpecific; set => Set(ref _typeSpecific, value); }
    public bool HighPrecisionPolygonsEnableBit { get => _highPrecision; set => Set(ref _highPrecision, value); }
    public bool AviationLightsEnableBit { get => _lights; set => Set(ref _lights, value); }
    public bool GroundShadowsEnableBit { get => _shadows; set => Set(ref _shadows, value); }
    public bool AltitudeLinesEnableBit { get => _altitudeLines; set => Set(ref _altitudeLines, value); }
    public bool ShowLabelsEnableBit { get => _labels; set => Set(ref _labels, value); }
    public bool ShowTrailsEnableBit { get => _trails; set => Set(ref _trails, value); }
    public bool StableLabelsEnableBit { get => _stableLabels; set => Set(ref _stableLabels, value); }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Set(ref bool field, bool value, [CallerMemberName] string? name = null)
    {
        if (field == value) return;
        field = value;
        PropertyChanged?.Invoke(this, new(name));
    }
}
