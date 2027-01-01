namespace CommonGeoRenderer;

// Retarget only on a new snapshot. The vertex shader evaluates the segment between updates.
public readonly record struct AircraftSegment(AircraftPose Start, AircraftPose End)
{
    public static double Turn(double from, double to) => Math.IEEERemainder(to - from, 360);

    public AircraftPose Sample(double fraction)
    {
        if (fraction >= 1) return End;
        if (fraction <= 0) return Start;
        return End with
        {
            Longitude = double.Lerp(Start.Longitude, End.Longitude, fraction),
            Latitude = double.Lerp(Start.Latitude, End.Latitude, fraction),
            HeightMetres = double.Lerp(Start.HeightMetres, End.HeightMetres, fraction),
            PositionOpacity = float.Lerp(Start.PositionOpacity, End.PositionOpacity, (float)fraction),
            TrackDegrees = Start.TrackDegrees + Turn(Start.TrackDegrees, End.TrackDegrees) * fraction
        };
    }

    public static bool IsContinuous(AircraftPose a, AircraftPose b)
    {
        if (a.Key.Length == 0 || a.Key != b.Key || !ReferenceEquals(a.Model, b.Model)) return false;
        double north = (a.Latitude - b.Latitude) * 111320;
        double east = (a.Longitude - b.Longitude) * 111320 * Math.Cos(b.Latitude * Math.PI / 180);
        return east*east + north*north <= 2000*2000 && Math.Abs(a.HeightMetres - b.HeightMetres) <= 500;
    }
}

public sealed class AircraftMotion
{
    private Dictionary<string,AircraftSegment> active = new(StringComparer.Ordinal);
    private Dictionary<string,AircraftSegment>? spare;
    private double started;
    private double duration;
    public int Revision { get; private set; }
    public Dictionary<string,AircraftSegment>.ValueCollection Segments => active.Values;
    public double Duration => duration;
    public double Elapsed(double now) => Math.Clamp(now - started, 0, duration);
    public bool TryGetSegment(string key, out AircraftSegment segment) => active.TryGetValue(key, out segment);
    public AircraftPose? Sample(string key,double now)
        =>active.TryGetValue(key,out var segment)?segment.Sample(duration>0?Elapsed(now)/duration:1):null;

    // A published motion state is immutable while a render frame is using it.
    public AircraftMotion Retarget(ReadOnlySpan<AircraftPose> frame, double seconds, double interval)
    {
        var next = new AircraftMotion();
        next.ReplaceFrom(this,frame,seconds,interval);
        return next;
    }

    public void Replace(ReadOnlySpan<AircraftPose> frame, double seconds, double interval) =>
        ReplaceFrom(this,frame,seconds,interval);

    // Write into an unpublished destination. The source can still be in use
    // by the render worker. For an in-place update keep the original swap.
    public void ReplaceFrom(AircraftMotion source, ReadOnlySpan<AircraftPose> frame, double seconds, double interval)
    {
        if (!double.IsFinite(seconds) || !double.IsFinite(interval) || interval < 0)
            throw new ArgumentOutOfRangeException(nameof(interval));
        bool blend = interval > 0 && seconds >= source.started && seconds - source.started <= 1;
        double fraction = source.duration > 0 ? source.Elapsed(seconds) / source.duration : 1;
        bool moving = false;
        var destination = ReferenceEquals(source,this) ? spare ??= new(StringComparer.Ordinal) : active;
        destination.Clear();
        // Each published frame owns its segments. Avoid copying large segments through
        // multiple dictionary growth steps while the previous frame is still in use.
        destination.EnsureCapacity(frame.Length);
        foreach (ref readonly var next in frame)
        {
            var start = next;
            if (blend && source.active.TryGetValue(next.Key, out var previous) &&
                AircraftSegment.IsContinuous(previous.End, next))
            {
                start = previous.Sample(fraction);
                moving |= start.Longitude != next.Longitude || start.Latitude != next.Latitude ||
                    start.HeightMetres != next.HeightMetres || start.TrackDegrees != next.TrackDegrees ||
                    start.Ground != next.Ground || start.PositionOpacity != next.PositionOpacity;
            }
            destination[next.Key] = new(start, next);
        }
        if (ReferenceEquals(source,this)) (active, spare) = (destination, active);
        started = seconds;
        duration = moving ? Math.Min(interval, .25) : 0;
        Revision = source.Revision + 1;
    }
}
