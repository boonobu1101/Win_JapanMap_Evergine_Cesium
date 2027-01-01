namespace CommonGeoRenderer.Native;

public sealed partial class TileRenderer
{
    private readonly object renderGate = new();
    private readonly object frameGate = new();
    private Thread? renderWorker;
    private RenderFrame? pendingFrame;
    // Only written while holding renderGate. A queued frame may already have been
    // dequeued when an upload or a synchronous fade frame replaces its camera.
    private volatile int sceneVersion;
    private int pendingVersion;
    private bool stoppingWorker;
    private Exception? renderFailure;

    public string? LargeOrbitTargetKey { get; set; }
    public TrackedFlightEffects TrackingEffects { get; set; }
    public bool SolarPreview { get; set; }
    public bool AnimateSun { get; set; }
    public float LargeOrbitBaseDistance { get; set; }
    // Local metres relative to the map centre. Keep sub-cell camera motion off the integer terrain grid.
    public System.Numerics.Vector3 CameraOffset { get; set; }
    public float CameraRoll { get; set; }

    private readonly record struct RenderFrame(float Yaw, float Tilt, float Distance, float Scale,
        bool Verify, int East, int North, double Seconds, float Aspect, float LookUp,
        float? FocusHeight, System.Numerics.Vector3 CameraOffset, float CameraRoll, float Fade, FlightStyle Style, DateTimeOffset SolarTime,
        IReadOnlyList<MapPlace> Places, AircraftMotion Motion, IReadOnlyList<ScreenOverlay> Overlays, string? LargeOrbitTargetKey, float LargeOrbitBaseDistance, bool AnimateSun, TrackedFlightEffects TrackingEffects);

    private RenderFrame CaptureFrame(float yaw, float tilt, float distance, float scale,
        bool verify, int east, int north, double seconds) => new(yaw, tilt, distance, scale,
        verify, east, north, seconds, Aspect, LookUp, FocusHeight, CameraOffset, CameraRoll, Fade,
        SolarPreview && (!Style.Atmosphere || Style.ForceNight) ? Style with { Atmosphere=true, ForceNight=false } : Style,
        SolarTime ?? DateTimeOffset.UtcNow, Places, motion, ScreenOverlays, LargeOrbitTargetKey, LargeOrbitBaseDistance, AnimateSun, TrackingEffects);

    // Only the latest pending camera is useful. Never accumulate a queue of obsolete frames.
    public void QueueDraw(float yaw, float tilt, float distance, float scale, int east, int north, double seconds)
    {
        var version = sceneVersion;
        lock (frameGate)
        {
            if (renderFailure is { } failure) throw new InvalidOperationException("Render worker failed", failure);
            pendingFrame = CaptureFrame(yaw, tilt, distance, scale, false, east, north, seconds);
            pendingVersion = version;
            if (renderWorker == null)
            {
                stoppingWorker = false;
                renderWorker = new Thread(RenderLoop) { IsBackground = true, Name = "Evergine render" };
                if (OperatingSystem.IsWindows()) renderWorker.SetApartmentState(ApartmentState.STA);
                renderWorker.Start();
            }
            Monitor.Pulse(frameGate);
        }
    }

    private void RenderLoop()
    {
        while (true)
        {
            RenderFrame frame;
            int version;
            lock (frameGate)
            {
                while (!stoppingWorker && pendingFrame == null) Monitor.Wait(frameGate);
                if (stoppingWorker) return;
                frame = pendingFrame.GetValueOrDefault();
                workerMotion = frame.Motion;
                version = pendingVersion;
                pendingFrame = null;
            }
            try
            {
                lock (renderGate)
                {
                    if (version == sceneVersion && terrain != null && chain != null) DrawCore(frame);
                }
            }
            catch (Exception ex)
            {
                lock (frameGate) { renderFailure = ex; pendingFrame = null; }
                return;
            }
            finally { lock (frameGate) workerMotion = null; }
        }
    }

    private void StopRenderWorker()
    {
        Thread? worker;
        lock (frameGate)
        {
            stoppingWorker = true;
            pendingFrame = null;
            worker = renderWorker;
            Monitor.PulseAll(frameGate);
        }
        worker?.Join();
        lock (frameGate) { renderWorker = null; renderFailure = null; }
    }
}
