using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Globalization;
using System.Text.Json;
using Win_AirMap.Models;

namespace Win_AirMap.Services;

public sealed class ApiClient
{
    private readonly HttpClient _httpClient;

    public ApiClient()
    {
        _httpClient = new HttpClient();
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("HanedaAirMap/1.0 (.NET WPF)");
        _httpClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    public async Task<ApiFetchResult> FetchAdsbxLikeAsync(
        string url,
        string sourceName,
        int timeoutSeconds,
        CancellationToken cancellationToken)
    {
        using var document = await GetJsonAsync(url, timeoutSeconds, cancellationToken).ConfigureAwait(false);
        return ParseAdsbxLike(document.RootElement, sourceName);
    }

    public async Task<ApiFetchResult> FetchOpenSkyAsync(
        string url,
        int timeoutSeconds,
        CancellationToken cancellationToken)
    {
        using var document = await GetJsonAsync(url, timeoutSeconds, cancellationToken).ConfigureAwait(false);
        return ParseOpenSky(document.RootElement);
    }

    public async Task<ApiFetchResult> FetchFr24RelayAsync(
        string url,
        int timeoutSeconds,
        int staleSeconds,
        CancellationToken cancellationToken)
    {
        using var document = await GetJsonAsync(url, timeoutSeconds, cancellationToken).ConfigureAwait(false);
        return ParseFr24Relay(document.RootElement, staleSeconds, DateTime.Now);
    }

    private async Task<JsonDocument> GetJsonAsync(string url, int timeoutSeconds, CancellationToken cancellationToken)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, 1, 60)));

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("HanedaAirMap/1.0 (.NET WPF)");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        HttpResponseMessage response;
        try
        {
            response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ApiFetchException("timeout", null, null, ex);
        }
        catch (HttpRequestException ex)
        {
            throw new ApiFetchException(ex.Message, ex.StatusCode, null, ex);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                throw new ApiFetchException(
                    $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}".Trim(),
                    response.StatusCode,
                    GetRetryAfterSeconds(response));
            }

            await using var stream = await response.Content.ReadAsStreamAsync(timeoutCts.Token).ConfigureAwait(false);
            try
            {
                return await JsonDocument.ParseAsync(stream, cancellationToken: timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
            {
                throw new ApiFetchException("timeout", null, null, ex);
            }
            catch (JsonException ex)
            {
                throw new ApiFetchException("JSON parse error: " + ex.Message, null, null, ex);
            }
        }
    }

    private static int? GetRetryAfterSeconds(HttpResponseMessage response)
    {
        var retryAfter = response.Headers.RetryAfter;
        if (retryAfter is null)
        {
            return null;
        }

        if (retryAfter.Delta is { } delta && delta.TotalSeconds > 0)
        {
            return (int)Math.Ceiling(delta.TotalSeconds);
        }

        if (retryAfter.Date is { } date)
        {
            var seconds = (date - DateTimeOffset.Now).TotalSeconds;
            if (seconds > 0)
            {
                return (int)Math.Ceiling(seconds);
            }
        }

        return null;
    }

    internal static ApiFetchResult ParseAdsbxLike(JsonElement root, string sourceName)
    {
        var fetchTime = DateTime.Now;
        var baseTime = GetAdsbxBaseTime(root, fetchTime);
        var updates = new List<AircraftUpdate>();
        var count = 0;

        foreach (var ac in EnumerateAdsbxAircraft(root))
        {
            count++;
            var hex = JsonValue.GetText(ac, "hex").ToUpperInvariant();
            if (hex.Length == 0)
            {
                continue;
            }

            var seen = JsonValue.GetNullableDouble(ac, "seen") ?? 0.0;
            var dataTime = baseTime.AddSeconds(-seen);
            var seenPos = JsonValue.GetNullableDouble(ac, "seen_pos") ?? seen;
            var positionTime = baseTime.AddSeconds(-seenPos);

            double? altFt = null;
            bool? isGround = null;
            if (JsonValue.TryGetProperty(ac, "alt_baro", out var altRaw))
            {
                if (JsonValue.ToText(altRaw).Equals("ground", StringComparison.OrdinalIgnoreCase))
                {
                    isGround = true;
                }
                else
                {
                    altFt = JsonValue.ToNullableDouble(altRaw);
                    if (altFt is not null)
                    {
                        isGround = false;
                    }
                }
            }

            altFt ??= JsonValue.GetNullableDouble(ac, "alt_geom");
            var verticalRate = JsonValue.GetNullableDouble(ac, "baro_rate")
                ?? JsonValue.GetNullableDouble(ac, "geom_rate");

            updates.Add(new AircraftUpdate
            {
                Key = hex,
                Source = sourceName,
                Flight = JsonValue.GetText(ac, "flight"),
                Reg = JsonValue.GetText(ac, "r"),
                TypeCode = JsonValue.GetText(ac, "t"),
                Category = JsonValue.GetText(ac, "category"),
                IsMilitary = JsonValue.GetNullableDouble(ac, "dbFlags") is { } flags
                    ? ((long)flags & 1) != 0 : null,
                Squawk = JsonValue.GetText(ac, "squawk"),
                AltitudeFt = altFt,
                GroundSpeedKt = JsonValue.GetNullableDouble(ac, "gs"),
                TrackDeg = JsonValue.GetNullableDouble(ac, "track"),
                VRateFtMin = verticalRate,
                Lat = JsonValue.GetNullableDouble(ac, "lat"),
                Lon = JsonValue.GetNullableDouble(ac, "lon"),
                IsGround = isGround,
                DataTime = dataTime,
                PositionTime = positionTime
            });
        }

        return new ApiFetchResult(count, updates);
    }

    private static IEnumerable<JsonElement> EnumerateAdsbxAircraft(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in root.EnumerateArray())
            {
                yield return item;
            }

            yield break;
        }

        if (JsonValue.TryGetProperty(root, "aircraft", out var aircraft) || JsonValue.TryGetProperty(root, "ac", out aircraft))
        {
            if (aircraft.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in aircraft.EnumerateArray())
                {
                    yield return item;
                }
            }
        }
    }

    private static DateTime GetAdsbxBaseTime(JsonElement root, DateTime fallback)
    {
        var nowValue = JsonValue.GetNullableDouble(root, "now");
        if (nowValue is null)
        {
            return fallback;
        }

        if (nowValue > 100_000_000_000)
        {
            return GeoMath.FromEpochMilliseconds(nowValue.Value);
        }

        if (nowValue > 1_000_000_000)
        {
            return GeoMath.FromEpochSeconds(nowValue.Value);
        }

        return fallback;
    }

    internal static ApiFetchResult ParseOpenSky(JsonElement root)
    {
        var updates = new List<AircraftUpdate>();
        if (!JsonValue.TryGetProperty(root, "states", out var states) || states.ValueKind != JsonValueKind.Array)
        {
            return new ApiFetchResult(0, updates);
        }

        var count = 0;
        foreach (var row in states.EnumerateArray())
        {
            count++;
            if (row.ValueKind != JsonValueKind.Array || row.GetArrayLength() < 17)
            {
                continue;
            }

            var key = JsonValue.ToText(GetArrayItem(row, 0)).ToUpperInvariant();
            if (key.Length == 0)
            {
                continue;
            }

            var timePos = JsonValue.ToNullableDouble(GetArrayItem(row, 3));
            var lastContact = JsonValue.ToNullableDouble(GetArrayItem(row, 4));
            var lon = JsonValue.ToNullableDouble(GetArrayItem(row, 5));
            var lat = JsonValue.ToNullableDouble(GetArrayItem(row, 6));
            var altM = JsonValue.ToNullableDouble(GetArrayItem(row, 7));
            var onGround = JsonValue.ToNullableBool(GetArrayItem(row, 8));
            var velMs = JsonValue.ToNullableDouble(GetArrayItem(row, 9));
            var track = JsonValue.ToNullableDouble(GetArrayItem(row, 10));
            var vrMs = JsonValue.ToNullableDouble(GetArrayItem(row, 11));
            var geoAltM = JsonValue.ToNullableDouble(GetArrayItem(row, 13));
            var squawk = JsonValue.ToText(GetArrayItem(row, 14));
            var category = row.GetArrayLength() >= 18 ? JsonValue.ToText(GetArrayItem(row, 17)) : "";

            var dataTime = lastContact is null ? DateTime.Now : GeoMath.FromEpochSeconds(lastContact.Value);
            var positionTime = timePos is null ? dataTime : GeoMath.FromEpochSeconds(timePos.Value);
            double? altitudeFt = altM is not null
                ? altM.Value * 3.280839895
                : geoAltM is not null ? geoAltM.Value * 3.280839895 : null;
            double? speedKt = velMs is null ? null : velMs.Value * 1.943844492;
            double? verticalRateFpm = vrMs is null ? null : vrMs.Value * 196.850394;

            updates.Add(new AircraftUpdate
            {
                Key = key,
                Source = "OS",
                Flight = JsonValue.ToText(GetArrayItem(row, 1)),
                Reg = "",
                TypeCode = "",
                Category = category,
                Squawk = squawk,
                AltitudeFt = altitudeFt,
                GroundSpeedKt = speedKt,
                TrackDeg = track,
                VRateFtMin = verticalRateFpm,
                Lat = lat,
                Lon = lon,
                IsGround = onGround,
                DataTime = dataTime,
                PositionTime = positionTime
            });
        }

        return new ApiFetchResult(count, updates);
    }

    internal static ApiFetchResult ParseFr24Relay(JsonElement root, int staleSeconds, DateTime now)
    {
        var fetchedAt = GetNullableDateTime(root, "fetchedAt")
                       ?? GetNullableDateTime(root, "fetched")
                       ?? GetNullableDateTime(root, "timestamp")
                       ?? GetNullableDateTime(root, "ts")
                       ?? GetNullableDateTime(root, "time")
                       ?? GetNullableDateTime(root, "now")
                       ?? DateTime.Now;

        var aircraft = root.TryGetProperty("aircraft", out var aircraftElement)
            ? aircraftElement
            : (root.TryGetProperty("aircrafts", out aircraftElement)
                ? aircraftElement
                : (root.TryGetProperty("data", out aircraftElement)
                    ? aircraftElement
                    : default));

        if (aircraft.ValueKind != JsonValueKind.Array)
        {
            return new ApiFetchResult(0, []);
        }

        var ageSeconds = (now - fetchedAt).TotalSeconds;
        if (ageSeconds > staleSeconds)
        {
            throw new ApiFetchException($"FR24 relay stale: {ageSeconds:0}s");
        }

        var updates = new List<AircraftUpdate>();

        var count = 0;
        foreach (var ac in aircraft.EnumerateArray())
        {
            count++;
            var key = JsonValue.GetText(ac, "key");
            if (string.IsNullOrWhiteSpace(key))
            {
                key = JsonValue.GetText(ac, "hex");
            }

            if (string.IsNullOrWhiteSpace(key))
            {
                key = JsonValue.GetText(ac, "icao24");
            }

            if (string.IsNullOrWhiteSpace(key))
            {
                key = JsonValue.GetText(ac, "id");
            }

            if (string.IsNullOrWhiteSpace(key))
            {
                key = JsonValue.GetText(ac, "icao");
            }

            var callsign = JsonValue.GetText(ac, "callsign");
            var flight = JsonValue.GetText(ac, "flight");
            if (key.Length == 0)
            {
                key = callsign.Length > 0 ? "FR24:CS:" + callsign : "FR24:FL:" + flight;
            }

            if (key.Length == 0)
            {
                continue;
            }

            var lat = JsonValue.GetNullableDouble(ac, "lat") ?? JsonValue.GetNullableDouble(ac, "latitude");
            var lon = JsonValue.GetNullableDouble(ac, "lon") ?? JsonValue.GetNullableDouble(ac, "longitude");
            if (lat is null || lon is null)
            {
                continue;
            }

            var altitudeFt = JsonValue.GetNullableDouble(ac, "altitudeFt")
                             ?? JsonValue.GetNullableDouble(ac, "altitude")
                             ?? JsonValue.GetNullableDouble(ac, "alt");
            var isGround = JsonValue.GetNullableBool(ac, "isGround")
                           ?? JsonValue.GetNullableBool(ac, "onGround")
                           ?? altitudeFt is <= 50;
            var positionTime = GetNullableDateTime(ac, "positionTime")
                               ?? GetNullableDateTime(ac, "position_time")
                               ?? GetNullableDateTime(ac, "time") ?? fetchedAt;
            var dataTime = GetNullableDateTime(ac, "dataTime")
                           ?? GetNullableDateTime(ac, "data_time")
                           ?? GetNullableDateTime(ac, "timestamp") ?? fetchedAt;

            var groundSpeed = JsonValue.GetNullableDouble(ac, "groundSpeedKt")
                               ?? JsonValue.GetNullableDouble(ac, "groundSpeed")
                               ?? JsonValue.GetNullableDouble(ac, "speed");
            var track = JsonValue.GetNullableDouble(ac, "trackDeg")
                        ?? JsonValue.GetNullableDouble(ac, "track")
                        ?? JsonValue.GetNullableDouble(ac, "heading");
            var verticalRate = JsonValue.GetNullableDouble(ac, "verticalRate")
                               ?? JsonValue.GetNullableDouble(ac, "vRate")
                               ?? JsonValue.GetNullableDouble(ac, "vRateFpm");

            updates.Add(new AircraftUpdate
            {
                Key = key,
                Source = "FR24",
                Flight = flight.Length > 0 ? flight : callsign,
                OriginAirportCode = JsonValue.GetText(ac, "originAirportCode"),
                DestinationAirportCode = JsonValue.GetText(ac, "destinationAirportCode"),
                DivertedToAirportCode = ac.TryGetProperty("divertedToAirportCode", out var diverted)
                    && diverted.ValueKind == JsonValueKind.String ? diverted.GetString() : null,
                Reg = JsonValue.GetText(ac, "registration"),
                TypeCode = JsonValue.GetText(ac, "typeCode"),
                Category = JsonValue.GetText(ac, "category"),
                IsMilitary = JsonValue.GetNullableBool(ac, "isMilitary"),
                AltitudeFt = altitudeFt,
                GroundSpeedKt = groundSpeed,
                TrackDeg = track,
                VRateFtMin = verticalRate,
                Lat = lat,
                Lon = lon,
                IsGround = isGround,
                PositionTime = positionTime,
                DataTime = dataTime
            });
        }

        return new ApiFetchResult(count, updates);
    }

    private static JsonElement GetArrayItem(JsonElement array, int index)
    {
        var i = 0;
        foreach (var item in array.EnumerateArray())
        {
            if (i == index)
            {
                return item;
            }

            i++;
        }

        return default;
    }

    private static DateTime? GetNullableDateTime(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var property) || property.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (property.ValueKind == JsonValueKind.Number && property.TryGetDouble(out var epochSeconds))
        {
            return epochSeconds > 1_000_000_000_000
                ? GeoMath.FromEpochMilliseconds(epochSeconds)
                : GeoMath.FromEpochSeconds(epochSeconds);
        }

        var text = JsonValue.ToText(property);
        if (text.Length == 0)
        {
            return null;
        }

        if (!DateTime.TryParse(
                text,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeLocal | DateTimeStyles.AllowWhiteSpaces,
                out var parsed))
        {
            return null;
        }

        return parsed.Kind == DateTimeKind.Utc ? parsed.ToLocalTime() : parsed;
    }

    public static string BuildAdsbFiUrl(AppSettings settings)
    {
        return $"https://opendata.adsb.fi/api/v3/lat/{GeoMath.FormatInvariant(settings.CenterLat)}/lon/{GeoMath.FormatInvariant(settings.CenterLon)}/dist/{GeoMath.FormatInvariant(settings.FetchRadiusNm, "0.###")}";
    }

    public static string BuildAdsbLolPrimaryUrl(AppSettings settings)
    {
        return $"https://api.adsb.lol/v2/lat/{GeoMath.FormatInvariant(settings.CenterLat)}/lon/{GeoMath.FormatInvariant(settings.CenterLon)}/dist/{GeoMath.FormatInvariant(settings.FetchRadiusNm, "0.###")}";
    }

    public static string BuildAdsbLolFallbackUrl(AppSettings settings)
    {
        return $"https://api.adsb.lol/v2/point/{GeoMath.FormatInvariant(settings.CenterLat)}/{GeoMath.FormatInvariant(settings.CenterLon)}/{GeoMath.FormatInvariant(settings.FetchRadiusNm, "0.###")}";
    }

    public static string BuildAdsbOneUrl(AppSettings settings)
    {
        return $"https://api.adsb.one/v2/point/{GeoMath.FormatInvariant(settings.CenterLat)}/{GeoMath.FormatInvariant(settings.CenterLon)}/{GeoMath.FormatInvariant(settings.FetchRadiusNm, "0.###")}";
    }

    public static string BuildOpenSkyUrl(AppSettings settings)
    {
        var fetchRadiusNm = settings.FetchRadiusNm;
        var latDelta = fetchRadiusNm / 60.0;
        var cosLat = Math.Cos(GeoMath.DegreesToRadians(settings.CenterLat));
        if (Math.Abs(cosLat) < 0.01)
        {
            cosLat = 0.01;
        }

        var lonDelta = fetchRadiusNm / (60.0 * cosLat);
        var lamin = settings.CenterLat - latDelta;
        var lamax = settings.CenterLat + latDelta;
        var lomin = settings.CenterLon - lonDelta;
        var lomax = settings.CenterLon + lonDelta;

        return "https://opensky-network.org/api/states/all"
            + $"?lamin={GeoMath.FormatInvariant(lamin)}"
            + $"&lomin={GeoMath.FormatInvariant(lomin)}"
            + $"&lamax={GeoMath.FormatInvariant(lamax)}"
            + $"&lomax={GeoMath.FormatInvariant(lomax)}"
            + "&extended=1";
    }
}
