namespace Win_AirMap.Models;

public sealed record ScheduleFilterStats(
    int AdsbAircraftCount,
    int FlightAwareMatchedCount,
    int GroundBypassCount,
    int ArrivalCount,
    int DepartureCount,
    int UnknownAirborneCount,
    int FilteredOutCount)
{
    public static ScheduleFilterStats Empty { get; } = new(0, 0, 0, 0, 0, 0, 0);
}
