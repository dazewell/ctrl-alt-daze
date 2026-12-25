using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CtrlAltDaze.Core.Catalog;
using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Core.Runs;
using CtrlAltDaze.Core.Validation;

namespace CtrlAltDaze.Editor.ViewModels.Inspector;

/// <summary>
/// The "Only if" row and the words of check steps (D-081, DESIGN B6). The row's choices come from the step type's
/// <see cref="ProviderDescriptor.Conditions"/>, so providers add checks without touching the editor.
/// </summary>
public sealed partial class InspectorViewModel
{
    public const string AlwaysText = "Always (default)";

    private ValueList<ConditionSpec> _conditions = [];

    /// <summary>The step type has conditions: the row shows.</summary>
    [ObservableProperty]
    public partial bool HasOnlyIf { get; private set; }

    /// <summary>"Always (default)" then one entry per condition, in the user's words.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> OnlyIfOptions { get; private set; } = [];

    /// <summary>The step sets its own "Only if" (else it follows its type's default, T14.10).</summary>
    [ObservableProperty]
    public partial bool OnlyIfIsSet { get; private set; }

    [ObservableProperty]
    public partial string ResetOnlyIfTip { get; private set; } = "";

    /// <summary>0 = Always.</summary>
    [ObservableProperty]
    public partial int OnlyIfIndex { get; set; }

    /// <summary>A check step (<c>area.check</c>): it fails when the answer isn't what the user chose.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PolicySectionTitle), nameof(StopSwitchText), nameof(FallbackTip))]
    public partial bool IsCheck { get; private set; }

    /// <summary>"If it isn't" for a check, else "If it fails".</summary>
    public string PolicySectionTitle => IsCheck ? "If it isn't" : "If it fails";

    public string FallbackTip => IsCheck ? "Add a step that runs only if the answer is no" : "Add a step that runs only if this one fails";


    private void LoadOnlyIf(StepNode step, ProviderDescriptor? descriptor)
    {
        _conditions = descriptor?.Conditions ?? [];
        HasOnlyIf = _conditions.Count > 0;
        var inherited = TypeDefault(step.Step)?.Only;
        var overrides = inherited is not null && inherited != StepNode.OnlyAlways;
        var options = OnlyChoices(_conditions, overrides);
        if (!options.SequenceEqual(OnlyIfOptions)) // a new list resets the open ComboBox's selection, even with the same rows
            OnlyIfOptions = options;
        OnlyIfIndex = OnlyIndex(_conditions, step.Only ?? inherited);
        OnPropertyChanged(nameof(OnlyIfIndex)); // read again: the box may have dropped its selection meanwhile
        OnlyIfIsSet = step.Only is not null;
        ResetOnlyIfTip = $"Use the default ({OnlyIfOptions[OnlyIndex(_conditions, inherited)].ToLowerInvariant()})";
        IsCheck = Outcomes.IsCheck(step.Step);
    }

    private void ClearOnlyIf()
    {
        _conditions = [];
        HasOnlyIf = false;
        IsCheck = false;
        OnlyIfOptions = [];
        OnlyIfIndex = 0;
        OnlyIfIsSet = false;
    }

    partial void OnOnlyIfIndexChanged(int value)
    {
        if (_loading || Node is not StepNode || value < 0 || value > _conditions.Count)
            return;
        // "Always" is the same as no key, unless the type's default has an "only" (T14.10) that it must override.
        var only = OnlyAt(_conditions, value);
        EditStep(s =>
        {
            var inherited = TypeDefault(s.Step)?.Only;
            if (only is null)
                return s with { Only = inherited is not null && inherited != StepNode.OnlyAlways ? StepNode.OnlyAlways : null };
            return s with { Only = only == inherited ? null : only }; // the default's own choice is "not set"
        });
    }

    /// <summary>The selected step's conditions beside its own <see cref="OnlyIfOptions"/> (D-175).</summary>
    public ConditionsViewModel StepConditions => _stepConditions ??= new(this);

    /// <summary>What a Wait waits for (D-186).</summary>
    public ConditionsViewModel UntilConditions => _untilConditions ??= new(this);

    /// <summary>The step waits for something to be true: <see cref="UntilConditions"/> shows.</summary>
    [ObservableProperty]
    public partial bool HasUntil { get; private set; }

    /// <summary>The flow's: read before anything starts it by itself (D-150).</summary>
    public ConditionsViewModel FlowConditions => _flowConditions ??= new(this);

    private ConditionsViewModel? _stepConditions, _untilConditions, _flowConditions;

    /// <summary>Each event's, by its place; kept while the rows of "Starts when" are made anew, so a list stays as it is on screen.</summary>
    private readonly List<ConditionsViewModel> _eventConditions = [];

    /// <summary>"Also when I start it myself": the flow's conditions hold back a start by hand too.</summary>
    [ObservableProperty]
    public partial bool FlowOnlyIfByHand { get; set; }

    partial void OnFlowOnlyIfByHandChanged(bool value) => EditFlow(f => f with { OnlyIfByHand = value });

    private IEnumerable<ConditionsViewModel> ConditionLists() => [StepConditions, UntilConditions, FlowConditions, .. _eventConditions];

    private void LoadConditions(StepNode? step, Flow? flow)
    {
        ConditionsPlace? PlaceOf(string list, Func<StepNode, Func<ValueList<StepNode>, ValueList<StepNode>>, StepNode> edit) => step is null || Flow is not { } around ? null
            : new($"flows.{FlowId}.nodes.{step.Id}.{list}", (around, step.Id), change => EditFlow(f => f with
            {
                Nodes = [.. f.Nodes.Select(n => n is StepNode s && s.Id == step.Id ? edit(s, change) : n)],
            }));
        StepConditions.Load(step?.OnlyIf ?? [], PlaceOf("onlyIf", (s, change) => s with { OnlyIf = change(s.OnlyIf) }));
        HasUntil = step is not null && WaitUntil.IsOn(step);
        UntilConditions.Load(step?.Until ?? [], HasUntil ? PlaceOf("until", (s, change) => s with { Until = change(s.Until) }) : null);
        FlowConditions.Load(flow?.OnlyIf ?? [], flow is null ? null
            : new($"flows.{FlowId}.onlyIf", (ConditionValues(flow, flow.OnlyIf, flow.Triggers), ""), change => EditFlow(f => change(f.OnlyIf) is var next && next.Count == 0
                ? f with { OnlyIf = next, OnlyIfByHand = false }
                : f with { OnlyIf = next })));
        if (flow is not null)
            Warn(FlowConditions, flow, null);
        FlowOnlyIfByHand = flow?.OnlyIfByHand ?? false;
        if (flow is null)
            _eventConditions.Clear();
    }

    /// <summary>What a condition's settings may name: the checks beside it, the flow's inputs, and what the events that read it bring (D-178).</summary>
    internal static Flow ConditionValues(Flow flow, ValueList<StepNode> checks, ValueList<Trigger> events) =>
        ConfigValidator.GuardFlow(flow with { OnlyIf = checks }) with { Triggers = events };

    /// <summary>The conditions of the event at <paramref name="index"/>.</summary>
    private ConditionsViewModel EventConditions(Flow flow, int index)
    {
        while (_eventConditions.Count <= index)
            _eventConditions.Add(new(this));
        _eventConditions[index].Load(flow.Triggers[index].OnlyIf, new($"flows.{FlowId}.triggers[{index}].onlyIf",
            (ConditionValues(flow, flow.Triggers[index].OnlyIf, [flow.Triggers[index]]), ""),
            change => EditTrigger(index, t => t with { OnlyIf = change(t.OnlyIf) })));
        Warn(_eventConditions[index], flow, index);
        return _eventConditions[index];
    }

    /// <summary>Fills a condition's settings and says what is wrong with it.</summary>
    internal void LoadCheck(ConditionRowViewModel row, ConditionsPlace place)
    {
        var path = $"{place.Path}.{row.Check.Id}";
        LoadFields(row.Fields, row.Check, path + ".with", place.Values);
        row.Sentence = Upper(ConditionsText([row.Check]));
        // What no setting on screen says itself.
        var shown = row.ShownFields.Where(f => f.HasError).Select(f => f.Name).ToHashSet();
        row.Problem = string.Join(Environment.NewLine, _session.Problems
            .Where(p => p.Path.StartsWith(path + ".", StringComparison.Ordinal) && !shown.Contains(p.Path[(p.Path.LastIndexOf('.') + 1)..])
                && !(p.Path == path + ".with" && shown.Count > 0))
            .Select(p => p.Message));
    }

    /// <summary>"on battery and Wi-Fi: Home, connected": conditions on one line, named as the open flow and Library name things.</summary>
    internal string ConditionsText(IReadOnlyList<StepNode> checks) => ConditionText.All(checks, _session.Current, Flow);

    /// <summary>What the file's check says about exactly <paramref name="path"/>, or "".</summary>
    internal string ProblemAt(string path) => string.Join(Environment.NewLine, _session.Problems.Where(p => p.Path == path).Select(p => p.Message));

    [RelayCommand]
    private void ResetOnlyIf() => EditStep(s => s with { Only = null });

    /// <summary>"Always (default)" then each condition's label.</summary>
    public static IReadOnlyList<string> OnlyChoices(IReadOnlyList<ConditionSpec> conditions, bool alwaysOverrides = false) =>
        [alwaysOverrides ? "Always" : AlwaysText, .. conditions.Select(c => c.Label)];

    /// <summary>The choice for a stored <c>only</c>: 0 for absent, <c>always</c> or an id the type doesn't know.</summary>
    public static int OnlyIndex(IReadOnlyList<ConditionSpec> conditions, string? only)
    {
        for (var i = 0; i < conditions.Count && only is not null; i++)
            if (conditions[i].Id == only)
                return i + 1;
        return 0;
    }

    /// <summary>What to store for a choice: null (no key) for Always, else the condition's id (B6).</summary>
    public static string? OnlyAt(IReadOnlyList<ConditionSpec> conditions, int index) =>
        index <= 0 || index > conditions.Count ? null : conditions[index - 1].Id;

    /// <summary>"Test this step" on a check says yes or no (a normal answer), on a skipped step what it would skip.</summary>
    public static string ExplainTest(string stepId, NodeResult result)
    {
        ArgumentNullException.ThrowIfNull(stepId);
        ArgumentNullException.ThrowIfNull(result);
        if (result.SkippedBecause is { Length: > 0 } why)
            return "Skipped: " + why;
        if (!Outcomes.IsCheck(stepId))
            return Explain(result);
        return result.Outcome switch
        {
            NodeOutcome.Succeeded => "Yes: " + (result.Summary is { Length: > 0 } yes ? yes : "it is"),
            NodeOutcome.Cancelled => "Test stopped.",
            _ => "No: " + FirstLine(result.Error ?? "it isn't"),
        };
    }
}
