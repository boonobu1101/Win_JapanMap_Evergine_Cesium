namespace Win_AirMap.Models;

public sealed class AirportScheduleSnapshot
{
    public static AirportScheduleSnapshot Empty { get; } = new([], DateTime.MinValue, false, "");
    private readonly Lazy<AirportScheduleIndex> _index;

    public AirportScheduleSnapshot(
        IReadOnlyList<AirportScheduleEntry> entries,
        DateTime updatedAt,
        bool isFromCache,
        string message)
    {
        Entries = entries;
        UpdatedAt = updatedAt;
        IsFromCache = isFromCache;
        Message = message;
        Arrivals = entries.Where(e => e.Direction == AirportScheduleDirection.Arrival).ToArray();
        Departures = entries.Where(e => e.Direction == AirportScheduleDirection.Departure).ToArray();
        _index = new(() => new AirportScheduleIndex(Arrivals, Departures));
    }

    public IReadOnlyList<AirportScheduleEntry> Entries { get; }

    public IReadOnlyList<AirportScheduleEntry> Arrivals { get; }

    public IReadOnlyList<AirportScheduleEntry> Departures { get; }

    public DateTime UpdatedAt { get; }

    public bool IsFromCache { get; }

    public string Message { get; }

    public bool HasEntries => Entries.Count > 0;

    internal AirportScheduleIndex Index => _index.Value;
}
