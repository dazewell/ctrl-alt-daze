using CtrlAltDaze.Core.Catalog;

namespace CtrlAltDaze.Core.Model;

/// <summary>
/// "Only if" on a step, an event and a whole flow (D-175): one list of check steps, written and picked the same way everywhere. All must
/// hold; a check that can't answer counts as holding (D-081). Everything that walks a flow's steps for what they name (a Library item, an
/// input, a value) walks these too, through <see cref="Steps"/> and <see cref="Map"/>.
/// </summary>
public static class FlowChecks
{
    /// <summary>Most conditions in one list.</summary>
    public const int Max = 12;

    /// <summary>Between a step's id and its check's in <see cref="Expand"/>; no id a file can hold clashes with it in practice.</summary>
    private const string Of = "/if/";

    /// <summary>The flow's steps and every check: of its steps, its events and itself.</summary>
    public static IEnumerable<StepNode> Steps(Flow flow)
    {
        ArgumentNullException.ThrowIfNull(flow);
        return flow.Nodes.OfType<StepNode>().SelectMany(s => s.OnlyIf.Prepend(s)).Concat(flow.Triggers.SelectMany(t => t.OnlyIf)).Concat(flow.OnlyIf);
    }

    /// <summary>The flow with <paramref name="change"/> made to every step and check; the same instance when it changed none.</summary>
    public static Flow Map(Flow flow, Func<StepNode, StepNode> change)
    {
        ArgumentNullException.ThrowIfNull(flow);
        ArgumentNullException.ThrowIfNull(change);
        ValueList<StepNode> Checks(ValueList<StepNode> checks)
        {
            if (checks.Count == 0)
                return checks;
            ValueList<StepNode> changed = [.. checks.Select(change)];
            return changed.Where((c, i) => !ReferenceEquals(c, checks[i])).Any() ? changed : checks;
        }
        var any = false;
        T Kept<T>(T was, T now) where T : class
        {
            any |= !ReferenceEquals(was, now);
            return now;
        }
        List<Node> nodes = [];
        foreach (var node in flow.Nodes)
        {
            if (node is not StepNode step)
            {
                nodes.Add(node);
                continue;
            }
            var next = change(step);
            if (step.OnlyIf.Count > 0 && Checks(step.OnlyIf) is var own && !own.Equals(step.OnlyIf))
                next = next with { OnlyIf = own };
            nodes.Add(Kept(step, next));
        }
        List<Trigger> triggers = [.. flow.Triggers.Select(t => t.OnlyIf.Count > 0 && Checks(t.OnlyIf) is var own && !own.Equals(t.OnlyIf) ? Kept(t, t with { OnlyIf = own }) : t)];
        var guards = Checks(flow.OnlyIf);
        any |= !guards.Equals(flow.OnlyIf);
        return any ? flow with { Nodes = [.. nodes], Triggers = [.. triggers], OnlyIf = guards } : flow;
    }

    /// <summary>The id a step's check has in <see cref="Expand"/>.</summary>
    public static string IdIn(string step, string check) => step + Of + check;

    /// <summary>The step and the check behind an <see cref="Expand"/> id; null for a plain step.</summary>
    public static (string Step, string Check)? Split(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        return id.IndexOf(Of, StringComparison.Ordinal) is > 0 and var at ? (id[..at], id[(at + Of.Length)..]) : null;
    }

    /// <summary>
    /// A stand-in where each step's checks are steps of their own that wait for what the step waits for: what a check may read, and every
    /// rule for a step's settings, is then the same as for the step it guards. For checking and filling only; it never runs.
    /// </summary>
    public static Flow Expand(Flow flow)
    {
        ArgumentNullException.ThrowIfNull(flow);
        if (!flow.Nodes.OfType<StepNode>().Any(s => s.OnlyIf.Count > 0))
            return flow;
        return flow with
        {
            Nodes = [.. flow.Nodes.SelectMany<Node, Node>(n => n is not StepNode { OnlyIf.Count: > 0 } step ? [n]
                : [step with { OnlyIf = [] }, .. step.OnlyIf.Select(c => c with { Id = IdIn(step.Id, c.Id), OnlyIf = [], OnFailure = FailurePolicy.Skip, After = Waits(flow, step.Id) })])],
        };
    }

    private static ValueList<Edge> Waits(Flow flow, string step) => flow.FindNode(FlowShape.UnitOf(flow, step))?.After ?? [];

    /// <summary>
    /// The flow as its guard reads it for a start by <paramref name="trigger"/>: the event's own conditions beside the flow's, all of which
    /// must hold. Null = a start with no event of its own.
    /// </summary>
    public static Flow For(Flow flow, Trigger? trigger)
    {
        ArgumentNullException.ThrowIfNull(flow);
        return trigger is null or { OnlyIf.Count: 0 } ? flow
            : flow with { OnlyIf = [.. flow.OnlyIf, .. trigger.OnlyIf.Select(c => c with { Id = IdIn("start", c.Id) })] };
    }

    /// <summary>"The battery level": what a condition checks, in a sentence about it.</summary>
    public static string Words(StepNode check)
    {
        ArgumentNullException.ThrowIfNull(check);
        return StepFamilies.VariantOf(check)?.Label ?? ProviderCatalog.Find(check.Step)?.Title ?? check.Step;
    }
}
