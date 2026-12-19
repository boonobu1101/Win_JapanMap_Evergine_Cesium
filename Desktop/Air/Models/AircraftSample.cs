namespace Win_AirMap.Models;

public sealed record AircraftSample(
    DateTime PositionTime,
    DateTime DataTime,
    double Lat,
    double Lon,
    double? AltitudeFt,
    double? GroundSpeedKt,
    double? TrackDeg,
    double? VRateFtMin,
    bool IsGround,
    string Source)
{
    internal double? RunwaySurfaceAltitudeFt { get; init; }
    internal double? ReportedLandingAltitudeFt { get; init; }
    internal bool? ReportedLandingIsGround { get; init; }
}
