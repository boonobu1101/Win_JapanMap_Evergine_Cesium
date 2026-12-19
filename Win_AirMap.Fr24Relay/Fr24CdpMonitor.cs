using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Win_AirMap.Fr24Relay;

public sealed class Fr24CdpMonitor
{
    private readonly CdpClient _client;
    private readonly Fr24SnapshotCache _cache;
    private readonly ILogger<Fr24CdpMonitor> _logger;
    private readonly ConcurrentDictionary<string, RequestInfo> _requests = new(StringComparer.OrdinalIgnoreCase);

    public Fr24CdpMonitor(CdpClient client, Fr24SnapshotCache cache, ILogger<Fr24CdpMonitor> logger)
    {
        _client = client;
        _cache = cache;
        _logger = logger;
    }

    public async Task StartAsync(Fr24RelayOptions options, CancellationToken cancellationToken)
    {
        _client.EventReceived += OnEventReceivedAsync;
        await _client.SendCommandAsync("Network.enable", new Dictionary<string, object?>
        {
            ["maxTotalBufferSize"] = 100_000_000,
            ["maxResourceBufferSize"] = 20_000_000,
            ["maxPostDataSize"] = 1_000_000
        }, cancellationToken).ConfigureAwait(false);
        await _client.SendCommandAsync("Page.enable", cancellationToken: cancellationToken).ConfigureAwait(false);

        if (options.NavigateTarget)
        {
            await _client.SendCommandAsync("Page.navigate", new Dictionary<string, object?>
            {
                ["url"] = options.TargetUrl
            }, cancellationToken).ConfigureAwait(false);
        }

        _cache.SetStatus("capturing FR24 LiveFeed");
    }

    private Task OnEventReceivedAsync(string method, JsonElement parameters)
    {
        try
        {
            switch (method)
            {
                case "Network.responseReceived":
                    HandleResponseReceived(parameters);
                    break;
                case "Network.loadingFinished":
                    _ = HandleLoadingFinishedAsync(parameters);
                    break;
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "FR24 CDP event ignored");
        }

        return Task.CompletedTask;
    }

    private void HandleResponseReceived(JsonElement parameters)
    {
        var requestId = GetString(parameters, "requestId");
        if (requestId.Length == 0 || !parameters.TryGetProperty("response", out var response))
        {
            return;
        }

        var url = GetString(response, "url");
        var mimeType = GetString(response, "mimeType");
        var status = GetInt(response, "status");
        if (url.Contains("/fr24.feed.api.v1.Feed/LiveFeed", StringComparison.OrdinalIgnoreCase))
        {
            _requests[requestId] = new RequestInfo(url, mimeType, status);
        }
    }

    private async Task HandleLoadingFinishedAsync(JsonElement parameters)
    {
        var requestId = GetString(parameters, "requestId");
        if (requestId.Length == 0 ||
            !_requests.TryGetValue(requestId, out var request) ||
            !IsLiveFeed(request))
        {
            return;
        }

        try
        {
            var result = await _client.SendCommandAsync("Network.getResponseBody", new Dictionary<string, object?>
            {
                ["requestId"] = requestId
            }).ConfigureAwait(false);

            var body = GetString(result, "body");
            var base64Encoded = result.TryGetProperty("base64Encoded", out var base64) && base64.ValueKind == JsonValueKind.True;
            var bytes = base64Encoded ? Convert.FromBase64String(body) : BodyStringToBytes(body);
            var capturedAt = DateTime.Now;
            var aircraft = Fr24LiveFeedParser.ParseGrpcWebLiveFeed(bytes, capturedAt);
            if (aircraft.Count > 0)
            {
                _cache.Update(aircraft, capturedAt);
                _logger.LogInformation("FR24 LiveFeed {Count} aircraft", aircraft.Count);
            }
            else
            {
                _cache.SetStatus("FR24 LiveFeed decoded but no aircraft");
            }
        }
        catch (Exception ex)
        {
            _cache.SetStatus("FR24 body capture failed: " + ex.Message);
            _logger.LogWarning(ex, "FR24 body capture failed");
        }
    }

    private static bool IsLiveFeed(RequestInfo request)
        => request.Status == 200 &&
           request.Url.Contains("/fr24.feed.api.v1.Feed/LiveFeed", StringComparison.OrdinalIgnoreCase) &&
           request.MimeType.Contains("grpc-web", StringComparison.OrdinalIgnoreCase);

    private static byte[] BodyStringToBytes(string value)
        => value.All(character => character <= byte.MaxValue) ? Encoding.Latin1.GetBytes(value) : Encoding.UTF8.GetBytes(value);

    private static string GetString(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? ""
            : "";

    private static int GetInt(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.TryGetInt32(out var parsed) ? parsed : 0;

    private sealed record RequestInfo(string Url, string MimeType, int Status);
}
