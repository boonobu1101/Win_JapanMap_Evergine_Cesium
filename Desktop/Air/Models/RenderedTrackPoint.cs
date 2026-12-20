namespace Win_AirMap.Models;

public sealed record RenderedTrackPoint(
    double Lat,
    double Lon,
    double? AltitudeFt,
    bool IsGround,
    double? VRateFtMin = null,
    DateTime? Time = null);
