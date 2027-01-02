using System.IO;
using Win_AirMap.Models;
using Win_AirMap.Services;

namespace Win_JapanMap.Services;

// The dispatcher owns each cache entry. Only the selected key is looked up on disk.
// The worker returns positions in observation time; displayed trails use display time.
internal sealed class PinpTrackHistory : IDisposable
{
    private readonly record struct Identity(string Root, bool Playback, double Delay, string Key, string Flight, string Reg);
    private sealed class Entry
    {
        internal List<RenderedTrackPoint> Points = [];
        internal DateTime Last;
        internal long Used;
    }

    private readonly Dictionary<Identity, Entry> cache = new();
    private readonly PinpTrackArchive reader = new();
    private readonly SemaphoreSlim serial = new(1);
    private CancellationTokenSource? cancel;
    private Task<IReadOnlyList<RenderedTrackPoint>>? pending;
    private Entry? selected;
    private (List<RenderedTrackPoint> Points, DateTime Last)? backup;
    private IReadOnlyList<RenderedTrackPoint>? previousTail;
    private SpecialFlightInfo? previousInfo, previousRoute;
    private long sequence;
    internal int Reads { get; private set; }
    internal bool Loading => pending is { IsCompleted: false };

    internal static string RecordingRoot(string folder, string playbackFile)
    {
        if (string.IsNullOrWhiteSpace(folder)) folder = DataRecordingService.DefaultFolder;
        if (string.IsNullOrWhiteSpace(playbackFile)) return folder;
        var dir = Path.HasExtension(playbackFile) ? Path.GetDirectoryName(playbackFile)
            : Path.TrimEndingDirectorySeparator(playbackFile);
        if (string.IsNullOrEmpty(dir)) return folder;
        if (DateTime.TryParseExact(Path.GetFileName(dir),"yyyyMMdd",System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None,out _))
            return Path.GetDirectoryName(dir) ?? folder;
        return dir;
    }

    internal SpecialFlightInfo? Update(RenderedAircraft plane, SpecialFlightInfo? info, string folder,
        bool playback, DateTime now, double delay)
    {
        var id = new Identity(folder, playback, delay, plane.Key, plane.RouteFlight, plane.Reg);
        if (!cache.TryGetValue(id, out var entry))
        {
            if (cache.Count >= 24) cache.Remove(cache.MinBy(kv => kv.Value.Used).Key);
            cache[id] = entry = new();
        }
        bool rewind = now < entry.Last;
        if (entry != selected || rewind || (now-entry.Last).TotalSeconds > 60)
        {
            Stop();
            selected = entry;
            entry.Used = ++sequence;
            if (rewind || now-entry.Last > TimeSpan.FromHours(24)) entry.Points = [];
            if (entry.Points.Count == 0 || (now-entry.Last).TotalSeconds > 30)
            {
                var saved = entry.Points;
                if (folder.Length != 0 && plane.Key.Length != 0)
                {
                    backup = (saved, entry.Last);
                    entry.Points = [];
                    cancel = new();
                    Reads++;
                    pending = LoadAsync(plane, folder, now, delay, saved.ToArray(), cancel.Token);
                }
            }
        }
        entry.Last = now;
        if (pending is { IsCompleted: true })
        {
            if (pending.IsCompletedSuccessfully)
                entry.Points = Join(pending.Result, entry.Points);
            else if (pending.Exception is {} error) System.Diagnostics.Debug.WriteLine(error);
            previousTail = null;
            backup = null;
            pending = null;
            cancel?.Dispose();
            cancel = null;
        }
        var points = entry.Points;
        var recent = info?.Track ?? plane.GeoTrackPoints;
        if (points.Count == 0 || now - points[^1].Time >= TimeSpan.FromSeconds(10))
        {
            foreach (var p in recent)
            {
                if (p.Time is not {} time || time > now || time < now.AddHours(-24) ||
                    points.Count > 0 && time - points[^1].Time < TimeSpan.FromSeconds(10)) continue;
                points.Add(p);
            }
            if (!plane.IsPositionEstimated && (points.Count == 0 || now-points[^1].Time >= TimeSpan.FromSeconds(10)))
                points.Add(new(plane.Lat,plane.Lon,plane.AltitudeFt,plane.IsGround,Time:now));
            previousTail = null;
        }
        int expired = 0;
        while (expired < points.Count && now-points[expired].Time > TimeSpan.FromHours(24)) expired++;
        if (expired > 0)
        {
            points.RemoveRange(0,expired);
            previousTail = null;
        }
        if (ReferenceEquals(previousTail,recent) && ReferenceEquals(previousInfo,info)) return previousRoute;
        // Keep the denser live tail, especially for turns near an airport.
        if (points.Count == 0) return info;
        int prefix = points.Count;
        if (recent.Count > 0 && recent[0].Time is {} first)
            while (prefix > 0 && points[prefix-1].Time >= first) prefix--;
        if (prefix == 0) return info;
        var combined = new RenderedTrackPoint[prefix+recent.Count];
        points.CopyTo(0,combined,0,prefix);
        for (int i=0; i<recent.Count; i++) combined[prefix+i] = recent[i];
        previousTail = recent;
        previousInfo = info;
        return previousRoute = info == null ? new("",0,"",combined,null,null,null) : info with { Track = combined };
    }

    private async Task<IReadOnlyList<RenderedTrackPoint>> LoadAsync(RenderedAircraft plane, string folder, DateTime now,
        double delay, IReadOnlyList<RenderedTrackPoint> saved, CancellationToken token)
    {
        try
        {
            await serial.WaitAsync(token).ConfigureAwait(false);
            try
            {
                return await Task.Run(() =>
                {
                    var since = saved.Count == 0 ? null : saved[^1].Time?.AddSeconds(-delay-30);
                    var fixes = reader.Read(folder, plane, now.AddSeconds(-delay), token, since);
                    if (fixes.Count == 0) return saved;
                    var shown = fixes.Select(p => p with { Time = p.Time?.AddSeconds(delay) }).ToArray();
                    return shown[0].IsGround ? shown : Join(saved,shown);
                }, token).ConfigureAwait(false);
            }
            finally { serial.Release(); }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return []; }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or
            System.Text.Json.JsonException or ArgumentException or NotSupportedException) { return saved; }
    }

    private static List<RenderedTrackPoint> Join(IReadOnlyList<RenderedTrackPoint> earlier, IReadOnlyList<RenderedTrackPoint> later)
    {
        if (later.Count == 0) return [..earlier];
        int n = earlier.Count;
        while (n>0 && earlier[n-1].Time >= later[0].Time) n--;
        if (n == 0) return [..later];
        var a = earlier[n-1];
        var b = later[0];
        var seconds = (b.Time!.Value - a.Time!.Value).TotalSeconds;
        if (seconds > 300 || GeoMath.DistanceNm(a.Lat,a.Lon,b.Lat,b.Lon)*1.852 > 3 + seconds*.40)
            return [..later];
        return [..earlier.Take(n), ..later];
    }

    internal void Stop()
    {
        if (selected != null && backup is {} interrupted)
            (selected.Points,selected.Last) = interrupted;
        backup = null;
        previousTail = null;
        previousInfo = previousRoute = null;
        cancel?.Cancel();
        cancel?.Dispose();
        cancel = null;
        pending = null;
        selected = null;
    }

    public void Dispose()
    {
        Stop();
        cache.Clear();
    }
}
