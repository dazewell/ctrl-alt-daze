using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Ipc;

namespace CtrlAltDaze.Editor.ViewModels.Inspector;

// The schedules and events of "Starts when" (M20 T20.6, D-107). Edits go through the draft like every flow setting (D-047);
// a row keeps its place and is filled again on each refresh, so the box being used in its window keeps the focus.
public sealed partial class InspectorViewModel
{
    public ObservableCollection<TriggerRowViewModel> Triggers { get; } = [];

    /// <summary>The line under "Starts when".</summary>
    public const string StartsHelp = "A shortcut, a time, or something that happens on this PC.";

    /// <summary>The Library's audio device keys: what an audio event's device picker offers (T24.6).</summary>
    internal IEnumerable<string> LibraryAudioKeys => _session.Current.Library.Audio.Select(d => d.Key);

    /// <summary>The other flows a "when a flow finishes" row can wait for (a flow can't wait for itself), in YAML order.</summary>
    internal IReadOnlyList<(string Id, string Name)> OtherFlows =>
        [.. _session.Current.Flows.Where(f => f.Id != FlowId).Select(f => (f.Id, f.Name))];

    /// <summary>Why a trigger in the file is ignored (from the validator and the reader), or "".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTriggerNotes))]
    public partial string TriggerNotes { get; private set; } = "";

    public bool HasTriggerNotes => TriggerNotes.Length > 0;

    /// <summary>The editor's clock: "Next:" lines and the date a new schedule starts from.</summary>
    internal TimeProvider Clock => _time;

    private void LoadTriggers(Flow flow)
    {
        var now = _time.GetLocalNow();
        var problems = _session.Problems.Where(p => p.Path.StartsWith($"flows.{flow.Id}.triggers[", StringComparison.Ordinal)).ToList();
        if (_eventConditions.Count > flow.Triggers.Count)
            _eventConditions.RemoveRange(flow.Triggers.Count, _eventConditions.Count - flow.Triggers.Count);
        for (var i = 0; i < flow.Triggers.Count; i++)
        {
            var conditions = EventConditions(flow, i);
            if (i == Triggers.Count)
                Triggers.Add(new TriggerRowViewModel(this, i, conditions));
            else if (Triggers[i].Conditions != conditions)
                Triggers[i] = new TriggerRowViewModel(this, i, conditions);
            Triggers[i].Load(flow.Triggers[i], now);
        }
        while (Triggers.Count > flow.Triggers.Count)
            Triggers.RemoveAt(Triggers.Count - 1);
        // The reader drops a trigger it can't read but keeps its file position, so a warning's index doesn't match the
        // rows: say them under the rows instead of on a possibly wrong one. A condition's come from the rows' own flow and stand on it.
        TriggerNotes = string.Join(Environment.NewLine, problems.Where(p => !p.Path.Contains("].onlyIf", StringComparison.Ordinal)).Select(p => p.Message));
    }

    /// <summary>The same event can be added twice: each has its own settings (which folder, which flow).</summary>
    internal void AddTrigger(Trigger made) => EditFlow(f => f with { Triggers = [.. f.Triggers, made] });

    public void RemoveTrigger(int index)
    {
        if (Flow is { } flow && index >= 0 && index < flow.Triggers.Count)
            EditFlow(f => f with { Triggers = [.. f.Triggers.Where((_, i) => i != index)] });
    }

    /// <summary>Replaces row <paramref name="index"/> by <paramref name="change"/> of it (unchanged = no draft edit).</summary>
    internal void EditTrigger(int index, Func<Trigger, Trigger> change)
    {
        if (Flow is not { } flow || index < 0 || index >= flow.Triggers.Count)
            return;
        var before = flow.Triggers[index];
        var after = change(before);
        if (after.Equals(before))
        {
            LoadTriggers(flow); // a refused value (the last day, a zero interval): the row shows what is real again
            return;
        }
        EditFlow(f => f with { Triggers = [.. f.Triggers.Select((t, i) => i == index ? after : t)] });
    }

    /// <summary>"Test": runs the saved flow now, named as the trigger would start it, so its prompts behave the same.</summary>
    internal async Task TestTriggerAsync(int index)
    {
        if (Flow is not { } flow || index < 0 || index >= flow.Triggers.Count)
            return;
        var trigger = flow.Triggers[index];
        var occurrence = flow.Triggers.Take(index).Count(t => t == trigger); // equal triggers are allowed: the nth of them
        var answer = await _engine.SendAsync(new PipeRequest { Op = Ops.Run, Flow = flow.Id, Trigger = CtrlAltDaze.Core.Model.TriggerText.Describe(trigger) }).ConfigureAwait(false);
        var text = answer is { Ok: true } ? "Started. See Runs for how it went." : answer?.Error ?? "The engine isn't running.";
        // The list may have changed while the engine answered: find the same
        // trigger of the same flow again instead of trusting the index.
        _post(() =>
        {
            if (Flow?.Id == flow.Id && Triggers.Where(r => r.Trigger == trigger).Skip(occurrence).FirstOrDefault() is { } row)
                row.TestResult = text;
        });
    }
}

/// <summary>A schedule or an event of the flow: its sentence, next run, and the settings of its kind.</summary>
public sealed partial class TriggerRowViewModel : ObservableObject
{
    private readonly InspectorViewModel _owner;
    private bool _loading;

    internal TriggerRowViewModel(InspectorViewModel owner, int index, ConditionsViewModel conditions) =>
        (_owner, Index, Conditions) = (owner, index, conditions);

    /// <summary>Shows <paramref name="trigger"/>, in the same row: controls bound to it stay as they are.</summary>
    internal void Load(Trigger trigger, DateTimeOffset now)
    {
        _loading = true;
        if (!trigger.Equals(Trigger))
            TestResult = null;
        Trigger = trigger;
        // A key the Library no longer has stays in the list, so the row still shows what the file says.
        var missing = trigger is EventTrigger { Device: { } own } audio && TriggerText.IsAudioEvent(audio.Name) ? [own] : Array.Empty<string>();
        SoundDevices = Same(SoundDevices, ["Any sound device", .. _owner.LibraryAudioKeys.Concat(missing).Distinct()]);
        var others = _owner.OtherFlows;
        var wanted = trigger is EventTrigger { Flow: not null } flowEvent && TriggerText.IsFlowEvent(flowEvent.Name) ? TriggerText.FlowFilter(flowEvent.Flow) : null;
        // A flow the file names but the config no longer has stays in the list, so the row still shows what the file says.
        _flowIds = ["", .. others.Select(f => f.Id), .. wanted is not null && others.All(f => f.Id != wanted) ? [wanted] : Array.Empty<string>()];
        FlowNames = Same(FlowNames, ["Any flow", .. others.Select(f => f.Name), .. _flowIds.Skip(1 + others.Count)]);
        string? NameOf(string id) => others.FirstOrDefault(f => f.Id == id).Name;
        Title = WhenThisRuns.Sentence(trigger with { OnlyIf = [] }, NameOf);
        Sentence = WhenThisRuns.Sentence(trigger, NameOf, _owner.ConditionsText);
        KindIndex = WhenThisRuns.KindOf(trigger);
        switch (trigger)
        {
            case AtTrigger at:
                Time = at.Time.ToTimeSpan();
                break;
            case EveryTrigger every:
                var hours = every.Interval.Ticks % TimeSpan.TicksPerHour == 0;
                IntervalUnitIndex = hours ? 1 : 0;
                IntervalCount = hours ? every.Interval.TotalHours : Math.Round(every.Interval.TotalMinutes);
                HasWindow = every.From is not null;
                From = (every.From ?? new TimeOnly(9, 0)).ToTimeSpan();
                To = (every.To ?? new TimeOnly(18, 0)).ToTimeSpan();
                break;
            case OnceTrigger once:
                OnceDate = new DateTimeOffset(once.When.Date, TimeZoneInfo.Local.GetUtcOffset(once.When.Date));
                Time = once.When.TimeOfDay;
                break;
        }
        for (var i = 0; i < DayToggles.Count; i++)
            DayToggles[i].Show(trigger is AtTrigger week && week.Days.HasFlag((Days)(1 << i)));
        var e = trigger as EventTrigger;
        var name = e?.Name;
        EventIndex = trigger is ScheduleTrigger ? -1 : Math.Max(0, IndexOfEvent(name ?? EngineStartTrigger.Name));
        ConnectionIndex = WhenThisRuns.ConnectionIndex(trigger);
        NetworkName = e?.Ssid ?? "";
        DeviceText = TriggerText.IsDeviceEvent(name) ? e!.Device ?? "" : "";
        SoundDevice = TriggerText.IsAudioEvent(name) ? Math.Max(0, SoundDevices.ToList().IndexOf(e!.Device ?? "")) : 0;
        FlowChoice = TriggerText.IsFlowEvent(name) ? Math.Max(0, Array.IndexOf(_flowIds, TriggerText.FlowFilter(e!.Flow) ?? "")) : 0;
        FolderText = TriggerText.IsFileEvent(name) ? e!.Path ?? "" : "";
        FilterText = TriggerText.IsFileEvent(name) ? e!.Filter ?? "" : "";
        var windows = TriggerText.IsWindowsEvent(name) ? e : null;
        LogText = windows?.Log ?? "";
        SourceText = windows?.Source ?? "";
        EventIdText = windows?.EventId?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
        QueryText = windows?.Query ?? "";
        Next = null;
        if (trigger is ScheduleTrigger schedule)
        {
            IfMissedIndex = (int)schedule.IfMissed;
            GraceMinutes = (schedule.Grace ?? TimeSpan.FromMinutes(WhenThisRuns.GraceDefaultMinutes)).TotalMinutes;
            Next = WhenThisRuns.NextText(ScheduleTable.Next(schedule, now, _owner.Clock), now);
        }
        // What shows depends on the trigger itself; the choices again, as a box drops its choice when its list changes, and what is refused goes back.
        foreach (var changed in (string[])[nameof(IsSchedule), nameof(IsAt), nameof(IsEvery), nameof(IsOnce), nameof(HasTime), nameof(IsEvent), nameof(IsNetwork), nameof(ShowNetworkName),
            nameof(IsDeviceEvent), nameof(IsSoundEvent), nameof(IsFlowEvent), nameof(IsFileEvent), nameof(IsWindowsEvent), nameof(ShowGrace), nameof(SoundDevice), nameof(FlowChoice),
            nameof(EventIdText), nameof(GraceMinutes), nameof(IntervalCount)])
            OnPropertyChanged(changed);
        _loading = false;
    }

    /// <summary>The list there is, when nothing in it changed: a new one resets the box that shows it.</summary>
    private static IReadOnlyList<string> Same(IReadOnlyList<string> now, IReadOnlyList<string> next) => now.SequenceEqual(next) ? now : next;

    private static int IndexOfEvent(string name) => WhenThisRuns.EventChoices.ToList().FindIndex(c => c.Name == name);

    public int Index { get; }

    internal Trigger Trigger { get; private set; } = null!; // Load follows the constructor at once

    /// <summary>"When you step away": without its conditions.</summary>
    [ObservableProperty]
    public partial string Title { get; private set; } = "";

    [ObservableProperty]
    public partial string Sentence { get; private set; } = "";

    public static IReadOnlyList<string> KindNames => WhenThisRuns.Kinds;

    /// <summary>Why its conditions may keep it from ever starting the flow, or "".</summary>
    public string Warning => Conditions.Warning;

    /// <summary>"Only if": what must hold for this event to start the flow (D-175).</summary>
    public ConditionsViewModel Conditions { get; }

    public static IReadOnlyList<string> EventNames { get; } = [.. WhenThisRuns.EventChoices.Select(c => c.Sentence)];

    public static IReadOnlyList<string> UnitNames { get; } = ["minutes", "hours"];

    public static IReadOnlyList<string> ConnectionNames => WhenThisRuns.ConnectionNames;

    public static IReadOnlyList<string> IfMissedNames { get; } = ["Run it late", "Skip it"];

    public IReadOnlyList<DayToggleViewModel> DayToggles => field ??= [.. WhenThisRuns.DayNames.Select((n, i) => new DayToggleViewModel(this, i, n))];

    public bool IsSchedule => Trigger is ScheduleTrigger;

    public bool IsAt => Trigger is AtTrigger;

    public bool IsEvery => Trigger is EveryTrigger;

    public bool IsOnce => Trigger is OnceTrigger;

    public bool IsEvent => !IsSchedule;

    /// <summary>A network event: the connection picker shows.</summary>
    public bool IsNetwork => Trigger is EventTrigger e && TriggerText.IsNetworkEvent(e.Name);

    /// <summary>Wi-Fi picked: the network name box shows.</summary>
    public bool ShowNetworkName => IsNetwork && ConnectionIndex == WhenThisRuns.WiFiConnection;

    /// <summary>A connect/disconnect device event: the name box shows ("name contains").</summary>
    public bool IsDeviceEvent => Trigger is EventTrigger e && TriggerText.IsDeviceEvent(e.Name);

    /// <summary>The default-sound-device event: the Library audio device picker shows.</summary>
    public bool IsSoundEvent => Trigger is EventTrigger e && TriggerText.IsAudioEvent(e.Name);

    [ObservableProperty]
    public partial IReadOnlyList<string> SoundDevices { get; private set; } = [];

    /// <summary>A flow event: the flow picker shows ("Any flow", then the other flows by name).</summary>
    public bool IsFlowEvent => Trigger is EventTrigger e && TriggerText.IsFlowEvent(e.Name);

    [ObservableProperty]
    public partial IReadOnlyList<string> FlowNames { get; private set; } = [];

    private string[] _flowIds = [];

    /// <summary>A file event: the folder and file name boxes show.</summary>
    public bool IsFileEvent => Trigger is EventTrigger e && TriggerText.IsFileEvent(e.Name);

    /// <summary>The folder to watch, as written (like %USERPROFILE%\Downloads); empty = none yet.</summary>
    [ObservableProperty]
    public partial string FolderText { get; set; } = "";

    /// <summary>The file name pattern (like *.pdf); empty = any file.</summary>
    [ObservableProperty]
    public partial string FilterText { get; set; } = "";

    /// <summary>A Windows event: the log, source, number and query boxes show.</summary>
    public bool IsWindowsEvent => Trigger is EventTrigger e && TriggerText.IsWindowsEvent(e.Name);

    /// <summary>The Windows log to watch (System, Application…); empty with a pasted &lt;QueryList&gt;.</summary>
    [ObservableProperty]
    public partial string LogText { get; set; } = "";

    /// <summary>The event's source (provider); empty = any.</summary>
    [ObservableProperty]
    public partial string SourceText { get; set; } = "";

    /// <summary>The event's number; empty = any.</summary>
    [ObservableProperty]
    public partial string EventIdText { get; set; } = "";

    /// <summary>A query instead of source and number; empty = none.</summary>
    [ObservableProperty]
    public partial string QueryText { get; set; } = "";

    /// <summary>Time of day for "At a time" and "Once".</summary>
    public bool HasTime => Trigger is AtTrigger or OnceTrigger;

    /// <summary>Run late only: how late is still worth running.</summary>
    public bool ShowGrace => IsSchedule && IfMissedIndex == (int)IfMissed.Run;

    public string Glyph => StartGallery.Glyph(Trigger);

    /// <summary>"Next: today 22:30" of a schedule.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNext))]
    public partial string? Next { get; private set; }

    public bool HasNext => Next is not null;

    /// <summary>What "Test" said: started, or why not.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTestResult))]
    public partial string? TestResult { get; internal set; }

    public bool HasTestResult => TestResult is not null;

    [ObservableProperty]
    public partial int KindIndex { get; set; }

    [ObservableProperty]
    public partial TimeSpan Time { get; set; }

    [ObservableProperty]
    public partial TimeSpan From { get; set; }

    [ObservableProperty]
    public partial TimeSpan To { get; set; }

    [ObservableProperty]
    public partial bool HasWindow { get; set; }

    [ObservableProperty]
    public partial double IntervalCount { get; set; } = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IntervalMax))]
    public partial int IntervalUnitIndex { get; set; }

    /// <summary>24 hours at most: an interval restarts at midnight, so a longer one would never come due.</summary>
    public double IntervalMax => IntervalUnitIndex == 1 ? 24 : 1440;

    [ObservableProperty]
    public partial DateTimeOffset OnceDate { get; set; }

    [ObservableProperty]
    public partial int EventIndex { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNetworkName))]
    public partial int ConnectionIndex { get; set; }

    /// <summary>The Wi-Fi network's name; empty = any Wi-Fi.</summary>
    [ObservableProperty]
    public partial string NetworkName { get; set; } = "";

    /// <summary>Part of a device's name (any case); empty = any device.</summary>
    [ObservableProperty]
    public partial string DeviceText { get; set; } = "";

    /// <summary>The picked Library audio device (0 = any).</summary>
    [ObservableProperty]
    public partial int SoundDevice { get; set; }

    /// <summary>The picked flow (0 = any).</summary>
    [ObservableProperty]
    public partial int FlowChoice { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowGrace))]
    public partial int IfMissedIndex { get; set; }

    [ObservableProperty]
    public partial double GraceMinutes { get; set; }

    private void Edit(Func<Trigger, Trigger> change)
    {
        if (!_loading)
            _owner.EditTrigger(Index, change);
    }

    partial void OnKindIndexChanged(int value) => Edit(t => WhenThisRuns.ChangeKind(t, value, _owner.Clock.GetLocalNow()));

    partial void OnTimeChanged(TimeSpan value) => Edit(t => t is OnceTrigger once
        ? WhenThisRuns.WithWhen(t, once.When.Date + value)
        : WhenThisRuns.WithTime(t, TimeOnly.FromTimeSpan(value)));

    partial void OnOnceDateChanged(DateTimeOffset value) => Edit(t => t is OnceTrigger once ? WhenThisRuns.WithWhen(t, value.Date + once.When.TimeOfDay) : t);

    partial void OnHasWindowChanged(bool value) => Edit(t => WhenThisRuns.WithWindow(t, value));

    partial void OnFromChanged(TimeSpan value) => Edit(t => WhenThisRuns.WithWindowTimes(t, TimeOnly.FromTimeSpan(value), null));

    partial void OnToChanged(TimeSpan value) => Edit(t => WhenThisRuns.WithWindowTimes(t, null, TimeOnly.FromTimeSpan(value)));

    partial void OnIntervalCountChanged(double value) => Edit(t => WhenThisRuns.WithInterval(t, Interval(value, IntervalUnitIndex)));

    partial void OnIntervalUnitIndexChanged(int value) => Edit(t => WhenThisRuns.WithInterval(t, Interval(IntervalCount, value)));

    private static TimeSpan Interval(double count, int unit)
    {
        var n = double.IsNaN(count) ? 1 : Math.Clamp(Math.Round(count), 1, unit == 1 ? 24 : 1440);
        return unit == 1 ? TimeSpan.FromHours(n) : TimeSpan.FromMinutes(n);
    }

    partial void OnEventIndexChanged(int value) => Edit(t => value >= 0 && value < WhenThisRuns.EventChoices.Count ? WhenThisRuns.WithEvent(t, WhenThisRuns.EventChoices[value].Name) : t);

    partial void OnConnectionIndexChanged(int value) => Edit(t => WhenThisRuns.WithConnection(t, value));

    partial void OnNetworkNameChanged(string value) => Edit(t => WhenThisRuns.WithNetworkName(t, value));

    partial void OnDeviceTextChanged(string value) => Edit(t => WhenThisRuns.WithDevice(t, value));

    partial void OnSoundDeviceChanged(int value) => Edit(t => WhenThisRuns.WithDevice(t, value > 0 && value < SoundDevices.Count ? SoundDevices[value] : null));

    partial void OnFolderTextChanged(string value) => Edit(t => WhenThisRuns.WithFolder(t, value));

    partial void OnFilterTextChanged(string value) => Edit(t => WhenThisRuns.WithFilter(t, value));

    partial void OnLogTextChanged(string value) => Edit(t => WhenThisRuns.WithLog(t, value));

    partial void OnSourceTextChanged(string value) => Edit(t => WhenThisRuns.WithSource(t, value));

    partial void OnEventIdTextChanged(string value) => Edit(t => WhenThisRuns.WithEventId(t, value));

    partial void OnQueryTextChanged(string value) => Edit(t => WhenThisRuns.WithQuery(t, value));

    partial void OnFlowChoiceChanged(int value) => Edit(t => WhenThisRuns.WithFlow(t, value > 0 && value < _flowIds.Length ? _flowIds[value] : null));

    partial void OnIfMissedIndexChanged(int value) => Edit(t => WhenThisRuns.WithIfMissed(t, value == 1 ? IfMissed.Skip : IfMissed.Run));

    partial void OnGraceMinutesChanged(double value) => Edit(t => WhenThisRuns.WithGrace(t, double.IsNaN(value) ? WhenThisRuns.GraceDefaultMinutes : (int)Math.Round(value)));

    internal void ToggleDay(int dayIndex) => Edit(t => WhenThisRuns.ToggleDay(t, dayIndex));
}

/// <summary>A weekday switch of an "At a time" row.</summary>
public sealed partial class DayToggleViewModel : ObservableObject
{
    private readonly TriggerRowViewModel _row;
    private readonly int _index;
    private bool _showing;

    internal DayToggleViewModel(TriggerRowViewModel row, int index, string name)
    {
        _row = row;
        _index = index;
        Name = name;
    }

    internal void Show(bool on)
    {
        _showing = true;
        IsOn = on;
        _showing = false;
    }

    public string Name { get; }

    [ObservableProperty]
    public partial bool IsOn { get; set; }

    partial void OnIsOnChanged(bool value)
    {
        // The toggle already shows the click; a refused change (the last day) is put back as the row is loaded again.
        if (!_showing)
            _row.ToggleDay(_index);
    }
}
