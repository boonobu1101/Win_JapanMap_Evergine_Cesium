using Win_AirMap.Models;

namespace Win_AirMap.Services;

public sealed record YouTubeChatCameraScheduleEvaluation(
    bool IsAccepting,
    bool IsExecuted,
    DateTime SlotStart,
    DateTime WindowEnd,
    DateTime NextSlotStart,
    string StatusText);

public sealed class YouTubeChatCameraScheduleGate
{
    private DateTime _executedSlotStart = DateTime.MinValue;

    public YouTubeChatCameraScheduleEvaluation Evaluate(AppSettings settings, DateTime now)
    {
        var intervalMinutes = Math.Clamp(settings.YouTubeChatCameraScheduleIntervalMinutes, 1, 1440);
        var startMinute = Math.Clamp(settings.YouTubeChatCameraScheduleStartMinute, 0, 59);
        var startSecond = Math.Clamp(settings.YouTubeChatCameraScheduleStartSecond, 0, 59);
        var windowSeconds = Math.Clamp(
            settings.YouTubeChatCameraAcceptWindowSeconds,
            1,
            Math.Max(1, intervalMinutes * 60));

        var anchor = now.Date.AddMinutes(startMinute).AddSeconds(startSecond);
        var slotStart = ResolveSlotStart(anchor, intervalMinutes, now);
        var windowEnd = slotStart.AddSeconds(windowSeconds);
        var nextSlotStart = now < windowEnd
            ? slotStart.AddMinutes(intervalMinutes)
            : ResolveSlotStart(anchor, intervalMinutes, now.AddMinutes(intervalMinutes)).AddMinutes(intervalMinutes);
        var isAccepting = now >= slotStart && now < windowEnd;
        var isExecuted = _executedSlotStart == slotStart;
        var status = isAccepting
            ? isExecuted
                ? $"executed; next {nextSlotStart:HH:mm:ss}"
                : $"accepting until {windowEnd:HH:mm:ss}"
            : $"waiting next {NextFutureSlotStart(slotStart, intervalMinutes, now):HH:mm:ss}";

        return new YouTubeChatCameraScheduleEvaluation(
            isAccepting,
            isExecuted,
            slotStart,
            windowEnd,
            isAccepting ? nextSlotStart : NextFutureSlotStart(slotStart, intervalMinutes, now),
            status);
    }

    public bool TryReserve(AppSettings settings, DateTime now, out YouTubeChatCameraScheduleEvaluation evaluation)
    {
        evaluation = Evaluate(settings, now);
        if (!evaluation.IsAccepting || evaluation.IsExecuted)
        {
            return false;
        }

        _executedSlotStart = evaluation.SlotStart;
        evaluation = Evaluate(settings, now);
        return true;
    }

    public void Reset()
    {
        _executedSlotStart = DateTime.MinValue;
    }

    private static DateTime ResolveSlotStart(DateTime anchor, int intervalMinutes, DateTime now)
    {
        var interval = TimeSpan.FromMinutes(intervalMinutes);
        var slotStart = anchor;
        if (now >= anchor)
        {
            var slotCount = Math.Floor((now - anchor).TotalSeconds / interval.TotalSeconds);
            slotStart = anchor.AddTicks((long)(slotCount * interval.Ticks));
        }

        while (slotStart > now)
        {
            slotStart -= interval;
        }

        while (slotStart + interval <= now)
        {
            slotStart += interval;
        }

        return slotStart;
    }

    private static DateTime NextFutureSlotStart(DateTime slotStart, int intervalMinutes, DateTime now)
    {
        var interval = TimeSpan.FromMinutes(intervalMinutes);
        var next = slotStart;
        while (next <= now)
        {
            next += interval;
        }

        return next;
    }
}
