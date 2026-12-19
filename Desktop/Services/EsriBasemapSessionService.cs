using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Win_JapanMap.Services;

internal sealed record EsriBasemapSession(long Revision, string Token, DateTimeOffset ExpiresAt);

// A single session serves both WebViews. All state changes run on the owner's dispatcher.
internal sealed class EsriBasemapSessionService(HttpClient? httpClient = null, TimeProvider? timeProvider = null) : IDisposable
{
    private static readonly Uri StartSessionUri = new(
        "https://basemapstyles-api.arcgis.com/arcgis/rest/services/styles/v2/sessions/start?styleFamily=arcgis&durationSeconds=43200");
    private static readonly TimeSpan RenewalLeadTime = TimeSpan.FromMinutes(15);
    private readonly HttpClient _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
    private CancellationTokenSource? _run;
    private EsriBasemapSession? _cachedSession;
    private long _sessionRevision;
    private bool _selected;
    private string _apiKey = "";

    public EsriBasemapSession? Session => _selected && _cachedSession?.ExpiresAt > _time.GetUtcNow()
        ? _cachedSession : null;
    public string StatusText { get; private set; } = "地図メニューでArcGISを選ぶと接続します。";
    public event EventHandler? StatusChanged;

    public void Configure(bool selected, string apiKey)
    {
        if (_selected == selected && _apiKey == apiKey) return;
        Stop();
        if (_apiKey != apiKey) _cachedSession = null;
        _apiKey = apiKey;
        _selected = selected;
        if (!selected || apiKey.Length == 0)
        {
            Publish(selected ? "Esri APIキーを入力してください。" : "地図メニューでArcGISを選ぶと接続します。");
            return;
        }

        _run = new CancellationTokenSource();
        _ = MaintainSessionAsync(apiKey, _run);
    }

    private async Task MaintainSessionAsync(string apiKey, CancellationTokenSource run)
    {
        var token = run.Token;
        var retryMinutes = 1;
        try
        {
            if (Session is { } cached)
            {
                Publish(ActiveText(cached));
                await WaitUntilAsync(cached.ExpiresAt - RenewalLeadTime, token);
            }

            while (!token.IsCancellationRequested)
            {
                Publish(Session is null ? "ArcGISセッションを取得中" : "ArcGISセッションを更新中");
                DateTimeOffset nextAttempt;
                try
                {
                    var (sessionToken, expiresAt) = await StartSessionAsync(apiKey, token);
                    token.ThrowIfCancellationRequested();
                    _cachedSession = new EsriBasemapSession(++_sessionRevision, sessionToken, expiresAt);
                    Publish(ActiveText(_cachedSession));
                    nextAttempt = expiresAt - RenewalLeadTime;
                    var now = _time.GetUtcNow();
                    if (nextAttempt <= now)
                        nextAttempt = expiresAt < now.AddMinutes(1) ? expiresAt : now.AddMinutes(1);
                    retryMinutes = 1;
                }
                catch (Exception ex) when (!token.IsCancellationRequested
                    && ex is HttpRequestException or IOException or JsonException or OperationCanceledException or FormatException or ArgumentException or InvalidOperationException)
                {
                    var now = _time.GetUtcNow();
                    nextAttempt = now.AddMinutes(retryMinutes);
                    var current = Session;
                    if (current is not null && current.ExpiresAt < nextAttempt)
                        nextAttempt = current.ExpiresAt;
                    retryMinutes = Math.Min(retryMinutes * 2, 15);
                    var detail = ex is HttpRequestException { StatusCode: { } code } ? $"（HTTP {(int)code}）" : "";
                    var state = current is null ? "ArcGISに接続できませんでした" : "ArcGISの更新に失敗し、既存のセッションを使用中";
                    Publish($"{state}{detail}。{nextAttempt.ToLocalTime():HH:mm} に再試行します。");
                }

                await WaitUntilAsync(nextAttempt, token);
            }
        }
        catch (Exception) when (token.IsCancellationRequested)
        {
        }
        finally
        {
            if (ReferenceEquals(_run, run)) _run = null;
            run.Dispose();
        }
    }

    private async Task<(string Token, DateTimeOffset ExpiresAt)> StartSessionAsync(string apiKey, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, StartSessionUri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        using var result = await _http.SendAsync(request, token);
        result.EnsureSuccessStatusCode();
        using var response = JsonDocument.Parse(await result.Content.ReadAsStringAsync(token));
        var root = response.RootElement;
        if (root.ValueKind != JsonValueKind.Object
            || !root.TryGetProperty("sessionToken", out var value) || value.ValueKind != JsonValueKind.String
            || value.GetString()?.Trim() is not { Length: > 0 } sessionToken
            || !root.TryGetProperty("endTime", out var end) || end.ValueKind != JsonValueKind.Number
            || !end.TryGetInt64(out var endTime))
            throw new InvalidDataException("Invalid Esri basemap session response.");

        var expiresAt = DateTimeOffset.FromUnixTimeMilliseconds(endTime);
        if (expiresAt <= _time.GetUtcNow())
            throw new InvalidDataException("Esri basemap session has expired.");
        return (sessionToken, expiresAt);
    }

    private Task WaitUntilAsync(DateTimeOffset time, CancellationToken token)
    {
        var remaining = time - _time.GetUtcNow();
        return Task.Delay(remaining > TimeSpan.FromSeconds(1) ? remaining : TimeSpan.FromSeconds(1), _time, token);
    }

    private static string ActiveText(EsriBasemapSession session)
        => $"ArcGISセッション接続中（有効期限 {session.ExpiresAt.ToLocalTime():MM/dd HH:mm}）";

    private void Publish(string status)
    {
        StatusText = status;
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Stop()
    {
        var run = _run;
        _run = null;
        run?.Cancel();
    }

    public void Dispose()
    {
        Stop();
        if (httpClient is null) _http.Dispose();
    }
}
