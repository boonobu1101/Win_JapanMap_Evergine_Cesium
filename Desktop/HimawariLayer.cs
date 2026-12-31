using CommonGeoRenderer;
using Himawari.Link;
using System.IO;
using System.Text.Json;

namespace Win_JapanMap;

// One patch per visible camera. All state transitions except the pipe I/O run
// on the owner dispatcher. An old request cannot replace a new camera's patch.
internal sealed class HimawariLayer(HimawariCloudClient client, Action<HimawariClouds?, float> publish)
{
    private CloudRegion? area;
    private HimawariClouds? patch;
    private string? generation;
    private string? heightMode;
    private bool includeWeather, weatherOnly, weatherAvailable, windAvailable;
    private int opacity;
    private long nextPoll;
    private CancellationTokenSource? pending;
    private string status = "";

    internal static CloudRegion RegionFor(TerrainView view, CloudRegion? current)
    {
        // Far views use the full observation. At airports leave room for the
        // horizon and orbit so ordinary movement needs no further transfers.
        if (view.Level <= 6) return new(118, 20, 155, 50, 1024, 832);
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

    internal string Caption(TerrainView view)
    {
        if (patch is not { } image) return status;
        var jst = image.ObservedAt.ToOffset(TimeSpan.FromHours(9));
        string stale = DateTimeOffset.UtcNow - image.ObservedAt > TimeSpan.FromMinutes(30) ? " 更新待ち" : "";
        int x = (int)Math.Floor((view.Longitude - image.West) * image.Width / (image.East - image.West));
        int y = (int)Math.Floor((image.North - view.Latitude) * image.Height / (image.North - image.South));
        string label = $"{jst:MM/dd HH:mm} JST{stale}";
        if (includeWeather)
            label += !weatherAvailable ? " 降水データなし" : image.Weather == null ? " 降水なし" :
                windAvailable ? " 雨雪・風" : " 雨雪（風なし）";
        if (view.Latitude < 20 || view.Latitude > 50 || view.Longitude < 118 || view.Longitude > 155 ||
            x < 0 || x >= image.Width || y < 0 || y >= image.Height) return label + " 中心は範囲外";
        int i = (y * image.Width + x) * 4;
        if (image.Weather is { } weather && weather[i]+weather[i+1] > 0)
        {
            label += weather[i] == 0 ? " 中心は雪" : weather[i+1] == 0 ? " 中心は雨" : " 中心は雨雪混在";
            if (windAvailable)
            {
                int east = weather[i+2]-128, north = weather[i+3]-128;
                if (east != 0 || north != 0) label += $" {Math.Sqrt(east*east+north*north)*.25:F1}m/s";
            }
        }
        if (opacity == 0) return label;
        string origin = heightMode == "NOAA" ? "NOAA" : "赤外推定";
        if (image.Rgba[i+3] == 0) return label + " 中心に雲なし";
        return $"{label} 中心の雲頂 約{image.Rgba[i] * (20.0 / 255):F1} km（{origin}）";
    }

    internal void Rebind() => publish(patch, opacity * .01f);

    private void Clear(string message)
    {
        status = message;
        generation = null;
        if (patch == null) return;
        patch = null;
        Rebind();
    }

    internal void Reset()
    {
        pending?.Cancel();
        pending = null;
        area = null;
        nextPoll = 0;
        Clear("");
    }

    internal async Task UpdateAsync(TerrainView view, int percent, long now, CancellationToken lifetime,
        bool requestWeather = false)
    {
        var region = RegionFor(view, area);
        bool omitClouds = requestWeather && percent == 0;
        if (area != region || includeWeather != requestWeather || weatherOnly != omitClouds)
        {
            Reset();
            area = region;
            includeWeather = requestWeather;
            weatherOnly = omitClouds;
        }
        if (opacity != percent)
        {
            opacity = percent;
            if (patch != null) Rebind();
        }
        if (pending != null || now < nextPoll || lifetime.IsCancellationRequested) return;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        pending = request;
        if (patch == null) status = "接続中";
        var previous = generation;
        try
        {
            var result = await Task.Run(() => client.RequestAsync(region, previous, request.Token, requestWeather,
                omitClouds, enhanceVisible: !omitClouds), request.Token);
            if (request.IsCancellationRequested) return;
            nextPoll = now + 60_000;
            if (result.Status == "unchanged") return;
            if (result.Status != "ok")
            {
                Clear(result.Status switch
                {
                    "unavailable" => "完成した観測を待っています",
                    "outside" => "観測範囲外",
                    _ => "配信元のデータを確認してください"
                });
                nextPoll = now + 15_000;
                return;
            }
            generation = result.Frame;
            heightMode = result.HeightMode;
            weatherAvailable = result.WeatherAvailable;
            windAvailable = result.WindAvailable;
            patch = new(region.West, region.South, region.East, region.North,
                region.Width, region.Height, result.Rgba, result.ObservedAt, result.Weather);
            Rebind();
        }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException or
            OperationCanceledException or JsonException or InvalidDataException)
        {
            if (request.IsCancellationRequested) return;
            Clear(e is JsonException or InvalidDataException ? "応答形式エラー" : "Win Hima Air の配信待ち");
            nextPoll = now + 10_000;
        }
        finally { if (pending == request) pending = null; }
    }
}

internal sealed partial class GeoPane
{
    private HimawariLayer? cloudLayer;
    private bool animateWeather;
    private int weatherStrength;
    internal string CloudCaption => cloudLayer?.Caption(view) ?? "地図を準備中";

    internal void UpdateClouds(bool force=false)
    {
        var settings = DesktopApp.Rendering;
        bool weather = settings.HimawariPrecipitationEnableBit;
        if (closed || !IsVisible || !(settings.HimawariCloudsEnableBit || weather))
        {
            cloudLayer?.Reset();
            cloudLayer = null;
            return;
        }
        if (displayed == null || owner.WindowState == System.Windows.WindowState.Minimized) return;
        cloudLayer ??= new(new HimawariCloudClient(), (patch, opacity) =>
        {
            if (closed) return;
            renderer.SetHimawariClouds(patch, opacity, animateWeather, weatherStrength * .01f);
            drawPending = true;
            Subscribe();
        });
        bool animate = weather && settings.HimawariAnimationEnableBit;
        bool restyle = animateWeather != animate || weatherStrength != settings.HimawariWeatherStrengthPercent;
        animateWeather = animate;
        weatherStrength = settings.HimawariWeatherStrengthPercent;
        if (force) cloudLayer.Reset();
        _ = cloudLayer.UpdateAsync(view, settings.HimawariCloudsEnableBit ? settings.HimawariOpacityPercent : 0,
            Environment.TickCount64, lifetime.Token, weather);
        if (restyle) cloudLayer.Rebind();
        // The render worker can finish the first frame after WPF unsubscribes.
        if (animate && renderer.IsAnimatingWeather) Subscribe();
    }
}

internal sealed partial class GeoPreview
{
    private void UpdateCloudLayers(bool force=false)
    {
        wide.UpdateClouds(force);
        detail?.UpdateClouds(force);
        airport?.UpdateClouds(force);
        if (settingsWindow is Win_AirMap.SettingsWindow w)
            w.WeatherStatus.Text = CloudCredit() is { Length: >0 } caption ? caption.Trim() : "雲・雨雪の表示はオフです。";
    }

    private string CloudCredit()
    {
        if (!DesktopApp.Rendering.HimawariCloudsEnableBit && !DesktopApp.Rendering.HimawariPrecipitationEnableBit) return "";
        var labels = new List<string>(3);
        if (wide.IsVisible) labels.Add("Wide " + wide.CloudCaption);
        if (detail?.IsVisible == true) labels.Add("Detail " + detail.CloudCaption);
        if (airport?.IsVisible == true) labels.Add("Airport " + airport.CloudCaption);
        return "\nひまわり（気象庁 加工）　" + string.Join("　", labels);
    }
}
