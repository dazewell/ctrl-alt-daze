namespace CtrlAltDaze.Core.Model;

/// <summary>
/// What a flow's edges make of its nodes, beyond the graph itself (D-065). Ids cover units (steps outside cards and
/// cards) and card members, which follow their card.
/// </summary>
public static class FlowShape
{
    /// <summary>
    /// Fallback steps: a unit with an incoming <c>when: failure</c> edge, or an incoming <c>when: success</c> edge
    /// from a fallback step. They only run when something failed, so a run where they didn't is no problem. The same goes for a
    /// unit behind one answer of a step (D-173), and one behind the step's plain links when others name an answer.
    /// </summary>
    public static IReadOnlySet<string> Fallbacks(Flow flow)
    {
        ArgumentNullException.ThrowIfNull(flow);
        var fallbacks = new HashSet<string>(StringComparer.Ordinal);
        var branching = flow.Nodes.SelectMany(n => n.After).Where(e => e.Answers.Count > 0).Select(e => e.From).ToHashSet(StringComparer.Ordinal);
        // A valid flow is a DAG over units: at most one pass per unit adds anything.
        for (var changed = true; changed;)
        {
            changed = false;
            foreach (var node in flow.Nodes)
            {
                if (!fallbacks.Contains(node.Id) && node.After.Any(e =>
                        e.When == EdgeWhen.Failure || (e.When == EdgeWhen.Success && (fallbacks.Contains(e.From) || branching.Contains(e.From)))))
                    changed = fallbacks.Add(node.Id);
            }
        }
        return WithMembers(flow, fallbacks);
    }

    /// <summary>Units with an outgoing <c>when: failure</c> edge (and their members): their failure is handled.</summary>
    public static IReadOnlySet<string> WithFallback(Flow flow)
    {
        ArgumentNullException.ThrowIfNull(flow);
        var sources = flow.Nodes.SelectMany(n => n.After).Where(e => e.When == EdgeWhen.Failure).Select(e => e.From);
        return WithMembers(flow, new HashSet<string>(sources, StringComparer.Ordinal));
    }

    /// <summary>
    /// Units (and their members) whose failure a line of theirs is ready for: "only if it fails" or "always" (D-185). They don't stop the
    /// flow, and their failure is no problem of the run. Which branches are alternatives is <see cref="WithFallback"/>'s question.
    /// </summary>
    public static IReadOnlySet<string> ReadyForFailure(Flow flow)
    {
        ArgumentNullException.ThrowIfNull(flow);
        var sources = flow.Nodes.SelectMany(n => n.After).Where(e => e.When is EdgeWhen.Failure or EdgeWhen.Always).Select(e => e.From);
        return WithMembers(flow, new HashSet<string>(sources, StringComparer.Ordinal));
    }

    /// <summary>
    /// Whether another link into the same unit comes from a later step of <paramref name="edge"/>'s source: then the two are ways
    /// that meet again, and one is enough. Otherwise a link for an answer (D-173) is a condition the unit waits for.
    /// </summary>
    public static bool MeetsAgain(Flow flow, Node unit, Edge edge)
    {
        ArgumentNullException.ThrowIfNull(flow);
        ArgumentNullException.ThrowIfNull(unit);
        ArgumentNullException.ThrowIfNull(edge);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        bool Follows(string id) => id == edge.From || seen.Add(id) && (flow.FindNode(id)?.After ?? []).Any(e => Follows(e.From));
        return unit.After.Any(e => e.From != edge.From && Follows(e.From));
    }

    /// <summary>The unit a node belongs to: its card for a member, else itself.</summary>
    public static string UnitOf(Flow flow, string nodeId)
    {
        ArgumentNullException.ThrowIfNull(flow);
        return flow.Nodes.OfType<GroupNode>().FirstOrDefault(c => c.Members.Contains(nodeId))?.Id ?? nodeId;
    }

    private static HashSet<string> WithMembers(Flow flow, HashSet<string> units)
    {
        foreach (var card in flow.Nodes.OfType<GroupNode>().Where(c => units.Contains(c.Id)).ToList())
            units.UnionWith(card.Members);
        return units;
    }
}
