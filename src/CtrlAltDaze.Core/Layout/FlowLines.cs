using CtrlAltDaze.Core.Model;

namespace CtrlAltDaze.Core.Layout;

/// <summary>
/// When each line runs is set on the line: when it works, only if it fails, always (D-185). <c>onFailure: ignore</c> on a step with
/// lines is the older way to say "these too if it fails"; it still runs as it did, reads "Even if it fails" on its lines, and moves
/// onto them (<see cref="OntoLines"/>) once one of them is set.
/// </summary>
public static class FlowLines
{
    /// <summary>The node's own policy, else its step type's default, else Stop (D-080).</summary>
    public static FailurePolicy PolicyOf(Node node, ValueDictionary<StepDefault>? defaults) =>
        node?.OnFailure
        ?? (node is StepNode step && defaults is { } d && d.TryGetValue(step.Step, out var type) ? type.OnFailure : null)
        ?? FailurePolicy.Stop;

    /// <summary>Lines leave this step or card. A card's member has none of its own.</summary>
    public static bool HasLines(Flow flow, string unit)
    {
        ArgumentNullException.ThrowIfNull(flow);
        return flow.Nodes.Any(n => n.After.Any(e => e.From == unit));
    }

    /// <summary>A line set to "when it works" that runs after a failure too, because its step still ignores failures.</summary>
    public static bool EvenIfItFails(Flow flow, Edge edge, ValueDictionary<StepDefault>? defaults)
    {
        ArgumentNullException.ThrowIfNull(flow);
        ArgumentNullException.ThrowIfNull(edge);
        // No answer comes from a failed step, so a line for one stays quiet (D-173).
        return edge is { When: EdgeWhen.Success, Answers.Count: 0 } && flow.FindNode(edge.From) is { } from && PolicyOf(from, defaults) == FailurePolicy.Ignore;
    }

    /// <summary>
    /// Says on <paramref name="unit"/>'s lines what its <c>ignore</c> did: they become "always" and the step "skip what follows". The flow
    /// unchanged when it doesn't ignore failures. One difference: "always" also runs when the step itself was skipped (D-025).
    /// </summary>
    public static Flow OntoLines(Flow flow, string unit, ValueDictionary<StepDefault>? defaults)
    {
        ArgumentNullException.ThrowIfNull(flow);
        if (flow.FindNode(unit) is not { } node || PolicyOf(node, defaults) != FailurePolicy.Ignore)
            return flow;
        return flow with
        {
            Nodes = [.. flow.Nodes.Select(n =>
            {
                var next = n.After.Any(e => e.From == unit && EvenIfItFails(flow, e, defaults))
                    ? n with { After = [.. n.After.Select(e => e.From == unit && EvenIfItFails(flow, e, defaults) ? e with { When = EdgeWhen.Always } : e)] }
                    : n;
                return next.Id == unit ? next with { OnFailure = FailurePolicy.Skip } : next;
            })],
        };
    }

    /// <summary>The steps and cards that ignored failures with no line after them, and got one in an edit: their lines take it over.</summary>
    public static IReadOnlyList<string> NewlyLined(Flow before, Flow after, ValueDictionary<StepDefault>? defaults)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        return [.. after.Nodes.Where(n => PolicyOf(n, defaults) == FailurePolicy.Ignore && before.FindNode(n.Id) is not null
            && HasLines(after, n.Id) && !HasLines(before, n.Id)).Select(n => n.Id)];
    }
}
