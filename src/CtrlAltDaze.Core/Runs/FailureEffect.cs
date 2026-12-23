using CtrlAltDaze.Core.Model;

namespace CtrlAltDaze.Core.Runs;

/// <summary>
/// What a run does when one step or card fails (D-191), found by playing the flow through the <see cref="Scheduler"/> the engine
/// uses, so the editor can't say something else than what happens. Ids are units (steps outside cards, and cards); steps that are
/// turned off are left out. What depends on something else too (an answer still to be given, another failure) is in neither list.
/// </summary>
/// <param name="Unit">Where the failure counts: the step itself, or its card.</param>
/// <param name="Ignored">The failure counts as done (<see cref="FailurePolicy.Ignore"/> on the step, or on its card).</param>
/// <param name="HasLine">A "failure" or "always" line of the unit is ready for it, so it never stops the flow (D-024, D-185).</param>
/// <param name="Stops">It stops the flow: what runs beside it is stopped too.</param>
/// <param name="Runs">What runs after it, in order.</param>
/// <param name="DoesntRun">What would run after it if it worked, and doesn't now.</param>
/// <param name="Beside">What can still be running, or about to, when it fails. Only with these does stopping change which steps run.</param>
/// <param name="HasNext">Something comes after the unit.</param>
public sealed record FailureEffect(string Unit, bool Ignored, bool HasLine, bool Stops, IReadOnlyList<string> Runs,
    IReadOnlyList<string> DoesntRun, IReadOnlyList<string> Beside, bool HasNext)
{
    private const int MaxAlwaysLines = 4;

    /// <summary>What happens when <paramref name="id"/> fails. A draft that isn't valid yet gets the best answer it allows.</summary>
    /// <param name="flow">The flow, as in the file.</param>
    /// <param name="id">A step, a card, or a step in a card.</param>
    /// <param name="defaults"><c>settings.stepDefaults</c>, for steps that inherit their policy (D-080).</param>
    public static FailureEffect Of(Flow flow, string id, ValueDictionary<StepDefault>? defaults = null)
    {
        ArgumentNullException.ThrowIfNull(flow);
        flow = Playable(StepDefaults.Apply(flow, defaults ?? []), id);
        var unit = FlowShape.UnitOf(flow, id);
        if (flow.FindNode(id) is not { } node || flow.FindNode(unit) is not { } top)
            return new(unit, false, false, false, [], [], [], false);
        var ignored = node.OnFailure == FailurePolicy.Ignore || top.OnFailure == FailurePolicy.Ignore;
        var hasLine = FlowShape.ReadyForFailure(flow).Contains(unit);
        var after = Downstream(flow, unit);

        var way = new Way(flow, unit, failing: 0);
        var worked = Play(way.AnyAnswer(), way, null);
        // No way leads to it (two answers at once, a failure of a step that is off): start there, as "Run from this step" does.
        string? startAt = worked.Contains(unit) ? null : unit;
        if (startAt is not null)
            worked = Play(way.AnyAnswer(), way, null, startAt);
        var ran = Play(way.Flow, way, id, startAt);
        var could = Play(way.AnyNext(), way, id, startAt);
        var unsure = flow.Nodes.SelectMany(n => n.After).Where(e => e.Answers.Count > 0 && e.From != unit && !way.Before.Contains(e.From))
            .SelectMany(e => Downstream(flow, e.From)).ToHashSet(StringComparer.Ordinal);

        var beside = Beside(worked, way);
        // Behind an "always" line it runs after a failure too, and other steps run beside it then: every mix of the first few such lines.
        for (var failing = 1; failing < 1 << Math.Min(way.AlwaysLines, MaxAlwaysLines); failing++)
        {
            var other = new Way(flow, unit, failing);
            beside = [.. beside.Union(Beside(Play(other.AnyAnswer(), other, null), other))];
        }
        return new(unit, ignored, hasLine, !ignored && !hasLine && top.OnFailure is null or FailurePolicy.Stop,
            [.. ran.Where(u => after.Contains(u) && !unsure.Contains(u))],
            [.. worked.Where(u => after.Contains(u) && !ran.Contains(u) && !could.Contains(u))],
            beside, after.Count > 0);

        List<string> Beside(List<string> started, Way by) => [.. started.Where(u => u != unit && !after.Contains(u) && !by.Before.Contains(u))];
    }

    /// <summary>Without what a draft may still have and the scheduler can't take, and with the asked step turned on.</summary>
    private static Flow Playable(Flow flow, string id)
    {
        var ids = flow.Nodes.Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
        var asked = flow.FindNode(id) as GroupNode;
        return flow with
        {
            Nodes = [.. flow.Nodes.DistinctBy(n => n.Id).Select(n =>
            {
                var next = n.After.All(e => ids.Contains(e.From)) ? n : n with { After = [.. n.After.Where(e => ids.Contains(e.From))] };
                return next switch
                {
                    GroupNode card when !card.Members.All(ids.Contains) => card with { Members = [.. card.Members.Where(ids.Contains)] },
                    StepNode { Enabled: false } step when step.Id == id => step with { Enabled = true },
                    // "If this card fails": one of its steps does, so none of them may hide it.
                    StepNode { OnFailure: FailurePolicy.Ignore } step when asked?.Members.Contains(step.Id) == true => step with { OnFailure = FailurePolicy.Skip },
                    _ => next,
                };
            })],
        };
    }

    private static HashSet<string> Downstream(Flow flow, string unit)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>([unit]);
        while (queue.Count > 0)
        {
            var at = queue.Dequeue();
            foreach (var next in flow.Nodes.Where(n => n.After.Any(e => e.From == at)))
            {
                if (next.Id != unit && seen.Add(next.Id))
                    queue.Enqueue(next.Id);
            }
        }
        return seen;
    }

    /// <summary>Plays the flow to its end; the units in the order they started. <paramref name="failing"/> fails, null = nothing more than the way there.</summary>
    private static List<string> Play(Flow flow, Way way, string? failing, string? startAt = null)
    {
        var scheduler = new Scheduler(flow, startAt);
        var started = new List<string>();
        var queue = new Queue<string>(scheduler.Start());
        while (queue.Count > 0)
        {
            var step = queue.Dequeue();
            if (!scheduler.Running.Contains(step))
                continue; // a draft with a step in two cards
            var unit = FlowShape.UnitOf(flow, step);
            if (!started.Contains(unit))
                started.Add(unit);
            // A card fails when one of its steps does.
            var fails = failing is not null && (step == failing || unit == failing) || startAt is null && way.Fails.Contains(unit);
            var result = scheduler.IsStopped ? StepResult.Cancelled : fails ? StepResult.Failed : StepResult.Succeeded;
            foreach (var next in scheduler.Complete(step, result, way.Answers.GetValueOrDefault(step)))
                queue.Enqueue(next);
        }
        return started;
    }

    /// <summary>How the steps before a unit have to end for it to start. Bit n of <c>failing</c>: the step before the n-th "always" line fails.</summary>
    private sealed class Way
    {
        private readonly string _unit;

        public Way(Flow flow, string unit, int failing)
        {
            _unit = unit;
            Back(unit);
            // A step in a card on the way that ignores its failure wouldn't fail the card.
            Flow = flow with
            {
                Nodes = [.. flow.Nodes.Select(n => FlowShape.UnitOf(flow, n.Id) is var card && card != n.Id && Fails.Contains(card)
                    ? n with { OnFailure = FailurePolicy.Skip } : n)],
            };

            void Back(string to)
            {
                foreach (var edge in flow.FindNode(to)?.After ?? [])
                {
                    if (edge.From == unit || !Before.Add(edge.From))
                        continue;
                    if (edge.When == EdgeWhen.Failure || edge.When == EdgeWhen.Always && (failing >> Math.Min(AlwaysLines++, 30) & 1) == 1)
                        Fails.Add(edge.From);
                    else if (edge.Answers.Count > 0)
                        Answers[edge.From] = edge.Answers[0];
                    Back(edge.From);
                }
            }
        }

        public Flow Flow { get; }

        public HashSet<string> Before { get; } = new(StringComparer.Ordinal);

        public HashSet<string> Fails { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, string> Answers { get; } = new(StringComparer.Ordinal);

        /// <summary>Steps on the way that may end either way.</summary>
        public int AlwaysLines { get; private set; }

        /// <summary>Every answer still to come is given at once.</summary>
        public Flow AnyAnswer() => Lines(e => e.Answers.Count > 0 && !Before.Contains(e.From) ? e with { Answers = [] } : e);

        /// <summary>Everything that could still run after the failure does: any answer, and the steps that wait for another failure.</summary>
        public Flow AnyNext() => Lines(e => Before.Contains(e.From) || e.From == _unit ? e
            : e with { Answers = [], When = e.When == EdgeWhen.Failure ? EdgeWhen.Success : e.When });

        private Flow Lines(Func<Edge, Edge> change) => Flow with { Nodes = [.. Flow.Nodes.Select(n => n with { After = [.. n.After.Select(change)] })] };
    }
}
