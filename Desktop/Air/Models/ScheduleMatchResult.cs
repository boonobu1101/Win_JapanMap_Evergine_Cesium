namespace Win_AirMap.Models;

public sealed record ScheduleMatchResult(
    AirportScheduleEntry? Entry,
    bool IsArrival,
    bool IsDeparture)
{
    public static ScheduleMatchResult None { get; } = new(null, false, false);

    public bool IsMatched => Entry is not null;
}
