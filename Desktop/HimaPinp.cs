using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using CommonGeoRenderer.Native;
using PinpEngine;
using Win_AirMap.Models;
using Win_JapanMap.Services;

namespace Win_JapanMap;

// Dispatcher owns the timeline. Only an immutable request and the cancellation
// token cross into the worker. Completed images can outlive a tour stop.
internal sealed partial class HimaPinp(Action invalidate) : IDisposable
{
    internal readonly record struct View(string Root, double Lat, double Lon, double Depression,
        double Distance, int Width, int Height);
    private sealed record Frame(DateTimeOffset Time, View Camera, ScreenOverlay Image, ScreenOverlay Stamp);
    private readonly DispatcherTimer clock = new(DispatcherPriority.Background);
    private readonly SemaphoreSlim worker = new(1);
    private readonly List<Frame> frames = [];
    private CancellationTokenSource? loading;
    private View? current;
    private (double Lat, double Lon) target;
    private Frame? shown;
    private ScreenOverlay? credit;
    private double deadline, nextFrame, nextScan, period;
    private int minutes;
    private bool complete;
    internal string Status { get; private set; } = "オフ";
    internal DateTimeOffset? VisibleTime => flight == null ? shown?.Time : null;
    internal bool Visible => shown != null;
    internal bool Active => clock.IsEnabled;

    internal static DateTimeOffset[] Sample(DateTimeOffset[] times, int width, int height)
    {
        int limit = Math.Min(60, 64 * 1024 * 1024 / (width * height * 4));
        if (times.Length <= limit) return times;
        return Enumerable.Range(0, limit)
            .Select(i => times[(int)Math.Round(i * (times.Length - 1d) / (limit - 1))]).ToArray();
    }

    internal void Start(HimaPinpSettings settings, double lat, double lon, bool restart = true,
        RenderedAircraft? aircraft = null, SpecialFlightInfo? special = null)
    {
        if (!settings.EnableBit) { Dispose(); return; }
        double now = GeoPane.Now;
        if (!restart && (!Active || now >= deadline)) return;
        if (restart) deadline = settings.DisplaySeconds == 0 ? double.PositiveInfinity : now + settings.DisplaySeconds;
        if (restart)
        {
            flight = aircraft;
            focus = aircraft == null ? null : special;
            trail = null;
            if (aircraft == null) trailSurface = null;
        }
        var view = new View(settings.Root.Length == 0 ? HimaRenderer.DefaultRoot : settings.Root,
            lat, lon, settings.Depression, flight == null ? settings.DistanceKm : 100, settings.Width, settings.Height);
        if (focus != null) view = FitFlightMap(view, focus);
        if (current != view || flight != null) frames.Clear();
        current = view;
        target = (lat, lon);
        minutes = settings.Minutes;
        period = flight == null ? 1 / settings.Fps : 1;
        clock.Tick -= Tick;
        clock.Tick += Tick;
        Schedule(now);
        clock.Start();
        CancelLoad();
        if (restart) Show(null);
        BeginLoad(true);
    }

    // Follow a moving target only once it has moved visibly on the regional map.
    // Camera motion must never extend the display timeout.
    internal void Follow(HimaPinpSettings settings, double lat, double lon, RenderedAircraft? aircraft = null,
        SpecialFlightInfo? special = null)
    {
        if (!Active || current is not {} view) return;
        target = (lat, lon);
        if (flight != null && aircraft != null)
        {
            bool changed = (focus == null) != (special == null);
            if (shown != null && (focus != special || flight.Lat != lat || flight.Lon != lon ||
                flight.AltitudeFt != aircraft.AltitudeFt || flight.IsGround != aircraft.IsGround ||
                !ReferenceEquals(flight.GeoTrackPoints, aircraft.GeoTrackPoints)))
                trail = DrawTrail(shown.Camera, aircraft, special);
            flight = aircraft;
            focus = special;
            if (changed)
            {
                Start(settings, lat, lon, false);
                return;
            }
            if (special != null)
            {
                // The regional view is centred on the route, not the aircraft.
                if (shown?.Camera == view && FitFlightMap(view with { Lat = lat, Lon = lon }, special, view) != view)
                    Start(settings, lat, lon, false);
                return;
            }
        }
        if (flight == null ? frames.Count == 0 : shown?.Camera != view) return;
        double north = (lat - view.Lat) * 111, east = (lon - view.Lon) * 111 * Math.Cos(lat * Math.PI / 180);
        if (north * north + east * east > Math.Pow(view.Distance * (flight == null ? .015 : .07), 2))
            Start(settings, lat, lon, false);
    }

    private void CancelLoad()
    {
        loading?.Cancel();
        loading = null;
    }

    private void Show(Frame? frame)
    {
        if (shown == frame) return;
        shown = frame;
        nextFrame = GeoPane.Now + period;
        if (frame != null) Schedule(GeoPane.Now);
        invalidate();
    }

    private void Schedule(double now)
    {
        // A slow playback speed must not delay expiry. WPF timers round down to ms.
        double delay = Math.Min(deadline - now, nextFrame > now ? nextFrame - now : period);
        clock.Interval = TimeSpan.FromMilliseconds(Math.Max(1, Math.Ceiling(delay * 1000)));
    }

    private void Tick(object? sender, EventArgs args)
    {
        double now = GeoPane.Now;
        if (now >= deadline)
        {
            clock.Stop();
            CancelLoad();
            trail = null;
            trailSurface = null;
            flight = null;
            focus = null;
            Show(null);
            Status = "表示終了・次の画面切替を待っています。 " + Status;
            return;
        }
        if (now >= nextScan && loading == null) BeginLoad(false);
        Schedule(now);
        if (flight != null || now < nextFrame || frames.Count == 0) return;
        int next = shown == null ? 0 : frames.IndexOf(shown) + 1;
        if (next < frames.Count) Show(frames[next]);
        else if (complete) Show(frames[0]);
    }

    private async void BeginLoad(bool restart)
    {
        if (current is not {} view) return;
        using var source = new CancellationTokenSource();
        loading = source;
        var token = source.Token;
        int range = minutes;
        var resume = restart ? shown?.Time : null;
        int spacing = (int)Math.Min(50, period * 400);
        complete = false;
        if (restart) Status = flight == null ? "保存済みの観測を確認中…" : "飛行軌跡の地図を準備中…";
        try
        {
            // Coalesce a burst of layout, camera and text-field changes.
            if (restart) await Task.Delay(160, token);
            await worker.WaitAsync(token);
            try
            {
                if (flight != null)
                {
                    await LoadFlightMap(view, token);
                    return;
                }
                var times = await Task.Run(() => Sample(HimaRenderer.Discover(view.Root, range),
                    view.Width, view.Height), token);
                token.ThrowIfCancellationRequested();
                frames.RemoveAll(f => !times.Contains(f.Time));
                if (times.Length == 0)
                {
                    Show(null);
                    Status = "観測履歴がありません。参照先 " + view.Root;
                    return;
                }
                if (restart && frames.Count > 0 && frames[0].Time == times[0]) Show(frames[0]);
                // Moving continuously (for example between saved views) must not
                // replay only the oldest observations. Resume at the next timestamp.
                int start = resume.HasValue ? Array.FindIndex(times, t => t > resume.Value) : 0;
                if (start < 0) start = 0;
                var known = frames.Select(f => f.Time).ToHashSet();
                int skipped = 0;
                var dispatcher = clock.Dispatcher;
                await Task.Run(async () =>
                {
                    HimaRenderer? renderer = null;
                    try
                    {
                        for (int i = 0; i < times.Length; i++)
                        {
                            var time = times[(start + i) % times.Length];
                            token.ThrowIfCancellationRequested();
                            if (known.Contains(time)) continue;
                            // Space out uploads even when the entire timeline is on disk.
                            if (renderer != null) await Task.Delay(spacing, token);
                            renderer ??= new HimaRenderer();
                            byte[] pixels;
                            try
                            {
                                pixels = renderer.Render(view.Root, time, view.Lat, view.Lon,
                                    view.Depression, view.Distance, view.Width, view.Height, token);
                            }
                            catch (Exception ex) when (ex is IOException or InvalidDataException)
                            {
                                // Recorder retention or compression can race a previous scan.
                                if (++skipped == times.Length) throw;
                                continue;
                            }
                            await dispatcher.InvokeAsync(() =>
                            {
                                token.ThrowIfCancellationRequested();
                                var stamp = Label($"ひまわり   {JapanTime(time)} JST", 14);
                                var frame = new Frame(time, view, new(pixels, view.Width, view.Height, 0, 0, 1, 1), stamp);
                                int at = frames.FindIndex(f => f.Time > time);
                                frames.Insert(at < 0 ? frames.Count : at, frame);
                                if (shown == null || resume.HasValue && frames.Count == 1) Show(frame);
                                Status = $"読み込み中  {frames.Count} / {times.Length} 枚";
                            }, DispatcherPriority.Background, token);
                        }
                    }
                    finally { renderer?.Dispose(); }
                }, token);
                token.ThrowIfCancellationRequested();
                Status = $"{JapanTime(frames[0].Time)} ～ {JapanTime(frames[^1].Time)} JST　{frames.Count} 枚"
                    + (skipped > 0 ? $"（読み込み失敗 {skipped} 枚）" : "");
            }
            finally { worker.Release(); }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (token.IsCancellationRequested) return;
            if (frames.Count == 0) Show(null);
            Status = (flight == null ? "観測" : "飛行軌跡の地図") + "の読み込みに失敗しました。 " + ex.Message;
            try { DesktopApp.Log("HimaPinp " + ex); }
            catch (UnauthorizedAccessException) { }
        }
        finally
        {
            if (loading == source)
            {
                loading = null;
                complete = true;
                nextScan = flight != null && shown?.Camera == view
                    ? double.PositiveInfinity : GeoPane.Now + (frames.Count == 0 ? 10 : 60);
            }
        }
    }

    private static string JapanTime(DateTimeOffset time) => time.ToOffset(TimeSpan.FromHours(9)).ToString("MM/dd HH:mm");

    private static ScreenOverlay Label(string text, int fontSize)
    {
        var label = new TextBlock { Text = text, FontSize = fontSize, Foreground = Brushes.White,
            Background = new SolidColorBrush(Color.FromArgb(190, 9, 21, 36)), Padding = new Thickness(5, 1, 5, 1) };
        label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return GeoPreview.RasterizeOverlay(label, (int)Math.Ceiling(label.DesiredSize.Width),
            (int)Math.Ceiling(label.DesiredSize.Height));
    }

    internal void Append(List<ScreenOverlay> overlays, ScreenOverlay marker, double width, double height, double bottom)
    {
        if (shown is not {} frame || width < 40 || height < bottom + 24) return;
        credit ??= Label("気象庁・NOAA / NASA・Natural Earth・国土地理院 / Geolonia（加工）", 10);
        double scale = Math.Min(1, Math.Min((width - 20) / frame.Image.Width, (height - bottom - 20) / frame.Image.Height));
        double w = frame.Image.Width * scale, h = frame.Image.Height * scale;
        double x = width - w - 10, y = height - h - bottom - 10;
        void Add(ScreenOverlay image, double factor, bool lower = false)
        {
            double iw = image.Width * factor, ih = image.Height * factor;
            overlays.Add(image with { X = (float)((lower ? x + w - iw : x) / width),
                Y = (float)((lower ? y + h - ih : y) / height), W = (float)(iw / width), H = (float)(ih / height) });
        }
        Add(frame.Image, scale);
        if (trail != null) Add(trail, scale);
        Add(frame.Stamp, Math.Min(scale, w / frame.Stamp.Width));
        Add(credit, Math.Min(scale, w / credit.Width), true);

        // During recentering the previous frame may still be visible. Project
        // against its camera, never the pending request. Reuse the locator pixels.
        var camera = frame.Camera;
        var projection = Projection(camera);
        if (projection.Project(target.Lat, target.Lon) is not {} point) return;
        if (flight != null)
        {
            point = FlightPoint(camera,projection,flight,point);
            marker = AircraftIcon(flight,projection);
        }
        double diameter = Math.Min(marker.Width, Math.Min(w, h) / 8);
        double left = point.X * scale - diameter / 2, top = point.Y * scale - diameter / 2;
        if (left < 0 || top < 0 || left + diameter > w || top + diameter > h) return;
        overlays.Add(marker with { X = (float)((x + left) / width), Y = (float)((y + top) / height),
            W = (float)(diameter / width), H = (float)(diameter / height) });
    }

    public void Dispose()
    {
        clock.Stop();
        clock.Tick -= Tick;
        CancelLoad();
        frames.Clear();
        flight = null;
        focus = null;
        trail = null;
        trailSurface = null;
        current = null;
        credit = null;
        Status = "オフ";
        Show(null);
    }
}

internal sealed partial class GeoPane
{
    internal Action? PinpViewChanged;
    internal bool HasScreenOverlays(List<ScreenOverlay> layers) => renderer.ScreenOverlays.SequenceEqual(layers);
    internal (double Lat, double Lon) PinpCenter => (view.Latitude, view.Longitude);
    internal Size PinpSize
    {
        get
        {
            var dpi = VisualTreeHelper.GetDpi(viewport);
            return new(viewport.ActualWidth * dpi.DpiScaleX, viewport.ActualHeight * dpi.DpiScaleY);
        }
    }
}

internal sealed partial class GeoPreview
{
    private HimaPinp? pinp;
    private readonly PinpTrackHistory pinpHistory = new();

    private SpecialFlightInfo? PinpRoute(RenderedAircraft? aircraft)
    {
        if (aircraft == null)
        {
            pinpHistory.Stop();
            return null;
        }
        var info = SpecialInfo(aircraft);
        bool playback = vm.IsDataPlaying;
        var now = playback ? vm.DataPlaybackTime : DateTime.Now;
        if (now == null) return info;
        var settings = vm.Settings;
        var root = PinpTrackHistory.RecordingRoot(settings.DataRecordingFolder, playback ? settings.DataPlaybackFile : "");
        return pinpHistory.Update(aircraft, info, root, playback, now.Value,
            settings.EnableInterpolation ? settings.DisplayDelaySeconds : 0);
    }

    private GeoPane? PinpPane => views.Children.OfType<GeoPane>().LastOrDefault(p => p.IsVisible);

    private void SetupPinp()
    {
        var settings = vm.Settings.HimaPinp;
        settings.PropertyChanged += Change;
        void Change(object? sender, System.ComponentModel.PropertyChangedEventArgs args) => RestartPinp();
        foreach (GeoPane pane in views.Children)
            pane.PinpViewChanged = () => { if (settings.EnableBit && pane == PinpPane) RestartPinp(); };
        ContentRendered += (_, _) => RestartPinp();
        Closed += (_, _) =>
        {
            settings.PropertyChanged -= Change;
            pinpHistory.Dispose();
            pinp?.Dispose();
        };
    }

    private RenderedAircraft? PinpFlight()
    {
        var key = orbitKey ?? (airportStay is { Started: not null, Returning: null, Finished: false } stay ? stay.Target : null);
        return key == null ? null : CurrentFlight(key);
    }

    private void RestartPinp()
    {
        var settings = vm.Settings.HimaPinp;
        if (!settings.EnableBit || stopping)
        {
            vm.Settings.RuntimePinpTrailKey = null;
            pinpHistory.Dispose();
            pinp?.Dispose();
            pinp = null;
            return;
        }
        if (!IsLoaded || PinpPane is not {} pane) return;
        pinp ??= new(() => { if (!closed) refreshScreenOverlays?.Invoke(); });
        var aircraft = PinpFlight();
        vm.Settings.RuntimePinpTrailKey = aircraft?.Key;
        var (lat, lon) = aircraft == null ? pane.PinpCenter : (aircraft.Lat, aircraft.Lon);
        pinp.Start(settings, lat, lon, aircraft: aircraft, special: PinpRoute(aircraft));
    }

    private void UpdatePinp()
    {
        if (pinp is { Active: true } && PinpPane is {} pane)
        {
            var aircraft = PinpFlight();
            if (vm.Settings.RuntimePinpTrailKey != aircraft?.Key) RestartPinp();
            else
            {
                var (lat, lon) = aircraft == null ? pane.PinpCenter : (aircraft.Lat, aircraft.Lon);
                pinp.Follow(vm.Settings.HimaPinp, lat, lon, aircraft, PinpRoute(aircraft));
            }
        }
        else
        {
            pinpHistory.Stop();
            vm.Settings.RuntimePinpTrailKey = null;
        }
        if (settingsWindow is Win_AirMap.SettingsWindow w)
            w.HimaPinpStatus.Text = pinp?.Status ?? "オフ";
    }
}
