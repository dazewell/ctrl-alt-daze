using CtrlAltDaze.Core.Catalog;

namespace CtrlAltDaze.Core.Model;

/// <summary>A condition that one way to start can hardly meet.</summary>
/// <param name="Start">The place of that way in <see cref="Flow.Triggers"/>.</param>
/// <param name="OfFlow">The condition is one of the flow's own, not of that event.</param>
/// <param name="Check">Its place in its list.</param>
/// <param name="Why">A sentence of its own: "The PC is on battery then."</param>
/// <param name="Fix">What the fix does ("Use 3 minutes"); "" = none but removing the condition.</param>
/// <param name="Fixed">The condition with the fix; null = none.</param>
public sealed record FlowClash(int Start, bool OfFlow, int Check, string Why, string Fix = "", StepNode? Fixed = null);

/// <summary>
/// Conditions that contradict what starts the flow (T32.2, D-195), so it may never start. Pure, and only ever a warning: a check that can't
/// answer lets the flow start (D-081), a late schedule may meet one after all, and only a setting written out is judged, never a value.
/// </summary>
public static class FlowClashes
{
    /// <summary>
    /// How long without input before Windows says the person stepped away. Windows documents that there is such a time, not how long it is:
    /// this one was measured (D-195).
    /// </summary>
    public static readonly TimeSpan AwayAfter = TimeSpan.FromMinutes(4);

    private const int AwayFix = 3; // minutes, safely under it

    public static IReadOnlyList<FlowClash> Find(Flow flow)
    {
        ArgumentNullException.ThrowIfNull(flow);
        List<FlowClash> found = [];
        for (var start = 0; start < flow.Triggers.Count; start++)
        {
            var trigger = flow.Triggers[start];
            Add(trigger.OnlyIf, ofFlow: false);
            Add(flow.OnlyIf, ofFlow: true);

            void Add(ValueList<StepNode> checks, bool ofFlow)
            {
                for (var i = 0; i < checks.Count; i++)
                {
                    if (Of(trigger, checks[i]) is { } clash)
                        found.Add(clash with { Start = start, OfFlow = ofFlow, Check = i });
                }
            }
        }
        return found;
    }

    private static FlowClash? Of(Trigger trigger, StepNode check)
    {
        // One that keeps trying may see its fact change; one that is turned off asks nothing.
        if (!check.Enabled || check.RetryCount > 0 || check.RetryFor > TimeSpan.Zero)
            return null;
        return (trigger, check.Step) switch
        {
            (EventTrigger { Name: "session.away" }, "pc.idle") => Away(check),
            (EventTrigger { Name: "power.battery" }, "power.source") => Opposite(check, "pluggedIn", "onBattery", "The PC is on battery then."),
            (EventTrigger { Name: "power.ac" }, "power.source") => Opposite(check, "onBattery", "pluggedIn", "The PC is plugged in then."),
            (EventTrigger { Name: "session.lock" }, "pc.locked") => Opposite(check, "unlocked", "locked", "The PC is locked then."),
            (EventTrigger { Name: "session.unlock" }, "pc.locked") => Opposite(check, "locked", "unlocked", "The PC is unlocked then."),
            (ScheduleTrigger schedule, "time.check") when TriggerText.IsValidSchedule(schedule) => Time(schedule, check),
            _ => null,
        };
    }

    private static FlowClash? Away(StepNode check)
    {
        if (Setting(check, "is") != "idle" || !Duration.TryParse(Setting(check, "for"), out var idle) || idle <= AwayAfter)
            return null;
        return new(0, false, 0, $"Windows usually says you stepped away after about {AwayAfter.TotalMinutes:0} minutes without input; this condition asks for {Duration.Format(idle)}.",
            $"Use {AwayFix} minutes", With(check, "for", $"{AwayFix}m"));
    }

    private static FlowClash? Opposite(StepNode check, string clashes, string fits, string why)
    {
        if (Setting(check, "is") != clashes)
            return null;
        var spec = ProviderCatalog.Find(check.Step)!.FindParam("is")!;
        return new(0, false, 0, why, $"Use “{spec.CaptionOf(fits)}”", With(check, "is", fits));
    }

    private static FlowClash? Time(ScheduleTrigger schedule, StepNode check)
    {
        if (!TriggerText.TryParseDays(Setting(check, "days"), out var days) || Setting(check, "is") is not ("inside" or "outside") || !Clock("from", out var from) || !Clock("to", out var to)
            || from is null != to is null)
            return null;
        var inside = Setting(check, "is") == "inside";
        return Due(schedule).Any(when => TimeWindow.Contains(when, days, from, to) == inside) ? null
            : new(0, false, 0, schedule is OnceTrigger ? "Its time is ruled out by this condition." : "Every one of its times is ruled out by this condition.");

        // False = something is written that isn't a time.
        bool Clock(string name, out TimeOnly? time)
        {
            var parsed = TriggerText.TryParseTime(Setting(check, name), out var read);
            time = parsed ? read : null;
            return parsed || string.IsNullOrWhiteSpace(Setting(check, name));
        }
    }

    /// <summary>Every time of one week a schedule is due; one that repeats does so each week.</summary>
    private static IEnumerable<DateTime> Due(ScheduleTrigger schedule)
    {
        var week = Enumerable.Range(0, 7).Select(d => new DateTime(2024, 1, 1).AddDays(d)); // a Monday
        return schedule switch
        {
            OnceTrigger once => [once.When],
            AtTrigger at => week.Where(d => TimeWindow.OnDay(d, at.Days)).Select(d => d + at.Time.ToTimeSpan()),
            EveryTrigger every => week.SelectMany(d => Times(every).Select(t => d + t)),
            _ => [],
        };
    }

    private static IEnumerable<TimeSpan> Times(EveryTrigger every)
    {
        var day = TimeSpan.FromDays(1);
        var first = (every.From ?? TimeOnly.MinValue).ToTimeSpan();
        var last = every.To is not { } to ? day - TimeSpan.FromTicks(1) : to.ToTimeSpan() + (to < every.From ? day : TimeSpan.Zero);
        for (var at = first; at <= last; at += every.Interval)
            yield return at;
    }

    /// <summary>What is written, else the default; a value like <c>{ask.answer}</c> matches nothing.</summary>
    private static string? Setting(StepNode check, string name) =>
        check.With.TryGetValue(name, out var set) && set is ScalarParam { Text: var text } && !string.IsNullOrWhiteSpace(text) ? text.Trim()
            : ProviderCatalog.Find(check.Step)?.FindParam(name)?.Default;

    private static StepNode With(StepNode check, string name, string value) =>
        check with { With = new([.. check.With.Where(p => p.Key != name), new(name, new ScalarParam(value))]) };
}
