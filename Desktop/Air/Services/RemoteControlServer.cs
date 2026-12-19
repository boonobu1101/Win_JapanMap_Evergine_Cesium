using System.Net;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Win_AirMap.Models;

namespace Win_AirMap.Services;

public sealed class RemoteControlServer : IAsyncDisposable
{
    private const long MaxUploadBytes = 512L * 1024 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false
    };

    private readonly Func<AppSettings> _settingsProvider;
    private readonly IRemoteControlHost _host;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private WebApplication? _app;
    private int _runningPort;
    private string _status = "not started";
    private string _url = "";

    public RemoteControlServer(Func<AppSettings> settingsProvider, IRemoteControlHost host)
    {
        _settingsProvider = settingsProvider;
        _host = host;
    }

    public string Status => _status;

    public string Url => _url;

    public async Task ApplySettingsAsync(CancellationToken cancellationToken = default)
    {
        var settings = _settingsProvider();
        if (!settings.EnableRemoteControl)
        {
            await StopAsync("remote control off", cancellationToken).ConfigureAwait(false);
            return;
        }

        if (_app is not null && _runningPort == settings.RemoteControlPort)
        {
            _status = $"running {_url}";
            return;
        }

        await StopAsync("restarting", cancellationToken).ConfigureAwait(false);
        await StartAsync(settings.RemoteControlPort, cancellationToken).ConfigureAwait(false);
    }

    public async Task StopAsync(string status = "stopped", CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_app is not null)
            {
                await _app.StopAsync(cancellationToken).ConfigureAwait(false);
                await _app.DisposeAsync().ConfigureAwait(false);
                _app = null;
            }

            _runningPort = 0;
            _url = "";
            _status = status;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync("stopped").ConfigureAwait(false);
        _gate.Dispose();
    }

    private async Task StartAsync(int port, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                ApplicationName = typeof(RemoteControlServer).Assembly.GetName().Name
            });
            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(options =>
            {
                options.ListenAnyIP(port);
                options.Limits.MaxRequestBodySize = MaxUploadBytes;
            });

            var app = builder.Build();
            MapEndpoints(app);

            await app.StartAsync(cancellationToken).ConfigureAwait(false);
            _app = app;
            _runningPort = port;
            _url = $"http://{ResolveLanAddress()}:{port}/";
            _status = $"running {_url}";
        }
        catch (Exception ex)
        {
            _app = null;
            _runningPort = 0;
            _url = "";
            _status = "ERR " + ex.Message;
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    private void MapEndpoints(WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            context.Response.Headers.AccessControlAllowOrigin = "*";
            context.Response.Headers.AccessControlAllowMethods = "GET,POST,OPTIONS";
            context.Response.Headers.AccessControlAllowHeaders = "Content-Type,X-File-Name,X-AirMap-Password";
            if (HttpMethods.IsOptions(context.Request.Method))
            {
                context.Response.StatusCode = StatusCodes.Status204NoContent;
                return;
            }

            await next().ConfigureAwait(false);
        });

        app.MapGet("/", () => Results.Content(BuildRemotePage(), "text/html", Encoding.UTF8));
        app.MapGet("/api/health", () => Results.Json(new
        {
            status = "ok",
            generatedAt = DateTimeOffset.Now,
            url = _url
        }, JsonOptions));

        app.MapGet("/api/viewpoints", async (CancellationToken ct) =>
            Results.Json(await _host.GetRemoteSnapshotAsync(_status, _url, ct).ConfigureAwait(false), JsonOptions));

        app.MapGet("/api/airport-tour", async (CancellationToken ct) =>
            Results.Json(await _host.GetRemoteAirportTourAsync(ct).ConfigureAwait(false), JsonOptions));

        app.MapPost("/api/airport-tour/settings", async (HttpRequest httpRequest, CancellationToken ct) =>
        {
            var request = await ReadJsonAsync<RemoteAirportTourSettingsRequest>(httpRequest, ct).ConfigureAwait(false)
                ?? new RemoteAirportTourSettingsRequest();
            try
            {
                var result = await _host.UpdateRemoteAirportTourAsync(request, ct).ConfigureAwait(false);
                return Results.Json(result, JsonOptions, statusCode: result.Available
                    ? StatusCodes.Status200OK : StatusCodes.Status404NotFound);
            }
            catch (InvalidOperationException ex)
            {
                return Results.Json(new { status = "error", message = ex.Message }, JsonOptions,
                    statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapPost("/api/airport-tour/control", async (HttpRequest httpRequest, CancellationToken ct) =>
        {
            var request = await ReadJsonAsync<RemoteAirportTourControlRequest>(httpRequest, ct).ConfigureAwait(false)
                ?? new RemoteAirportTourControlRequest();
            try
            {
                var result = await _host.ControlRemoteAirportTourAsync(request.Action ?? "", ct).ConfigureAwait(false);
                return Results.Json(result, JsonOptions);
            }
            catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
            {
                return Results.Json(new { status = "error", message = ex.Message }, JsonOptions,
                    statusCode: StatusCodes.Status400BadRequest);
            }
        });

        app.MapPost("/api/view/select", async (HttpRequest httpRequest, CancellationToken ct) =>
        {
            var request = await ReadJsonAsync<RemoteViewpointSelectRequest>(httpRequest, ct).ConfigureAwait(false)
                ?? new RemoteViewpointSelectRequest();
            var target = ParseTarget(request.Target, RemoteViewTarget.Both);
            await _host.SelectRemoteViewpointAsync(target, request.Index, request.Seconds, ct).ConfigureAwait(false);
            return Results.Json(new { status = "ok", target = target.ToString(), request.Index }, JsonOptions);
        });

        app.MapPost("/api/view/manual", async (HttpRequest httpRequest, CancellationToken ct) =>
        {
            var request = await ReadJsonAsync<RemoteManualCameraRequest>(httpRequest, ct).ConfigureAwait(false)
                ?? new RemoteManualCameraRequest();
            var action = NormalizeManualAction(request.Action);
            if (action is null)
            {
                return Results.Json(
                    new
                    {
                        status = "error",
                        message = $"unsupported camera action: {request.Action}"
                    }, JsonOptions, statusCode: StatusCodes.Status400BadRequest);
            }

            var target = ParseTarget(request.Target, RemoteViewTarget.Both);
            if (action == "none")
            {
                return Results.Json(new { status = "ok", target = target.ToString(), action = "none", request.Amount }, JsonOptions);
            }

            try
            {
                await _host.MoveRemoteCameraAsync(target, action, request.Amount, ct).ConfigureAwait(false);
                return Results.Json(new { status = "ok", target = target.ToString(), action, request.Amount }, JsonOptions);
            }
            catch (Exception ex)
            {
                return Results.Json(new
                {
                    status = "error",
                    target = target.ToString(),
                    action,
                    message = ex.Message
                }, JsonOptions, statusCode: StatusCodes.Status500InternalServerError);
            }
        });

        app.MapPost("/api/view/orbit360", async (HttpRequest httpRequest, CancellationToken ct) =>
        {
            var request = await ReadJsonAsync<RemoteOrbit360Request>(httpRequest, ct).ConfigureAwait(false)
                ?? new RemoteOrbit360Request();
            await _host.PlayRemoteOrbit360Async(request.Index, request.Seconds, ct).ConfigureAwait(false);
            var settings = _settingsProvider();
            var seconds = NormalizeOrbitSeconds(request.Seconds ?? settings.ViewpointOrbitSeconds);
            return Results.Json(new { status = "ok", target = "Wide", index = request.Index, cell = settings.ViewpointOrbitCell, seconds }, JsonOptions);
        });

        app.MapPost("/api/view/orbit360-timer/start", async (HttpRequest httpRequest, CancellationToken ct) =>
        {
            var request = await ReadJsonAsync<RemoteOrbit360TimerRequest>(httpRequest, ct).ConfigureAwait(false)
                ?? new RemoteOrbit360TimerRequest();
            await _host.StartRemoteOrbit360TimerAsync(request.Index, request.IntervalMinutes, request.Seconds, ct).ConfigureAwait(false);
            var settings = _settingsProvider();
            var seconds = NormalizeOrbitSeconds(request.Seconds ?? settings.ViewpointOrbitSeconds);
            var intervalMinutes = NormalizeOrbitTimerMinutes(request.IntervalMinutes ?? settings.ViewpointOrbitTimerMinutes);
            return Results.Json(new
            {
                status = "ok",
                target = "Wide",
                index = request.Index,
                seconds,
                intervalMinutes
            }, JsonOptions);
        });

        app.MapPost("/api/view/stop", async (CancellationToken ct) =>
        {
            await _host.StopRemoteViewpointsAsync(ct).ConfigureAwait(false);
            return Results.Json(new { status = "ok" }, JsonOptions);
        });

        app.MapPost("/api/render/reset", async (HttpRequest httpRequest, CancellationToken ct) =>
        {
            var settings = _settingsProvider();
            if (!settings.EnableRemoteRenderReset)
            {
                return RemoteOperationDisabled("remote render reset is disabled");
            }

            var request = await ReadJsonAsync<RemoteRenderResetRequest>(httpRequest, ct).ConfigureAwait(false)
                ?? new RemoteRenderResetRequest();
            var target = ParseTarget(request.Target, RemoteViewTarget.Both);
            await _host.ResetRemoteRenderAsync(target, RemoteRenderResetMode.Render, ct).ConfigureAwait(false);
            return Results.Json(new { status = "ok", mode = "render", target = target.ToString() }, JsonOptions);
        });

        app.MapPost("/api/webview/hard-reset", async (HttpRequest httpRequest, CancellationToken ct) =>
        {
            var settings = _settingsProvider();
            if (!settings.EnableRemoteWebViewHardReset)
            {
                return RemoteOperationDisabled("remote WebView hard reset is disabled");
            }

            var request = await ReadJsonAsync<RemoteRenderResetRequest>(httpRequest, ct).ConfigureAwait(false)
                ?? new RemoteRenderResetRequest();
            var target = ParseTarget(request.Target, RemoteViewTarget.Both);
            await _host.ResetRemoteRenderAsync(target, RemoteRenderResetMode.WebViewHard, ct).ConfigureAwait(false);
            return Results.Json(new { status = "ok", mode = "webViewHard", target = target.ToString() }, JsonOptions);
        });

        app.MapPost("/api/app/restart", async (CancellationToken ct) =>
        {
            var settings = _settingsProvider();
            if (!settings.EnableRemoteAppRestart)
            {
                return RemoteOperationDisabled("remote app restart is disabled");
            }

            await _host.RestartRemoteAppAsync(ct).ConfigureAwait(false);
            return Results.Json(new { status = "restarting" }, JsonOptions);
        });

        app.MapPost("/api/fr24/restart", async (CancellationToken ct) =>
        {
            var settings = _settingsProvider();
            if (!settings.EnableRemoteFr24Restart)
            {
                return RemoteOperationDisabled("remote FR24 restart is disabled");
            }

            try
            {
                await _host.RestartRemoteFr24Async(ct).ConfigureAwait(false);
                return Results.Json(new { status = "FR24 restarted" }, JsonOptions);
            }
            catch (NotSupportedException ex)
            {
                return Results.Json(new { status = "unavailable", message = ex.Message }, JsonOptions,
                    statusCode: StatusCodes.Status409Conflict);
            }
            catch (InvalidOperationException ex)
            {
                return Results.Json(new { status = "error", message = ex.Message }, JsonOptions,
                    statusCode: StatusCodes.Status409Conflict);
            }
        });

        app.MapPost("/api/screenshot", async (HttpRequest httpRequest, CancellationToken ct) =>
        {
            var request = await ReadJsonAsync<RemoteScreenshotRequest>(httpRequest, ct).ConfigureAwait(false)
                ?? new RemoteScreenshotRequest();
            var target = ParseTarget(request.Target, RemoteViewTarget.Airport);
            var png = await _host.CaptureRemoteScreenshotAsync(target, ct).ConfigureAwait(false);
            if (png is null || png.Length == 0)
            {
                return Results.Problem("screenshot is not available yet", statusCode: StatusCodes.Status409Conflict);
            }

            var saved = await SaveScreenshotAsync(target, png, ct).ConfigureAwait(false);
            return Results.Json(saved, JsonOptions);
        });

        app.MapGet("/api/screenshot/{fileName}", async (string fileName, CancellationToken ct) =>
        {
            var safeName = Path.GetFileName(fileName);
            var path = Path.Combine(GetSaveFolder(), "screenshots", safeName);
            if (!File.Exists(path))
            {
                return Results.NotFound();
            }

            var bytes = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
            return Results.File(bytes, "image/png", safeName);
        });

        app.MapPost("/api/upload", async (HttpRequest httpRequest, CancellationToken ct) =>
        {
            var response = await SaveUploadAsync(httpRequest, ct).ConfigureAwait(false);
            return Results.Json(response, JsonOptions);
        });

        app.MapPost("/api/phone/photo", async (HttpRequest httpRequest, CancellationToken ct) =>
        {
            if (!IsPhonePhotoPasswordValid(httpRequest))
            {
                return Results.Json(
                    new { status = "unauthorized", message = "invalid phone photo password" },
                    JsonOptions,
                    statusCode: StatusCodes.Status401Unauthorized);
            }

            var response = await SavePhonePhotoAsync(httpRequest, ct).ConfigureAwait(false);
            return Results.Json(response, JsonOptions);
        });
    }

    private async Task<RemoteScreenshotResponse> SaveScreenshotAsync(RemoteViewTarget target, byte[] png, CancellationToken cancellationToken)
    {
        var directory = Path.Combine(GetSaveFolder(), "screenshots");
        Directory.CreateDirectory(directory);
        var captureId = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
        var fileName = $"{captureId}_{target.ToString().ToLowerInvariant()}.png";
        var path = Path.Combine(directory, fileName);
        await File.WriteAllBytesAsync(path, png, cancellationToken).ConfigureAwait(false);
        return new RemoteScreenshotResponse(
            captureId,
            target.ToString(),
            png.LongLength,
            path,
            "/api/screenshot/" + Uri.EscapeDataString(fileName),
            DateTimeOffset.Now);
    }

    private async Task<RemoteUploadResponse> SaveUploadAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        var requestedName = request.Query["fileName"].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(requestedName))
        {
            requestedName = request.Headers["X-File-Name"].FirstOrDefault();
        }

        var safeName = SanitizeFileName(requestedName);
        var directory = Path.Combine(GetSaveFolder(), "uploads");
        Directory.CreateDirectory(directory);
        var fileName = $"{DateTime.Now:yyyyMMdd_HHmmss_fff}_{safeName}";
        var path = Path.Combine(directory, fileName);

        await using var output = File.Create(path);
        await request.Body.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
        return new RemoteUploadResponse(fileName, output.Length, path, DateTimeOffset.Now);
    }

    private async Task<RemoteUploadResponse> SavePhonePhotoAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        var requestedName = request.Query["fileName"].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(requestedName))
        {
            requestedName = request.Headers["X-File-Name"].FirstOrDefault();
        }

        var safeName = SanitizeFileName(requestedName);
        if (!Path.HasExtension(safeName))
        {
            safeName += ".jpg";
        }

        var directory = Path.Combine(GetSaveFolder(), "phone_photos");
        Directory.CreateDirectory(directory);
        var fileName = $"{DateTime.Now:yyyyMMdd_HHmmss_fff}_{safeName}";
        var path = Path.Combine(directory, fileName);

        await using var output = File.Create(path);
        await request.Body.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
        return new RemoteUploadResponse(fileName, output.Length, path, DateTimeOffset.Now);
    }

    private bool IsPhonePhotoPasswordValid(HttpRequest request)
    {
        var expected = _settingsProvider().RemoteControlPhotoPassword;
        if (string.IsNullOrWhiteSpace(expected))
        {
            return true;
        }

        var supplied = request.Headers["X-AirMap-Password"].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(supplied))
        {
            supplied = request.Query["password"].FirstOrDefault();
        }

        return string.Equals(supplied, expected, StringComparison.Ordinal);
    }

    private static IResult RemoteOperationDisabled(string message)
        => Results.Json(
            new { status = "disabled", message },
            JsonOptions,
            statusCode: StatusCodes.Status403Forbidden);

    private string GetSaveFolder()
    {
        var folder = _settingsProvider().RemoteControlSaveFolder;
        if (string.IsNullOrWhiteSpace(folder))
        {
            folder = Path.Combine(@"D:\_codex", "Win_JapanMap", "AirMap", "Remote");
        }

        Directory.CreateDirectory(folder);
        return Path.GetFullPath(folder);
    }

    private static async Task<T?> ReadJsonAsync<T>(HttpRequest request, CancellationToken cancellationToken)
    {
        if (request.ContentLength is 0 or null)
        {
            return default;
        }

        return await JsonSerializer.DeserializeAsync<T>(request.Body, JsonOptions, cancellationToken).ConfigureAwait(false);
    }

    private static RemoteViewTarget ParseTarget(string? value, RemoteViewTarget fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        return value.Trim().ToLowerInvariant() switch
        {
            "wide" or "widearea" or "wide_area" => RemoteViewTarget.Wide,
            "airport" or "air" or "haneda" => RemoteViewTarget.Airport,
            "both" or "all" => RemoteViewTarget.Both,
            _ => fallback
        };
    }

    private static string? NormalizeManualAction(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "none";
        }

        return value.Trim().ToLowerInvariant() switch
        {
            "panleft" or "left" => "panLeft",
            "panright" or "right" => "panRight",
            "panup" or "forward" or "up" => "panUp",
            "pandown" or "back" or "down" => "panDown",
            "zoomin" => "zoomIn",
            "zoomout" => "zoomOut",
            "yawleft" or "headingleft" => "yawLeft",
            "yawright" or "headingright" => "yawRight",
            "pitchup" => "pitchUp",
            "pitchdown" => "pitchDown",
            "home" => "home",
            "none" => "none",
            _ => null
        };
    }

    private static double NormalizeOrbitSeconds(double seconds)
        => double.IsFinite(seconds) ? Math.Clamp(seconds, 5, 3600) : 120;

    private static double NormalizeOrbitTimerMinutes(double minutes)
        => double.IsFinite(minutes) ? Math.Clamp(minutes, 0.1, 1440) : 30;

    private static string SanitizeFileName(string? fileName)
    {
        var name = string.IsNullOrWhiteSpace(fileName) ? "upload.bin" : Path.GetFileName(fileName.Trim());
        foreach (var invalid in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(invalid, '_');
        }

        return string.IsNullOrWhiteSpace(name) ? "upload.bin" : name;
    }

    private static string ResolveLanAddress()
    {
        try
        {
            var host = Dns.GetHostEntry(Dns.GetHostName());
            var candidates = host.AddressList.Where(ip =>
                ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
                && !IPAddress.IsLoopback(ip)
                && !ip.ToString().StartsWith("169.254.", StringComparison.Ordinal))
                .ToArray();
            var address = candidates.FirstOrDefault(IsPrivateLanAddress)
                ?? candidates.FirstOrDefault();
            return address?.ToString() ?? "127.0.0.1";
        }
        catch
        {
            return "127.0.0.1";
        }
    }

    private static bool IsPrivateLanAddress(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes[0] == 10
            || (bytes[0] == 172 && bytes[1] is >= 16 and <= 31)
            || (bytes[0] == 192 && bytes[1] == 168);
    }

    private static string BuildRemotePage()
    {
        return """
<!doctype html>
<html lang="ja">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width,initial-scale=1">
  <title>Win_JapanMap Remote</title>
  <style>
    body{font-family:system-ui,-apple-system,"Segoe UI",sans-serif;background:#071116;color:#eef7fa;margin:0;padding:16px}
    h1{font-size:20px;margin:0 0 12px}.card{background:#102027;border:1px solid #26414a;border-radius:8px;padding:12px;margin:10px 0}
    button,select,input{font:inherit;margin:4px;padding:10px;border-radius:6px;border:1px solid #56717b;box-sizing:border-box}
    button{background:#1f6f8a;color:white}.grid{display:grid;grid-template-columns:repeat(3,1fr);gap:6px}.muted{color:#9fb4bd;font-size:13px}
    .settings{display:grid;gap:8px}.setting{display:grid;grid-template-columns:minmax(160px,1fr) minmax(110px,42%);align-items:center;gap:8px}
    .setting input,.setting select{width:100%;margin:0}.actions{display:flex;flex-wrap:wrap;gap:6px}.danger{background:#8a2f36}
    @media(max-width:560px){.setting{grid-template-columns:1fr}.setting input,.setting select{min-height:44px}}
  </style>
</head>
<body>
  <h1>Win_JapanMap Remote</h1>
  <div class="card">
    <label>Target <select id="target"><option>Both</option><option>Wide</option><option>Airport</option></select></label>
    <div id="views"></div>
  </div>
  <div class="card" id="airportTourCard" hidden>
    <h2>全国空港の自動切り替え</h2>
    <div id="airportTourState" class="muted"></div>
    <div class="actions">
      <button onclick="tourControl('start')">開始</button>
      <button onclick="tourControl('stop')">停止</button>
      <button onclick="tourControl('next')">次の空港</button>
      <button onclick="tourControl('major')">主要空港</button>
    </div>
    <div id="airportTourSettings" class="settings"></div>
    <button onclick="saveAirportTourSettings()">設定を保存・反映</button>
  </div>
  <div class="card">
    <h2>Orbit360</h2>
    <label>Cell <select id="orbitTimerCell"></select></label>
    <label>Seconds <input id="orbitSeconds" type="number" min="5" max="3600" value="120"></label>
    <button onclick="orbit360()">Play Orbit360</button>
    <label>Timer min <input id="orbitTimerMinutes" type="number" min="0.1" max="1440" step="0.1" value="30"></label>
    <button onclick="orbit360TimerStart()">Start Orbit Timer</button>
    <button onclick="stopView()">Stop View</button>
    <div class="muted">Wide only. Play moves to the selected cell, orbits, then returns. Timer repeats the same cycle.</div>
  </div>
  <div class="card">
    <div class="grid">
      <button onclick="move('panLeft')">Left</button><button onclick="move('panUp')">Forward</button><button onclick="move('panRight')">Right</button>
      <button onclick="move('yawLeft')">Yaw -</button><button onclick="move('zoomIn')">Zoom +</button><button onclick="move('yawRight')">Yaw +</button>
      <button onclick="move('pitchUp')">Pitch +</button><button onclick="move('panDown')">Back</button><button onclick="move('pitchDown')">Pitch -</button>
      <button onclick="move('zoomOut')">Zoom -</button><button onclick="move('home')">Home</button><button onclick="refresh()">Refresh</button>
    </div>
  </div>
  <div class="card">
    <h2>Recovery</h2>
    <button onclick="renderReset()">Render Reset</button>
    <button onclick="webViewHardReset()">Hard Reset</button>
    <button class="danger" onclick="fr24Restart()">FR24 Relay 再起動</button>
    <button class="danger" onclick="appRestart()">アプリ再起動</button>
    <div class="muted">Reset uses the selected target. Restart briefly disconnects this remote page.</div>
  </div>
  <div class="card">
    <button onclick="screenshot()">Screenshot</button>
    <input id="upload" type="file">
    <button onclick="upload()">Upload</button>
    <div class="muted" id="status"></div>
  </div>
<script>
const status = document.getElementById('status');
const target = () => document.getElementById('target').value;
async function post(url, data){ const r=await fetch(url,{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(data||{})}); if(!r.ok) throw new Error(await r.text()); return await r.json(); }
async function refresh(){
  const s=await (await fetch('/api/viewpoints')).json();
  document.getElementById('views').innerHTML=s.viewpoints.map(v=>`<button onclick="selectView(${v.index}, '${v.label}')">${v.label}</button>`).join('');
  document.getElementById('orbitSeconds').value=s.viewpointOrbitSeconds || 120;
  document.getElementById('orbitTimerMinutes').value=s.viewpointOrbitTimerMinutes || 30;
  document.getElementById('orbitTimerCell').innerHTML=s.viewpoints.map(v=>`<option value="${v.index}" ${v.label === s.viewpointOrbitCell ? 'selected' : ''} ${v.wide ? '' : 'disabled'}>${v.label}${v.wide ? '' : ' (no Wide)'}</option>`).join('');
  status.textContent=`${s.status} ${new Date(s.generatedAt).toLocaleTimeString()}`;
  await refreshAirportTour();
}
function esc(value){ return String(value??'').replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c])); }
function renderAirportTour(t){
  const card=document.getElementById('airportTourCard');
  card.hidden=!t.available;
  if(!t.available) return;
  document.getElementById('airportTourState').textContent=`${t.running?'運転中':'停止中'}${t.switching?'・切替中':''} / 現在: ${t.currentAirport} / 次: ${t.nextAirport}`;
  document.getElementById('airportTourSettings').innerHTML=t.settings.map(s=>{
    const id='tour_'+s.name;
    let control='';
    if(s.kind==='boolean') control=`<input id="${id}" data-tour-setting="${esc(s.name)}" data-kind="boolean" type="checkbox" ${s.value?'checked':''}>`;
    else if(s.kind==='select') control=`<select id="${id}" data-tour-setting="${esc(s.name)}" data-kind="select">${(s.options||[]).map(o=>`<option value="${esc(o)}" ${o===s.value?'selected':''}>${esc(o||'(なし)')}</option>`).join('')}</select>`;
    else control=`<input id="${id}" data-tour-setting="${esc(s.name)}" data-kind="number" type="number" value="${esc(s.value)}" min="${s.minimum}" max="${s.maximum}" step="${s.step||'any'}">`;
    return `<label class="setting" for="${id}"><span>${esc(s.label)}</span>${control}</label>`;
  }).join('');
}
async function refreshAirportTour(){
  try{ const r=await fetch('/api/airport-tour'); if(r.ok) renderAirportTour(await r.json()); }
  catch(e){ status.textContent='空港巡回の取得に失敗: '+e; }
}
async function saveAirportTourSettings(){
  const settings={};
  document.querySelectorAll('[data-tour-setting]').forEach(input=>{
    settings[input.dataset.tourSetting]=input.dataset.kind==='boolean'?input.checked:input.dataset.kind==='number'?Number(input.value):input.value;
  });
  const result=await post('/api/airport-tour/settings',{settings});
  renderAirportTour(result); status.textContent='空港巡回設定を保存しました';
}
async function tourControl(action){ const result=await post('/api/airport-tour/control',{action}); renderAirportTour(result); status.textContent='空港巡回: '+action; }
async function selectView(index,label){ status.textContent='moving...'; await post('/api/view/select',{target:target(),index}); status.textContent=`view ${label}`; }
async function move(action){ await post('/api/view/manual',{target:target(),action,amount:1}); status.textContent=action; }
async function orbit360(){ const seconds=Number(document.getElementById('orbitSeconds').value)||120; const index=Number(document.getElementById('orbitTimerCell').value); const r=await post('/api/view/orbit360',{index,seconds}); status.textContent=`orbit ${r.cell || ''} ${r.seconds}s`; }
async function orbit360TimerStart(){ const seconds=Number(document.getElementById('orbitSeconds').value)||120; const intervalMinutes=Number(document.getElementById('orbitTimerMinutes').value)||30; const index=Number(document.getElementById('orbitTimerCell').value); const r=await post('/api/view/orbit360-timer/start',{index,seconds,intervalMinutes}); status.textContent=`orbit timer ${r.intervalMinutes}m`; }
async function stopView(){ await post('/api/view/stop',{}); status.textContent='view stopped'; }
async function renderReset(){ const r=await post('/api/render/reset',{target:target()}); status.textContent=`render reset ${r.target}`; }
async function webViewHardReset(){ if(!confirm('Hard reset selected map view?')) return; const r=await post('/api/webview/hard-reset',{target:target()}); status.textContent=`hard reset ${r.target}`; }
async function fr24Restart(){ if(!confirm('FR24 Relayとブラウザーを再起動しますか？')) return; status.textContent='FR24 Relayを再起動中...'; const r=await post('/api/fr24/restart',{}); status.textContent=r.status || 'FR24 restarted'; }
async function appRestart(){ if(!confirm('Restart Win_JapanMap now? Remote will disconnect.')) return; const r=await post('/api/app/restart',{}); status.textContent=r.status || 'restarting'; }
async function screenshot(){ const r=await post('/api/screenshot',{target:target()}); status.innerHTML=`saved ${r.filePath}<br><a href="${r.downloadUrl}" target="_blank">open screenshot</a>`; }
async function upload(){ const f=document.getElementById('upload').files[0]; if(!f){status.textContent='select file'; return;} const r=await fetch('/api/upload?fileName='+encodeURIComponent(f.name),{method:'POST',body:f}); if(!r.ok) throw new Error(await r.text()); const j=await r.json(); status.textContent=`uploaded ${j.filePath}`; }
refresh().catch(e=>status.textContent=e);
</script>
</body>
</html>
""";
    }
}
