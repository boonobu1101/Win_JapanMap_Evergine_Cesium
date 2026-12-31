using CommonGeoRenderer;
using Himawari.Link;
using System.IO;
using System.Text.Json;

namespace Win_JapanMap;

// A window's visible panes and one speculative destination can share the same immutable
// pixels. Only retain leased transfers, including when a pane changes level or is hidden.
internal sealed class HimawariTransfers(HimawariCloudClient client)
{
    internal readonly record struct Key(CloudRegion Region, bool Weather, bool WeatherOnly);
    internal sealed record Result(CloudReply? Data, string Status, int PollMilliseconds);

    internal sealed class Transfer(Key key, long started, CancellationTokenSource stop, Task<Result> ready)
    {
        internal readonly Key Query = key;
        internal readonly Task<Result> Ready = ready;
        internal int Users;
        internal bool Fresh(long now) => !stop.IsCancellationRequested &&
            (!Ready.IsCompleted || Ready.IsCompletedSuccessfully && now - started < Ready.Result.PollMilliseconds);
        internal void Close()
        {
            if (!Ready.IsCompleted) stop.Cancel();
            stop.Dispose();
        }
    }

    private readonly Dictionary<Key, Transfer> live = [];

    // Do not reacquire another pane's old generation during a manual refresh.
    internal void Invalidate() => live.Clear();

    internal Transfer Acquire(Key query, long now, CancellationToken lifetime, DateTimeOffset? minimumObservation = null)
    {
        // A moving local patch can discover a new observation before the wide
        // raster's next poll. Revalidate that raster without invalidating other panes.
        if (!live.TryGetValue(query, out var transfer) || !transfer.Fresh(now) ||
            minimumObservation.HasValue && transfer.Ready.IsCompletedSuccessfully &&
            transfer.Ready.Result.Data?.ObservedAt < minimumObservation)
        {
            // An unchanged reply is useful only together with the pixels of this exact query.
            var previous = transfer?.Ready.IsCompletedSuccessfully == true ? transfer.Ready.Result.Data : null;
            var stop = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
            var token = stop.Token;
            transfer = new(query, now, stop, Task.Run(() => Read(query, previous, token)));
            live[query] = transfer;
        }
        transfer.Users++;
        return transfer;
    }

    internal void Release(ref Transfer? slot)
    {
        var transfer = slot;
        slot = null;
        if (transfer == null || --transfer.Users != 0) return;
        if (live.GetValueOrDefault(transfer.Query) == transfer) live.Remove(transfer.Query);
        transfer.Close();
    }

    private async Task<Result> Read(Key query, CloudReply? previous, CancellationToken token)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            var reply = await client.RequestAsync(query.Region, previous?.Frame, token, query.Weather,
                query.WeatherOnly, enhanceVisible: !query.WeatherOnly).ConfigureAwait(false);
            return reply.Status switch
            {
                "ok" => new(reply, "", 60_000),
                "unchanged" when previous != null => new(previous, "", 60_000),
                "unavailable" => new(null, "完成した観測を待っています", 15_000),
                "outside" => new(null, "観測範囲外", 15_000),
                _ => new(null, "配信元のデータを確認してください", 15_000)
            };
        }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException or
            OperationCanceledException or JsonException or InvalidDataException)
        {
            return new(null, e is JsonException or InvalidDataException ? "応答形式エラー" : "Win Hima Air の配信待ち", 10_000);
        }
    }
}

// Slot ownership and publication stay on the dispatcher. I/O never blocks the renderer.
internal sealed partial class HimawariLayer(HimawariTransfers transfers, Action<HimawariClouds?, float> publish)
{
    internal HimawariLayer(HimawariCloudClient client, Action<HimawariClouds?, float> publish)
        : this(new HimawariTransfers(client), publish) { }

    private static readonly CloudRegion Japan = new(118, 20, 155, 50, 1024, 832);
    private HimawariTransfers.Transfer? active, prepared, distant;
    private bool needDistant;
    private DateTimeOffset? distantFor;
    private Task pending = Task.CompletedTask;
    internal Task PendingInitialPatch => patch == null ? pending : Task.CompletedTask;
    private HimawariClouds? patch;
    private CloudReply? published;
    private string? heightMode;
    private bool includeWeather, weatherAvailable, windAvailable;
    private int opacity;
    private string status = "";

    internal static CloudRegion RegionFor(TerrainView view, CloudRegion? current)
    {
        // Far views use the full observation. At airports leave room for the
        // horizon and orbit so ordinary movement needs no further transfers.
        if (view.Level <= 6) return Japan;
        int km = view.Level switch { 7 => 1100, 8 => 600, 9 => 320, _ => 150 };
        // Resolve the 500 m visible product locally. Keep the same IPC and texture cap.
        int size = Math.Min(1024, km * 4);
        double north = km / 111.32, east = north / Math.Cos(view.Latitude * Math.PI / 180);
        if (current is { } old && old.Width == size && old.Height == size &&
            Math.Abs(old.North - old.South - north * 2) < 1e-6 &&
            Math.Abs(view.Longitude - (old.West + old.East) / 2) < east * .3 &&
            Math.Abs(view.Latitude - (old.South + old.North) / 2) < north * .3)
            return old;
        return new(view.Longitude - east, view.Latitude - north, view.Longitude + east, view.Latitude + north, size, size);
    }

    internal string Caption(TerrainView view, bool compact = false)
    {
        if (patch is not { } image) return status;
        var jst = image.ObservedAt.ToOffset(TimeSpan.FromHours(9));
        string stale = DateTimeOffset.UtcNow - image.ObservedAt > TimeSpan.FromMinutes(30) ? " 更新待ち" : "";
        int x = (int)Math.Floor((view.Longitude - image.West) * image.Width / (image.East - image.West));
        int y = (int)Math.Floor((image.North - view.Latitude) * image.Height / (image.North - image.South));
        string label = $"{jst:MM/dd HH:mm} JST{stale}";
        if (compact && includeWeather && !weatherAvailable) label += " 降水不明";
        if (includeWeather && !compact)
            label += !weatherAvailable ? " 降水データなし" : image.Weather == null ? " 降水なし" :
                windAvailable ? " 雨雪・風" : " 雨雪（風なし）";
        if (view.Latitude < 20 || view.Latitude > 50 || view.Longitude < 118 || view.Longitude > 155 ||
            x < 0 || x >= image.Width || y < 0 || y >= image.Height) return label + (compact ? " 範囲外" : " 中心は範囲外");
        int i = (y * image.Width + x) * 4;
        if (image.Weather is { } weather && weather[i]+weather[i+1] > 0)
        {
            label += compact ? " " : " 中心は";
            label += weather[i] == 0 ? "雪" : weather[i+1] == 0 ? "雨" : "雨雪混在";
            if (windAvailable)
            {
                int east = weather[i+2]-128, north = weather[i+3]-128;
                if (east != 0 || north != 0) label += $" {Math.Sqrt(east*east+north*north)*.25:F1}m/s";
            }
        }
        else if (compact && includeWeather && weatherAvailable) label += " 降水なし";
        if (opacity == 0) return label;
        string origin = heightMode == "NOAA" ? "NOAA" : "赤外推定";
        if (image.Rgba[i+3] == 0) return label + (compact ? " 雲なし" : " 中心に雲なし");
        double top = image.Rgba[i] * (20.0 / 255);
        return compact ? $"{label} 雲頂{top:F1}km({origin})" : $"{label} 中心の雲頂 約{top:F1} km（{origin}）";
    }

    internal void Rebind() => publish(patch, opacity * .01f);

    private void Clear(string message)
    {
        status = message;
        if (patch == null) return;
        published = null;
        patch = null;
        Rebind();
    }

    internal void CancelPreload() => transfers.Release(ref prepared);

    internal void Reset()
    {
        pending = Task.CompletedTask;
        CancelPreload();
        transfers.Release(ref active);
        transfers.Release(ref distant);
        needDistant = false;
        distantFor = null;
        Clear("");
    }

    internal Task Preload(TerrainView view, int percent, long now, CancellationToken lifetime, bool requestWeather = false)
    {
        if (lifetime.IsCancellationRequested) return Task.CompletedTask;
        var region = RegionFor(view, active?.Query.Region);
        var query = new HimawariTransfers.Key(region, requestWeather, requestWeather && percent == 0);
        if (prepared?.Query == query && (prepared.Fresh(now) ||
            prepared.Ready.IsCompletedSuccessfully && prepared.Ready.Result.Data != null)) return prepared.Ready;
        transfers.Release(ref prepared);
        if (active?.Query == query && active.Fresh(now)) return active.Ready;
        prepared = transfers.Acquire(query, now, lifetime);
        return prepared.Ready;
    }

    internal async Task UpdateAsync(TerrainView view, int percent, long now, CancellationToken lifetime,
        bool requestWeather = false, bool highFlight = false)
    {
        if (lifetime.IsCancellationRequested) return;
        needDistant = highFlight && percent > 0 && view.Level > 6;
        if (!needDistant && distant != null)
        {
            transfers.Release(ref distant);
            distantFor = null;
            if (patch?.Distant != null)
            {
                patch = patch with { Distant = null };
                Rebind();
            }
        }

        // Local clouds and weather take priority on the single pipe. The fade
        // waits only for this first publication, never for the extra coverage.
        var local = UpdateLocal(view, percent, now, lifetime, requestWeather);
        await local;
        if (lifetime.IsCancellationRequested || !needDistant || local != pending || patch == null) return;

        // The first 100 km aerial framing already starts this shared request.
        // Keep it through the descent and through local recentering at 500 m/px.
        if (distant == null || !distant.Fresh(now) || distantFor != patch.ObservedAt)
        {
            var next = transfers.Acquire(new(Japan, false, false), now, lifetime, patch.ObservedAt);
            transfers.Release(ref distant);
            distant = next;
            distantFor = patch.ObservedAt;
        }
        var request = distant;
        var result = await request.Ready;
        if (lifetime.IsCancellationRequested || request != distant || patch == null ||
            result.Data is not {} image || image.ObservedAt != patch.ObservedAt ||
            ReferenceEquals(patch.Distant?.Rgba, image.Rgba)) return;
        patch = patch with { Distant = ToPatch(image) };
        Rebind();
    }

    private Task UpdateLocal(TerrainView view, int percent, long now, CancellationToken lifetime, bool requestWeather)
    {
        bool omitClouds = requestWeather && percent == 0;
        // Prefer the actual requested destination over the current region's recentering margin.
        bool usePrepared = prepared is { Query: var candidate } && candidate.Weather == requestWeather &&
            candidate.WeatherOnly == omitClouds && RegionFor(view, candidate.Region) == candidate.Region;
        var region = usePrepared ? prepared!.Query.Region : RegionFor(view, active?.Query.Region);
        var query = new HimawariTransfers.Key(region, requestWeather, omitClouds);
        bool restyle = opacity != percent;
        opacity = percent;
        if (active?.Query == query && active.Fresh(now))
        {
            if (restyle && patch != null) Rebind();
            return pending;
        }

        // Acquire before releasing: a completed prefetch is bound synchronously, and an
        // in-flight prefetch becomes the foreground request without another pipe connection.
        var request = transfers.Acquire(query, now, lifetime);
        var preview = usePrepared && prepared!.Ready.IsCompletedSuccessfully ? prepared.Ready.Result.Data : null;
        if (usePrepared || prepared is {} p && (p.Query.Weather != requestWeather || p.Query.WeatherOnly != omitClouds))
            transfers.Release(ref prepared);
        bool compatible = active != null && active.Query.Weather == requestWeather && active.Query.WeatherOnly == omitClouds;
        transfers.Release(ref active);
        active = request;
        includeWeather = requestWeather;
        if (!request.Ready.IsCompletedSuccessfully)
        {
            // Keep geographically valid pixels through zoom/LOD changes. Do not carry an
            // unrelated airport's patch or a weather-only buffer into the new camera.
            // Fixed tours may dwell longer than the polling interval. Show the prepared
            // region right away while revalidating its generation with the server.
            if (preview != null) Publish(preview);
            else if (!compatible || patch == null || view.Longitude < patch.West || view.Longitude >= patch.East ||
                view.Latitude <= patch.South || view.Latitude > patch.North) Clear("接続中");
            else if (restyle) Rebind();
        }
        return pending = ApplyAsync(request, lifetime);
    }

    private async Task ApplyAsync(HimawariTransfers.Transfer request, CancellationToken lifetime)
    {
        var result = await request.Ready;
        if (lifetime.IsCancellationRequested || active != request) return;
        if (result.Data is not {} image)
        {
            Clear(result.Status);
            return;
        }
        if (!ReferenceEquals(published, image)) Publish(image);
    }

    private static HimawariClouds ToPatch(CloudReply image, HimawariClouds? far = null)
    {
        var region = image.Region;
        return new(region.West, region.South, region.East, region.North,
            region.Width, region.Height, image.Rgba, image.ObservedAt, image.Weather) { Distant = far };
    }

    private void Publish(CloudReply image)
    {
        published = image;
        heightMode = image.HeightMode;
        weatherAvailable = image.WeatherAvailable;
        windAvailable = image.WindAvailable;
        var far = patch?.Distant;
        patch = ToPatch(image, far?.ObservedAt == image.ObservedAt ? far : null);
        Rebind();
    }
}

internal sealed partial class GeoPane
{
    private HimawariLayer? cloudLayer;
    private bool animateWeather, realisticRain;
    private int weatherStrength;
    internal string CloudCaption(bool compact) => cloudLayer?.Caption(view, compact) ?? "地図を準備中";

    private bool CloudsEnabled(out bool weather, out int percent)
    {
        var settings = DesktopApp.Rendering;
        weather = settings.HimawariPrecipitationEnableBit;
        percent = settings.HimawariCloudsEnableBit ? settings.HimawariOpacityPercent : 0;
        return !closed && IsVisible && (settings.HimawariCloudsEnableBit || weather);
    }

    private HimawariLayer EnsureCloudLayer() => cloudLayer ??= new(
        owner is GeoPreview preview ? preview.CloudTransfers : new HimawariTransfers(new HimawariCloudClient()), (patch, opacity) =>
        {
            if (closed) return;
            renderer.SetHimawariClouds(patch, opacity, animateWeather, weatherStrength * .01f, realisticRain);
            drawPending = true;
            Subscribe();
        });

    private void CancelCloudPreload() => cloudLayer?.CancelPreload();

    private Task PreloadClouds(TerrainView target)
    {
        if (!CloudsEnabled(out var weather, out var percent) || owner.WindowState == System.Windows.WindowState.Minimized) return Task.CompletedTask;
        return EnsureCloudLayer().Preload(target, percent, Environment.TickCount64, lifetime.Token, weather);
    }

    // A fade may hide the last fraction of a pending cloud transfer. Never wait for
    // the pipe's full connection timeout when Win Hima Air is unavailable.
    private async Task WaitClouds(CancellationToken ct)
    {
        if (cloudLayer?.PendingInitialPatch is not { IsCompleted: false } task) return;
        await Task.WhenAny(task, Task.Delay(500, ct));
        ct.ThrowIfCancellationRequested();
    }

    internal void UpdateClouds(bool force=false)
    {
        if (!CloudsEnabled(out var weather, out var percent))
        {
            cloudLayer?.Reset();
            cloudLayer = null;
            return;
        }
        if (owner.WindowState == System.Windows.WindowState.Minimized) return;
        var settings = DesktopApp.Rendering;
        var layer = EnsureCloudLayer();
        bool animate = weather && settings.HimawariAnimationEnableBit;
        bool natural = weather && settings.HimawariRealisticRainEnableBit;
        bool restyle = animateWeather != animate || realisticRain != natural || weatherStrength != settings.HimawariWeatherStrengthPercent;
        realisticRain = natural;
        animateWeather = animate;
        weatherStrength = settings.HimawariWeatherStrengthPercent;
        if (force) layer.Reset();
        // Flight tracking sets FocusHeight before navigating. Zoom expresses
        // distance to the aircraft and cannot tell us how far the horizon is.
        _ = layer.UpdateAsync(view, percent, Environment.TickCount64, lifetime.Token, weather,
            highFlight: renderer.FocusHeight >= 1500);
        if (restyle) layer.Rebind();
        // The render worker can finish the first frame after WPF unsubscribes.
        if (animate && renderer.IsAnimatingWeather) Subscribe();
    }
}

internal sealed partial class GeoPreview
{
    internal HimawariTransfers CloudTransfers { get; } = new(new HimawariCloudClient());

    private void UpdateCloudLayers(bool force=false)
    {
        if (force) CloudTransfers.Invalidate();
        wide.UpdateClouds(force);
        detail?.UpdateClouds(force);
        airport?.UpdateClouds(force);
        if (settingsWindow is Win_AirMap.SettingsWindow w)
            w.WeatherStatus.Text = CloudCredit() is { Length: >0 } caption ? caption.Trim() : "雲・雨雪の表示はオフです。";
    }

    private string CloudCredit(bool compact = false)
    {
        if (!DesktopApp.Rendering.HimawariCloudsEnableBit && !DesktopApp.Rendering.HimawariPrecipitationEnableBit) return "";
        var labels = new List<string>(3);
        bool multi = views.Columns == 3;
        void Add(GeoPane? pane, string name)
        {
            if (pane?.IsVisible != true) return;
            string prefix = !compact ? name + " " : multi ? name[0] + ":" : "";
            labels.Add(prefix + pane.CloudCaption(compact));
        }
        Add(wide, "Wide");
        Add(detail, "Detail");
        Add(airport, "Airport");
        return compact ? "ひまわり(気象庁・加工) " + string.Join(" / ", labels)
            : "ひまわり（気象庁 加工）　" + string.Join("　", labels);
    }
}
