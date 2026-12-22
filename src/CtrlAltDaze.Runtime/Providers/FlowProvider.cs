using CtrlAltDaze.Core.Catalog;
using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Core.Validation;
using CtrlAltDaze.Runtime.Control;

namespace CtrlAltDaze.Runtime.Providers;

/// <summary>
/// <c>flow.run</c> in start mode (<c>wait: false</c>, D-054): starts the flow the way the tray does and succeeds once
/// the start was accepted. With <c>after</c> (D-179) it sets the flow's one timer instead and ends at once; the flow then starts in
/// the version the config holds at that time. A call that waits never reaches a provider: the runner runs it nested (D-062).
/// </summary>
/// <param name="flows">Finds and starts flows.</param>
/// <param name="later">The engine's timers; null = this engine can't start a flow later.</param>
public sealed class FlowProvider(IFlowStarter flows, LaterTimers? later = null) : IStepProvider
{
    public string Id => ProviderCatalog.RunFlowId;

    /// <summary>The timer key of a flow that starts later.</summary>
    public static string Key(string flowId) => "flow:" + flowId;

    public Task ExecuteAsync(StepContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        var target = ConfigValidator.CalledFlow(context.Node) ?? "";
        var trigger = "Flow · " + context.Flow.Name;
        var inputs = FlowInputs.Given(context.Node);
        if (context.Node.With.TryGetValue(LaterTime.Param, out var setting) && setting is ScalarParam { Text: var text }
            && !string.IsNullOrWhiteSpace(text)) // empty = now, as when it isn't there
        {
            if (!LaterTime.TryRead(text, out var delay, out var problem))
                throw new StepFailedException(problem!);
            if (later is null)
                throw new StepFailedException("Flows can't start later yet.");
            context.SetValue("at", "");
            if (delay is not { } after)
            {
                context.SetSummary(later.Cancel(Key(target)) is { } was ? $"Cancelled {was.What} at {later.Clock(was.At)}." : "No timer was set.");
                return Task.CompletedTask;
            }
            if (after > TimeSpan.Zero)
            {
                StartLater(context, later, target, trigger, inputs, after);
                return Task.CompletedTask;
            }
        }
        var answer = flows.Start(target, trigger, context.Chain, inputs, context.Flow.Name);
        if (!answer.Started)
            return Task.FromException(new StepFailedException(answer.Message ?? "It didn't start."));
        later?.Cancel(Key(target)); // one start per flow: "now" wins over a timer set earlier, with or without After
        return Task.CompletedTask;
    }

    private void StartLater(StepContext context, LaterTimers later, string target, string trigger, IReadOnlyDictionary<string, string> inputs, TimeSpan after)
    {
        // What can be known now fails the step now; the start checks it all again with the config of that time.
        var called = flows.Resolve(target);
        if (called.Flow is not { } flow)
            throw new StepFailedException(called.Refusal ?? "It can't start.");
        if ((FlowCalls.Guard(context.Chain, target, called.Name) ?? FlowInputs.Check(flow, called.Library, inputs, context.Flow.Name)) is { } refusal)
            throw new StepFailedException(refusal);
        var (chain, caller) = (context.Chain, context.Flow.Name);
        var texts = inputs.Keys.Where(n => flow.Inputs.TryGetValue(n, out var input) && input.Kind is null).ToList();
        var at = later.Set(new LaterWork(Key(target), called.Name, caller, () =>
        {
            // A text can come from a Sensitive value, and the check of a device input repeats what it was given (D-014).
            if (flows.Resolve(target).Flow is { } now && texts.Exists(n => now.Inputs.TryGetValue(n, out var input) && input.Kind is not null))
                throw new StepFailedException($"{called.Name} didn't start: its inputs changed after this was set.");
            if (flows.Start(target, trigger, chain, inputs, caller) is { Message: { } message })
                throw new StepFailedException(message);
        })
        {
            Warning = Warns(context.Node) ? $"{called.Name} starts in a minute.{LaterTimers.CancelHint}" : null,
            Skipped = $"{called.Name} didn't start: the PC was asleep at its time.",
        }, after);
        context.SetValue("at", later.Clock(at));
        context.SetSummary($"{called.Name} starts at {later.Clock(at)}.");
    }

    private static bool Warns(StepNode step) =>
        !(step.With.TryGetValue(LaterTime.WarnParam, out var warn) && warn is ScalarParam { Text: var text } && bool.TryParse(text, out var on) && !on);
}
