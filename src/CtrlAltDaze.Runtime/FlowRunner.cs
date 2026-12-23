using CtrlAltDaze.Core.Catalog;
using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Core.Runs;
using CtrlAltDaze.Core.Validation;
using CtrlAltDaze.Runtime.Control;
using CtrlAltDaze.Runtime.Providers;
using CtrlAltDaze.Runtime.Scheduling;

namespace CtrlAltDaze.Runtime;

/// <param name="Outcome">How the run ended.</param>
/// <param name="Nodes">One result per node, in flow order.</param>
public sealed record RunResult(FlowOutcome Outcome, ValueList<NodeResult> Nodes)
{
    /// <summary>Same id as the run's events.</summary>
    public Guid RunId { get; init; }

    /// <summary>Wall-clock start (UTC).</summary>
    public DateTimeOffset Started { get; init; }

    public TimeSpan Duration { get; init; }

    /// <summary>A step ended the run on purpose (<see cref="StepEndsFlowException"/>): the pop-up shows nothing.</summary>
    public bool Quiet { get; init; }

    /// <summary>The run ended quietly only because a Stop flow step said so (T24.1): a caller that waited counts its step as done.</summary>
    public bool Stopped { get; init; }

    /// <summary>The flow's outputs (T23.7), filled when it succeeded (fully or partly); empty otherwise.</summary>
    public ValueDictionary<string> Outputs { get; init; }

    /// <summary>Outputs that hold a Sensitive value of the run (a step's, or a text input the caller filled from one).</summary>
    public ValueList<string> SensitiveOutputs { get; init; } = [];
}

/// <summary>
/// Runs one flow: the <see cref="Scheduler"/> decides what starts, this class runs those steps on the pool with
/// retries and a timeout each, and cancels what's running when the flow stops or is cancelled. Every task it
/// starts is awaited (ARCHITECTURE → Invariants: no unobserved task).
/// </summary>
public sealed class FlowRunner
{
    private readonly Dictionary<string, IStepProvider> _providers;
    private readonly TimeProvider _time;
    private readonly IReadOnlyList<ProviderDescriptor> _catalog;
    private readonly ResourceLocks _locks;
    private readonly Action<RunEvent>? _events;
    private readonly Dictionary<string, IFactProbe> _probes;

    /// <param name="providers">One per step type the engine can run.</param>
    /// <param name="time">Clock for timeouts and retry delays.</param>
    /// <param name="locks">Shared by every runner in the engine, so locks hold across flows.</param>
    /// <param name="catalog">Step types; the compiled-in catalog by default.</param>
    /// <param name="events">Receives <see cref="RunEvent"/>s from pool threads; must be quick and thread-safe.</param>
    /// <param name="probes">Read-only fact probes for "Only if" (D-081). None (the dry runner) = every condition counts as met.</param>
    public FlowRunner(IEnumerable<IStepProvider> providers, TimeProvider time, ResourceLocks? locks = null,
        IReadOnlyList<ProviderDescriptor>? catalog = null, Action<RunEvent>? events = null, IEnumerable<IFactProbe>? probes = null)
    {
        _probes = (probes ?? []).ToDictionary(p => p.Fact);
        _events = events;
        _locks = locks ?? new ResourceLocks();
        _providers = providers.ToDictionary(p => p.Id);
        _time = time;
        _catalog = catalog ?? ProviderCatalog.All;
    }

    /// <summary>
    /// Where <c>flow.run</c> steps that wait find the flows they run (D-062). Null = such steps go to the
    /// <c>flow.run</c> provider like any step (the dry runner: a call doesn't descend, D-042).
    /// </summary>
    public IFlowStarter? Flows { get; set; }

    /// <param name="flow">The version to run.</param>
    /// <param name="library">The library <paramref name="flow"/> was validated with (<c>FlowState.Library</c>).</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    public Task<RunResult> RunAsync(Flow flow, Library library, CancellationToken cancellationToken) =>
        RunAsync(flow, library, [], cancellationToken);

    /// <param name="flow">The version to run.</param>
    /// <param name="library">The library <paramref name="flow"/> was validated with.</param>
    /// <param name="chain">The call chain of the flow that started this one (start-mode <c>flow.run</c>); empty for
    /// a trigger by a person, which starts a fresh chain (D-063).</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <param name="trigger">What started the run ("Schedule · 22:30"): prompts there default to stopping (D-107).</param>
    /// <param name="inputs">Values from outside (the command line, T24.9), checked by the caller; null = the defaults.</param>
    /// <param name="eventDetail">The device, Wi-Fi or cable name an event trigger brought (<c>{@event}</c>, T24.6); empty otherwise.</param>
    /// <param name="startAt">"Run from this step" (T27.4, D-149): the step to start at, checked by the caller; null = the whole flow.</param>
    public Task<RunResult> RunAsync(Flow flow, Library library, IReadOnlyList<string> chain, CancellationToken cancellationToken, string trigger = "",
        IReadOnlyDictionary<string, string>? inputs = null, StartedBy eventDetail = default, string? startAt = null)
    {
        ArgumentNullException.ThrowIfNull(flow);
        ArgumentNullException.ThrowIfNull(chain);
        // Text given from outside may be a secret (D-014): masked in errors, summaries and history like a Sensitive value.
        // One of the answers the flow itself offers is no secret.
        HashSet<string>? external = inputs is null ? null
            : [.. inputs.Where(e => e.Value.Length > 0 && flow.Inputs.TryGetValue(e.Key, out var i) && i.IsText && i.Answers.All(a => a.Value != e.Value)).Select(e => e.Key)];
        return RunCoreAsync(flow, library, inputs ?? NoInputs, [.. chain, flow.Id], null, null, cancellationToken, trigger, external, eventDetail, startAt);
    }

    /// <summary>
    /// A flow run inside a <c>flow.run</c> step (D-062): its own scheduler and RunId, events tagged with the parent,
    /// no launcher slot (<c>whenRunning</c> doesn't apply). Locks are taken by its steps, as at top level.
    /// </summary>
    /// <param name="flow">The called flow's runnable version.</param>
    /// <param name="library">The library that version was validated with.</param>
    /// <param name="chain">Flow ids from the top run down to the caller; <paramref name="flow"/> is appended.</param>
    /// <param name="parentRunId">The calling run.</param>
    /// <param name="parentNodeId">The calling step.</param>
    /// <param name="inputs">What the caller passes (D-064): input name → Library key; missing inputs use their defaults.</param>
    /// <param name="cancellationToken">The calling step's: the caller's cancel, stop or timeout ends this run.</param>
    public Task<RunResult> RunNestedAsync(Flow flow, Library library, IReadOnlyList<string> chain, Guid parentRunId,
        string parentNodeId, IReadOnlyDictionary<string, string> inputs, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(flow);
        ArgumentNullException.ThrowIfNull(chain);
        ArgumentNullException.ThrowIfNull(inputs);
        return RunCoreAsync(flow, library, inputs, [.. chain, flow.Id], parentRunId, parentNodeId, cancellationToken);
    }

    private static readonly IReadOnlyDictionary<string, string> NoInputs = new Dictionary<string, string>();

    /// <summary>Finds a called flow for its outputs (T23.7); null when calls don't descend (the dry runner).</summary>
    private Func<string, Flow?>? CalledFlows => Flows is null ? null : id => Flows.Resolve(id).Flow;

    /// <param name="sensitiveInputs">Text inputs the caller filled from a Sensitive value (T23.7): hidden in errors and summaries.</param>
    private async Task<RunResult> RunCoreAsync(Flow flow, Library library, IReadOnlyDictionary<string, string> inputs, string[] chain,
        Guid? parentRunId, string? parentNodeId, CancellationToken cancellationToken, string trigger = "", HashSet<string>? sensitiveInputs = null, StartedBy eventDetail = default, string? startAt = null)
    {
        // Inputs resolve before anything runs (D-064): steps, their locks and nested calls only ever see Library keys.
        flow = FlowInputs.Apply(flow, inputs);
        var scheduler = new Scheduler(flow, startAt);
        var runId = Guid.NewGuid();
        var started = _time.GetUtcNow();
        var startedTicks = _time.GetTimestamp();
        var scope = new RunScope(runId, chain, parentRunId, parentNodeId, trigger) { NotRun = scheduler.NotRun };
        Raise(new RunStarted(runId, flow.Id, started, flow.Nodes.Count) { Flow = flow, ParentRunId = parentRunId, ParentNodeId = parentNodeId });
        var reported = new HashSet<string>();
        using var stepsCancel = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var running = new Dictionary<Task<StepRun>, string>();
        var results = new Dictionary<string, StepRun>();
        var order = new Dictionary<string, int>();
        var quiet = false;
        var otherQuiet = false;
        // D-117, D-129: what steps give, only what some setting references; thread-safe for parallel branches.
        var calls = CalledFlows;
        var values = new RunValues(StepValues.Wanted(flow, _catalog, calls), _time) { FlowName = flow.Name, Trigger = trigger, Event = eventDetail, LongValues = StepValues.LongValues(flow) };
        foreach (var (name, input) in flow.Inputs)
        {
            var given = inputs.TryGetValue(name, out var key) ? key : input.Default;
            if (input.Kind is { } kind)
                values.SetInput(name, kind, given.Trim());
            else
                values.SetInputText(name, given, sensitiveInputs?.Contains(name) == true); // T23.7: as the caller filled it
        }

        void Launch(IEnumerable<string> ids)
        {
            foreach (var id in ids)
            {
                // Numbered here, on the scheduler's thread, so parallel steps get a stable start order (dry run).
                order[id] = order.Count + 1;
                running.Add(RunStepAsync(scope, flow, library, (StepNode)flow.FindNode(id)!, values, startedTicks, stepsCancel.Token), id);
            }
        }

        // Shown on every step a partial run didn't run (T27.4): counted as done, like an unmet "Only if" (D-081).
        var startWords = startAt is null ? null : $"this run started at {NameOfNode(flow, startAt)}";
        NodeResult ResultOf(string id) => results.TryGetValue(id, out var r)
            ? new NodeResult(id, scheduler.Outcomes[id], r.Attempts, r.Error, r.Duration, r.Start, order[id],
                r.Retries.Count > 0 ? [.. r.Retries] : null) { Called = r.Called, Summary = r.Summary, SkippedBecause = r.SkippedBecause, Values = r.Values, Used = r.Used, NotMet = r.NotMet }
            : scheduler.NotRun.Contains(id) ? new NodeResult(id, scheduler.Outcomes[id], Attempts: 0) { SkippedBecause = startWords }
            : new NodeResult(id, scheduler.Outcomes[id], Attempts: 0)
            {
                TurnedOff = scheduler.IsOff(id) && scheduler.Outcomes[id] == NodeOutcome.Succeeded ? true : null,
            };

        void ReportFinished()
        {
            foreach (var id in scheduler.Outcomes.Keys.Where(reported.Add).ToList())
                Raise(new NodeFinished(runId, flow.Id, _time.GetUtcNow(), ResultOf(id)) { ParentRunId = parentRunId, ParentNodeId = parentNodeId });
        }

        Launch(scheduler.Start());
        ReportFinished(); // a partial run's steps before the start count as done at once (T27.4)
        while (running.Count > 0)
        {
            var done = await Task.WhenAny(running.Keys).ConfigureAwait(false);
            var id = running[done];
            running.Remove(done);
            var run = await done.ConfigureAwait(false); // RunStepAsync never throws
            results[id] = run;
            if (cancellationToken.IsCancellationRequested && !scheduler.IsCancelled)
                scheduler.Cancel();
            if (run.Result == StepResult.Succeeded && run.Called?.Outcome == FlowOutcome.PartiallySucceeded)
                scheduler.MarkPartialCall();
            if (run.Quiet) // before Complete: a stop that finishes a parallel card must not start the steps after it
            {
                quiet = true; // a step ended the run on purpose, or the flow it called did (a menu, nothing picked)
                otherQuiet |= !run.Stopped;
                if (!scheduler.IsCancelled)
                    scheduler.Cancel();
            }
            var next = scheduler.Complete(id, run.Result, run.Answer).ToList();
            ReportFinished(); // before the next steps start, so a listener sees a step finish before its dependents begin
            Launch(next);
            ReportFinished();
            if (scheduler.IsStopped || scheduler.IsCancelled)
                await stepsCancel.CancelAsync().ConfigureAwait(false);
        }
        if (cancellationToken.IsCancellationRequested && !scheduler.IsCancelled)
            scheduler.Cancel(); // cancelled after the last step finished: the outcome stays as run
        ReportFinished(); // nodes resolved without running (empty flow, cancel before start)

        // Outputs (T23.7) are filled once, from what the steps gave, when the run has worked.
        var outputs = flow.Outputs.Count == 0 || scheduler.Result is not (FlowOutcome.Succeeded or FlowOutcome.PartiallySucceeded) ? default
            : DryRun ? new ValueDictionary<string>(flow.Outputs.Select(o => KeyValuePair.Create(o.Key, StepValues.Describe(flow, o.Value, _catalog, flows: calls))))
            : new ValueDictionary<string>(FlowOutputs.Fill(flow, values, library));
        var endSecrets = outputs.Count == 0 || DryRun ? [] : StepValues.Secrets(flow, null, values, library, _catalog, calls);
        ValueList<string> sensitiveOutputs = [.. outputs.Where(o => endSecrets.Any(s => o.Value.Contains(s.Text, StringComparison.Ordinal))).Select(o => o.Key)];
        var result = new RunResult(scheduler.Result, new(flow.Nodes.Select(n => ResultOf(n.Id))))
        {
            RunId = runId,
            Started = started,
            Duration = _time.GetElapsedTime(startedTicks),
            Quiet = quiet,
            Stopped = quiet && !otherQuiet,
            Outputs = outputs,
            SensitiveOutputs = sensitiveOutputs,
        };
        Raise(new RunFinished(runId, flow.Id, _time.GetUtcNow(), result.Outcome) { ParentRunId = parentRunId, ParentNodeId = parentNodeId, Quiet = quiet });
        return result;
    }

    private string NameOfNode(Flow flow, string id) => flow.FindNode(id) switch
    {
        StepNode step => StepValues.NameOf(step, _catalog.FirstOrDefault(d => d.Id == step.Step)),
        GroupNode card => card.Name is { Length: > 0 } name ? name : card.Id,
        _ => id,
    };

    private void Raise(RunEvent e)
    {
        try
        {
            _events?.Invoke(e);
        }
#pragma warning disable CA1031 // fail-soft: a broken listener must not break the run
        catch (Exception)
#pragma warning restore CA1031
        {
        }
    }

    /// <param name="Start">From the run's start.</param>
    /// <param name="Retries">Start of each try after the first, from the run's start.</param>
    /// <param name="Called">A call that waited: its last try's nested run.</param>
    /// <param name="Summary">What the step said about itself (<see cref="StepContext.SetSummary"/>), last try's.</param>
    /// <param name="Quiet">The step ended the run on purpose, or the called flow ended quietly: this run ends quietly too.</param>
    /// <param name="SkippedBecause">"Only if" wasn't met: the probe's sentence (D-081). The result is Succeeded.</param>
    /// <param name="Answer">What a person answered, last try's: decides which links fire (D-173).</param>
    private readonly record struct StepRun(StepResult Result, int Attempts, string? Error, TimeSpan Duration, TimeSpan Start,
        List<TimeSpan> Retries, CalledRun? Called = null, bool Quiet = false, string? Summary = null, string? SkippedBecause = null, bool Stopped = false,
        ShownValue[]? Values = null, ShownValue[]? Used = null, bool NotMet = false, string? Answer = null);

    /// <summary>One try of an ordinary step: null <paramref name="Error"/> = it worked; <paramref name="EndsFlow"/> = see <see cref="StepEndsFlowException"/>.</summary>
    /// <param name="NotMet">A check read its fact and it isn't as asked (<see cref="CheckNotMetException"/>), as opposed to failing to read it.</param>
    /// <param name="TimedOut">The step was running when its time was up: it may have done its work all the same.</param>
    private readonly record struct AttemptResult(string? Error, bool EndsFlow = false, string? SkippedBecause = null, bool Stop = false, bool NotMet = false, bool TimedOut = false);

    /// <param name="Chain">Flow ids from the top run down to this run's flow.</param>
    private sealed record RunScope(Guid RunId, string[] Chain, Guid? ParentRunId, string? ParentNodeId, string Trigger = "")
    {
        /// <summary>Steps a partial run counts as done without running them (T27.4): their values are missing.</summary>
        public IReadOnlySet<string> NotRun { get; init; } = new HashSet<string>();
    }

    /// <summary>One try of a call that waits.</summary>
    private readonly record struct CallTry(string? Error, CalledRun? Called, bool Quiet, bool TimedOut = false);

    /// <summary>Tries whose start Runs marks; a step that kept trying for hours must not fill the history.</summary>
    private const int MaxShownRetries = 50;

    /// <summary>The time a step's tries have: <paramref name="Each"/> for one, <paramref name="All"/> for all of them (null = no such limit).</summary>
    private sealed record TryBudget(TimeSpan Each, TimeSpan? All, Func<TimeSpan> Spent)
    {
        /// <summary>What is left for all tries; null = no such limit.</summary>
        public TimeSpan? Left => All - Spent();

        /// <summary>The limit of a try, call or item that starts now.</summary>
        public TimeSpan ForOne => Left is { } left && RoundUp(left) is var rest && rest < Each ? rest : Each;

        /// <summary>To a tenth of a second, so a failure says "within 1m" and not "within 59.998s".</summary>
        private static TimeSpan RoundUp(TimeSpan left) => TimeSpan.FromMilliseconds(Math.Max(1, Math.Ceiling(left.TotalMilliseconds / 100)) * 100);
    }

    /// <summary>What a Wait gets on top of its own length before the step's time limit ends it.</summary>
    private static readonly TimeSpan WaitMargin = TimeSpan.FromMinutes(2);

    /// <summary>All attempts of one step. Never throws: every failure becomes a <see cref="StepRun"/>.</summary>
    private async Task<StepRun> RunStepAsync(RunScope scope, Flow flow, Library library, StepNode node,
        RunValues values, long runTicks, CancellationToken flowToken)
    {
        var runId = scope.RunId;
        await Task.Yield(); // run on the pool, never inline in the scheduler loop
        var started = _time.GetTimestamp();
        var offset = _time.GetElapsedTime(runTicks, started);
        List<TimeSpan> retries = [];
        CalledRun? called = null;
        var quiet = false;
        var stopped = false;
        string? summary = null;
        string? skipped = null;
        string? answer = null;
        var notMet = false;
        var written = node;
        StepRun Done(StepResult result, int attempts, string? error)
        {
            var (shownValues, shownUsed) = skipped is null ? Snapshot(flow, written, node, values, library) : (null, null);
            return new(result, attempts, error, _time.GetElapsedTime(started), offset, retries, called, quiet, summary, skipped, stopped,
                shownValues, shownUsed, result == StepResult.Failed && notMet, answer);
        }
        // "Only if" (D-175): before anything of the step itself, so a step that is skipped can't fail on a setting it never needed.
        var announced = false;
        if (written.OnlyIf.Count > 0 && !DryRun)
        {
            announced = true;
            Raise(new NodeStarted(runId, flow.Id, _time.GetUtcNow(), node.Id, 1) { ParentRunId = scope.ParentRunId, ParentNodeId = scope.ParentNodeId });
            skipped = await UnmetChecksAsync(scope, flow, library, written, values, flowToken).ConfigureAwait(false);
            if (flowToken.IsCancellationRequested)
                return Done(StepResult.Cancelled, 0, "Cancelled.");
            if (skipped is not null)
                return Done(StepResult.Succeeded, 1, null);
        }
        string? unpicked = null;
        // Values go in now (D-117, D-129): the lock, the provider and a called flow see plain text and Library keys.
        node = DryRun ? Describe(flow, node, values, out unpicked) : StepValues.Fill(flow, node, values, library, out unpicked, _catalog.FirstOrDefault(d => d.Id == node.Step));
        if (unpicked is not null) // a device setting never falls back (D-117, D-130): the step fails
            return new(StepResult.Failed, 1, NotGiven(flow, unpicked, scope.NotRun), TimeSpan.Zero, offset, retries);
        var descriptor = _catalog.FirstOrDefault(d => d.Id == node.Step);
        // A number, time, choice or on/off that came from a value: read as people write it, or the step fails saying why (D-171).
        if (!DryRun && descriptor is not null)
        {
            node = StepValues.Settle(written, node, descriptor, out var misfit);
            if (misfit is not null)
                return Done(StepResult.Failed, 1, misfit);
        }
        var waits = Flows is not null && node.Step == ProviderCatalog.RunFlowId && !IsOff(node, "wait");
        IStepProvider? provider = null;
        if (descriptor is null || (!waits && !_providers.TryGetValue(node.Step, out provider)))
            return new(StepResult.Failed, 1, $"This version can't run \"{node.Step}\" steps.", TimeSpan.Zero, offset, retries);

        var timeout = node.Timeout ?? descriptor.DefaultTimeout;
        // A Wait with no time limit of its own lasts as long as it says (D-171): a value can ask for more than the default hour.
        // Until something is true it is its own limit that ends it, so its last look must fit in too (D-186).
        if (node.Step == ProviderCatalog.WaitId && node.Timeout is null && WaitUntil.Length(node) is { } asked && asked + WaitMargin > timeout)
        {
            if (asked > ConfigValidator.MaxDuration)
                return Done(StepResult.Failed, 1, "A wait is at most 24 hours.");
            timeout = asked + WaitMargin;
        }
        // Repeat (T27.6, D-151): read after values were filled, with the validator's own reader.
        var repeat = new FlowRepeat.Plan(1, true, TimeSpan.Zero);
        if (waits && !(DryRun && FlowRepeat.TakesValues(written))) // a dry run knows no values: one round shows what would run
        {
            if (FlowRepeat.Read(node, out var repeatProblem) is not { } plan)
                return new(StepResult.Failed, 1, repeatProblem, TimeSpan.Zero, offset, retries);
            repeat = plan;
        }
        // For each (D-180): the list is read once; a retry only does the items that didn't work.
        EachRun? each = null;
        if (waits && FlowEach.IsOn(written))
        {
            var items = FlowEach.Items(node);
            if (FlowEach.TooMany(items.Count) is { } tooMany)
                return Done(StepResult.Failed, 1, tooMany);
            var texts = FlowEach.Written(written);
            if (texts.Select(StepValues.WholeRef).OfType<ValueRef>().Any(values.MayBeCut))
                return Done(StepResult.Failed, 1, FlowEach.TooLong);
            each = new EachRun(items, FlowEach.StopAt(node), repeat.Pause, ReadsSensitive(values, texts) || StepValues.UsesSensitive(flow, texts, _catalog, CalledFlows));
        }
        // "Keep trying for" (D-188): one clock for all tries, their pauses and what a call repeats. Without a count of its own, time alone decides.
        var count = Math.Max(0, node.RetryCount ?? 0);
        TimeSpan? keepFor = !DryRun && node.RetryFor is { } all && all > TimeSpan.Zero ? all : null;
        var attempts = keepFor is not null && count == 0 ? int.MaxValue : 1 + count;
        var pause = node.RetryDelay ?? StepSettings.DefaultRetryDelay;
        if (keepFor is not null && pause < KeepTrying.LeastPause)
            pause = KeepTrying.LeastPause;
        var tryingSince = _time.GetTimestamp();
        var budget = new TryBudget(timeout, keepFor, () => _time.GetElapsedTime(tryingSince));
        string? error = null;
        StepRun GaveUp(int tried, string? why)
        {
            why = $"Kept trying for {Duration.Format(keepFor)}: {why}";
            values.SetError(written.Id, why);
            return Done(StepResult.Failed, tried, why);
        }
        for (var attempt = 1; attempt <= attempts; attempt++)
        {
            if (attempt > 1 && budget.Left is { } left && left <= pause) // no try could start in time: say so now
                return GaveUp(attempt - 1, error);
            var lastError = error;
            try
            {
                if (attempt > 1)
                    await Task.Delay(pause, _time, flowToken).ConfigureAwait(false);
                flowToken.ThrowIfCancellationRequested(); // a cancelled run starts no further side effects
            }
            catch (OperationCanceledException)
            {
                return Done(StepResult.Cancelled, attempt - 1, error);
            }
            catch (ArgumentOutOfRangeException e) // a delay the timer can't hold
            {
                return Done(StepResult.Failed, attempt - 1, e.Message);
            }
            var timedOut = false;
            if (attempt > 1 && retries.Count < MaxShownRetries)
                retries.Add(_time.GetElapsedTime(runTicks));
            values.Clear(node.Id); // an attempt starts: the last attempt's values stand (D-129)
            if (attempt > 1 || !announced)
                Raise(new NodeStarted(runId, flow.Id, _time.GetUtcNow(), node.Id, attempt)
                    { ParentRunId = scope.ParentRunId, ParentNodeId = scope.ParentNodeId });
            if (each is not null)
            {
                (error, var last, quiet, _) = await RunItemsAsync(each, scope, flow, node, budget, values, library, flowToken).ConfigureAwait(false);
                called = last ?? called;
                summary = each.Summary;
                if (quiet)
                    return Done(StepResult.Cancelled, attempt, null);
                if (flowToken.IsCancellationRequested && !each.IsDone)
                    return Done(StepResult.Cancelled, attempt, error ?? "Cancelled.");
            }
            else if (waits)
            {
                // Rounds (T27.6, D-151): each call has the step's time limit; the last round decides the step and its values stand.
                var round = 0;
                while (true)
                {
                    round++;
                    if (round > 1)
                    {
                        if (budget.Left <= repeat.Pause)
                        {
                            round--;
                            error ??= $"Only {round} of {repeat.Rounds} rounds fit in the time.";
                            break;
                        }
                        try
                        {
                            if (repeat.Pause > TimeSpan.Zero)
                                await Task.Delay(repeat.Pause, _time, flowToken).ConfigureAwait(false);
                            flowToken.ThrowIfCancellationRequested(); // cancelled between rounds: no further round starts
                        }
                        catch (OperationCanceledException)
                        {
                            summary = FlowRepeat.Summary(repeat, round - 1, false, cancelled: true);
                            return Done(StepResult.Cancelled, attempt, error);
                        }
                        values.Clear(node.Id);
                    }
                    var call = await CallAsync(scope, flow, node, ConfigValidator.CalledFlow(node) ?? "", FlowInputs.Given(node), budget.ForOne, flowToken,
                        values, library).ConfigureAwait(false);
                    if (round > 1)
                        lastError = error ?? lastError;
                    (error, called, quiet, timedOut) = (call.Error, call.Called ?? called, call.Quiet, call.TimedOut);
                    if (quiet)
                        return Done(StepResult.Cancelled, attempt, null);
                    if ((error is null) == repeat.UntilWorks || round >= repeat.Rounds || flowToken.IsCancellationRequested)
                        break;
                }
                summary = FlowRepeat.Summary(repeat, round, error is null, cancelled: flowToken.IsCancellationRequested);
            }
            else
            {
                var context = new StepContext(flow, FillStart(flow, node, values, library), descriptor, library, attempt)
                {
                    Chain = scope.Chain,
                    Trigger = scope.Trigger,
                    WantsValue = name => values.Wants(node.Id, name),
                    WantsLongValue = name => values.IsLong(node.Id, name),
                    ReadsPrivate = name => written.With.TryGetValue(name, out var set) && set is ScalarParam { Text: var from }
                        && (ReadsSensitive(values, [from]) || StepValues.UsesSensitive(flow, [from], _catalog, CalledFlows)),
                    Variables = node.Step == ProviderCatalog.PowerShellId ? StepValues.Variables(flow, node.Id, values, library, _catalog, CalledFlows) : null,
                    AskUntil = DryRun || written.Until.Count == 0 ? null : (most, token) => UnmetUntilAsync(scope, flow, library, written, values, most, token),
                    RunNested = Flows is null ? null : (target, token) => NestedAsync(scope, flow, node, target, c => called = c, token),
                };
                var attemptResult = await AttemptAsync(provider!, context, budget.ForOne, flowToken).ConfigureAwait(false);
                notMet = attemptResult.NotMet;
                timedOut = attemptResult.TimedOut;
                // Sensitive values never reach the log or history (D-014): an error or summary that holds one shows its title.
                var secrets = DryRun ? [] : StepValues.Secrets(flow, node.Id, values, library, _catalog, CalledFlows);
                error = StepValues.Mask(attemptResult.Error, secrets);
                summary = StepValues.Mask(context.Summary, secrets);
                skipped = attemptResult.SkippedBecause;
                answer = skipped is null ? context.Answer : null;
                if (skipped is null) // an unmet "Only if" gives nothing (DESIGN §4.5), though its probe may have read values
                {
                    if (error is null && !DryRun)
                        GiveReports(values, written, node, descriptor);
                    GiveValues(values, node.Id, descriptor, context, error is null);
                    MarkSensitiveReads(values, written);
                    foreach (var name in context.PrivateValues)
                        values.MarkSensitive(node.Id, name);
                }
                if (!DryRun && answer is not null && (values.IsMarkedSensitive(node.Id, Prompts.AnswerValue)
                    || StepValues.Find(flow, written, descriptor, Prompts.AnswerValue, CalledFlows, _catalog)?.Sensitive == true))
                    summary = StepValues.Mask(summary, [(context.AnswerText ?? "", "Answer"), (answer, "Answer")]);
                called = context.Called ?? called;
                if (attemptResult.EndsFlow)
                {
                    (quiet, stopped) = (true, attemptResult.Stop);
                    return Done(StepResult.Cancelled, attempt, error);
                }
            }
            if (error is null)
                return Done(StepResult.Succeeded, attempt, null);
            values.SetError(node.Id, error);
            if (flowToken.IsCancellationRequested)
                return Done(StepResult.Cancelled, attempt, error);
            if (keepFor is not null && timedOut && KeepTrying.MayDoTwice(node))
            {
                error += " It may have worked all the same, so it wasn't tried again.";
                values.SetError(node.Id, error);
                return Done(StepResult.Failed, attempt, error);
            }
            if (budget.Left <= TimeSpan.Zero) // a try that was cut short says less than the one before it
                return GaveUp(attempt, timedOut ? lastError ?? error : error);
        }
        return Done(StepResult.Failed, attempts, error);
    }

    /// <summary>
    /// What Runs shows for a finished step (T25.5, D-145): its values and the text its settings really got, both masked and cut.
    /// Only built when a step ends, never in a dry run; fail-soft: a problem here costs the "Values", not the run.
    /// </summary>
    private (ShownValue[]? Values, ShownValue[]? Used) Snapshot(Flow flow, StepNode written, StepNode filled, RunValues values, Library library)
    {
        if (DryRun || _catalog.FirstOrDefault(d => d.Id == written.Step) is not { } descriptor)
            return (null, null);
        try
        {
            var secrets = StepValues.Secrets(flow, written.Id, values, library, _catalog, CalledFlows);
            return ShownValues.Of(flow, written, filled, descriptor, values, library, secrets, _catalog, CalledFlows);
        }
#pragma warning disable CA1031 // fail-soft
        catch (Exception)
#pragma warning restore CA1031
        {
            return (null, null);
        }
    }

    /// <summary>A dry run (D-042) fills text with each value's title ("Connected to ‹Device›"), never a real or sample device; the Pick's key still goes into device settings.</summary>
    public bool DryRun { get; init; }

    private ParamValue DescribeParam(Flow flow, ParamValue setting, ParamSpec? spec) => setting switch
    {
        ScalarParam { Text: var text } when spec is not null && StepValues.Takes(spec) => new ScalarParam(StepValues.Describe(flow, text, _catalog)),
        ListParam list when spec is not null && StepValues.TakesItems(spec) => new ListParam(new ValueList<ParamValue>(list.Items.Select(i =>
            i is ScalarParam { Text: var item } ? new ScalarParam(StepValues.Describe(flow, item, _catalog)) : i))),
        MapParam map when spec is not null && StepValues.TakesItems(spec) => new MapParam(new(map.Entries.Select(e => KeyValuePair.Create(e.Key,
            e.Value is ScalarParam { Text: var entry } ? new ScalarParam(StepValues.Describe(flow, entry, _catalog)) : e.Value)))),
        _ => setting,
    };

    private StepNode Describe(Flow flow, StepNode step, RunValues values, out string? missing)
    {
        var descriptor = _catalog.FirstOrDefault(d => d.Id == step.Step);
        var shown = descriptor is null ? step : step with
        {
            With = new(step.With.Select(e => KeyValuePair.Create(e.Key, DescribeParam(flow, e.Value, descriptor.FindParam(e.Key))))),
        };
        // A Pick's dry result is its default (or it fails), so its missing key fails as in a real run. Other steps don't run
        // in a dry run, so their Device values (Previous default) aren't known: the reference stays, and the dry step says so.
        var resolved = PickResults.Resolve(shown, (id, value) => values.Device(id, value)
            ?? (flow.FindNode(id) is StepNode p && PickResults.IsPick(p) && value == StepValues.DeviceName ? null : PickResults.Ref(id, value)),
            out missing, descriptor);
        // A dry flow.run passing such a value: the called flow can't check a key nobody knows yet, so it dry-runs with that
        // input's default instead (the validator already checked the reference).
        static bool Unknown(ParamValue v) => PickResults.StepIn(v) is not null || v is ScalarParam { Text: var t } && FlowEach.IsWholeItem(t); // an item (D-180) neither
        if (missing is null && resolved.Step == ProviderCatalog.RunFlowId
            && resolved.With.TryGetValue(FlowInputs.Param, out var given) && given is MapParam map
            && map.Entries.Values.Any(Unknown))
        {
            var kept = new MapParam(new(map.Entries.Where(e => !Unknown(e.Value))));
            resolved = resolved with
            {
                With = new(resolved.With.Select(e => KeyValuePair.Create(e.Key, e.Key == FlowInputs.Param ? kept : e.Value))),
            };
        }
        return resolved;
    }

    /// <summary>
    /// Why a device setting got no key: "Nothing was picked in "Pick device"." for a Pick's result (D-117), else
    /// ""Set default device" gave no Previous default." (D-130). <paramref name="written"/> is the reference after <c>$result:</c>.
    /// </summary>
    private string NotGiven(Flow flow, string written, IReadOnlySet<string> notRun)
    {
        var (id, value) = PickResults.RefIn(PickResults.Prefix + written) ?? (written, StepValues.DeviceName);
        if (flow.FindNode(id) is not StepNode producer)
            return $"Nothing was picked in \"{id}\".";
        if (notRun.Contains(id)) // a partial run (T27.4): the step that gives the device came before the start
            return $"\"{StepValues.NameOf(producer, _catalog.FirstOrDefault(d => d.Id == producer.Step))}\" didn't run: this run started after it.";
        if (PickResults.IsPick(producer) && value == StepValues.DeviceName)
            return $"Nothing was picked in \"{PickResults.NameOf(producer)}\".";
        var descriptor = _catalog.FirstOrDefault(d => d.Id == producer.Step);
        var title = descriptor is null ? value : StepValues.Find(descriptor, value)?.Title ?? value;
        return $"\"{StepValues.NameOf(producer, descriptor)}\" gave no {title}.";
    }

    /// <summary>
    /// Copies what the attempt gave into the run (D-129): all of it on success, only <see cref="ValueSpec.OnFailure"/> values
    /// when it failed. Undeclared names are dropped; a Device value without a kind takes the step type's or the Pick's.
    /// </summary>
    private static void GiveValues(RunValues values, string step, ProviderDescriptor descriptor, StepContext context, bool succeeded)
    {
        foreach (var (name, given) in context.Values)
        {
            if (descriptor.Values.FirstOrDefault(v => v.Name == name) is not { } spec || !succeeded && !spec.OnFailure)
                continue;
            var kind = given.Library ?? spec.Library ?? (PickResults.IsPick(context.Node) ? PickResults.KindOf(context.Node) : null);
            if (given.Kind == ValueKind.Text)
                values.SetText(step, name, given.Text); // trimmed and cut
            else if (given.Kind == ValueKind.Device)
                values.SetDevice(step, name, given.Text, kind);
            else
                values.Set(step, name, given);
        }
    }

    /// <summary>
    /// What the step set (D-177), before what its provider says itself, which wins (the lock key it toggled to). One filled from a value
    /// this run marked Sensitive is Sensitive too; the static check can't see that (D-144).
    /// </summary>
    internal static void GiveReports(RunValues values, StepNode written, StepNode filled, ProviderDescriptor descriptor)
    {
        foreach (var (name, value) in StepReports.Of(descriptor, filled))
        {
            if (value.Kind == ValueKind.Text)
                values.SetText(written.Id, name, value.Text);
            else
                values.Set(written.Id, name, value);
            var texts = !written.With.TryGetValue(name, out var set) ? [] : set switch
            {
                ScalarParam scalar => [scalar.Text],
                ListParam list => list.Items.OfType<ScalarParam>().Select(i => i.Text),
                _ => (IEnumerable<string>)[],
            };
            if (ReadsSensitive(values, texts))
                values.MarkSensitive(written.Id, name);
        }
    }

    /// <summary>
    /// What a Get from text, a Make text, an Ask or a check gives is Sensitive when something it takes a part of was marked Sensitive in this run (a called
    /// flow's output filled from a Sensitive input, or such an input itself): the static check cannot see that, so the runner marks it (D-144).
    /// </summary>
    internal static void MarkSensitiveReads(RunValues values, StepNode node)
    {
        IEnumerable<string> From(IEnumerable<string> settings) =>
            settings.Select(p => node.With.TryGetValue(p, out var s) && s is ScalarParam { Text: var text } ? text : "");
        (IEnumerable<string> Texts, string[] Gives)? derived = node.Step switch
        {
            ProviderCatalog.PromptAskId => (StepValues.AnswerTexts(node), [Prompts.AnswerValue, Prompts.AnswerTextValue]),
            ProviderCatalog.ExtractId => (From(TextExtract.Sources), ["text", "number"]),
            ProviderCatalog.MakeTextId => (From([StepValues.MakeTextParam]), ["text"]),
            _ when ProviderCatalog.Checks.Contains(node.Step) => (From(node.With.Select(w => w.Key)), ["result"]), // a check's result names what it checked
            _ => null,
        };
        if (derived is not { } from || !ReadsSensitive(values, from.Texts))
            return;
        foreach (var name in from.Gives)
            values.MarkSensitive(node.Id, name);
    }

    /// <summary>True when one of the texts, as written, names a value or an input this run marked Sensitive.</summary>
    private static bool ReadsSensitive(RunValues values, IEnumerable<string> texts)
    {
        var hidden = values.SensitiveInputs().Select(i => i.Name).ToHashSet(StringComparer.Ordinal);
        return texts.SelectMany(StepValues.Parse).Any(r => r.Source == ValueSource.Step && values.IsMarkedSensitive(r.Name, r.Value)
            || r.Source == ValueSource.Input && hidden.Contains(r.Name));
    }

    private static bool IsOff(StepNode node, string param) =>
        node.With.TryGetValue(param, out var value) && value is ScalarParam { Text: var text }
        && bool.TryParse(text, out var on) && !on;

    /// <summary>
    /// One try of a <c>flow.run</c> that waits (DESIGN §2.2): runs the called flow nested and maps its outcome. The
    /// nested run honours the token itself, so it is awaited to the end (its steps are bounded by their own timeouts).
    /// </summary>
    /// <param name="values">The caller's values: text inputs are filled from them, and a <c>flow.run</c> gives the called
    /// flow's outputs into them (T23.7). Null for a menu's call.</param>
    /// <param name="callerLibrary">The library the caller was validated with, for device names in filled text.</param>
    /// <param name="each">For each (D-180): the item this call is for; the outputs then go to it, not into <paramref name="values"/>.</param>
    private async Task<CallTry> CallAsync(RunScope scope, Flow caller, StepNode node, string target,
        IReadOnlyDictionary<string, string> inputs, TimeSpan timeout, CancellationToken flowToken,
        RunValues? values = null, Library? callerLibrary = null, EachItem? each = null)
    {
        var resolved = Flows!.Resolve(target);
        if (FlowCalls.Guard(scope.Chain, target, resolved.Name) is { } loop)
            return new(loop, null, false);
        if (resolved.Flow is not { } flow)
            return new(resolved.Refusal, null, false);
        var itemIn = each is null ? [] : inputs.Where(i => FlowEach.Uses(i.Value)).Select(i => i.Key).ToList();
        if (each is not null)
        {
            inputs = FlowEach.Pass(inputs, flow, resolved.Library, each.Text, out var noItem);
            if (noItem is not null)
                return new(noItem, null, false);
        }
        // The caller's own $names are already resolved (RunCoreAsync).
        if (FlowInputs.Check(flow, resolved.Library, inputs, caller.Name) is { } missing)
            return new(missing, null, false);
        HashSet<string>? sensitive = null;
        if (values is not null && callerLibrary is not null)
            inputs = FillTexts(caller, node, flow, inputs, values, callerLibrary, out sensitive);
        // One line of a private list is private too, though it isn't the whole value.
        if (each is { Private: true })
            (sensitive ??= new(StringComparer.Ordinal)).UnionWith(itemIn.Where(n => flow.Inputs[n].IsText));
        CancellationTokenSource timeoutCancel;
        try
        {
            timeoutCancel = new CancellationTokenSource(timeout, _time);
        }
        catch (ArgumentOutOfRangeException)
        {
            return new($"A timeout of {Duration.Format(timeout)} is longer than this version supports.", null, false);
        }
        using var ownedTimeout = timeoutCancel;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(flowToken, timeoutCancel.Token);
        RunResult result;
        try
        {
            result = await RunCoreAsync(flow, resolved.Library, inputs, [.. scope.Chain, flow.Id], scope.RunId, node.Id, linked.Token, scope.Trigger,
                sensitive).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // a runner bug in the nested run fails this step only
        catch (Exception e)
#pragma warning restore CA1031
        {
            return new(e.Message, null, false);
        }
        var called = new CalledRun(result.RunId, flow.Id, flow.Name, result.Outcome, [.. result.Nodes]);
        if (values is not null && node.Step == ProviderCatalog.RunFlowId)
        {
            // What the called flow gives back (T23.7); an output it no longer has stays missing: the fallback, else empty.
            foreach (var (name, text) in result.Outputs)
            {
                if (each is not null)
                {
                    each.Outputs.Add((name, text, result.SensitiveOutputs.Contains(name)));
                    continue;
                }
                values.SetText(node.Id, name, text);
                if (result.SensitiveOutputs.Contains(name))
                    values.MarkSensitive(node.Id, name); // stays hidden in the caller's errors and summaries (D-014)
            }
        }
        return result.Outcome switch
        {
            FlowOutcome.Succeeded or FlowOutcome.PartiallySucceeded => new(null, called, false),
            FlowOutcome.Failed => new($"{flow.Name} didn't finish: {FirstFailure(flow, result.Nodes)}", called, false),
            _ when result.Stopped => new(null, called, false), // the called flow ended itself on purpose (T24.1): this step is done
            _ when flowToken.IsCancellationRequested => new("Cancelled.", called, false),
            _ when timeoutCancel.IsCancellationRequested => new($"{flow.Name} didn't finish in {Duration.Format(timeout)}.", called, false, TimedOut: true),
            _ => new(null, called, true), // ended quietly from inside (a menu with nothing picked, D-054)
        };
    }

    /// <summary>One item of a For each, and what the flow gave back for it.</summary>
    private sealed class EachItem(string text, bool isPrivate, string label)
    {
        public string Text => text;
        public bool Private => isPrivate;

        /// <summary>What messages call it: the item, or "item 3" when it may be private (D-014).</summary>
        public string Label => label;
        public bool Worked { get; set; }

        /// <summary>Why it didn't work, last time; null = it worked or wasn't reached.</summary>
        public string? Error { get; set; }
        public List<(string Name, string Text, bool Sensitive)> Outputs { get; } = [];

        /// <summary>Its run, last time.</summary>
        public CalledRun? Called { get; set; }
    }

    /// <summary>A step's For each (D-180), across its tries.</summary>
    private sealed class EachRun(IReadOnlyList<string> items, string stopAt, TimeSpan pause, bool isPrivate)
    {
        /// <summary>Failures an error names one by one; the rest are counted.</summary>
        private const int MaxNamed = 3;

        public IReadOnlyList<EachItem> Items { get; } = [.. items.Select((t, i) => new EachItem(t, isPrivate, isPrivate ? $"item {i + 1}" : RunValues.Cut(t, 80)))];
        public string StopAt => stopAt;
        public TimeSpan Pause => pause;
        public bool Private => isPrivate;
        public string? Summary { get; private set; }

        public bool IsDone => stopAt == FlowEach.AtSuccess ? Items.Any(i => i.Worked) : Items.All(i => i.Worked);

        /// <summary>Sets <see cref="Summary"/>; returns why the step fails, or null.</summary>
        public string? Finish(bool cancelled)
        {
            var (count, worked, failed) = (Items.Count, Items.Count(i => i.Worked), Items.Where(i => i.Error is not null).ToList());
            if (count == 0)
            {
                Summary = "Nothing in the list";
                return null;
            }
            Summary = cancelled ? $"Stopped after {worked + failed.Count} of {count}"
                : stopAt == FlowEach.AtSuccess && worked > 0 ? $"Worked with {Items.First(i => i.Worked).Label}"
                : worked == count ? count == 1 ? "Ran for 1 item" : $"Ran for {count} items"
                : $"{worked} of {count} worked";
            if (IsDone || failed.Count == 0)
                return cancelled ? "Cancelled." : null;
            var named = string.Join(" ", failed.Take(MaxNamed).Select(i => $"{i.Label}: {i.Error}"));
            var more = failed.Count > MaxNamed ? $" And {failed.Count - MaxNamed} more." : "";
            return stopAt switch
            {
                _ when count == 1 => named,
                FlowEach.AtFailure => $"Stopped at {named}",
                FlowEach.AtSuccess => $"None of the {count} worked. {named}{more}",
                _ => $"{failed.Count} of {count} didn't work. {named}{more}",
            };
        }
    }

    /// <summary>
    /// The items of a For each that haven't worked yet, one after the other (D-180): each a nested call with the step's time limit. Gives the
    /// called flow's outputs as lists (one line per item that gave one) and which items worked. A menu closed inside ends the step's flow, as in any call.
    /// </summary>
    private async Task<CallTry> RunItemsAsync(EachRun each, RunScope scope, Flow flow, StepNode node, TryBudget budget, RunValues values, Library library,
        CancellationToken flowToken)
    {
        CalledRun? called = null, failed = null;
        var first = true;
        foreach (var item in each.Items.Where(i => !i.Worked).ToList())
        {
            if (!first && budget.Left <= each.Pause)
            {
                item.Error ??= "There was no time left.";
                continue;
            }
            try
            {
                if (!first && each.Pause > TimeSpan.Zero)
                    await Task.Delay(each.Pause, _time, flowToken).ConfigureAwait(false);
                flowToken.ThrowIfCancellationRequested(); // no further item starts
            }
            catch (OperationCanceledException)
            {
                break;
            }
            first = false;
            item.Outputs.Clear();
            var call = await CallAsync(scope, flow, node, ConfigValidator.CalledFlow(node) ?? "", FlowInputs.Given(node), budget.ForOne, flowToken, values, library, item)
                .ConfigureAwait(false);
            called = call.Called ?? called;
            if (call.Quiet)
                return new(null, called, true);
            var cut = call.TimedOut && budget.Left <= TimeSpan.Zero; // says less than why it failed before
            (item.Worked, item.Error, item.Called) = (call.Error is null, cut ? item.Error ?? call.Error : call.Error, call.Called);
            if (!item.Worked)
                failed ??= call.Called;
            if (each.StopAt == (item.Worked ? FlowEach.AtSuccess : FlowEach.AtFailure))
                break;
        }
        void Give(string name, IEnumerable<string> lines, bool sensitive)
        {
            values.SetText(node.Id, name, string.Join('\n', lines.Select(l => l.ReplaceLineEndings(" ").Trim()).Where(l => l.Length > 0)));
            if (sensitive)
                values.MarkSensitive(node.Id, name);
        }
        Give(FlowEach.WorkedValue, each.Items.Where(i => i.Worked).Select(i => i.Text), each.Private);
        Give(FlowEach.FailedValue, each.Items.Where(i => i.Error is not null).Select(i => i.Text), each.Private);
        foreach (var output in each.Items.SelectMany(i => i.Outputs).GroupBy(o => o.Name)) // after ours: the flow's own name wins
            Give(output.Key, output.Select(o => o.Text), each.Private || output.Any(o => o.Sensitive)); // part of a private item in one can't be told apart
        var error = each.Finish(flowToken.IsCancellationRequested && !each.IsDone);
        // Runs opens a run that explains the error, or else one that worked only in part: the step is as good as its worst item.
        var partly = each.Items.Select(i => i.Called).FirstOrDefault(c => c?.Outcome == FlowOutcome.PartiallySucceeded);
        return new(error, error is null ? partly ?? called : failed ?? called, false);
    }

    /// <summary>
    /// What a call passes, with its text inputs filled from the caller's values (T23.7), so the called flow sees plain text.
    /// <paramref name="sensitive"/>: the inputs that hold a Sensitive value.
    /// </summary>
    private IReadOnlyDictionary<string, string> FillTexts(Flow caller, StepNode node, Flow called, IReadOnlyDictionary<string, string> inputs,
        RunValues values, Library library, out HashSet<string>? sensitive)
    {
        sensitive = null;
        if (!inputs.Keys.Any(n => called.Inputs.TryGetValue(n, out var i) && i.IsText))
            return inputs;
        var secrets = StepValues.Secrets(caller, node.Id, values, library, _catalog, CalledFlows);
        var filled = new Dictionary<string, string>(inputs, StringComparer.Ordinal);
        foreach (var (name, text) in inputs)
        {
            if (!called.Inputs.TryGetValue(name, out var input) || !input.IsText)
                continue;
            filled[name] = StepValues.FillText(caller, text, values, library, singleLine: false);
            if (secrets.Any(s => filled[name].Contains(s.Text, StringComparison.Ordinal)))
                (sensitive ??= new(StringComparer.Ordinal)).Add(name);
        }
        return filled;
    }

    /// <summary>A start-mode call (<c>wait: false</c>) with its text inputs filled now: the flow it starts can't read this run's values later.</summary>
    private StepNode FillStart(Flow caller, StepNode node, RunValues values, Library library)
    {
        if (DryRun || Flows is null || node.Step != ProviderCatalog.RunFlowId || FlowInputs.Given(node) is not { Count: > 0 } given
            || Flows.Resolve(ConfigValidator.CalledFlow(node) ?? "").Flow is not { } called)
            return node;
        var filled = FillTexts(caller, node, called, given, values, library, out _);
        return ReferenceEquals(filled, given) ? node : node with
        {
            With = new(node.With.Select(e => e.Key == FlowInputs.Param
                ? KeyValuePair.Create(e.Key, (ParamValue)new MapParam(new(filled.Select(f => KeyValuePair.Create(f.Key, (ParamValue)new ScalarParam(f.Value))))))
                : e)),
        };
    }

    /// <summary>
    /// A step that runs a flow nested (a menu with <c>wait</c>): same rules as a waiting <c>flow.run</c>, but the
    /// step's own token already carries its timeout, so the call adds none.
    /// </summary>
    private async Task<NestedAnswer> NestedAsync(RunScope scope, Flow caller, StepNode node, string target, Action<CalledRun> record,
        CancellationToken token)
    {
        var call = await CallAsync(scope, caller, node, target, NoInputs, Timeout.InfiniteTimeSpan, token).ConfigureAwait(false);
        if (call.Called is { } called)
            record(called);
        return new(call.Error, call.Quiet);
    }

    /// <summary>The called flow's first failure in its own words (#56).</summary>
    private static string FirstFailure(Flow flow, IEnumerable<NodeResult> nodes)
    {
        var failure = nodes.Where(n => n.Outcome == NodeOutcome.Failed && flow.FindNode(n.NodeId) is StepNode)
            .OrderBy(n => n.Order == 0 ? int.MaxValue : n.Order).FirstOrDefault();
        if (failure is null)
            return "a step didn't work.";
        if (!string.IsNullOrWhiteSpace(failure.Error))
            return failure.Error.Trim();
        var step = (StepNode)flow.FindNode(failure.NodeId)!;
        var name = step.Name is { Length: > 0 } own ? own : ProviderCatalog.Find(step.Step)?.Title ?? step.Id;
        return $"{name} didn't work.";
    }

    /// <returns>No error on success, else why it failed.</returns>
    private async Task<AttemptResult> AttemptAsync(IStepProvider provider, StepContext context, TimeSpan timeout, CancellationToken flowToken)
    {
        CancellationTokenSource timeoutCancel;
        try
        {
            timeoutCancel = new CancellationTokenSource(timeout, _time);
        }
        catch (ArgumentOutOfRangeException)
        {
            return new($"A timeout of {Duration.Format(timeout)} is longer than this version supports.");
        }
        using var ownedTimeout = timeoutCancel;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(flowToken, timeoutCancel.Token);
        IDisposable held;
        try
        {
            // Waiting for a lock counts toward the timeout: a step stuck behind another still ends on time.
            held = await _locks.AcquireAsync(ResourcesOf(context.Descriptor, context.Node, context.Library), linked.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return new(flowToken.IsCancellationRequested ? "Cancelled." : $"Waited {Duration.Format(timeout)} for another step using the same device.");
        }
        using var release = held;
        if (linked.IsCancellationRequested) // AcquireAsync with no resources doesn't check
            return new(flowToken.IsCancellationRequested ? "Cancelled." : $"Didn't finish within {Duration.Format(timeout)}.");
        if (context.Attempt == 1 && await UnmetAsync(context, linked.Token).ConfigureAwait(false) is { } unmet)
            return new(null, SkippedBecause: unmet); // Succeeded with a note, never NodeOutcome.Skipped (D-081)
        if (linked.IsCancellationRequested) // the probe used up the time or the run was cancelled meanwhile
            return new(flowToken.IsCancellationRequested ? "Cancelled." : $"Didn't finish within {Duration.Format(timeout)}.");
        // On the pool, so a provider that blocks before returning its task is still bounded by WaitAsync.
        var execution = Task.Run(() => provider.ExecuteAsync(context, linked.Token), CancellationToken.None);
        try
        {
            // WaitAsync ends the attempt on time even if the provider ignores its token.
            await execution.WaitAsync(linked.Token).ConfigureAwait(false);
            return new(null);
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
            Observe(execution);
            return new(flowToken.IsCancellationRequested ? "Cancelled." : $"Didn't finish within {Duration.Format(timeout)}.", TimedOut: true);
        }
        catch (StepEndsFlowException e)
        {
            return new(e.Message, EndsFlow: true, Stop: e.IsStop);
        }
        catch (CheckNotMetException e)
        {
            return new(e.Message, NotMet: true);
        }
#pragma warning disable CA1031
        catch (Exception e)
#pragma warning restore CA1031
        {
            return new(e.Message);
        }
    }

    /// <summary>
    /// The step's "Only if" checks (D-175), one after the other, each with its own time limit and what earlier steps gave. Returns the
    /// first unmet one's sentence (skip the step); null = run it. A check that can't answer (no device picked, an error, a timeout)
    /// counts as holding, as a probe that can't (D-081).
    /// </summary>
    private async Task<string?> UnmetChecksAsync(RunScope scope, Flow flow, Library library, StepNode step, RunValues values, CancellationToken flowToken)
    {
        var expanded = FlowChecks.Expand(flow);
        foreach (var check in step.OnlyIf.Where(c => c.Enabled))
        {
            if (flowToken.IsCancellationRequested)
                return null;
            if (await AskAsync(scope, expanded, library, FlowChecks.IdIn(step.Id, check.Id), check, values, null, flowToken).ConfigureAwait(false) is { Known: true, Why: { } why })
                return why;
        }
        return null;
    }

    /// <summary>
    /// One look at what a Wait waits for (D-186): the first check that doesn't hold, in its words; null = all hold. Here a check that can't
    /// answer isn't true yet: a network that is still coming up often answers with an error first. Values are read anew for each look.
    /// </summary>
    private async Task<string?> UnmetUntilAsync(RunScope scope, Flow flow, Library library, StepNode step, RunValues values, TimeSpan most, CancellationToken token)
    {
        var expanded = FlowChecks.Expand(flow);
        var started = _time.GetTimestamp();
        foreach (var check in step.Until.Where(c => c.Enabled))
        {
            token.ThrowIfCancellationRequested();
            if ((await AskAsync(scope, expanded, library, FlowChecks.UntilIdIn(step.Id, check.Id), check, values,
                WaitUntil.ToAnswer(most - _time.GetElapsedTime(started)), token).ConfigureAwait(false)).Why is { } why)
                return why;
        }
        return null;
    }

    /// <summary>What a check said. <paramref name="Why"/> null = it holds; <paramref name="Known"/> false = it couldn't tell, and why.</summary>
    private readonly record struct CheckAnswer(string? Why, bool Known = true);

    /// <summary>Asks one check of a step, <paramref name="id"/> in <paramref name="expanded"/>, with its own time limit but no more than <paramref name="most"/>.</summary>
    private async Task<CheckAnswer> AskAsync(RunScope scope, Flow expanded, Library library, string id, StepNode check, RunValues values, TimeSpan? most, CancellationToken token)
    {
        if (expanded.FindNode(id) is not StepNode node || !ProviderCatalog.Checks.Contains(node.Step)
            || _catalog.FirstOrDefault(d => d.Id == node.Step) is not { } descriptor || !_providers.TryGetValue(node.Step, out var provider))
            return new($"This version can't run \"{check.Step}\" steps.", Known: false);
        var filled = StepValues.Fill(expanded, node, values, library, out var missing, descriptor);
        if (missing is not null)
            return new(NotGiven(expanded, missing, scope.NotRun), Known: false);
        filled = StepValues.Settle(node, filled, descriptor, out var misfit);
        if (misfit is not null)
            return new(misfit, Known: false);
        var context = new StepContext(expanded, filled, descriptor, library, 1) { Chain = scope.Chain, Trigger = scope.Trigger };
        var timeout = node.Timeout ?? descriptor.DefaultTimeout;
        var answer = await AttemptAsync(provider, context, most < timeout ? most.Value : timeout, token).ConfigureAwait(false);
        if (answer.Error is null)
            return default;
        var why = StepValues.Mask(answer.Error, StepValues.Secrets(expanded, node.Id, values, library, _catalog, CalledFlows));
        return new(why is { Length: > 0 } ? why : $"{FlowChecks.Words(check)} isn't as asked", answer.NotMet);
    }

    /// <summary>
    /// "Only if" (D-081), read once at the first attempt, after the lock, inside the timeout. Returns the probe's sentence
    /// when the condition is not met (skip the step); null = run it. Anything that stops the answer (no probe, a throw,
    /// a timeout) means "cannot tell": run, never skip on doubt.
    /// </summary>
    private async Task<string?> UnmetAsync(StepContext context, CancellationToken token)
    {
        if (context.Node.Only is not { } only || only == StepNode.OnlyAlways
            || context.Descriptor.Conditions.FirstOrDefault(c => c.Id == only) is not { } condition
            || !_probes.TryGetValue(condition.Fact, out var probe))
            return null;
        try
        {
            var reading = await probe.ReadAsync(context, token).WaitAsync(token).ConfigureAwait(false);
            return reading.Value == condition.Expected ? null : reading.Text;
        }
#pragma warning disable CA1031 // fail-soft: a probe that can't answer lets the step run (D-081)
        catch (Exception)
#pragma warning restore CA1031
        {
            return null;
        }
    }

    /// <summary>
    /// The descriptor's lock names with "{param}" replaced by that param's value ("audio"). A Bluetooth or Android
    /// reference becomes the device's address, so two library keys for one device share its lock ("bluetooth:B8:20:…").
    /// </summary>
    internal static IEnumerable<string> ResourcesOf(ProviderDescriptor descriptor, StepNode node, Library library) =>
        descriptor.Resources.Select(resource => node.With.Aggregate(resource, (name, param) =>
            param.Value is ScalarParam scalar
                ? name.Replace("{" + param.Key + "}", Identity(descriptor.FindParam(param.Key), scalar.Text, library), StringComparison.Ordinal)
                : name))
            // Service names are case-insensitive: "Spooler" and "spooler" are one service, so one lock.
            .Select(name => name.StartsWith("service:", StringComparison.Ordinal) ? name.ToUpperInvariant() : name);

    private static string Identity(ParamSpec? spec, string text, Library library) => spec switch
    {
        { Kind: ParamKind.LibraryRef, Library: LibraryKind.Bluetooth }
            when library.ResolveBluetooth(text) is { } device => device.Address.ToUpperInvariant(),
        { Kind: ParamKind.LibraryRef, Library: LibraryKind.Android }
            when library.Android.FirstOrDefault(d => d.Key == text) is { } tv => tv.Serial.ToUpperInvariant(),
        _ => text,
    };

    // A provider abandoned on timeout may still fault later; observe it so it never surfaces as unobserved.
    private static void Observe(Task task) =>
        _ = task.ContinueWith(t => _ = t.Exception, CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
}
