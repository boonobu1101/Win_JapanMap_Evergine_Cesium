using System.Text.Json.Serialization;
using Win_AirMap.Models;

namespace Win_JapanMap.Aircraft;

// Static metadata is sent on change. Track history uses exact suffix/prefix deltas,
// with a reset for corrections or discontinuities (never an approximate match).
internal sealed class AircraftPayloadEncoder
{
    private readonly Dictionary<string, AircraftFrame> _previous = new(StringComparer.Ordinal);
    private bool _reset = true;

    public void Reset()
    {
        _previous.Clear();
        _reset = true;
    }

    public AircraftEnvelope Encode(IReadOnlyList<AircraftFrame> frames, object modelLibrary, bool efficient)
    {
        if (!efficient) Reset();
        var reset = _reset;
        var active = frames.Select(x => x.Key).ToHashSet(StringComparer.Ordinal);
        var removed = _previous.Keys.Where(x => !active.Contains(x)).ToArray();
        foreach (var key in removed) _previous.Remove(key);
        var updates = new List<AircraftUpdate>(frames.Count);
        foreach (var frame in frames)
        {
            _previous.TryGetValue(frame.Key, out var previous);
            // Own the snapshots: the producer is allowed to reuse mutable lists.
            var current = frame with
            {
                Track = SnapshotTrack(frame.Track, previous?.Track, previous?.TrackVersion),
                PatternTrack = SnapshotTrack(frame.PatternTrack, previous?.PatternTrack, previous?.PatternTrackVersion),
                TrackVersion = (frame.Track as RenderedTrackSnapshot)?.Version,
                PatternTrackVersion = (frame.PatternTrack as RenderedTrackSnapshot)?.Version
            };
            updates.Add(new AircraftUpdate(
                frame.Key,
                previous is not null && Equals(previous.Metadata, frame.Metadata) ? null : frame.Metadata,
                frame.Motion,
                BuildTrackDelta(previous?.Track, current.Track),
                BuildTrackDelta(previous?.PatternTrack, current.PatternTrack)));
            _previous[frame.Key] = current;
        }
        _reset = false;
        return new AircraftEnvelope(1, reset, updates, removed, modelLibrary);
    }

    private static IReadOnlyList<RenderedTrackPoint> SnapshotTrack(IReadOnlyList<RenderedTrackPoint> source,
        IReadOnlyList<RenderedTrackPoint>? previous, long? previousVersion)
        => source is RenderedTrackSnapshot snapshot && snapshot.Version == previousVersion && previous is not null
            ? previous : source.TakeLast(240).ToArray();

    internal static AircraftTrackDelta? BuildTrackDelta(IReadOnlyList<RenderedTrackPoint>? previous, IReadOnlyList<RenderedTrackPoint> current)
    {
        if (previous is null) return new(true, 0, current);
        if (ReferenceEquals(previous, current)) return null;
        if (previous.SequenceEqual(current)) return null;
        // Skip old points until the start of the current bounded history is found.
        for (var drop = 0; drop < previous.Count; drop++)
        {
            var overlap = previous.Count - drop;
            if (overlap > current.Count || previous[drop] != current[0]) continue;
            if (previous.Skip(drop).SequenceEqual(current.Take(overlap)))
                return new(false, drop, current.Skip(overlap).ToArray());
        }
        return new(true, 0, current);
    }
}

internal sealed record AircraftFrame(string Key, object Metadata, object Motion,
    IReadOnlyList<RenderedTrackPoint> Track, IReadOnlyList<RenderedTrackPoint> PatternTrack)
{
    internal long? TrackVersion { get; init; }
    internal long? PatternTrackVersion { get; init; }
}
internal sealed record AircraftTrackDelta(bool Reset, int Drop, IReadOnlyList<RenderedTrackPoint> Points);
internal sealed record AircraftUpdate(string Key,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] object? Metadata,
    object Motion,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AircraftTrackDelta? Track,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AircraftTrackDelta? PatternTrack);
internal sealed record AircraftEnvelope(int JapanAircraftProtocol, bool Reset,
    IReadOnlyList<AircraftUpdate> Updates, IReadOnlyList<string> Removed, object ModelLibrary)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? MotionSampleMs { get; init; }
}
