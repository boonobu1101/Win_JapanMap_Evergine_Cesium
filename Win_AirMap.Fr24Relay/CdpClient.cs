using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace Win_AirMap.Fr24Relay;

public sealed class CdpClient : IAsyncDisposable
{
    private readonly int _port;
    private readonly ClientWebSocket _socket = new();
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonElement>> _pending = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly CancellationTokenSource _cts = new();
    private int _nextId;
    private Task? _receiveTask;

    public CdpClient(int port)
    {
        _port = port;
    }

    public event Func<string, JsonElement, Task>? EventReceived;

    public async Task ConnectToFirstPageAsync(CancellationToken cancellationToken)
    {
        var webSocketUrl = await DiscoverPageWebSocketUrlAsync(cancellationToken).ConfigureAwait(false);
        await _socket.ConnectAsync(new Uri(webSocketUrl), cancellationToken).ConfigureAwait(false);
        _receiveTask = Task.Run(() => ReceiveLoopAsync(_cts.Token), CancellationToken.None);
    }

    public async Task<JsonElement> SendCommandAsync(
        string method,
        object? parameters = null,
        CancellationToken cancellationToken = default)
    {
        if (_socket.State != WebSocketState.Open)
        {
            throw new InvalidOperationException("CDP WebSocket is not connected.");
        }

        var id = Interlocked.Increment(ref _nextId);
        var completion = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = completion;

        var message = new Dictionary<string, object?>
        {
            ["id"] = id,
            ["method"] = method
        };

        if (parameters is not null)
        {
            message["params"] = parameters;
        }

        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message));

        await _sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _socket.SendAsync(bytes, WebSocketMessageType.Text, true, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _sendLock.Release();
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        using var registration = linked.Token.Register(() => completion.TrySetCanceled(linked.Token));

        var root = await completion.Task.ConfigureAwait(false);
        if (root.TryGetProperty("error", out var error))
        {
            throw new InvalidOperationException($"CDP command failed: {method}: {error}");
        }

        return root.TryGetProperty("result", out var result) ? result.Clone() : root.Clone();
    }

    private async Task<string> DiscoverPageWebSocketUrlAsync(CancellationToken cancellationToken)
    {
        using var httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        var endpoint = $"http://127.0.0.1:{_port}/json/list";

        for (var attempt = 0; attempt < 40; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var json = await httpClient.GetStringAsync(endpoint, cancellationToken).ConfigureAwait(false);
                using var document = JsonDocument.Parse(json);

                foreach (var item in document.RootElement.EnumerateArray())
                {
                    if (item.TryGetProperty("type", out var type) &&
                        type.GetString() == "page" &&
                        item.TryGetProperty("webSocketDebuggerUrl", out var webSocket))
                    {
                        var url = webSocket.GetString();
                        if (!string.IsNullOrWhiteSpace(url))
                        {
                            return url;
                        }
                    }
                }
            }
            catch
            {
                // Chrome may still be starting.
            }

            await Task.Delay(250, cancellationToken).ConfigureAwait(false);
        }

        throw new TimeoutException($"No Chrome page target was available on 127.0.0.1:{_port}.");
    }

    private async Task ReceiveLoopAsync(CancellationToken cancellationToken)
    {
        var buffer = new byte[128 * 1024];

        try
        {
            while (!cancellationToken.IsCancellationRequested && _socket.State == WebSocketState.Open)
            {
                using var stream = new MemoryStream();
                WebSocketReceiveResult result;

                do
                {
                    result = await _socket.ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken).ConfigureAwait(false);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        return;
                    }

                    stream.Write(buffer, 0, result.Count);
                }
                while (!result.EndOfMessage);

                var json = Encoding.UTF8.GetString(stream.ToArray());
                using var document = JsonDocument.Parse(json);
                var root = document.RootElement.Clone();

                if (root.TryGetProperty("id", out var idElement))
                {
                    var id = idElement.GetInt32();
                    if (_pending.TryRemove(id, out var completion))
                    {
                        completion.TrySetResult(root);
                    }

                    continue;
                }

                if (root.TryGetProperty("method", out var methodElement))
                {
                    var method = methodElement.GetString() ?? "";
                    var parameters = root.TryGetProperty("params", out var p) ? p.Clone() : default;
                    var handler = EventReceived;
                    if (handler is not null)
                    {
                        _ = Task.Run(() => handler(method, parameters), CancellationToken.None);
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            foreach (var item in _pending)
            {
                if (_pending.TryRemove(item.Key, out var completion))
                {
                    completion.TrySetException(ex);
                }
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();

        try
        {
            if (_socket.State == WebSocketState.Open)
            {
                await _socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "dispose", CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch
        {
            // Ignore shutdown races.
        }

        if (_receiveTask is not null)
        {
            try
            {
                await _receiveTask.ConfigureAwait(false);
            }
            catch
            {
                // Ignore shutdown races.
            }
        }

        foreach (var item in _pending)
        {
            if (_pending.TryRemove(item.Key, out var completion))
            {
                completion.TrySetCanceled();
            }
        }

        _socket.Dispose();
        _cts.Dispose();
        _sendLock.Dispose();
    }
}
