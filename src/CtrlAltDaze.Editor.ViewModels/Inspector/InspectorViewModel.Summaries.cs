using CommunityToolkit.Mvvm.ComponentModel;
using CtrlAltDaze.Core.Catalog;
using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Editor.ViewModels.Canvas;

namespace CtrlAltDaze.Editor.ViewModels.Inspector;

/// <summary>
/// The one line that stands for the settings most steps and flows leave alone (D-172): it says what they are now, and opens
/// them. Nothing is hidden silently: whatever is set reads on the line.
/// </summary>
public sealed partial class InspectorViewModel
{
    /// <summary>"If it fails: stop the flow · no retries · 10 s".</summary>
    [ObservableProperty]
    public partial string StepMoreText { get; private set; } = "";

    /// <summary>The step's line is open. It stays as the user left it from step to step, so comparing steps takes no extra clicks.</summary>
    [ObservableProperty]
    public partial bool StepMoreOpen { get; set; }

    /// <summary>"Ignored while it runs · shows the pop-up · 2 inputs".</summary>
    [ObservableProperty]
    public partial string FlowMoreText { get; private set; } = "";

    [ObservableProperty]
    public partial bool FlowMoreOpen { get; set; }

    private void LoadSummaries()
    {
        LoadDoesntMatter();
        StepMoreText = Node switch
        {
            StepNode step => Describe(step, StepSettings.Resolve(step, ProviderCatalog.Find(step.Step), TypeDefault(step.Step))),
            GroupNode card => PolicyText(card.OnFailure ?? FailurePolicy.Stop, "If it fails"),
            _ => "",
        };
        FlowMoreText = Flow is { } flow ? Describe(flow) : "";
    }

    private string Describe(StepNode step, StepSettings settings)
    {
        List<string> parts = [];
        if (HasOnlyIf && settings.Only is { } only && only != StepNode.OnlyAlways)
            parts.Add("Only if " + CanvasNodeViewModel.OnlyLabel(step.Step, only));
        if (step.OnlyIf.Count > 0)
            parts.Add((parts.Count > 0 ? "and " : "Only if ") + ConditionsText(step.OnlyIf));
        parts.Add(PolicyText(settings.OnFailure, PolicySectionTitle));
        parts.Add(settings.RetryFor is { } all ? $"keeps trying for {Seconds(all)}" + (settings.RetryCount > 0 ? $", at most {Times(settings.RetryCount + 1)}" : "")
            : settings.RetryCount == 0 ? "no retries" : "tries again " + Times(settings.RetryCount));
        // A Wait takes as long as it says: a limit is only worth a mention when it has its own (D-171).
        if (step.Step != ProviderCatalog.WaitId || step.Timeout is not null)
            parts.Add(Seconds(settings.Timeout));
        return string.Join(" · ", parts);
    }

    private static string PolicyText(FailurePolicy policy, string when) =>
        $"{when}: {StepDefaultRow.Policy(policy).ToLowerInvariant()}";

    private string Describe(Flow flow)
    {
        List<string> parts =
        [
            flow.WhenRunning switch
            {
                WhenRunning.Queue => "If it's already running: run it after",
                WhenRunning.Restart => "If it's already running: start over",
                _ => "If it's already running: ignore it",
            },
            flow.Popup ? "shows the pop-up" : "no pop-up",
        ];
        if (flow.OnlyIf.Count > 0)
            parts.Insert(0, "Only if " + ConditionsText(flow.OnlyIf));
        if (flow.Inputs.Count > 0)
            parts.Add(flow.Inputs.Count == 1 ? "1 input" : $"{flow.Inputs.Count} inputs");
        if (flow.Outputs.Count > 0)
            parts.Add(flow.Outputs.Count == 1 ? "gives back 1 value" : $"gives back {flow.Outputs.Count} values");
        return string.Join(" · ", parts);
    }
}
