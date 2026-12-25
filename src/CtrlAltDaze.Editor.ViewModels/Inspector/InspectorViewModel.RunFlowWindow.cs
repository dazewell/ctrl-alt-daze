using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CtrlAltDaze.Core.Catalog;
using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Core.Validation;
using CtrlAltDaze.Editor.ViewModels.Runs;

namespace CtrlAltDaze.Editor.ViewModels.Inspector;

// "How often" and "What it needs" of a Run flow step (D-194, D-198): two rows of the panel, one window.
public sealed partial class InspectorViewModel
{
    private readonly Dictionary<OftenKind, StepNode> _oftenLeft = []; // the step as each choice was left, until the window closes
    private readonly HashSet<string> _oftenErrors = []; // what was wrong already when the window opened
    private bool _runFlowShown; // the open window is this one
    private (OftenKind Kind, StepNode Step)? _oftenReady; // the last choice that had what it needs, and the step then

    public PanelRowViewModel OftenRow { get; } = new("\uE895", "How often");

    public PanelRowViewModel NeedsRow { get; } = new("\uE9D5", "What it needs");

    /// <summary>One step is selected and it runs a flow, so the two rows show.</summary>
    public bool RunsFlow => Node is StepNode { Step: ProviderCatalog.RunFlowId } && IsStep;

    /// <summary>What is chosen in the open window. It may not do anything yet: "For each item" without a list.</summary>
    [ObservableProperty]
    public partial OftenKind Often { get; private set; }

    /// <summary>The settings of the choice.</summary>
    public ObservableCollection<ParamFieldViewModel> OftenFields { get; } = [];

    /// <summary>Settings of other choices the file has as well: shown, never dropped, until something else is chosen.</summary>
    public ObservableCollection<ParamFieldViewModel> OftenOthers { get; } = [];

    [ObservableProperty]
    public partial bool HasOftenOthers { get; private set; }

    public ParamFieldViewModel? FlowField => Fields.FirstOrDefault(f => f.IsFlowRef);

    public ParamFieldViewModel? NeedsField => Fields.FirstOrDefault(f => f.IsCallInputs);

    /// <summary>"“Close one program” asks for these inputs."; "" when it asks for none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNeeds))]
    public partial string NeedsNote { get; private set; } = "";

    public bool HasNeeds => NeedsNote.Length > 0;

    private static bool InRunFlowWindow(string stepType, string setting) =>
        stepType == ProviderCatalog.RunFlowId && (setting == FlowInputs.Param || setting != FlowOften.WaitParam && FlowOften.Settings.Contains(setting));

    /// <summary>Opens the window; null when the step runs no flow or nothing can be edited now.</summary>
    public PanelWindowViewModel? OpenRunFlow()
    {
        if (Window is not null || !RunsFlow || Node is not StepNode step || !_canvas.BeginWindow())
            return null;
        _runFlowShown = true;
        _libraryNote = "";
        Often = FlowOften.Of(step);
        Window = new(_canvas, Glyph, ProviderCatalog.Find(step.Step)!.Title, NameOf(step.Id), CanReadOften, () => false, _ =>
        {
            Window = null;
            _runFlowShown = false;
            _oftenLeft.Clear();
            OftenFields.Clear();
            OftenOthers.Clear();
            _oftenErrors.Clear();
            _oftenReady = null;
        })
        {
            // "For each item" without a list is no choice yet: saved like that, the flow would run once and what was set would be gone.
            Keeping = () =>
            {
                if (Window is { IsReady: false } && CanEdit && _oftenReady is var (last, then))
                    EditStep(s => FlowOften.Switch(s, last, new Dictionary<OftenKind, StepNode> { [last] = then }, _session.Current));
            },
        };
        _oftenErrors.UnionWith(OftenErrors());
        LoadRunFlow(step);
        return Window;
    }

    /// <summary>Nothing typed here is refused; what the file had wrong before doesn't keep Done off.</summary>
    private bool CanReadOften() => OftenErrors().All(_oftenErrors.Contains);

    private IEnumerable<string> OftenErrors() => Fields.Where(f => f.HasError && FlowOften.Settings.Contains(f.Name)).Select(f => $"{f.Name}: {f.Error}");

    /// <summary>Another choice: its settings come back as they were left, those of the others go. Choosing back takes all of it back.</summary>
    public void ChooseOften(OftenKind kind)
    {
        if (!_runFlowShown || !CanEdit || kind == Often || Node is not StepNode step)
            return;
        _oftenLeft[Often] = step;
        Often = kind;
        EditStep(s => FlowOften.Switch(s, kind, _oftenLeft, _session.Current));
        if (Node is StepNode now)
            LoadRunFlow(now); // also when the choice changed no setting yet
    }

    /// <summary>"Open that flow": Done, then the shell goes there.</summary>
    public void FinishAndOpenCalledFlow()
    {
        if (!_runFlowShown || CalledFlowId is not { } id)
            return;
        Window?.Finish();
        if (Window is null)
            OpenFlowRequested?.Invoke(id);
    }

    private void LoadRunFlow(StepNode step)
    {
        string[] often = [.. FlowOften.Settings];
        var warning = string.Join(" ", _session.Problems.Where(p => p.Severity == Severity.Warning && often.Any(name => p.Path == $"flows.{FlowId}.nodes.{step.Id}.with.{name}")).Select(p => p.Message).Distinct());
        var kind = FlowOften.Of(step);
        OftenRow.Show(Upper(DescribeOften(step, kind)), kind == OftenKind.Once, ProblemsFrom($"flows.{FlowId}.nodes.{step.Id}.with.", often), warning: warning);

        var given = FlowInputs.Given(step);
        var rows = NeedsField?.CallInputs ?? [];
        var passed = rows.Where(r => given.ContainsKey(r.Name)).Select(r => $"{r.Title}: {Gets(r, given[r.Name])}").ToList();
        var hint = NeedsField?.CallInputsHint ?? "";
        NeedsRow.Show(passed.Count > 0 ? string.Join(" · ", passed) : hint.Length > 0 ? hint : "Its defaults", passed.Count == 0,
            ProblemsFrom($"flows.{FlowId}.nodes.{step.Id}.with.", FlowInputs.Param));
        NeedsNote = rows.Count > 0 && CalledName is { } name ? $"“{name}” asks for {(rows.Count == 1 ? "this input" : "these inputs")}. What gets nothing here uses its default." : "";
        if (!_runFlowShown || Window is not { } window)
            return;

        var set = FlowOften.SetIn(step);
        var own = FlowOften.SettingsOf(Often);
        var others = set.Where(k => k != Often).SelectMany(FlowOften.SettingsOf).ToHashSet(StringComparer.Ordinal);
        Keep(OftenFields, [.. own.Select(n => Fields.FirstOrDefault(f => f.Name == n)).OfType<ParamFieldViewModel>()]);
        Keep(OftenOthers, [.. Fields.Where(f => !own.Contains(f.Name) && FlowOften.Settings.Contains(f.Name)
            && (others.Contains(f.Name) || f.HasError || f.Name == FlowOften.WaitParam && FlowOften.WaitIsWrong(step, Often)))]);
        HasOftenOthers = OftenOthers.Count > 0;
        var ready = Often == OftenKind.Once || set.Contains(Often);
        window.IsReady = ready;
        if (ready)
            _oftenReady = (Often, step);
        var (sentence, note) = ready ? SayOften(step, Often) : Often switch
        {
            OftenKind.Each => ("Doesn't know what to run it for yet.", "Write the list, one item per line, or use a value that has one."),
            OftenKind.Repeat => ("Doesn't repeat yet.", "Give a number of times over 1, or choose Once."),
            _ => ("Doesn't know when to start yet.", "Give a time, like 30m or 2 hours, or choose Once."),
        };
        if (ready && FlowOften.WaitIsWrong(step, Often))
            note = Often == OftenKind.Later ? "Turn “Wait for it to finish” off: this flow can't wait for one that starts later." : "Turn “Wait for it to finish” on: the next one starts when the one before has ended.";
        window.Say(sentence, Join(ready && warning.Length > 0 ? warning : note, _libraryNote));
    }

    private string? CalledName => CalledFlowId is { } id ? CalledFlowOf(id)?.Name : null;

    /// <summary>What an input gets, short: "the item", "Sony", "Closed by Ask: Answer".</summary>
    private static string Gets(CallInputViewModel row, string given) =>
        FlowEach.IsWholeItem(given) ? "the item" : row.IsText ? FirstLine(row.Text) : row.Device?.Title ?? given;

    /// <summary>"once", "for each of 4 items", "up to 5 times, until it works", "in 30 minutes".</summary>
    private string DescribeOften(StepNode step, OftenKind kind) => kind switch
    {
        OftenKind.Each => $"for {EachWords(step)}" + (FlowEach.StopAt(step) switch { FlowEach.AtFailure => ", until one fails", FlowEach.AtSuccess => ", until one works", _ => "" }),
        OftenKind.Repeat => RepeatWords(step),
        OftenKind.Later => LaterWords(step),
        _ => "once",
    };

    private (string Sentence, string Note) SayOften(StepNode step, OftenKind kind)
    {
        if (CalledName is not { } name)
            return ("Doesn't know which flow to run yet.", "Choose one under Flow.");
        var flow = $"“{name}”";
        var pause = PauseWords(step) is { } wait ? $"Waits {wait} between." : "";
        return kind switch
        {
            OftenKind.Each => ($"Runs {flow} once for {EachWords(step)}" + (FlowEach.Written(step) is [var one] && StepValues.WholeRef(one) is null ? "." : ", one after another."), Join(FlowEach.StopAt(step) switch
            {
                FlowEach.AtFailure => "Stops when one fails.",
                FlowEach.AtSuccess => "Stops when one works.",
                _ => "Carries on if one fails.",
            }, pause)),
            OftenKind.Repeat => ($"Runs {flow} {RepeatWords(step)}.", pause),
            OftenKind.Later when LaterTime.TryRead(FlowOften.Text(step, LaterTime.Param), out var delay, out _) && delay is null => ($"Stops the timer that would start {flow}.", "Nothing happens if none is set."),
            OftenKind.Later => ($"Starts {flow} {LaterWords(step)}.", Join("This flow doesn't wait for it.", Warns(step) ? "A message comes a minute before." : "")),
            _ => FlowOutputs.Waits(step) ? ($"Runs {flow} once and waits for it to finish.", "") : ($"Starts {flow} once and carries on at once.", ""),
        };
    }

    private static string Join(params string[] parts) => string.Join(" ", parts.Where(p => p.Length > 0));

    private string EachWords(StepNode step)
    {
        var items = FlowEach.Written(step);
        if (items is [var only] && ValueWords(only) is { } value)
            return $"each line of {value}";
        return items.Any(i => StepValues.WholeRef(i) is not null) ? "each item of the list" : items.Count == 1 ? "1 item" : $"each of {items.Count} items";
    }

    private string RepeatWords(StepNode step)
    {
        var times = FlowOften.Text(step, FlowRepeat.RepeatParam);
        var until = FlowOften.Text(step, FlowRepeat.UntilParam);
        return (ValueWords(times) is { } value ? $"as many times as {value} says" : $"up to {times} times")
            + (until == FlowRepeat.UntilFails ? ", until one fails" : StepValues.WholeRef(until) is null ? ", until it works" : "");
    }

    private string LaterWords(StepNode step)
    {
        var text = FlowOften.Text(step, LaterTime.Param);
        return ValueWords(text) is { } value ? $"after the time {value} says"
            : !LaterTime.TryRead(text, out var delay, out _) ? "later"
            : delay is not { } time ? "stops its timer"
            : time == TimeSpan.Zero ? "now" : $"in {RunWords.InFull(time)}";
    }

    private string? PauseWords(StepNode step)
    {
        var text = FlowOften.Text(step, FlowRepeat.PauseParam);
        return text.Length == 0 ? null : ValueWords(text) is { } value ? $"the time {value} says" : Duration.TryParse(text, out var pause) && pause > TimeSpan.Zero ? RunWords.InFull(pause) : null;
    }

    /// <summary>A message comes only for a wait over a minute, as in the run.</summary>
    private static bool Warns(StepNode step) => !(bool.TryParse(FlowOften.Text(step, LaterTime.WarnParam), out var on) && !on)
        && LaterTime.TryRead(FlowOften.Text(step, LaterTime.Param), out var delay, out _) && delay > TimeSpan.FromMinutes(1);

    /// <summary>"Answer from Ask" when the setting is one whole value; null when it is written out.</summary>
    private string? ValueWords(string text) => StepValues.WholeRef(text) is not { } value || Flow is not { } flow ? null
        : ValueText.Words(flow, value, flows: CalledFlowOf) is { } words ? $"{words.Title} from {words.From}" : "a value";
}
