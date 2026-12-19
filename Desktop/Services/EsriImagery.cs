using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Win_JapanMap.Services;

internal static class EsriImagery
{
    const string Root = "https://ibasemaps-api.arcgis.com/arcgis/rest/services/World_Imagery/MapServer";

    internal static HttpRequestMessage Request(EsriBasemapSession session, string? xyz = null)
    {
        if (session.ExpiresAt <= DateTimeOffset.UtcNow) throw new UnauthorizedAccessException();
        string url = Root + "?f=json";
        if (xyz != null)
        {
            var parts = xyz.Split('/');
            if (parts.Length != 3 || parts.Any(p => !uint.TryParse(p, out _))) throw new ArgumentException(nameof(xyz));
            url = $"{Root}/tile/{parts[0]}/{parts[2]}/{parts[1]}";
        }
        // World Imagery returns ArcGIS 499 when only the session Authorization header is sent.
        url += (xyz == null ? "&" : "?") + "token=" + Uri.EscapeDataString(session.Token);
        var request = new HttpRequestMessage(HttpMethod.Get, url);

        return request;
    }

    internal static async Task CheckAsync(HttpResponseMessage response, CancellationToken token)
    {
        if ((int)response.StatusCode is 401 or 403 or 498 or 499) throw new UnauthorizedAccessException();
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentType?.MediaType is "application/json" or "text/plain")
        {
            using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token));
            if (json.RootElement.TryGetProperty("error", out var error))
            {
                if (error.GetProperty("code").GetInt32() is 401 or 403 or 498 or 499)
                    throw new UnauthorizedAccessException();
                throw new HttpRequestException("ArcGIS World Imagery 応答エラー");
            }
        }
    }
}
