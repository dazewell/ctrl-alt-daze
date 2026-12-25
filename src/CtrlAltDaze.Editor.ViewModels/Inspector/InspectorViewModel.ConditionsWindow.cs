using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Core.Runs;
using CtrlAltDaze.Core.Yaml;
using CtrlAltDaze.Editor.ViewModels.Runs;
using CtrlAltDaze.Ipc;

namespace CtrlAltDaze.Editor.ViewModels.Inspector;

// The "Only if" window (D-194, D-195): one page for a step's conditions, a flow's and what a Wait waits for.
public sealed partial class InspectorViewModel
{
    private ConditionsViewModel? _shown; // the open window's list; null = none, or it is another window
    private string _libraryNote = "";

    /// <summary>"Until": what a Wait waits for.</summary>
    public PanelRowViewModel UntilRow { get; } = new("\uE823", "Until");

    /// <summary>"Only run if" of the flow.</summary>
    public PanelRowViewModel FlowOnlyIfRow { get; } = new("\uE71C", "Only run if");

    /// <summary>Opens the window for one of the panel's lists; null when it isn't on the panel or can't be edited now.</summary>
    public PanelWindowViewModel? OpenConditions(ConditionsViewModel list)
    {
        ArgumentNullException.ThrowIfNull(list);
        var row = list == StepConditions && IsStep ? OnlyIfRow
            : list == UntilConditions && HasUntil ? UntilRow
            : list == FlowConditions && Mode == InspectorMode.Flow ? FlowOnlyIfRow : null;
        if (Window is not null || row is null || Flow is not { } flow || !_canvas.BeginWindow())
            return null;
        list.Forget();
        _shown = list;
        _libraryNote = "";
        Window = new(_canvas, row.Glyph, row.Title, NodeId is { } id ? NameOf(id) : flow.Name, () => !list.HasUnread, () => false, _ =>
        {
            Window = null;
            _shown = null;
            list.Forget();
        });
        SayConditions();
        return Window;
    }

    private void SayConditions()
    {
        if (_shown is not { } list || Window is not { } window)
            return;
        var (sentence, note) =
            list == FlowConditions ? Flow is { OnlyIf.Count: > 0 } flow
                ? ($"Starts only if {ConditionsText(flow.OnlyIf)}.", flow.OnlyIfByHand ? "Asked at every start, also when you start it yourself."
                    : "Asked each time a schedule or an event would start it.")
                : ("Starts every time.", "Add a condition, and it is asked each time a schedule or an event would start it.")
            : Node is not StepNode step ? ("", "")
            : list == UntilConditions ? step.Until.Count > 0
                ? ($"Waits until {ConditionsText(step.Until)}" + (WaitUntil.Length(step) is { } most ? $", for up to {RunWords.InFull(most)}." : "."), "Goes on as soon as all of these are true.")
                : ("Doesn't know what to wait for yet.", "Add a condition to wait for.")
            : _settings is { } settings && DescribeOnlyIf(step, settings) is var text && text != AlwaysWord
                ? ($"Runs only if {ConditionText.Lower(text)}.", "Otherwise this step is skipped and the flow carries on.")
                : ("Always runs.", "Add a condition to skip this step when it isn't true.");
        window.Say(sentence, _libraryNote.Length > 0 ? $"{note} {_libraryNote}" : note);
    }

    /// <summary>A device or layout that a window's setting put into the Library stays there: Cancel is about the flow.</summary>
    private void NoteLibrary(string name)
    {
        if (Window is not null)
            _libraryNote = $"{name} is in your Library now. Cancel doesn't take that back.";
    }

    // ---- Check now ----

    /// <summary>Asks one condition once, as it is on screen: true, false, or null when it can't tell, and that in words.</summary>
    internal async Task<(bool? Answer, string Words)> AskAsync(StepNode check, ConditionsPlace place, CancellationToken cancellationToken)
    {
        var alone = new Flow(FlowId, place.Values.Flow.Name, [check with { After = [], Enabled = true, RetryCount = null, RetryFor = null }]) { Inputs = place.Values.Flow.Inputs };
        // An input is asked with its default, and the clock is the clock; the rest only a run knows.
        if (StepValues.Uses(alone).Any(u => u.Ref is not ({ Source: ValueSource.Input } or { Source: ValueSource.Run, Name: StepValues.RunTime or StepValues.RunDate or StepValues.RunFlow })))
            return (null, "Known when the flow runs.");
        PipeMessage? answer;
        try
        {
            answer = await _engine.SendAsync(new PipeRequest
            {
                Op = Ops.TestStep, Flow = FlowId, Node = check.Id, Config = ConfigYaml.Save(new Configuration { Library = _session.Current.Library, Flows = [alone] }),
            }, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return (null, "");
        }
        var result = answer?.Run?.Nodes.FirstOrDefault(n => n.NodeId == check.Id);
        var why = answer is null ? "The engine isn't running." : !answer.Ok ? answer.Error : answer.State == true ? result?.Summary : result?.Error;
        var words = answer?.State switch { true => "Now: yes", false => "Now: no", _ => "Now: can't tell" };
        return (answer?.State, why is { Length: > 0 } ? $"{words}. {FirstLine(why)}" : words + ".");
    }

    // ---- Clashes ----

    /// <summary>What the flow's own conditions and those of event <paramref name="start"/> (null = the flow's) contradict.</summary>
    private void Warn(ConditionsViewModel list, Flow flow, int? start) =>
        list.Warn(FlowClashes.Find(flow).Where(c => start is null ? c.OfFlow : !c.OfFlow && c.Start == start).Select(c => (c.Check,
            (start is null ? $"“{StartWords(flow.Triggers[c.Start])}” may never start this flow. " : "This may never start the flow. ") + c.Why, c)));

    private string StartWords(Trigger trigger) =>
        WhenThisRuns.Sentence(trigger with { OnlyIf = [] }, id => OtherFlows.FirstOrDefault(f => f.Id == id).Name);
}
