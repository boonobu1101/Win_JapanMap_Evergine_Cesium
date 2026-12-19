using Win_AirMap.Models;

namespace Win_AirMap.Services;

public sealed record ApiFetchResult(int Count, IReadOnlyList<AircraftUpdate> Updates);
