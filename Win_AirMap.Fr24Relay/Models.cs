using System.Text.Json.Serialization;

namespace Win_AirMap.Fr24Relay;

public sealed record Fr24RelayAircraft(
    string Key,
    string Callsign,
    string Flight,
    double Lat,
    double Lon,
    double? AltitudeFt,
    double? GroundSpeedKt,
    double? TrackDeg,
    bool? IsGround,
    DateTime PositionTime,
    DateTime DataTime)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TypeCode { get; init; }
    public string OriginAirportCode { get; init; } = "";
    public string DestinationAirportCode { get; init; } = "";
    public string? DivertedToAirportCode { get; init; }
}

public sealed record Fr24RelaySnapshot(
    string Source,
    DateTime ServerTime,
    DateTime? FetchedAt,
    int AircraftCount,
    bool HasData,
    string Status,
    IReadOnlyList<Fr24RelayAircraft> Aircraft);

public sealed record Fr24RelayStatus(
    string Status,
    DateTime ServerTime,
    DateTime? FetchedAt,
    int AircraftCount,
    string Message);
