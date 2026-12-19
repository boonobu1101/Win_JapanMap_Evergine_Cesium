using System.Diagnostics;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Win_AirMap.Fr24Relay;

public sealed class Fr24RelayWorker : BackgroundService
{
    private readonly Fr24RelayOptions _options;
    private readonly Fr24SnapshotCache _cache;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<Fr24RelayWorker> _logger;

    public Fr24RelayWorker(
        Fr24RelayOptions options,
        Fr24SnapshotCache cache,
        ILoggerFactory loggerFactory,
        ILogger<Fr24RelayWorker> logger)
    {
        _options = options;
        _cache = cache;
        _loggerFactory = loggerFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _cache.SetStatus("FR24 relay error: " + ex.Message);
                _logger.LogWarning(ex, "FR24 relay restarting after error");
                await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken).ConfigureAwait(false);
            }
        }
    }

    private async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        Process? chromeProcess = null;
        if (_options.LaunchChrome)
        {
            chromeProcess = new ChromeLauncher().Launch(_options);
            _cache.SetStatus($"Chrome launched PID={chromeProcess.Id}; attaching CDP");
        }
        else
        {
            _cache.SetStatus("attaching existing Chrome CDP");
        }

        await using var client = new CdpClient(_options.CdpPort);
        await client.ConnectToFirstPageAsync(cancellationToken).ConfigureAwait(false);

        var monitor = new Fr24CdpMonitor(client, _cache, _loggerFactory.CreateLogger<Fr24CdpMonitor>());
        await monitor.StartAsync(_options, cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("FR24 relay listening on {ListenUrl}", _options.ListenUrl);

        var lastReload = DateTime.MinValue;
        while (!cancellationToken.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false);
            var snapshot = _cache.GetSnapshot();
            if (_options.ReloadWhenStaleSeconds <= 0 || snapshot.FetchedAt is null)
            {
                continue;
            }

            var ageSeconds = (DateTime.Now - snapshot.FetchedAt.Value).TotalSeconds;
            if (ageSeconds < _options.ReloadWhenStaleSeconds ||
                (DateTime.Now - lastReload).TotalSeconds < _options.ReloadWhenStaleSeconds)
            {
                continue;
            }

            lastReload = DateTime.Now;
            _cache.SetStatus($"FR24 stale {ageSeconds:0}s; reloading page");
            _logger.LogWarning("FR24 LiveFeed stale for {AgeSeconds:0}s; reloading page", ageSeconds);
            await client.SendCommandAsync("Page.navigate", new Dictionary<string, object?>
            {
                ["url"] = _options.TargetUrl
            }, cancellationToken).ConfigureAwait(false);
        }

        // Do not forcibly kill Chrome; preserving the profile/session is safer for this backup relay.
        _ = chromeProcess;
    }
}
