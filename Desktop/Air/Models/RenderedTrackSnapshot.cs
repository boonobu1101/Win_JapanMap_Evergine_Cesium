using System.Collections;

namespace Win_AirMap.Models;

// Owns its points. A version is never reused, including after history resets.
public sealed class RenderedTrackSnapshot : IReadOnlyList<RenderedTrackPoint>
{
    private static long _nextVersion;
    private readonly RenderedTrackPoint[] _points;
    public RenderedTrackSnapshot(IEnumerable<RenderedTrackPoint> points)
    {
        _points = points.ToArray();
        Version = Interlocked.Increment(ref _nextVersion);
    }
    public long Version { get; }
    public int Count => _points.Length;
    public RenderedTrackPoint this[int index] => _points[index];
    public IEnumerator<RenderedTrackPoint> GetEnumerator() => ((IEnumerable<RenderedTrackPoint>)_points).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
