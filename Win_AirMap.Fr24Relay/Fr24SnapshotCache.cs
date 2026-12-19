namespace Win_AirMap.Fr24Relay;

public sealed class Fr24SnapshotCache
{
    private readonly object _gate = new();
    private IReadOnlyList<Fr24RelayAircraft> _aircraft = [];
    private DateTime? _fetchedAt;
    private string _status = "starting";

    public void Update(IReadOnlyList<Fr24RelayAircraft> aircraft, DateTime fetchedAt)
    {
        lock (_gate)
        {
            _aircraft = aircraft;
            _fetchedAt = fetchedAt;
            _status = $"ok; {aircraft.Count} aircraft";
        }
    }

    public void SetStatus(string status)
    {
        lock (_gate)
        {
            _status = status;
        }
    }

    public Fr24RelaySnapshot GetSnapshot()
    {
        lock (_gate)
        {
            return new Fr24RelaySnapshot(
                "FR24",
                DateTime.Now,
                _fetchedAt,
                _aircraft.Count,
                _fetchedAt is not null,
                _status,
                _aircraft);
        }
    }

    public Fr24RelayStatus GetStatus()
    {
        lock (_gate)
        {
            return new Fr24RelayStatus(
                _fetchedAt is null ? "WAIT" : "OK",
                DateTime.Now,
                _fetchedAt,
                _aircraft.Count,
                _status);
        }
    }
}
