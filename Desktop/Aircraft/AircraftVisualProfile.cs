// Ported from Win_AirMap 4a22780.
namespace Win_JapanMap.Aircraft;

public sealed record AircraftVisualProfile(
    string FuselageColor,
    string WingColor,
    string TailColor,
    string AccentColor,
    string LightColor,
    string HorizontalTailColor = "");
