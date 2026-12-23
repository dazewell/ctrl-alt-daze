using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CtrlAltDaze.Core.Catalog;
using CtrlAltDaze.Core.Layout;
using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Core.Runs;

namespace CtrlAltDaze.Editor.ViewModels.Inspector;

/// <summary>What the caption and Reset link of one Many-mode row say (DESIGN D3, D4).</summary>
public sealed record BulkRowView(string Caption, bool ShowReset, string ResetTip, string Name, bool IsDim)
{
    public static readonly BulkRowView None = new("", false, "", "", false);

    public bool ShowCaption => Caption.Length > 0;
}

/// <summary>
/// The Many-mode inspector (T15.2, D-084): the settings the selected steps share (If it fails, Timing, Only if),
/// with differing values shown as mixed, on <see cref="BulkEdit"/>. A change goes to every selected step as one Undo.
/// </summary>
public sealed partial class InspectorViewModel
{
    private BulkEdit? _bulk;

    /// <summary>"3 steps selected · Set default device".</summary>
    [ObservableProperty]
    public partial string ManyHeader { get; private set; } = "";

    /// <summary>What can be done with the whole selection (F-002).</summary>
    public string ManyHint => !IsMany ? "" : "Del deletes them all, Ctrl+G runs them together, Ctrl+C copies. Ctrl+Z undoes.";

    [ObservableProperty]
    public partial bool ManyHasTiming { get; private set; }

    [ObservableProperty]
    public partial bool ManyHasOnlyIf { get; private set; }

    [ObservableProperty]
    public partial string ManyPolicyTitle { get; private set; } = "";

    /// <summary>The setting changes something for one of them at least (<see cref="ShowsStopSwitch"/>), or one ignores its failure.</summary>
    [ObservableProperty]
    public partial bool ManyShowsPolicy { get; private set; }

    /// <summary>On, Off, "It doesn't matter" (<see cref="FailurePolicy"/>'s order); -1 when the steps differ.</summary>
    [ObservableProperty]
    public partial int ManyPolicyIndex { get; set; } = -1;

    /// <summary>An older setting (D-185), in the list only while all of them have it.</summary>
    [ObservableProperty]
    public partial bool ManyOffersDoesntMatter { get; private set; }

    [ObservableProperty]
    public partial BulkRowView ManyPolicyView { get; private set; } = BulkRowView.None;

    /// <summary>NaN when the steps differ: the box shows its "Mixed" placeholder.</summary>
    [ObservableProperty]
    public partial double ManyRetries { get; set; } = double.NaN;

    [ObservableProperty]
    public partial BulkRowView ManyRetriesView { get; private set; } = BulkRowView.None;

    [ObservableProperty]
    public partial double ManyRetryDelay { get; set; } = double.NaN;

    [ObservableProperty]
    public partial BulkRowView ManyRetryDelayView { get; private set; } = BulkRowView.None;

    [ObservableProperty]
    public partial double ManyKeepTryingFor { get; set; } = double.NaN;

    [ObservableProperty]
    public partial BulkRowView ManyKeepTryingForView { get; private set; } = BulkRowView.None;

    [ObservableProperty]
    public partial bool ManyCanRetryDelay { get; private set; }

    [ObservableProperty]
    public partial double ManyTimeout { get; set; } = double.NaN;

    [ObservableProperty]
    public partial BulkRowView ManyTimeoutView { get; private set; } = BulkRowView.None;

    [ObservableProperty]
    public partial IReadOnlyList<string> ManyOnlyOptions { get; private set; } = [];

    /// <summary>-1 when the steps differ.</summary>
    [ObservableProperty]
    public partial int ManyOnlyIndex { get; set; } = -1;

    [ObservableProperty]
    public partial BulkRowView ManyOnlyView { get; private set; } = BulkRowView.None;

    /// <summary>Why the last change was refused (nothing was applied), else empty.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasManyProblem))]
    public partial string ManyProblem { get; private set; } = "";

    public bool HasManyProblem => ManyProblem.Length > 0;

    private void LoadMany(IEnumerable<string> selected)
    {
        var flow = Flow;
        var nodes = flow is null ? [] : selected.Select(flow.FindNode).OfType<Node>().ToList();
        if (nodes.Count < 2)
        {
            _bulk = null;
            ClearManyFields();
            return;
        }
        var bulk = _bulk = new BulkEdit(nodes, TypeDefault);
        ManyHeader = ManyHeaderText(bulk);
        ManyHasTiming = bulk.HasTiming;
        IsCheck = bulk.StepType is { } type && Outcomes.IsCheck(type);
        ManyPolicyTitle = StopSwitchText;
        ManyShowsPolicy = nodes.Any(n => FlowLines.PolicyOf(n, _session.Current.Settings.StepDefaults) == FailurePolicy.Ignore
            || OffersStopSwitch(n, FailureEffect.Of(flow!, n.Id, _session.Current.Settings.StepDefaults)));
        var n = nodes.Count;
        var what = bulk.CardCount == 0 ? "steps" : "items";

        var policy = bulk.Row(BulkField.OnFailure);
        ManyPolicyIndex = policy is { State: not BulkState.Mixed, Value: FailurePolicy p } ? (int)p : -1;
        ManyOffersDoesntMatter = ManyPolicyIndex == (int)FailurePolicy.Ignore;
        ManyPolicyView = View(policy, ManyPolicyTitle, v => StepDefaultRow.OnOff((FailurePolicy)v!).ToLowerInvariant(), n, what);

        var retries = bulk.Row(BulkField.Retries);
        ManyRetries = retries is { State: not BulkState.Mixed, Value: int r } ? r : double.NaN;
        ManyRetriesView = View(retries, "Try again", v => Times((int)v!), n, what);
        var delay = bulk.Row(BulkField.RetryDelay);
        ManyRetryDelay = delay is { State: not BulkState.Mixed, Value: TimeSpan d } ? d.TotalSeconds : double.NaN;
        ManyRetryDelayView = View(delay, "Wait between tries", v => Seconds((TimeSpan)v!), n, what);
        // Nothing to wait between when no step tries again.
        var all = bulk.Row(BulkField.RetryFor);
        ManyKeepTryingFor = all is { State: not BulkState.Mixed, Value: TimeSpan a } ? a.TotalSeconds : double.NaN;
        ManyKeepTryingForView = View(all, "Keep trying for", v => (TimeSpan)v! == TimeSpan.Zero ? "off" : Seconds((TimeSpan)v!), n, what);
        ManyCanRetryDelay = retries is not { State: not BulkState.Mixed, Value: 0 } || ManyKeepTryingFor is not 0;
        var timeout = bulk.Row(BulkField.Timeout);
        ManyTimeout = timeout is { State: not BulkState.Mixed, Value: TimeSpan t } ? t.TotalSeconds : double.NaN;
        ManyTimeoutView = View(timeout, "Give up after", v => Seconds((TimeSpan)v!), n, what);

        LoadManyFields(bulk);

        var only = bulk.Row(BulkField.Only);
        ManyHasOnlyIf = only is not null;
        if (only is not null)
        {
            var inherited = bulk.StepType is { } stepType ? TypeDefault(stepType)?.Only : null;
            var options = OnlyChoices(bulk.OnlyChoices, inherited is not null && inherited != StepNode.OnlyAlways);
            if (!options.SequenceEqual(ManyOnlyOptions))
                ManyOnlyOptions = options;
            ManyOnlyIndex = only is { State: not BulkState.Mixed, Value: string o } ? OnlyIndex(bulk.OnlyChoices, o) : -1;
            OnPropertyChanged(nameof(ManyOnlyIndex));
            ManyOnlyView = View(only, "Only if", v => options[OnlyIndex(bulk.OnlyChoices, (string?)v)].ToLowerInvariant(), n, what);
        }
        else
        {
            ManyOnlyOptions = [];
            ManyOnlyIndex = -1;
            ManyOnlyView = BulkRowView.None;
        }
    }

    /// <summary>The params the selected steps share (T15.3), the same controls as for one step.</summary>
    public ObservableCollection<ParamFieldViewModel> ManyFields { get; } = [];

    [ObservableProperty]
    public partial bool ManyHasFields { get; private set; }

    private List<ParamSpec> _manySpecs = [];

    private void LoadManyFields(BulkEdit bulk)
    {
        // One that matters for none of the steps is left out, as for one step (D-174).
        var specs = bulk.Params.Select(p => p.Spec)
            .Where(spec => bulk.Nodes.OfType<StepNode>().Any(s => ProviderCatalog.Find(s.Step)?.Shows(spec, s.With) != false)).ToList();
        if (!specs.SequenceEqual(_manySpecs))
        {
            ClearManyFields();
            _manySpecs = specs;
            foreach (var spec in specs)
            {
                var field = new ParamFieldViewModel(spec, WriteParam, _fileExists);
                field.DevicePicked += OnDevicePicked;
                ManyFields.Add(field);
            }
            foreach (var kind in ManyFields.Where(f => f.IsDevice).Select(f => f.Spec.Library).OfType<LibraryKind>().Distinct())
                _ = RefreshDevicesAsync(kind);
        }
        ManyHasFields = ManyFields.Count > 0;
        foreach (var field in ManyFields)
            ShowMany(field, bulk.Param(field.Name)!);
    }

    private void ShowMany(ParamFieldViewModel field, BulkParam row)
    {
        var current = row.State == BulkState.Set ? (row.Value as ScalarParam)?.Text : null;
        var mixed = row.State == BulkState.Mixed;
        if (field.IsDevice && field.Spec.Library is { } kind)
            field.SetDevices(Options(field, kind, current), current);
        field.Load(row.State == BulkState.Set ? row.Value : null, null, mixed);
    }

    private void ClearManyFields()
    {
        foreach (var field in ManyFields)
            field.DevicePicked -= OnDevicePicked;
        ManyFields.Clear();
        _manySpecs = [];
        ManyHasFields = false;
    }

    /// <summary>A param change in Many mode: written to every selected step as one Undo, or refused with nothing applied.</summary>
    private void WriteManyParam(ParamFieldViewModel field, ParamValue? value)
    {
        if (_loading || _bulk is not { } bulk || !CanEdit || bulk.Param(field.Name) is not { } row)
            return;
        // An editable box pushing its empty text back on focus must not wipe values that differ.
        if (row.State == BulkState.Mixed ? value is null : Equals(row.Value, value))
            return;
        var result = BulkEdit.Apply(_session, _canvas, bulk.SetParam(field.Name, value));
        ManyProblem = result.Problems.Count > 0 ? result.Problems[0].Message : "";
        if (!result.Applied)
            Load(); // put the controls back to what the steps still say
    }

    private static string ManyHeaderText(BulkEdit bulk)
    {
        var text = bulk.CardCount == 0 ? Plural(bulk.StepCount, "step") + " selected"
            : bulk.StepCount == 0 ? Plural(bulk.CardCount, "card") + " selected"
            : $"{Plural(bulk.StepCount, "step")} and {Plural(bulk.CardCount, "card")} selected";
        return bulk.Descriptor is { } d ? $"{text} · {d.Title}" : text;
    }

    private static string Plural(int count, string noun) =>
        string.Create(CultureInfo.InvariantCulture, $"{count} {noun}{(count == 1 ? "" : "s")}");

    /// <summary>Caption, Reset and accessible name of a row: "Give up after, mixed", "Give up after, 10 s, default".</summary>
    private static BulkRowView View(BulkRow? row, string title, Func<object?, string> say, int count, string what)
    {
        if (row is null)
            return BulkRowView.None;
        var tip = $"Use the default for all {count} {what}";
        return row.State switch
        {
            BulkState.Mixed => new BulkRowView("Mixed", row.AnySet, tip, $"{title}, mixed", true),
            BulkState.Default => new BulkRowView("Default", false, tip, $"{title}, {say(row.Value)}, default", true),
            _ => new BulkRowView("", true, tip, $"{title}, {say(row.Value)}", false),
        };
    }

    private void ApplyMany(BulkField field, object? value, bool reset = false)
    {
        if (_loading || _bulk is not { } bulk || !CanEdit)
            return;
        var change = reset ? bulk.Reset(field) : bulk.Set(field, value!);
        if (field == BulkField.Retries && !reset)
            change = WithRetryDelays(bulk, change, (int)value!);
        var result = BulkEdit.Apply(_session, _canvas, change);
        ManyProblem = result.Problems.Count > 0 ? result.Problems[0].Message : "";
        if (!result.Applied)
            Load(); // put the controls back to what the steps still say
    }

    /// <summary>As for one step (OnRetriesChanged): no tries means no delay; a first retry waits 1 s unless the type's default has a delay.</summary>
    private Func<Flow, Flow> WithRetryDelays(BulkEdit bulk, Func<Flow, Flow> change, int count)
    {
        var ids = bulk.Nodes.Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
        return flow => change(flow) is var next && next == flow ? flow : next with
        {
            Nodes = [.. next.Nodes.Select(n => n is StepNode s && ids.Contains(s.Id)
                ? s with { RetryDelay = count == 0 ? KeepsTrying(s) ? s.RetryDelay : null : s.RetryDelay ?? (TypeDefault(s.Step)?.RetryDelay is null ? TimeSpan.FromSeconds(1) : null) }
                : n)],
        };
    }

    partial void OnManyPolicyIndexChanged(int value)
    {
        if (value is >= 0 and <= 2)
            ApplyMany(BulkField.OnFailure, (FailurePolicy)value);
    }

    partial void OnManyRetriesChanged(double value)
    {
        if (!double.IsNaN(value))
            ApplyMany(BulkField.Retries, (int)Math.Clamp(Math.Round(value), 0, MaxRetries));
    }

    partial void OnManyRetryDelayChanged(double value)
    {
        if (!double.IsNaN(value))
            ApplyMany(BulkField.RetryDelay, TimeSpan.FromMilliseconds(Math.Round(Math.Max(0, value) * 1000)));
    }

    partial void OnManyKeepTryingForChanged(double value)
    {
        if (double.IsNaN(value))
            return;
        // 0 is "not set" unless a type's default is on, as for one step.
        if (value <= 0 && _bulk?.Nodes.OfType<StepNode>().All(s => TypeDefault(s.Step)?.RetryFor is null) == true)
            ApplyMany(BulkField.RetryFor, null, reset: true);
        else
            ApplyMany(BulkField.RetryFor, TimeSpan.FromMilliseconds(Math.Round(Math.Max(0, value) * 1000)));
    }

    partial void OnManyTimeoutChanged(double value)
    {
        if (double.IsNaN(value))
            return;
        // 0 clears the limit, as for one step.
        if (value <= 0)
            ApplyMany(BulkField.Timeout, null, reset: true);
        else
            ApplyMany(BulkField.Timeout, TimeSpan.FromMilliseconds(Math.Round(value * 1000)));
    }

    partial void OnManyOnlyIndexChanged(int value)
    {
        if (_bulk is { } bulk && value >= 0 && value <= bulk.OnlyChoices.Count)
            ApplyMany(BulkField.Only, OnlyAt(bulk.OnlyChoices, value) ?? StepNode.OnlyAlways);
    }

    [RelayCommand]
    private void ResetManyPolicy() => ApplyMany(BulkField.OnFailure, null, reset: true);

    [RelayCommand]
    private void ResetManyRetries() => ApplyMany(BulkField.Retries, null, reset: true);

    [RelayCommand]
    private void ResetManyRetryDelay() => ApplyMany(BulkField.RetryDelay, null, reset: true);

    [RelayCommand]
    private void ResetManyKeepTryingFor() => ApplyMany(BulkField.RetryFor, null, reset: true);

    [RelayCommand]
    private void ResetManyTimeout() => ApplyMany(BulkField.Timeout, null, reset: true);

    [RelayCommand]
    private void ResetManyOnly() => ApplyMany(BulkField.Only, null, reset: true);
}
