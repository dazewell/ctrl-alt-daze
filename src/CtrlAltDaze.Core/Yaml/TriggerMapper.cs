using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Core.Validation;

namespace CtrlAltDaze.Core.Yaml;

/// <summary>
/// Maps a flow's <c>triggers:</c> (M20). A trigger that can't be understood is dropped with a warning on its flow, so the
/// flow stays and its other triggers keep working (D-021). Warnings, not errors: errors would disable the whole flow.
/// </summary>
internal static class TriggerMapper
{
    public static ValueList<Trigger> Read(List<TriggerDocument>? documents, string path, string flowId, ICollection<Problem> problems,
        Func<List<NodeDocument>?, string, ValueList<StepNode>> onlyIf)
    {
        var triggers = new List<Trigger>();
        for (var i = 0; i < (documents?.Count ?? 0); i++)
        {
            var itemPath = $"{path}[{i}]";
            string? why;
            Trigger? trigger;
            if (documents![i] is null)
                (trigger, why) = (null, "It is empty.");
            else
                (trigger, why) = ReadOne(documents[i]);
            if (trigger is null)
                problems.Add(new Problem(Severity.Warning, itemPath, why + " This way to start is ignored.", flowId));
            else
                triggers.Add(trigger with { OnlyIf = onlyIf(documents[i].OnlyIf, itemPath + ".onlyIf") });
        }
        return new(triggers);
    }

    private static (Trigger?, string?) ReadOne(TriggerDocument d)
    {
        var kinds = new[] { d.At is not null, d.Every is not null, d.Once is not null, d.On is not null }.Count(k => k);
        if (kinds != 1)
            return (null, kinds == 0 ? "Say when: at, every, once or on." : "Use one of at, every, once or on for each way to start.");
        if (d.Only is not null)
            return (null, "only is now onlyIf, which takes any check, like onlyIf: [{ step: power.source, with: { is: onBattery } }].");
        var isSchedule = d.On is null;
        if (!isSchedule && (d.IfMissed is not null || d.Grace is not null))
            return (null, "ifMissed and grace only go with at, every and once.");
        if (d.Days is not null && d.At is null)
            return (null, "days only goes with at.");
        if (d.Between is not null && d.Every is null)
            return (null, "between only goes with every.");

        if (d.On is not null)
        {
            var name = d.On.Trim();
            var ssid = string.IsNullOrWhiteSpace(d.Ssid) ? null : d.Ssid.Trim();
            NetworkVia? via = null;
            if (!string.IsNullOrWhiteSpace(d.Via))
            {
                if (!TriggerText.TryParseVia(d.Via, out var v))
                    return (null, $"via \"{d.Via.Trim()}\" isn't wifi or cable.");
                via = v;
            }
            if (TriggerText.NetworkFilterProblem(name, via, ssid) is { } filter)
                return (null, filter);
            var device = string.IsNullOrWhiteSpace(d.Device) ? null : d.Device.Trim();
            if (TriggerText.DeviceFilterProblem(name, device) is { } deviceProblem)
                return (null, deviceProblem);
            var flow = TriggerText.FlowFilter(d.Flow);
            if (TriggerText.FlowFilterProblem(name, flow) is { } flowProblem)
                return (null, flowProblem);
            var folder = TriggerText.Trimmed(d.Path);
            var pattern = TriggerText.Trimmed(d.Filter);
            if (TriggerText.FileFilterProblem(name, folder, pattern) is { } fileProblem)
                return (null, fileProblem);
            int? eventId = null;
            if (TriggerText.Trimmed(d.EventId) is { } idText)
            {
                if (!int.TryParse(idText, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id))
                    return (null, $"eventId \"{idText}\" isn't a number.");
                eventId = id;
            }
            // Log, source, eventId and query are kept as written even when they don't add up (the editor saves a row half filled):
            // the validator warns and the runtime skips such a trigger, and the next save writes it back instead of losing it.
            var log = TriggerText.Trimmed(d.Log);
            var source = TriggerText.Trimmed(d.Source);
            var query = TriggerText.Trimmed(d.Query);
            if (name == EngineStartTrigger.Name)
                return (new EngineStartTrigger(), null);
            return TriggerText.IsEvent(name)
                ? (new EventTrigger(name) { Ssid = ssid, Via = via, Device = device, Flow = flow, Path = folder, Filter = pattern, Log = log, Source = source, EventId = eventId, Query = query }, null)
                : (null, $"\"{name}\" isn't an event I know ({string.Join(", ", TriggerText.Events)}, {EngineStartTrigger.Name}).");
        }

        if (!TryIfMissed(d.IfMissed, out var ifMissed))
            return (null, $"\"{d.IfMissed}\" isn't run or skip.");
        TimeSpan? grace = null;
        if (d.Grace is not null)
        {
            if (!Duration.TryParse(d.Grace, out var g) || g < TimeSpan.Zero)
                return (null, $"\"{d.Grace}\" isn't a duration (like 10m).");
            grace = g;
        }

        ScheduleTrigger? schedule = null;
        string? error = null;
        if (d.At is not null)
        {
            if (!TriggerText.TryParseTime(d.At, out var time))
                error = $"\"{d.At}\" isn't a time of day (like 22:30).";
            else if (!TryReadDays(d.Days?.ToValue(), out var days))
                error = "days is daily, weekdays, weekends or a list of mon, tue, wed, thu, fri, sat, sun.";
            else
                schedule = new AtTrigger(time, days);
        }
        else if (d.Every is not null)
        {
            if (!Duration.TryParse(d.Every, out var interval) || interval < EveryTrigger.MinInterval || interval > EveryTrigger.MaxInterval)
                error = $"\"{d.Every}\" isn't an interval from a minute to 24 hours (like 2h or 30m).";
            else if (d.Between is null)
                schedule = new EveryTrigger(interval);
            else if (d.Between.ToValue() is ListParam { Items: [ScalarParam a, ScalarParam b] }
                && TriggerText.TryParseTime(a.Text, out var from) && TriggerText.TryParseTime(b.Text, out var to) && from != to)
                schedule = new EveryTrigger(interval, from, to);
            else
                error = "between is two different times, like [\"09:00\", \"18:00\"].";
        }
        else if (!TriggerText.TryParseDateTime(d.Once, out var when))
        {
            error = $"\"{d.Once}\" isn't a date and time (like 2026-12-01 09:30).";
        }
        else
        {
            schedule = new OnceTrigger(when);
        }
        return schedule is null ? (null, error) : (schedule with { IfMissed = ifMissed, Grace = grace }, null);
    }

    private static bool TryReadDays(ParamValue? value, out Days days)
    {
        days = Days.Daily;
        return value switch
        {
            null => true,
            ScalarParam s => TriggerText.TryParseDays(s.Text, out days),
            ListParam list when list.Items.All(i => i is ScalarParam) => TriggerText.TryParseDays(list.Items.Select(i => ((ScalarParam)i).Text), out days),
            _ => false,
        };
    }

    private static bool TryIfMissed(string? text, out IfMissed value)
    {
        value = IfMissed.Run;
        switch (text?.Trim().ToLowerInvariant())
        {
            case null:
            case "run":
                return true;
            case "skip":
                value = IfMissed.Skip;
                return true;
            default:
                return false;
        }
    }

    public static TriggerDocument ToDocument(Trigger trigger)
    {
        var document = trigger switch
        {
            AtTrigger at => new TriggerDocument
            {
                At = TriggerText.FormatTime(at.Time),
                Days = at.Days == Days.Daily ? null : DaysParam(at.Days),
            },
            EveryTrigger every => new TriggerDocument
            {
                Every = Duration.Format(every.Interval),
                Between = every is { From: { } from, To: { } to }
                    ? new ParamDocument(new ListParam(new([new ScalarParam(TriggerText.FormatTime(from)), new ScalarParam(TriggerText.FormatTime(to))])))
                    : null,
            },
            OnceTrigger once => new TriggerDocument { Once = TriggerText.FormatDateTime(once.When) },
            EngineStartTrigger => new TriggerDocument { On = EngineStartTrigger.Name },
            EventTrigger e => new TriggerDocument { On = e.Name, Ssid = e.Ssid, Via = e.Via is { } via ? TriggerText.ViaText(via) : null, Device = e.Device, Flow = e.Flow, Path = e.Path, Filter = e.Filter,
                Log = e.Log, Source = e.Source, EventId = e.EventId?.ToString(System.Globalization.CultureInfo.InvariantCulture), Query = e.Query },
            _ => new TriggerDocument(),
        };
        if (trigger is ScheduleTrigger schedule)
        {
            document.IfMissed = schedule.IfMissed == IfMissed.Run ? null : ConfigMapper.EnumText(schedule.IfMissed);
            document.Grace = Duration.Format(schedule.Grace);
        }
        return document;
    }

    private static ParamDocument DaysParam(Days days)
    {
        var names = TriggerText.FormatDays(days);
        return new ParamDocument(names.Count == 1
            ? new ScalarParam(names[0])
            : new ListParam(new(names.Select(n => (ParamValue)new ScalarParam(n)))));
    }
}
