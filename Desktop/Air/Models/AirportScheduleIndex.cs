using Win_AirMap.Services;

namespace Win_AirMap.Models;

internal sealed class AirportScheduleIndex(
    IReadOnlyList<AirportScheduleEntry> arrivals, IReadOnlyList<AirportScheduleEntry> departures)
{
    private readonly object _version = new();
    private readonly DirectionIndex _arrivals = new(arrivals);
    private readonly DirectionIndex _departures = new(departures);

    // Call with the aircraft state locked. Retain only its latest candidates.
    internal AirportScheduleCandidates GetCandidates(AircraftState aircraft)
    {
        var identity = new ScheduleAircraftIdentity(aircraft.Flight, aircraft.Reg, aircraft.ICAO, aircraft.TypeCode);
        var cached = aircraft.ScheduleCandidates;
        if (cached is not null && ReferenceEquals(cached.Version, _version) && cached.Identity == identity)
            return cached;

        var flightKeys = FlightNumberNormalizer.BuildMatchKeys(identity.Flight);
        var registration = AircraftIdentityNormalizer.NormalizeRegistration(identity.Registration);
        var icao = AircraftIdentityNormalizer.NormalizeIcaoHex(identity.Icao);
        var keyIcao = AircraftIdentityNormalizer.NormalizeIcaoHex(aircraft.Key);
        var type = AircraftIdentityNormalizer.NormalizeAircraftType(identity.AircraftType);
        var candidates = new AirportScheduleCandidates(_version, identity,
            _arrivals.GetCandidates(flightKeys, registration, icao, keyIcao, type),
            _departures.GetCandidates(flightKeys, registration, icao, keyIcao, type));
        aircraft.ScheduleCandidates = candidates;
        return candidates;
    }

    private sealed class DirectionIndex(IReadOnlyList<AirportScheduleEntry> entries)
    {
        private readonly ILookup<string, int> _flights = entries
            .SelectMany((entry, index) => entry.MatchKeys.Select(key => (Key: key, Index: index)))
            .ToLookup(item => item.Key, item => item.Index, StringComparer.OrdinalIgnoreCase);
        private readonly ILookup<string, int> _registrations =
            BuildIndex(entries, entry => AircraftIdentityNormalizer.NormalizeRegistration(entry.AircraftRegistration));
        private readonly ILookup<string, int> _icao =
            BuildIndex(entries, entry => AircraftIdentityNormalizer.NormalizeIcaoHex(entry.AircraftIcaoHex));
        private readonly Dictionary<string, AirportScheduleEntry[]> _types = entries
            .GroupBy(entry => AircraftIdentityNormalizer.NormalizeAircraftType(entry.AircraftType))
            .Where(group => group.Key.Length > 0)
            .ToDictionary(group => group.Key, group => group.ToArray());

        internal DirectionScheduleCandidates GetCandidates(
            IReadOnlyCollection<string> flightKeys, string registration, string icao, string keyIcao, string type)
        {
            var flights = new SortedSet<int>();
            foreach (var flightKey in flightKeys)
                flights.UnionWith(_flights[flightKey]);

            var identities = new SortedSet<int>(_registrations[registration]);
            identities.UnionWith(_icao[icao]);
            if (keyIcao != icao)
                identities.UnionWith(_icao[keyIcao]);

            // Preserve source order for equal time deltas. Multiple keys for one
            // board row collapse to one candidate, while separate rows stay separate.
            return new DirectionScheduleCandidates(
                flights.Select(index => entries[index]).ToArray(),
                identities.Select(index => entries[index]).ToArray(),
                _types.GetValueOrDefault(type) ?? []);
        }

        private static ILookup<string, int> BuildIndex(
            IReadOnlyList<AirportScheduleEntry> entries, Func<AirportScheduleEntry, string> keySelector)
            => entries.Select((entry, index) => (Key: keySelector(entry), Index: index))
                .Where(item => item.Key.Length > 0)
                .ToLookup(item => item.Key, item => item.Index);
    }
}

internal readonly record struct ScheduleAircraftIdentity(string Flight, string Registration, string Icao, string AircraftType);

internal sealed record AirportScheduleCandidates(
    object Version, ScheduleAircraftIdentity Identity, DirectionScheduleCandidates Arrivals, DirectionScheduleCandidates Departures);

internal readonly record struct DirectionScheduleCandidates(
    AirportScheduleEntry[] Flights, AirportScheduleEntry[] Identities, AirportScheduleEntry[] AircraftTypes);
