using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CtrlAltDaze.Core.Catalog;
using CtrlAltDaze.Core.Layout;
using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Core.Runs;

namespace CtrlAltDaze.Editor.ViewModels.Inspector;

// "If Connect (Technics) fails" (D-191): a sentence with the flow's own steps, and one switch only where it changes something.
public sealed partial class InspectorViewModel
{
    /// <summary>Names a list shows before "and 2 more".</summary>
    private const int MaxNames = 4;

    private FailureEffect? _failure;
    private bool _previewing; // the pointer or the focus is on "If … fails"

    /// <summary>"If Connect (Technics) fails"; a check "says no".</summary>
    [ObservableProperty]
    public partial string FailTitle { get; private set; } = "";

    /// <summary>"Runs: Set default device (SONY)" and "Doesn't run: Set default device (Technics)", a line each.</summary>
    [ObservableProperty]
    public partial string FailText { get; private set; } = "";

    /// <summary>
    /// The switch is in view where other steps can run beside this one and no "failure" or "always" line is ready; and where the
    /// file or the type's default says something else than "stop", which also changes how the run ends, so it isn't hidden.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsPolicyRow))]
    public partial bool ShowsStopSwitch { get; private set; }

    /// <summary>The failure counts as done, from an older flow or a type's default (D-185): offers <see cref="CountAsFailureCommand"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsPolicyRow))]
    public partial bool FailureIgnored { get; private set; }

    /// <summary>"Default" or "Reset" belongs under something that can be seen.</summary>
    public bool ShowsPolicyRow => ShowsStopSwitch || FailureIgnored;

    /// <summary>"Stop the flow if failed".</summary>
    public string StopSwitchText => IsCheck ? "Stop the flow if it isn't" : StepDefaultRow.StopText;

    /// <summary>What the switch does as it stands: "Stops these too: Wait, Show message."</summary>
    [ObservableProperty]
    public partial string StopSwitchNote { get; private set; } = "";

    /// <summary>The switch. Writes only when it is turned: a policy it doesn't show stays as it is in the file.</summary>
    public bool StopsFlow
    {
        get => PolicyIndex == (int)FailurePolicy.Stop;
        set
        {
            if (value == StopsFlow || _loading || !ShowsStopSwitch || !CanEdit)
                return;
            SetPolicy(value ? FailurePolicy.Stop : FailurePolicy.Skip);
        }
    }

    /// <summary>An ignored failure is a failure again: what the lines say decides.</summary>
    [RelayCommand]
    private void CountAsFailure()
    {
        if (FailureIgnored && CanEdit)
            SetPolicy(FailurePolicy.Stop);
    }

    private void SetPolicy(FailurePolicy policy)
    {
        PolicyIndex = (int)policy;
        if (_previewing)
            PreviewPolicy(PolicyIndex); // the canvas dims what the new setting stops
    }

    /// <summary>Whether <see cref="StopsFlow"/> is in view for this step or card.</summary>
    private bool OffersStopSwitch(Node node, FailureEffect effect) =>
        effect.Unit == node.Id && !effect.HasLine && !effect.Ignored
        && (effect.Beside.Count > 0 || FlowLines.PolicyOf(node, _session.Current.Settings.StepDefaults) != FailurePolicy.Stop
            || node is StepNode step && TypeDefault(step.Step)?.OnFailure is { } usual && usual != FailurePolicy.Stop);

    private void LoadIfItFails()
    {
        if (NodeId is not { } id || Flow is not { } flow || flow.FindNode(id) is not { } node)
        {
            _failure = null;
            ShowsStopSwitch = FailureIgnored = false;
            FailTitle = FailText = StopSwitchNote = "";
            return;
        }
        var defaults = _session.Current.Settings.StepDefaults;
        var effect = _failure = FailureEffect.Of(flow, id, defaults);
        var policy = FlowLines.PolicyOf(node, defaults);
        var check = node is StepNode step && Outcomes.IsCheck(step.Step);
        var card = effect.Unit == id ? null : effect.Unit;
        ShowsStopSwitch = OffersStopSwitch(node, effect);
        FailureIgnored = policy == FailurePolicy.Ignore;
        FailTitle = check ? $"If {NameOf(id)} says no" : $"If {NameOf(id)} fails";

        List<string> lines = [];
        if (FailureIgnored)
            lines.Add(check ? "That counts as a yes." : "It counts as done.");
        else if (card is not null)
            lines.Add(effect.Ignored ? $"The other steps in {NameOf(card)} still finish, and the card counts as done."
                : $"The other steps in {NameOf(card)} still finish, then the card fails.");
        if (effect.Runs.Count > 0)
            lines.Add("Runs: " + Names(effect.Runs));
        if (effect.DoesntRun.Count > 0)
            lines.Add("Doesn't run: " + Names(effect.DoesntRun));
        // The switch is on the card, so here its effect is only told.
        if (card is not null && effect.Stops && effect.Beside.Count > 0)
            lines.Add($"Stops too: {Names(effect.Beside)}. Select the card to change that.");
        if (!effect.HasNext)
            lines.Add(card is null ? "Nothing comes after it." : "Nothing comes after the card.");
        else if (effect.Runs.Count == 0 && effect.DoesntRun.Count == 0)
            lines.Add("What runs next depends on the steps after it.");
        FailText = string.Join("\n", lines);

        StopSwitchNote = !ShowsStopSwitch ? ""
            : effect.Beside.Count > 0 ? (effect.Stops ? "Stops these too: " : "These keep going: ") + Names(effect.Beside)
            : effect.Stops ? "Nothing runs beside it. The run ends as failed."
            : "Nothing runs beside it. The run can end as \"Done, with a problem\" instead of failed.";
    }

    /// <summary>"stop the flow", "run Set default device (SONY)": what is left when it failed for good, as an instruction.</summary>
    private string FailAction() => _failure is not { } effect ? ""
        : effect.Ignored ? "count it as done"
        : effect.Runs.Count > 0 ? "run " + FirstRun(effect)
        : effect.Stops ? "stop the flow"
        : "don't stop the flow";

    /// <summary>The same in a sentence: "the flow stops", "Set default device (SONY) runs".</summary>
    private string FailResult() => _failure is not { } effect ? ""
        : effect.Ignored ? "it counts as done"
        : effect.Runs.Count > 0 ? FirstRun(effect) + (effect.Runs.Count > 1 ? " run" : " runs")
        : effect.Stops ? "the flow stops"
        : "the flow doesn't stop";

    private string FirstRun(FailureEffect effect) => NameOf(effect.Runs[0]) + (effect.Runs.Count > 1 ? $" and {effect.Runs.Count - 1} more" : "");

    private string Names(IReadOnlyList<string> ids) => ids.Count <= MaxNames
        ? string.Join(", ", ids.Select(NameOf))
        : $"{string.Join(", ", ids.Take(MaxNames).Select(NameOf))} and {ids.Count - MaxNames} more";

    /// <summary>"Set default device (SONY)": what the step shows on the canvas.</summary>
    private string NameOf(string id)
    {
        if (_canvas.Find(id) is not { } shown)
            return id;
        return shown.Summary.Length == 0 ? shown.Title : $"{shown.Title} ({(shown.Summary.Length > 32 ? shown.Summary[..31].TrimEnd() + "…" : shown.Summary)})";
    }
}
