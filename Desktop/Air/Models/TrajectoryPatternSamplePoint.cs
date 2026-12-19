namespace Win_AirMap.Models;

public sealed record TrajectoryPatternSamplePoint(
    int Second,
    double Lat,
    double Lon,
    double? AltitudeFt,
    double? GroundSpeedKt,
    double? VRateFtMin,
    bool IsGround);
