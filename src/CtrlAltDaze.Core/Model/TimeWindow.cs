namespace CtrlAltDaze.Core.Model;

/// <summary>"The time and day" (<c>time.check</c>): the one place that says whether a moment is in it, for the check and for <see cref="FlowClashes"/>.</summary>
public static class TimeWindow
{
    /// <summary>A missing end = all day; an end before the start = past midnight, which belongs to the day it began on.</summary>
    public static bool Contains(DateTime now, Days days, TimeOnly? from, TimeOnly? to)
    {
        var clock = TimeOnly.FromDateTime(now);
        if (from is not { } start || to is not { } end)
            return OnDay(now, days);
        if (start < end)
            return clock >= start && clock < end && OnDay(now, days);
        // Past midnight: the evening part is today's, the morning part yesterday's.
        return clock >= start ? OnDay(now, days) : clock < end && OnDay(now.AddDays(-1), days);
    }

    public static bool OnDay(DateTime when, Days days) => (days & (Days)(1 << (((int)when.DayOfWeek + 6) % 7))) != 0;
}
