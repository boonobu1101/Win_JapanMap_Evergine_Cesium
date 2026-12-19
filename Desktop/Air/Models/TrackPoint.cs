namespace Win_AirMap.Models;

public sealed record TrackPoint(
    DateTime Time,
    double Lat,
    double Lon,
    double? AltitudeFt,
    bool IsGround,
    double? VRateFtMin,
    string Source);
