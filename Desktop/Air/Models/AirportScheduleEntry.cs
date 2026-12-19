namespace Win_AirMap.Models;

public sealed record AirportScheduleEntry(
    string FlightNumber,
    string Airline,
    string Origin,
    string Destination,
    DateTime? ScheduledTime,
    DateTime? EstimatedTime,
    DateTime? ActualTime,
    string Status,
    string AircraftType,
    AirportScheduleDirection Direction,
    DateTime SourceUpdatedTime)
{
    public IReadOnlyCollection<string> MatchKeys { get; init; } = [];

    public string DetailUrl { get; init; } = "";

    public string AircraftRegistration { get; init; } = "";

    public string AircraftIcaoHex { get; init; } = "";
}
