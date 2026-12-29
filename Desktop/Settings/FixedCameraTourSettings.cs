using System.IO;
using System.Text.Json;
using Win_AirMap.Infrastructure;
using Win_AirMap.Models;

namespace Win_JapanMap.Settings;

internal sealed class FixedCameraStop : ObservableObject
{
    private bool enabled;
    private int seconds = 30;
    public string Label { get; init; } = "";
    public bool EnableBit { get => enabled; set => SetProperty(ref enabled, value); }
    public int StaySeconds { get => seconds; set => SetProperty(ref seconds, Math.Clamp(value, 1, 3600)); }
}

internal sealed class FixedCameraTourSettings : ObservableObject
{
    private bool enabled, roundTrip = true;
    private double fadeSeconds = 1;
    public bool EnableBit { get => enabled; set => SetProperty(ref enabled, value); }
    public bool RoundTripEnableBit { get => roundTrip; set => SetProperty(ref roundTrip, value); }
    public double FadeSeconds
    {
        get => fadeSeconds;
        set => SetProperty(ref fadeSeconds, double.IsFinite(value) ? Math.Clamp(value, 0, 5) : 1);
    }
    public List<FixedCameraStop> Stops { get; set; } = Enumerable.Range(0, ViewpointGrid.SlotCount)
        .Select(i => new FixedCameraStop { Label = ViewpointGrid.GetLabel(i), EnableBit = i < 3 }).ToList();

    internal readonly record struct Shot(int Camera, string Label, int StaySeconds);

    // Resolve the stable A1–F5 slots against the current, potentially sparse bookmark list.
    internal Shot[] BuildRoute(Func<int,int> indexOfSlot)
    {
        var route = Stops.Where(s => s.EnableBit)
            .Select(s => new Shot(indexOfSlot(ViewpointGrid.ParseLabel(s.Label)), s.Label, s.StaySeconds))
            .Where(s => s.Camera >= 0).ToList();
        if (route.Count < 2) return [];
        if (RoundTripEnableBit)
            for (int i = route.Count - 2; i > 0; i--) route.Add(route[i]);
        return route.ToArray();
    }

    internal static FixedCameraTourSettings Load(string path)
    {
        if (!File.Exists(path)) return new();
        try
        {
            var settings = JsonSerializer.Deserialize<FixedCameraTourSettings>(File.ReadAllText(path));
            if (settings?.Stops == null) return new();
            var stops = new FixedCameraTourSettings().Stops;
            foreach (var stop in stops)
            {
                var saved = settings.Stops.FirstOrDefault(s => s?.Label == stop.Label);
                stop.EnableBit = saved?.EnableBit == true;
                if (saved != null) stop.StaySeconds = saved.StaySeconds;
            }
            settings.Stops = stops;
            return settings;
        }
        catch (JsonException) { return new(); }
        catch (IOException) { return new(); }
    }

    internal void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, path, overwrite: true);
    }
}
