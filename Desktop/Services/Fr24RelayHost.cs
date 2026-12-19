using System.Diagnostics;
using System.IO;
using System.Net.Http;

using Win_AirMap.Models;

namespace Win_JapanMap.Services;

internal sealed class Fr24RelayHost : IAsyncDisposable
{
    private const string DefaultListenUrl = "http://127.0.0.1:8789";
    private const string DefaultProfilePath = @"D:\_codex\Win_JapanMap\AirMap\Fr24Relay\ChromeProfile";
    private const int DefaultCdpPort = 9222;
    private static readonly string[] CandidateTargetFrameworks =
    [
        "net10.0-windows10.0.17763",
        "net10.0-windows"
    ];
    private const int StartReadyMaxRetries = 30;
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(2);
    private static readonly HttpClient HttpClient = new() { Timeout = ProbeTimeout };

    private readonly string _relayProjectDirectory;
    private readonly string _profilePath;
    private Process? _relayProcess;
    private OwnedProcessJob? _relayJob;
    private volatile bool _stopRequested;
    private string _status = "Relay: stopped";

    public event EventHandler? StatusChanged;

    public string Status
    {
        get => _status;
        private set
        {
            _status = value;
            StatusChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public Fr24RelayHost(string? profilePath = null)
    {
        _relayProjectDirectory = ResolveRelayProjectDirectory() ?? string.Empty;
        _profilePath = string.IsNullOrWhiteSpace(profilePath) ? DefaultProfilePath : profilePath;
    }

    public async Task StartAsync(AppSettings settings)
    {
        _stopRequested = false;
        if (!settings.EnableFr24Relay)
        {
            Status = "Relay: disabled";
            return;
        }

        if (!TryGetListenUrl(settings.Fr24RelayUrl, out var listenUrl))
        {
            Status = "Relay: invalid FR24 URL";
            return;
        }

        if (await IsRelayHealthyAsync(listenUrl).ConfigureAwait(false))
        {
            Status = $"Relay: already running ({listenUrl})";
            return;
        }

        if (_stopRequested) return;

        RelayLaunchPlan? launchCommand;
        try
        {
            launchCommand = ResolveLaunchCommand(listenUrl, settings.Fr24RelayStaleSeconds);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            Status = "Relay: 起動設定の読込に失敗 - " + ex.Message;
            return;
        }
        if (launchCommand is null)
        {
            Status = "Relay: executable/project not found";
            return;
        }

        if (_relayProcess is { HasExited: false })
        {
            Status = "Relay: already running";
            return;
        }

        try
        {
            Status = "Relay: launching...";
            _relayJob?.Dispose();
            _relayJob = new OwnedProcessJob();
            _relayProcess = launchCommand.Start();
            _relayJob.Add(_relayProcess);
            _relayProcess.EnableRaisingEvents = true;
            _relayProcess.Exited += (_, _) =>
            {
                if (_relayProcess is not null)
                {
                    Status = $"Relay: exited ({_relayProcess.ExitCode})";
                }
                else
                {
                    Status = "Relay: exited";
                }
            };
        }
        catch (Exception ex)
        {
            if (_relayProcess is { HasExited: false }) _relayProcess.Kill(entireProcessTree: true);
            _relayJob?.Dispose();
            _relayJob = null;
            _relayProcess?.Dispose();
            _relayProcess = null;
            Status = "Relay: start failed - " + ex.Message;
            return;
        }

        if (await IsRelayHealthyAsync(listenUrl).ConfigureAwait(false))
        {
            Status = $"Relay: running ({listenUrl})";
            return;
        }

        for (var i = 0; i < StartReadyMaxRetries; i++)
        {
            await Task.Delay(500).ConfigureAwait(false);
            if (await IsRelayHealthyAsync(listenUrl).ConfigureAwait(false))
            {
                Status = $"Relay: running ({listenUrl})";
                return;
            }

            if (_relayProcess is { HasExited: true })
            {
                Status = "Relay: exited before ready";
                return;
            }
        }

        Status = "Relay: start timeout";
    }

    public async Task StopAsync()
    {
        _stopRequested = true;
        // Close the job even when the relay has already exited: Chrome may
        // still be running and remains a member of the owned job.
        _relayJob?.Dispose();
        _relayJob = null;
        if (_relayProcess is null)
        {
            return;
        }

        try
        {
            if (!_relayProcess.HasExited)
            {
                _relayProcess.CloseMainWindow();
                var exitTask = _relayProcess.WaitForExitAsync();
                var stopTimedOut = await Task.WhenAny(exitTask, Task.Delay(2000)).ConfigureAwait(false) != exitTask;
                if (stopTimedOut)
                {
                    _relayProcess.Kill(entireProcessTree: true);
                    await _relayProcess.WaitForExitAsync().ConfigureAwait(false);
                }
            }
        }
        catch (InvalidOperationException)
        {
        }
        finally
        {
            _relayProcess.Dispose();
            _relayProcess = null;
            Status = "Relay: stopped";
        }
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

    private static bool TryGetListenUrl(string relayUrl, out string listenUrl)
    {
        listenUrl = DefaultListenUrl;

        if (!Uri.TryCreate(relayUrl, UriKind.Absolute, out var parsedUri))
        {
            return false;
        }

        if (!parsedUri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            && !parsedUri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        listenUrl = parsedUri.GetComponents(UriComponents.SchemeAndServer, UriFormat.Unescaped);
        return true;
    }

    private RelayLaunchPlan? ResolveLaunchCommand(string listenUrl, int staleSeconds)
    {
        var arguments = BuildRelayArgs(listenUrl, staleSeconds);
        var executablePath = ResolveExecutablePath();
        if (executablePath is not null)
        {
            return new RelayLaunchPlan(executablePath, null, arguments);
        }

        var projectPath = ResolveProjectPath();
        if (projectPath is null)
        {
            return null;
        }

        var dotnetArgs = new List<string> { "run", "--project", projectPath, "--" };
        dotnetArgs.AddRange(arguments);
        return new RelayLaunchPlan("dotnet", _relayProjectDirectory, dotnetArgs);
    }

    internal string[] BuildRelayArgs(string listenUrl, int staleSeconds)
    {
        List<string> arguments =
        [
            $"--listen={listenUrl}",
            $"--profile={_profilePath}",
            $"--cdp-port={DefaultCdpPort}",
            $"--reload-when-stale-seconds={Math.Clamp(staleSeconds, 10, 3600)}"
        ];
        arguments.AddRange(Fr24BrowserStartupSettings.Load(_profilePath).BuildArguments());
        return arguments.ToArray();
    }

    private string? ResolveExecutablePath()
    {
        // Use the relay built and copied with this JapanMap, including standalone output folders.
        var bundledExecutable = Path.Combine(AppContext.BaseDirectory, "Win_AirMap.Fr24Relay.exe");
        if (File.Exists(bundledExecutable)) return bundledExecutable;

        if (string.IsNullOrWhiteSpace(_relayProjectDirectory) || !Directory.Exists(_relayProjectDirectory))
        {
            return null;
        }

        var candidateBinaries = new List<string>();
        var preferredConfiguration = new DirectoryInfo(AppContext.BaseDirectory).Parent?.Name == "Release"
            ? "Release" : "Debug";
        var fallbackConfiguration = preferredConfiguration == "Release" ? "Debug" : "Release";
        foreach (var targetFramework in CandidateTargetFrameworks)
        {
            candidateBinaries.Add(Path.Combine(_relayProjectDirectory, "bin", preferredConfiguration, targetFramework, "Win_AirMap.Fr24Relay.exe"));
            candidateBinaries.Add(Path.Combine(_relayProjectDirectory, "bin", fallbackConfiguration, targetFramework, "Win_AirMap.Fr24Relay.exe"));
        }

        return candidateBinaries.FirstOrDefault(File.Exists);
    }

    private string? ResolveProjectPath()
    {
        if (string.IsNullOrWhiteSpace(_relayProjectDirectory) || !Directory.Exists(_relayProjectDirectory))
        {
            return null;
        }

        var candidateProjectPaths = new[]
        {
            Path.Combine(_relayProjectDirectory, "Win_AirMap.Fr24Relay.csproj")
        };

        return candidateProjectPaths.FirstOrDefault(File.Exists);
    }

    private static string? ResolveRelayProjectDirectory()
    {
        for (var info = new DirectoryInfo(AppContext.BaseDirectory); info is not null; info = info.Parent)
        {
            var relayPath = Path.Combine(info.FullName, "Win_AirMap.Fr24Relay");
            if (File.Exists(Path.Combine(relayPath, "Win_AirMap.Fr24Relay.csproj")))
            {
                return Path.GetFullPath(relayPath);
            }
        }

        return null;
    }

    private static async Task<bool> IsRelayHealthyAsync(string listenUrl)
    {
        try
        {
            using var cts = new CancellationTokenSource(ProbeTimeout);
            using var response = await HttpClient.GetAsync(new Uri(listenUrl.TrimEnd('/') + "/api/health"), cts.Token)
                .ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    private sealed record RelayLaunchPlan(string FileName, string? WorkingDirectory, IReadOnlyCollection<string> Arguments)
    {
        public Process Start()
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = FileName,
                UseShellExecute = false,
                CreateNoWindow = false
            };

            if (WorkingDirectory is not null)
            {
                startInfo.WorkingDirectory = WorkingDirectory;
            }

            foreach (var argument in Arguments)
            {
                startInfo.ArgumentList.Add(argument);
            }

            return Process.Start(startInfo) ?? throw new InvalidOperationException($"Failed to start {FileName}.");
        }
    }
}
