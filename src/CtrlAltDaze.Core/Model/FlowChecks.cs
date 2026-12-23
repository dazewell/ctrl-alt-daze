using CtrlAltDaze.Core.Catalog;

namespace CtrlAltDaze.Core.Model;

/// <summary>
/// "Only if" on a step, an event and a whole flow (D-175), and what a Wait waits for (D-186): one list of check steps, written and picked the same way everywhere. All must
/// hold; in an "Only if" a check that can't answer counts as holding (D-081), in a Wait it doesn't. Everything that walks a flow's steps for what they name (a Library item, an
/// input, a value) walks these too, through <see cref="Steps"/> and <see cref="Map"/>.
/// </summary>
public static class FlowChecks
{
    /// <summary>Most conditions in one list.</summary>
    public const int Max = 12;

    /// <summary>Between a step's id and its check's in <see cref="Expand"/>; no id a file can hold clashes with it in practice.</summary>
    private const string Of = "/if/";

    /// <summary>The same for a check of <see cref="StepNode.Until"/>.</summary>
    private const string OfUntil = "/until/";

    private static bool HasChecks(StepNode step) => step.OnlyIf.Count > 0 || step.Until.Count > 0;

    /// <summary>The flow's steps and every check: of its steps, its events and itself.</summary>
    public static IEnumerable<StepNode> Steps(Flow flow)
    {
        ArgumentNullException.ThrowIfNull(flow);
        return flow.Nodes.OfType<StepNode>().SelectMany(s => s.OnlyIf.Concat(s.Until).Prepend(s)).Concat(flow.Triggers.SelectMany(t => t.OnlyIf)).Concat(flow.OnlyIf);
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
            if (step.Until.Count > 0 && Checks(step.Until) is var awaited && !awaited.Equals(step.Until))
                next = next with { Until = awaited };
            nodes.Add(Kept(step, next));
        }
        List<Trigger> triggers = [.. flow.Triggers.Select(t => t.OnlyIf.Count > 0 && Checks(t.OnlyIf) is var own && !own.Equals(t.OnlyIf) ? Kept(t, t with { OnlyIf = own }) : t)];
        var guards = Checks(flow.OnlyIf);
        any |= !guards.Equals(flow.OnlyIf);
        return any ? flow with { Nodes = [.. nodes], Triggers = [.. triggers], OnlyIf = guards } : flow;
    }

    /// <summary>The id a step's check has in <see cref="Expand"/>.</summary>
    public static string IdIn(string step, string check) => step + Of + check;

    /// <summary>The same for a check of its <see cref="StepNode.Until"/>.</summary>
    public static string UntilIdIn(string step, string check) => step + OfUntil + check;

    /// <summary>The step, the list (<c>onlyIf</c> or <c>until</c>) and the check behind an <see cref="Expand"/> id; null for a plain step.</summary>
    public static (string Step, string List, string Check)? Split(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        return id.IndexOf(Of, StringComparison.Ordinal) is > 0 and var at ? (id[..at], "onlyIf", id[(at + Of.Length)..])
            : id.IndexOf(OfUntil, StringComparison.Ordinal) is > 0 and var until ? (id[..until], "until", id[(until + OfUntil.Length)..])
            : null;
    }

    /// <summary>The flow without any step's checks.</summary>
    public static Flow Bare(Flow flow)
    {
        ArgumentNullException.ThrowIfNull(flow);
        return !flow.Nodes.OfType<StepNode>().Any(HasChecks) ? flow
            : flow with { Nodes = [.. flow.Nodes.Select(n => n is StepNode s && HasChecks(s) ? s with { OnlyIf = [], Until = [] } : n)] };
    }

    /// <summary>
    /// A stand-in where each step's checks are steps of their own that wait for what the step waits for: what a check may read, and every
    /// rule for a step's settings, is then the same as for the step it guards. For checking and filling only; it never runs.
    /// </summary>
    public static Flow Expand(Flow flow)
    {
        ArgumentNullException.ThrowIfNull(flow);
        if (!flow.Nodes.OfType<StepNode>().Any(HasChecks))
            return flow;
        return flow with
        {
            Nodes = [.. flow.Nodes.SelectMany<Node, Node>(n => n is not StepNode step || !HasChecks(step) ? [n]
                : [step with { OnlyIf = [], Until = [] }, .. step.OnlyIf.Select(c => Beside(step, c, IdIn(step.Id, c.Id))),
                    .. step.Until.Select(c => Beside(step, c, UntilIdIn(step.Id, c.Id)))])],
        };
        StepNode Beside(StepNode step, StepNode check, string id) =>
            check with { Id = id, OnlyIf = [], Until = [], OnFailure = FailurePolicy.Skip, After = Waits(flow, step.Id) };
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
