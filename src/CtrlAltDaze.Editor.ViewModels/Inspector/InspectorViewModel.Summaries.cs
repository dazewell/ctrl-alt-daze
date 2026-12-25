using CommunityToolkit.Mvvm.ComponentModel;
using CtrlAltDaze.Core.Catalog;
using CtrlAltDaze.Core.Layout;
using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Core.Validation;
using CtrlAltDaze.Editor.ViewModels.Canvas;
using CtrlAltDaze.Editor.ViewModels.Runs;

namespace CtrlAltDaze.Editor.ViewModels.Inspector;

/// <summary>
/// The settings most steps and flows leave alone, in words: a named row each (D-194).
/// Nothing is hidden silently: whatever is set reads on the row.
/// </summary>
public sealed partial class InspectorViewModel
{
    public PanelRowViewModel OnlyIfRow { get; } = new("\uE71C", "Only if");

    public PanelRowViewModel FailRow { get; } = new("\uE8EE", "If it fails");

    public PanelRowViewModel ConnectionsRow { get; } = new("\uE8AB", "Connections");

    public PanelRowViewModel ValuesRow { get; } = new("\uE943", "Values it gives");

    /// <summary>A list of conditions with nothing in it.</summary>
    private const string AlwaysWord = "Always";

    /// <summary>The flow's single settings: desktop shortcut, already running, pop-up. Opens in place.</summary>
    public PanelRowViewModel OptionsRow { get; } = new("\uE713", "Other options");

    private void LoadSummaries()
    {
        if (Flow is { } flow && Mode == InspectorMode.Flow)
            OptionsRow.Show(Describe(flow), flow is { WhenRunning: WhenRunning.Ignore, Popup: true });
        if (Flow is { } own && Mode == InspectorMode.Flow)
            FlowOnlyIfRow.Show(own.OnlyIf.Count == 0 ? AlwaysWord : Upper(ConditionsText(own.OnlyIf)) + (own.OnlyIfByHand ? " · also when you start it yourself" : ""),
                own.OnlyIf.Count == 0, ProblemsFrom($"flows.{FlowId}.", "onlyIf"), warning: FlowConditions.Warning);
        if (Flow is { } starts && Mode == InspectorMode.Flow)
            LoadStartRows(starts);
        SayConditions();
        Start?.Refresh();
        if (Node is not { } node || !IsNode)
            return;
        var step = node as StepNode;
        var settings = step is null ? null : _settings;
        if (step is not null && settings is not null)
            OnlyIfRow.Show(DescribeOnlyIf(step, settings), settings.Only is null or StepNode.OnlyAlways && step.OnlyIf.Count == 0, ProblemUnder(node, "onlyIf", "only"));
        if (step is not null && HasUntil)
            UntilRow.Show(step.Until.Count == 0 ? "Nothing yet" : Upper(ConditionsText(step.Until)), step.Until.Count == 0, ProblemUnder(node, "until"));
        FailRow.Show(DescribeFail(settings), _failure is { Stops: true } && settings?.TriesAgain != true && !SaysTimeout(settings),
            ProblemUnder(node, "timeout", "retry", "onFailure"), PolicySectionTitle);
        ConnectionsRow.Show(DescribeConnections(), !HasConnections, ProblemUnder(node, "after"));
        ValuesRow.Show(HasGivenValues ? string.Join(", ", GivenValues.Select(v => v.Title)) : "None", !HasGivenValues);
        SayTries();
        if (step is not null && RunsFlow)
            LoadRunFlow(step);
    }

    /// <summary>"Always", "It isn't connected and Wi-Fi: Home, connected".</summary>
    private string DescribeOnlyIf(StepNode step, StepSettings settings)
    {
        List<string> parts = [];
        if (HasOnlyIf && settings.Only is { } only && only != StepNode.OnlyAlways)
            parts.Add(CanvasNodeViewModel.OnlyLabel(step.Step, only));
        if (step.OnlyIf.Count > 0)
            parts.Add(ConditionsText(step.OnlyIf));
        return parts.Count == 0 ? AlwaysWord : Upper(string.Join(" and ", parts));
    }

    /// <summary>"Stop the flow", "Keep trying for 2 minutes, then stop the flow", "Stop the flow · 5s per try".</summary>
    private string DescribeFail(StepSettings? settings)
    {
        var action = FailAction();
        var text = settings switch
        {
            { RetryFor: { } all } => $"Keep trying for {RunWords.InFull(all)}" + (settings.RetryCount > 0 ? $", at most {settings.RetryCount + 1} tries" : "") + $", then {action}",
            { RetryCount: > 0 } => $"Up to {settings.RetryCount + 1} tries, then {action}",
            _ => Upper(action),
        };
        return SaysTimeout(settings) ? $"{text} · {Duration.Format(settings!.Timeout)} per try" : text;
    }

    /// <summary>The limit of one try is worth a mention when it isn't the step type's built-in one.</summary>
    private bool SaysTimeout(StepSettings? settings) =>
        settings is not null && Node is StepNode step && (TimeoutIsSet || TypeDefault(step.Step)?.Timeout is not null);

    /// <summary>"After Connect · 2 steps after it".</summary>
    private string DescribeConnections()
    {
        if (NodeId is not { } id || Flow is not { } flow || !HasConnections)
            return "None";
        var self = FlowGraph.TopLevel(flow, id);
        var before = Connections.Where(c => c.To == self).Select(c => _canvas.Find(c.From)?.Title ?? c.From).ToList();
        var after = Connections.Count - before.Count;
        return Captions.Join(
            before.Count == 0 ? "First step" : "After " + string.Join(", ", before),
            after == 0 ? null : after == 1 ? "1 step after it" : $"{after} steps after it");
    }

    /// <summary>What the file's check says about these settings of the step or card.</summary>
    private string ProblemUnder(Node node, params string[] settings) => ProblemsFrom($"flows.{FlowId}.nodes.{node.Id}.", settings);

    private string ProblemsFrom(string start, params string[] settings)
    {
        return string.Join(" ", _session.Problems.Where(p => p.Severity == Severity.Error && p.Path.StartsWith(start, StringComparison.Ordinal)
            && p.Path[start.Length..].Split('.', '[')[0] is var setting && settings.Contains(setting)).Select(p => p.Message).Distinct());
    }

    private static string Upper(string text) => text.Length == 0 ? text : char.ToUpper(text[0], System.Globalization.CultureInfo.CurrentCulture) + text[1..];

    private static string Describe(Flow flow) => (flow.WhenRunning switch
    {
        WhenRunning.Queue => "If it's already running: run it after",
        WhenRunning.Restart => "If it's already running: start over",
        _ => "If it's already running: ignore it",
    }) + (flow.Popup ? " · shows the pop-up" : " · no pop-up");
}
