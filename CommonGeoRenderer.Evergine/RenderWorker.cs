namespace CommonGeoRenderer.Native;

public sealed partial class TileRenderer
{
    private readonly object renderGate = new();
    private readonly object frameGate = new();
    private Thread? renderWorker;
    private RenderFrame? pendingFrame;
    private bool stoppingWorker;
    private Exception? renderFailure;

    public string? LargeOrbitTargetKey { get; set; }
    public bool SolarPreview { get; set; }
    public bool AnimateSun { get; set; }
    public float LargeOrbitBaseDistance { get; set; }

    private sealed record RenderFrame(float Yaw, float Tilt, float Distance, float Scale,
        bool Verify, int East, int North, double Seconds, float Aspect, float LookUp,
        float? FocusHeight, float Fade, FlightStyle Style, DateTimeOffset SolarTime,
        IReadOnlyList<MapPlace> Places, AircraftMotion Motion, IReadOnlyList<ScreenOverlay> Overlays, string? LargeOrbitTargetKey, float LargeOrbitBaseDistance, bool AnimateSun);

    private RenderFrame CaptureFrame(float yaw, float tilt, float distance, float scale,
        bool verify, int east, int north, double seconds) => new(yaw, tilt, distance, scale,
        verify, east, north, seconds, Aspect, LookUp, FocusHeight, Fade,
        SolarPreview && (!Style.Atmosphere || Style.ForceNight) ? Style with { Atmosphere=true, ForceNight=false } : Style,
        SolarTime ?? DateTimeOffset.UtcNow, Places, motion, ScreenOverlays, LargeOrbitTargetKey, LargeOrbitBaseDistance, AnimateSun);

    // Only the latest pending camera is useful. Never accumulate a queue of obsolete frames.
    public void QueueDraw(float yaw, float tilt, float distance, float scale, int east, int north, double seconds)
    {
        var frame = CaptureFrame(yaw, tilt, distance, scale, false, east, north, seconds);
        lock (frameGate)
        {
            if (renderFailure is { } failure) throw new InvalidOperationException("Render worker failed", failure);
            pendingFrame = frame;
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
            lock (frameGate)
            {
                while (!stoppingWorker && pendingFrame == null) Monitor.Wait(frameGate);
                if (stoppingWorker) return;
                frame = pendingFrame!;
                pendingFrame = null;
            }
            try
            {
                lock (renderGate)
                {
                    if (terrain != null && chain != null) DrawCore(frame);
                }
            }
            catch (Exception ex)
            {
                lock (frameGate) { renderFailure = ex; pendingFrame = null; }
                return;
            }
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
