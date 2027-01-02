using System.IO;
using Win_AirMap.Models;
using Win_JapanMap.Services;
using Win_JapanMap.Settings;

namespace Win_JapanMap;

internal sealed partial class GeoPreview
{
    private SpecialSession? special;
    private bool specialOrbit;

    // There is one serial filter worker. The dispatcher reads only published snapshots.
    private sealed class SpecialSession : IDisposable
    {
        private readonly CancellationTokenSource cancel = new();
        private readonly SpecialFlightDetector detector;
        private readonly Dictionary<(string Key, string Event), DateTime> filmed = new();
        private Dictionary<string, (string Flight, SpecialFlightInfo Info)> active = new();
        private DateTime sampled;
        internal DateTime Time;
        internal readonly bool Playback;
        internal readonly string Folder;
        internal SpecialSession(DateTime time, bool playback, string folder)
        {
            Time = time;
            Playback = playback;
            Folder = folder;
            var history = new FlightRouteHistory();
            detector = new(history);
            var token = cancel.Token;
            _ = Task.Run(() =>
            {
                try { history.Load(folder, time, Path.Combine(DesktopApp.Root,"FlightRoutes"), token); }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { }
                catch (Exception e) { DesktopApp.Log("FlightRoutes " + e.Message); }
            });
        }

        internal Dictionary<string, (string, SpecialFlightInfo)>? Scan(IReadOnlyList<RenderedAircraft> planes,
            DateTime now, double age)
        {
            if ((now-sampled).TotalSeconds < 1) return null;
            sampled = now;
            var hits = new Dictionary<string, (string, SpecialFlightInfo)>();
            foreach (var p in planes)
                if (p.IsFresh(age) && detector.Observe(p,now) is {} info)
                    hits[p.Key] = (p.RouteFlight,info);
            return hits;
        }

        internal void Publish(Dictionary<string, (string, SpecialFlightInfo)> hits) => active = hits;
        internal SpecialFlightInfo? Find(RenderedAircraft p) =>
            !p.IsGround && !p.IsPositionEstimated && active.TryGetValue(p.Key,out var match) && match.Flight == p.RouteFlight
                ? match.Info : null;

        internal void Record(string key, string id)
        {
            foreach (var old in filmed.Where(kv => Time-kv.Value >= TimeSpan.FromMinutes(10)).Select(kv => kv.Key).ToArray())
                filmed.Remove(old);
            filmed[(key,id)] = Time;
        }

        internal RenderedAircraft? Select(IReadOnlyList<RenderedAircraft> planes, double age, double? offshoreKm) =>
            active.Count == 0 ? null : PickSpecial(planes,Find,filmed,Time,age,offshoreKm);

        public void Dispose()
        {
            cancel.Cancel();
            cancel.Dispose();
        }
    }

    internal static RenderedAircraft? PickSpecial(IReadOnlyList<RenderedAircraft> planes,
        Func<RenderedAircraft,SpecialFlightInfo?> lookup,
        IReadOnlyDictionary<(string Key,string Event),DateTime> filmed, DateTime time, double age, double? offshoreKm)
    {
        int best = 0;
        RenderedAircraft? selected = null;
        foreach (var p in planes)
        {
            if (lookup(p) is not {} hit || hit.Priority <= best || !p.CanStartTracking ||
                !LargeAircraftSelector.IsEligible(p,age,allowAnySize:true) || !JapanOutline.Allows(p,offshoreKm) ||
                filmed.TryGetValue((p.Key,hit.EventId), out var last) && time-last < TimeSpan.FromMinutes(10)) continue;
            selected = p;
            best = hit.Priority;
        }
        return selected;
    }

    private void ResetSpecial()
    {
        special?.Dispose();
        special = null;
        if (planned?.SpecialEvent != null) planned = null;
    }

    private SpecialSession? SpecialForFrame()
    {
        if (!tour.SpecialFlightSelectionEnableBit || (!vm.IsDataPlaying && !vm.IsRunning)) return null;
        var playback = vm.IsDataPlaying;
        var time = playback ? vm.DataPlaybackTime : DateTime.Now;
        if (!time.HasValue) return null;
        var folder = vm.Settings.DataRecordingFolder;
        if (special != null && (special.Playback != playback || special.Time > time.Value || special.Folder != folder))
            ResetSpecial();
        special ??= new(time.Value,playback,folder);
        special.Time = time.Value;
        return special;
    }

    internal static IReadOnlyList<RenderedAircraft> OrdinaryTraffic(IReadOnlyList<RenderedAircraft> all,
        Func<RenderedAircraft,SpecialFlightInfo?> lookup) => all.Where(p => lookup(p) == null).ToArray();

    private IReadOnlyList<RenderedAircraft> TourTraffic(bool excludeSpecial) =>
        excludeSpecial && special != null ? OrdinaryTraffic(latest,SpecialInfo) : latest;

    internal SpecialFlightInfo? SpecialInfo(RenderedAircraft plane) =>
        tour.SpecialFlightSelectionEnableBit ? special?.Find(plane) : null;

    private void SpecialSettingChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs change)
    {
        if (change.PropertyName != nameof(AirportTourSettings.SpecialFlightSelectionEnableBit)) return;
        ResetSpecial();
        if (stopping) return;
        if (specialOrbit && !tour.SpecialFlightSelectionEnableBit)
        {
            StopPlaneOrbit();
            nextTour = DateTime.Now;
        }
        UpdatePinp();
        TickLabels();
    }
}
