using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using Win_AirMap.Models;

namespace Win_AirMap.Services;

public sealed class FlightAwareAirportScheduleProvider : IAirportScheduleProvider
{
    private const string DefaultAirportCode = "RJTT";
    private const int MaxAirportFetchesPerRefresh = 6;
    private const int MaxDetailFetchesPerRefresh = 12;
    private static readonly Uri FlightAwareBaseUri = new("https://www.flightaware.com");
    private static readonly TimeSpan IdentityCacheTtl = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan AirportBoardCacheTtl = TimeSpan.FromMinutes(20);
    private readonly HttpClient _httpClient;
    private readonly FlightAwareAirportScheduleParser _parser = new();
    private readonly FlightAwareFlightDetailParser _detailParser = new();
    private readonly object _airportGate = new();
    private readonly Dictionary<string, AirportScheduleSnapshot> _airportSnapshots = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> _airportLastAttempts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, CachedScheduleIdentity> _identityCache = new(StringComparer.OrdinalIgnoreCase);
    private string[] _airportCodes = [DefaultAirportCode];
    private AirportScheduleSnapshot? _lastSuccessfulSnapshot;

    public FlightAwareAirportScheduleProvider()
    {
        _httpClient = new HttpClient();
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("HanedaAirMap/1.0 (.NET WPF; schedule)");
        _httpClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("text/html"));
        _httpClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/xhtml+xml"));
    }

    public void SetAirportCodes(IEnumerable<string> airportCodes)
    {
        ArgumentNullException.ThrowIfNull(airportCodes);
        var normalized = airportCodes
            .Select(NormalizeAirportCode)
            .Where(code => code.Length > 0)
            .Prepend(DefaultAirportCode)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(48)
            .ToArray();
        lock (_airportGate)
        {
            _airportCodes = normalized.Length == 0 ? [DefaultAirportCode] : normalized;
        }
    }

    public async Task<AirportScheduleSnapshot> FetchAsync(AppSettings settings, CancellationToken cancellationToken)
    {
        try
        {
            string[] configuredCodes;
            string[] targets;
            lock (_airportGate)
            {
                configuredCodes = _airportCodes.ToArray();
                targets = configuredCodes
                    .OrderBy(code => _airportLastAttempts.GetValueOrDefault(code, DateTime.MinValue))
                    .Take(MaxAirportFetchesPerRefresh)
                    .ToArray();
                var attemptTime = DateTime.Now;
                foreach (var code in targets) _airportLastAttempts[code] = attemptTime;
            }

            var errors = new List<string>();
            var freshCount = 0;
            foreach (var airportCode in targets)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var airportSnapshot = await FetchAirportAsync(airportCode, settings, cancellationToken).ConfigureAwait(false);
                    lock (_airportGate) _airportSnapshots[airportCode] = airportSnapshot;
                    freshCount++;
                }
                catch (ScheduleFetchException ex)
                {
                    errors.Add($"{airportCode}: {ex.Message}");
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    errors.Add($"{airportCode}: timeout");
                }
                catch (HttpRequestException ex)
                {
                    errors.Add($"{airportCode}: {ex.Message}");
                }
            }

            var now = DateTime.Now;
            AirportScheduleSnapshot[] cachedBoards;
            lock (_airportGate)
            {
                cachedBoards = _airportSnapshots
                    .Where(pair => now - pair.Value.UpdatedAt <= AirportBoardCacheTtl)
                    .Select(pair => pair.Value)
                    .ToArray();
            }

            var entries = cachedBoards
                .SelectMany(board => board.Entries)
                .DistinctBy(entry => new
                {
                    entry.FlightNumber,
                    entry.Origin,
                    entry.Destination,
                    entry.Direction,
                    entry.ScheduledTime,
                    entry.EstimatedTime,
                    entry.ActualTime
                })
                .ToArray();
            if (entries.Length == 0)
            {
                var reason = errors.Count == 0 ? "no airport boards" : string.Join("; ", errors.Take(3));
                throw new ScheduleFetchException("FlightAware nationwide fetch failed: " + reason);
            }

            var message = $"FlightAware OK: AIRPORT {cachedBoards.Length}/{configuredCodes.Length}, ARR {entries.Count(e => e.Direction == AirportScheduleDirection.Arrival)}, DEP {entries.Count(e => e.Direction == AirportScheduleDirection.Departure)}";
            if (errors.Count > 0) message += $", ERR {errors.Count}";
            var snapshot = new AirportScheduleSnapshot(entries, now, freshCount == 0, message);
            snapshot = await EnrichAircraftIdentitiesAsync(snapshot, settings, cancellationToken).ConfigureAwait(false);
            _lastSuccessfulSnapshot = snapshot;
            return snapshot;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (ScheduleFetchException ex)
        {
            return CachedOrThrow(ex.Message, ex);
        }
        catch (Exception ex)
        {
            return CachedOrThrow("FlightAware fetch failed: " + ex.Message, ex);
        }
    }

    private async Task<AirportScheduleSnapshot> FetchAirportAsync(
        string airportCode,
        AppSettings settings,
        CancellationToken cancellationToken)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(settings.TimeoutSeconds, 1, 60)));
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://www.flightaware.com/live/airport/{airportCode}");
        request.Headers.UserAgent.ParseAdd("JapanMap/1.0 (.NET WPF; nationwide schedule)");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/html"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/xhtml+xml"));

        using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new ScheduleFetchException($"HTTP error {(int)response.StatusCode} {response.ReasonPhrase}".Trim());
        }

        var html = await response.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
        return _parser.Parse(html, DateTime.Now, airportCode);
    }

    private static string NormalizeAirportCode(string? airportCode)
    {
        var normalized = (airportCode ?? "").Trim().ToUpperInvariant();
        return normalized.Length is >= 3 and <= 4 && normalized.All(char.IsAsciiLetterOrDigit)
            ? normalized
            : "";
    }

    private AirportScheduleSnapshot CachedOrThrow(string message, Exception ex)
    {
        if (_lastSuccessfulSnapshot is not null)
        {
            return new AirportScheduleSnapshot(
                _lastSuccessfulSnapshot.Entries,
                _lastSuccessfulSnapshot.UpdatedAt,
                true,
                message + "; using cached schedule");
        }

        throw new ScheduleFetchException(message, ex);
    }

    private async Task<AirportScheduleSnapshot> EnrichAircraftIdentitiesAsync(
        AirportScheduleSnapshot snapshot,
        AppSettings settings,
        CancellationToken cancellationToken)
    {
        if (!snapshot.HasEntries)
        {
            return snapshot;
        }

        var now = DateTime.Now;
        var entries = snapshot.Entries.ToArray();
        var enriched = new AirportScheduleEntry[entries.Length];
        var fetchedThisRefresh = 0;
        var identityCount = 0;

        foreach (var index in CandidateIndexes(entries, settings, now))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var entry = entries[index];
            var cacheKey = CacheKey(entry);
            if (cacheKey.Length == 0)
            {
                continue;
            }

            var identity = GetCachedIdentity(cacheKey, now);
            if (identity is null)
            {
                if (fetchedThisRefresh >= MaxDetailFetchesPerRefresh)
                {
                    continue;
                }

                fetchedThisRefresh++;
                identity = await TryFetchIdentityAsync(entry, cacheKey, settings, cancellationToken).ConfigureAwait(false);
            }

            if (identity.HasIdentity)
            {
                identityCount++;
                entries[index] = entry with
                {
                    AircraftRegistration = identity.Registration,
                    AircraftIcaoHex = identity.IcaoHex
                };
            }
        }

        for (var i = 0; i < entries.Length; i++)
        {
            enriched[i] = entries[i];
        }

        var message = identityCount > 0
            ? $"{snapshot.Message}, ID {identityCount}"
            : snapshot.Message;
        return new AirportScheduleSnapshot(enriched, snapshot.UpdatedAt, snapshot.IsFromCache, message);
    }

    private FlightAwareAircraftIdentity? GetCachedIdentity(string cacheKey, DateTime now)
    {
        if (_identityCache.TryGetValue(cacheKey, out var cached)
            && now - cached.FetchedAt <= IdentityCacheTtl)
        {
            return cached.Identity;
        }

        return null;
    }

    private async Task<FlightAwareAircraftIdentity> TryFetchIdentityAsync(
        AirportScheduleEntry entry,
        string cacheKey,
        AppSettings settings,
        CancellationToken cancellationToken)
    {
        var identity = FlightAwareAircraftIdentity.Empty;
        try
        {
            if (!TryCreateFlightAwareUri(entry.DetailUrl, out var uri))
            {
                return identity;
            }

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(settings.TimeoutSeconds, 1, 10)));
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd("HanedaAirMap/1.0 (.NET WPF; schedule-detail)");
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/html"));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/xhtml+xml"));

            using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
                .ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                var html = await response.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
                identity = _detailParser.ParseAircraftIdentity(html);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            identity = FlightAwareAircraftIdentity.Empty;
        }
        finally
        {
            _identityCache[cacheKey] = new CachedScheduleIdentity(identity, DateTime.Now);
        }

        return identity;
    }

    private static IEnumerable<int> CandidateIndexes(AirportScheduleEntry[] entries, AppSettings settings, DateTime now)
    {
        return entries
            .Select((entry, index) => new { Entry = entry, Index = index })
            .Where(item => !string.IsNullOrWhiteSpace(item.Entry.DetailUrl)
                && item.Entry.AircraftRegistration.Length == 0
                && item.Entry.AircraftIcaoHex.Length == 0
                && IsWithinIdentityFetchWindow(item.Entry, settings, now))
            .OrderByDescending(item => item.Entry.Direction == AirportScheduleDirection.Departure)
            .ThenBy(item => ClosestScheduleDelta(item.Entry, now))
            .Select(item => item.Index);
    }

    private static bool IsWithinIdentityFetchWindow(AirportScheduleEntry entry, AppSettings settings, DateTime now)
    {
        var before = entry.Direction == AirportScheduleDirection.Arrival
            ? TimeSpan.FromMinutes(settings.ArrivalWindowBeforeMinutes)
            : TimeSpan.FromMinutes(settings.DepartureWindowBeforeMinutes);
        var after = entry.Direction == AirportScheduleDirection.Arrival
            ? TimeSpan.FromMinutes(settings.ArrivalWindowAfterMinutes)
            : TimeSpan.FromMinutes(settings.DepartureWindowAfterMinutes);

        return ScheduleTimes(entry).Any(time => now >= time - before && now <= time + after);
    }

    private static double ClosestScheduleDelta(AirportScheduleEntry entry, DateTime now)
    {
        return ScheduleTimes(entry)
            .Select(time => Math.Abs((time - now).TotalSeconds))
            .DefaultIfEmpty(double.MaxValue)
            .Min();
    }

    private static IEnumerable<DateTime> ScheduleTimes(AirportScheduleEntry entry)
    {
        if (entry.ActualTime is { } actual)
        {
            yield return actual;
        }

        if (entry.EstimatedTime is { } estimated)
        {
            yield return estimated;
        }

        if (entry.ScheduledTime is { } scheduled)
        {
            yield return scheduled;
        }
    }

    private static string CacheKey(AirportScheduleEntry entry)
    {
        return !string.IsNullOrWhiteSpace(entry.DetailUrl)
            ? entry.DetailUrl.Trim()
            : entry.FlightNumber.Trim();
    }

    private static bool TryCreateFlightAwareUri(string detailUrl, out Uri uri)
    {
        if (Uri.TryCreate(detailUrl, UriKind.Absolute, out uri!))
        {
            return string.Equals(uri.Host, "www.flightaware.com", StringComparison.OrdinalIgnoreCase)
                || string.Equals(uri.Host, "flightaware.com", StringComparison.OrdinalIgnoreCase);
        }

        return Uri.TryCreate(FlightAwareBaseUri, detailUrl, out uri!);
    }

    private sealed record CachedScheduleIdentity(FlightAwareAircraftIdentity Identity, DateTime FetchedAt);
}
