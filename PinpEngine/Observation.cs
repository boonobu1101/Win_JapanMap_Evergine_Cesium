using System.Globalization;
using System.Text.Json;

namespace PinpEngine;

// Subset of Win_Hima_Air's schema 3. The nationwide RGBA observation already
// contains the optical fields. There's no need to decode its optional B03 zoom
// detail (another 54 MB per observation) at inset resolution.
internal sealed record Observation(int Schema, DateTimeOffset ObservedAt, string HeightMode,
    int Width, int Height, float[] Region, string CloudFile, string MapFile, string? ContextFile,
    int MapWidth, int MapHeight, bool PendingNoaa, DateTimeOffset? PreviousCloudAt,
    bool FineVisible, string? DetailFile)
{
    internal static Observation? Map(string root) => Read(root, Path.Combine(root, "latest.json"), mapOnly: true);

    private static Observation? Read(string root, string path, bool mapOnly = false)
    {
        try
        {
            using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            var m = JsonSerializer.Deserialize<Observation>(input, JsonSerializerOptions.Web);
            if (m == null || m.Schema != 3 ||
                m.Region is not [var w, var s, var e, var n] || w < -180 || e > 180 || s < -90 || n > 90 || e <= w || n <= s ||
                m.Width is < 1 or > 8192 || m.Height is < 1 or > 8192)
                return null;
            if (!mapOnly && (m.PendingNoaa || m.PreviousCloudAt.HasValue ||
                m.HeightMode is not ("NOAA" or "IR") || m.ObservedAt == default ||
                m.ObservedAt.Offset != TimeSpan.Zero || m.ObservedAt.Ticks % (TimeSpan.TicksPerMinute * 10) != 0 ||
                (m.FineVisible && m.DetailFile == null) ||
                !FrameTexture.Complete(root, m.CloudFile, m.Width, m.Height, 4) ||
                (m.DetailFile != null && !FrameTexture.Complete(root, m.DetailFile, m.Width*2, m.Height*2, 1))))
                return null;
            if (m.MapWidth == 0 && m.MapHeight == 0) m = m with { MapWidth = m.Width, MapHeight = m.Height };
            if (m.MapWidth is < 1 or > 8192 || m.MapHeight is < 1 or > 8192 ||
                !FrameTexture.Complete(root, m.MapFile, m.MapWidth, m.MapHeight, 4) ||
                (m.ContextFile != null && !FrameTexture.Complete(root, m.ContextFile, 2700, 1900, 4)))
                return null;
            return m;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            return null;
        }
    }

    internal static Observation At(string root, DateTimeOffset time)
    {
        string path = Path.Combine(root, "history", time.UtcDateTime.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture) + ".json");
        var frame = Read(root, path);
        if (frame?.ObservedAt != time) frame = Read(root, Path.Combine(root, "latest.json"));
        return frame?.ObservedAt == time ? frame : throw new InvalidDataException("対象時刻のひまわり観測データがありません。");
    }

    internal static DateTimeOffset[] Discover(string root, int minutes)
    {
        var times = new SortedSet<DateTimeOffset>();
        var latest = Read(root, Path.Combine(root, "latest.json"));
        if (latest != null) times.Add(latest.ObservedAt);
        var folder = Path.Combine(root, "history");
        var window = TimeSpan.FromMinutes(Math.Clamp(minutes, 0, 1440));
        if (Directory.Exists(folder))
        {
            foreach (string path in Directory.EnumerateFiles(folder, "????????????.json").OrderDescending(StringComparer.Ordinal))
            {
                if (!DateTimeOffset.TryParseExact(Path.GetFileNameWithoutExtension(path), "yyyyMMddHHmm",
                    CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time)) continue;
                if (times.Count > 0 && times.Max - time > window) break;
                if (!times.Contains(time) && Read(root, path)?.ObservedAt == time) times.Add(time);
            }
        }
        return times.Where(t => times.Max - t <= window).ToArray();
    }
}
