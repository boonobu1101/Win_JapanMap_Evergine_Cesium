namespace Win_AirMap.Models;

public sealed class AircraftUpdate
{
    public string Key { get; init; } = "";
    public string Source { get; init; } = "";
    public string Flight { get; init; } = "";
    public string OriginAirportCode { get; init; } = "";
    public string DestinationAirportCode { get; init; } = "";
    public string? DivertedToAirportCode { get; init; }
    public string Reg { get; init; } = "";
    public string TypeCode { get; init; } = "";
    public string Category { get; init; } = "";
    public bool? IsMilitary { get; init; }
    public string Squawk { get; init; } = "";
    public double? AltitudeFt { get; init; }
    public double? GroundSpeedKt { get; init; }
    public double? TrackDeg { get; init; }
    public double? VRateFtMin { get; init; }
    public double? Lat { get; init; }
    public double? Lon { get; init; }
    public bool? IsGround { get; init; }
    public DateTime PositionTime { get; init; }
    public DateTime DataTime { get; init; }
}
