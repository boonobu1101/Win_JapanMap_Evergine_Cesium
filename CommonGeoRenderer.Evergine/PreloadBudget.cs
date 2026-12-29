using System.Diagnostics;
using System.Runtime.InteropServices;

namespace CommonGeoRenderer.Native;

// Owned by one preload loop. Rendering only publishes the time of a slow frame,
// so there is no monitoring thread, timer or system polling between preloads.
public sealed class PreloadBudget
{
    private static long slowFrame;
    private long nextSample;
    private long previousIdle, previousTotal;
    private double cpu = 100;
    private long previousProcess;
    private bool throttle;
    private long recoverAfter;
    private long available;

    public (int DelayMs, int Loads) Sample()
    {
        long now = Stopwatch.GetTimestamp();
        if (now >= nextSample)
        {
            nextSample = now + Stopwatch.Frequency / 4;
            cpu = 100;
            available = 0;
            if (OperatingSystem.IsWindows() && GetSystemTimes(out long idle, out long kernel, out long user))
            {
                // Windows includes idle time in kernel time, across all logical CPUs.
                long total = kernel + user;
                if (previousTotal > 0)
                    cpu = BusyPercent(idle - previousIdle, total - previousTotal);
                // A quiet PC can still see large spikes when every tile is local.
                // Compare process time with the same system-wide time delta.
                if (GetProcessTimes(-1, out _, out _, out long kernelTime, out long userTime))
                {
                    var process = kernelTime + userTime;
                    if (previousProcess > 0 && total > previousTotal)
                    {
                        double percent = 100.0 * (process - previousProcess) / (total - previousTotal);
                        if (percent >= 15) recoverAfter = now + Stopwatch.Frequency;
                        throttle = now < recoverAfter || ShouldThrottle(throttle, percent);
                    }
                    previousProcess = process;
                }
                previousIdle = idle;
                previousTotal = total;
                available = AvailableMemory();
            }
            else previousTotal = 0;
        }

        long delayed = Volatile.Read(ref slowFrame);
        return Choose(throttle ? 100 : cpu, available, delayed != 0 && now - delayed < Stopwatch.Frequency);
    }

    internal static bool ShouldThrottle(bool active, double processPercent)
        => processPercent >= (active ? 9 : 15);

    internal static long AvailableMemory()
    {
        if (!OperatingSystem.IsWindows()) return 0;
        var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        return GlobalMemoryStatusEx(ref memory) && memory.Load < 90 ? memory.AvailablePhysical : 0;
    }

    internal static double BusyPercent(long idle, long total) =>
        total <= 0 || idle < 0 || idle > total ? 100 : 100.0 * (total - idle) / total;

    // Scale the limits to JapanMap's three tile workers. Only the background
    // loader samples this budget. Foreground map requests keep the usual limit.
    internal static (int DelayMs, int Loads) Choose(double cpu, long available, bool delayed)
    {
        if (delayed || available < (4L << 30)) return (16, 1);
        return cpu switch
        {
            < 40 => (4, 3),
            < 60 => (4, 2),
            < 75 => (8, 2),
            _ => (16, 1)
        };
    }

    internal static void ObservePresentation(long start, long end)
    {
        if (start <= 0 || end < start) return;
        long now = Stopwatch.GetTimestamp();
        // Use actual draw / presentation latency, never the interval between
        // submissions (an idle map may intentionally receive no frames).
        if (end - start > Stopwatch.Frequency / 30 || now - start > Stopwatch.Frequency / 15)
            Volatile.Write(ref slowFrame, now);
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetProcessTimes(nint process, out long created, out long exited,
        out long kernel, out long user);

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length, Load;
        public long TotalPhysical, AvailablePhysical, TotalPageFile, AvailablePageFile,
            TotalVirtual, AvailableVirtual, AvailableExtendedVirtual;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus memory);
}
