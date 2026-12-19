using Win_AirMap.Models;

namespace Win_AirMap.Services;

public interface IAirportScheduleProvider
{
    Task<AirportScheduleSnapshot> FetchAsync(AppSettings settings, CancellationToken cancellationToken);
}
