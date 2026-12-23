using CtrlAltDaze.Core.Layout;
using CtrlAltDaze.Core.Model;

namespace CtrlAltDaze.Editor.ViewModels.Canvas;

/// <summary>When a line runs (D-185, D-190), in the same words on the canvas, in a line's menu and in Connections.</summary>
public static class LineWords
{
    public const string Success = "Success", Failure = "Failure", Always = "Always", IgnoreErrors = "Ignore errors";

    /// <summary>
    /// What a "success" line's chip says: its answers, "Ignore errors" where the step still ignores failures, "Success" where
    /// another line of the step says otherwise; null = a step's plain lines need no words.
    /// </summary>
    public static string? Label(Configuration config, Flow flow, string from, string to)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(flow);
        if (flow.FindNode(to)?.After.FirstOrDefault(e => e.From == from) is not { When: EdgeWhen.Success } edge)
            return null;
        if (AnswerWords.Label(config, flow, from, to) is { } answers)
            return answers;
        if (FlowLines.EvenIfItFails(flow, edge, config.Settings.StepDefaults))
            return IgnoreErrors;
        return flow.Nodes.Any(n => n.After.Any(e => e.From == from && e.When != EdgeWhen.Success)) ? Success : null;
    }
}
