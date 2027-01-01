using Win_AirMap.Infrastructure;

namespace Win_AirMap.Models;

// Separate notifications keep PinP edits from triggering a full scene refresh.
public sealed class HimaPinpSettings : ObservableObject
{
    private bool _enableBit;
    private int _width = 480, _height = 270, _minutes = 180, _displaySeconds = 15;
    private double _depression = 35, _distanceKm = 1200, _fps = 4;
    private string _root = "";

    public bool EnableBit
    {
        get => _enableBit;
        set => SetProperty(ref _enableBit, value);
    }

    public int Width
    {
        get => _width;
        set => SetProperty(ref _width, Math.Clamp(value, 160, 1280));
    }

    public int Height
    {
        get => _height;
        set => SetProperty(ref _height, Math.Clamp(value, 90, 720));
    }

    public double Depression
    {
        get => _depression;
        set => SetProperty(ref _depression, double.IsFinite(value) ? Math.Clamp(value, 18, 90) : 35);
    }

    public double DistanceKm
    {
        get => _distanceKm;
        set => SetProperty(ref _distanceKm, double.IsFinite(value) ? Math.Clamp(value, 100, 4000) : 1200);
    }

    public int Minutes
    {
        get => _minutes;
        set => SetProperty(ref _minutes, Math.Clamp(value, 10, 1440));
    }

    public double Fps
    {
        get => _fps;
        set => SetProperty(ref _fps, double.IsFinite(value) ? Math.Clamp(value, 0.5, 12) : 4);
    }

    public int DisplaySeconds
    {
        get => _displaySeconds;
        set => SetProperty(ref _displaySeconds, Math.Clamp(value, 0, 3600));
    }

    public string Root
    {
        get => _root;
        set => SetProperty(ref _root, value?.Trim() ?? "");
    }
}
