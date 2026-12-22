using CtrlAltDaze.Core.Catalog;
using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Core.Runs;
using CtrlAltDaze.Core.Yaml;
using CtrlAltDaze.Runtime.Control;
using CtrlAltDaze.Runtime.Popup;
using CtrlAltDaze.Runtime.Providers;
using static CtrlAltDaze.Runtime.Tests.FlowRunnerTests;

namespace CtrlAltDaze.Runtime.Tests;

/// <summary><c>flow.run</c>: nested runs (DESIGN §2.2, §3), start mode and the loop guards (§4).</summary>
public sealed class FlowCallTests : IDisposable
{
    private readonly ManualTime _time = new();
    private readonly FakeProvider _provider = new();
    private readonly Dictionary<string, Flow> _flows = [];
    private readonly List<RunEvent> _events = [];
    private readonly Lock _lock = new();
    private readonly FakeStarter _starter;
    private readonly FlowRunner _runner;

    public FlowCallTests()
    {
        _starter = new FakeStarter(this);
        // "notify" holds a lock here, so a nested step and a top-level one can be seen sharing it.
        var catalog = ProviderCatalog.All.Select(d => d.Id == "notify" ? d with { Resources = ["message"] } : d).ToList();
        _runner = new FlowRunner([_provider, new FlowProvider(_starter)], _time, catalog: catalog, events: e =>
        {
            lock (_lock)
                _events.Add(e);
        })
        { Flows = _starter };
    }

    public void Dispose() => _time.Dispose();

    /// <summary>Flows from YAML (not validated: the guards must hold for shapes validation would refuse, D-021).</summary>
    private void Define(string yaml)
    {
        var load = ConfigYaml.Load("flows:\n" + yaml);
        Assert.Empty(load.Problems);
        foreach (var flow in load.Config!.Flows)
            _flows[flow.Id] = flow;
    }

    private static string Notify(string id, string extra = "") =>
        $"{{ id: {id}, step: notify, with: {{ text: x }}{(extra.Length > 0 ? ", " + extra : "")} }}";

    private static string Call(string id, string flow, string extra = "", string with = "") =>
        $"{{ id: {id}, step: flow.run, with: {{ flow: {flow}{with} }}{(extra.Length > 0 ? ", " + extra : "")} }}";

    private static string FlowYaml(string id, string name, params string[] nodes) =>
        $"  {id}:\n    name: {name}\n    nodes:\n" + string.Concat(nodes.Select(n => $"      - {n}\n"));

    private Task<RunResult> Run(string flowId, CancellationToken? token = null) =>
        Bound(_runner.RunAsync(_flows[flowId], Library.Empty, token ?? TestContext.Current.CancellationToken));

    private static NodeResult NodeOf(RunResult result, string id) => result.Nodes.Single(n => n.NodeId == id);

    /// <summary>Caller "top": call → after (success) and fix (failure).</summary>
    private void DefineCaller(params string[] called)
    {
        Define(FlowYaml("top", "Headphones",
            Call("call", "mk", "onFailure: skip"),
            Notify("after", "after: [call]"),
            Notify("fix", "after: [{ id: call, when: failure }]"))
            + FlowYaml("mk", "Make it the default", called));
    }

    [Fact]
    public async Task SucceededCalledFlowSucceedsTheStepAndKeepsItsResults()
    {
        DefineCaller(Notify("set"));

        var result = await Run("top");

        Assert.Equal(FlowOutcome.Succeeded, result.Outcome);
        var call = NodeOf(result, "call");
        Assert.Equal(NodeOutcome.Succeeded, call.Outcome);
        Assert.Equal(("mk", "Make it the default", FlowOutcome.Succeeded), (call.Called!.FlowId, call.Called.FlowName, call.Called.Outcome));
        Assert.Equal(NodeOutcome.Succeeded, Assert.Single(call.Called.Nodes).Outcome);
        Assert.Equal(NodeOutcome.Succeeded, NodeOf(result, "after").Outcome);
        Assert.Equal(NodeOutcome.NotNeeded, NodeOf(result, "fix").Outcome);
    }

    [Fact]
    public async Task AFailureTheCalledFlowsFallbackFixedIsASuccess()
    {
        _provider.On("set", (_, _) => FakeProvider.Fail("no"));
        DefineCaller(Notify("set", "onFailure: skip"), Notify("connect", "after: [{ id: set, when: failure }]"));

        var result = await Run("top");

        Assert.Equal(FlowOutcome.Succeeded, NodeOf(result, "call").Called!.Outcome);
        Assert.Equal(FlowOutcome.Succeeded, result.Outcome);
        Assert.Equal(NodeOutcome.Succeeded, NodeOf(result, "after").Outcome);
    }

    [Fact]
    public async Task APartialCalledFlowSucceedsTheStepButMakesTheCallerPartial()
    {
        _provider.On("set", (_, _) => FakeProvider.Fail("no"));
        DefineCaller(Notify("set", "onFailure: skip"), Notify("more")); // "may fail" would be fine (D-163)

        var result = await Run("top");

        var call = NodeOf(result, "call");
        Assert.Equal(NodeOutcome.Succeeded, call.Outcome);
        Assert.True(call.IsPartialCall);
        Assert.Equal(NodeOutcome.Succeeded, NodeOf(result, "after").Outcome); // success edges fire
        Assert.Equal(NodeOutcome.NotNeeded, NodeOf(result, "fix").Outcome); // no failure edge
        Assert.Equal(FlowOutcome.PartiallySucceeded, result.Outcome);
    }

    [Fact]
    public async Task AFailedCalledFlowFailsTheStepInItsOwnWords()
    {
        _provider.On("connect", (_, _) => FakeProvider.Fail("Bluetooth didn't connect in 20 s."));
        DefineCaller(Notify("connect"), Notify("again", "after: [connect]"));

        var result = await Run("top");

        var call = NodeOf(result, "call");
        Assert.Equal(NodeOutcome.Failed, call.Outcome);
        Assert.Equal("Make it the default didn't finish: Bluetooth didn't connect in 20 s.", call.Error);
        Assert.Equal(FlowOutcome.Failed, call.Called!.Outcome);
        Assert.Equal(NodeOutcome.Succeeded, NodeOf(result, "fix").Outcome); // failure edge
        Assert.Equal(NodeOutcome.Skipped, NodeOf(result, "after").Outcome);
        Assert.Equal(FlowOutcome.Succeeded, result.Outcome); // its fallback fixed it (D-065)
    }

    [Fact]
    public async Task AFailedCallWithoutAFallbackStopsTheCaller()
    {
        _provider.On("set", (_, _) => FakeProvider.Fail("no"));
        Define(FlowYaml("top", "Top", Call("call", "mk"), Notify("after", "after: [call]"))
            + FlowYaml("mk", "Mk", Notify("set")));

        var result = await Run("top");

        Assert.Equal(FlowOutcome.Failed, result.Outcome);
        Assert.Equal(NodeOutcome.Cancelled, NodeOf(result, "after").Outcome);
    }

    [Fact]
    public async Task TimeoutFailsTheStepAndCancelsTheNestedRun()
    {
        _provider.On("hang", (_, token) => FakeProvider.Hang(token));
        Define(FlowYaml("top", "Top", Call("call", "mk", "timeout: 1m")) + FlowYaml("mk", "Make it the default", Notify("hang", "timeout: 1h")));

        var run = Run("top");
        await _provider.Started("hang");
        _time.Advance(TimeSpan.FromMinutes(1));
        var result = await run;

        var call = NodeOf(result, "call");
        Assert.Equal(NodeOutcome.Failed, call.Outcome);
        Assert.Equal("Make it the default didn't finish in 1m.", call.Error);
        Assert.Equal(FlowOutcome.Cancelled, call.Called!.Outcome);
        Assert.Equal(NodeOutcome.Cancelled, Assert.Single(call.Called.Nodes).Outcome);
    }

    [Fact]
    public async Task CancellingTheCallerCancelsTheNestedRun()
    {
        _provider.On("hang", (_, token) => FakeProvider.Hang(token));
        DefineCaller(Notify("hang"));
        using var cancel = new CancellationTokenSource();

        var run = Run("top", cancel.Token);
        await _provider.Started("hang");
        await cancel.CancelAsync();
        var result = await run;

        Assert.Equal(FlowOutcome.Cancelled, result.Outcome);
        Assert.Equal(NodeOutcome.Cancelled, NodeOf(result, "call").Outcome);
        Assert.Equal(FlowOutcome.Cancelled, NodeOf(result, "call").Called!.Outcome);
    }

    [Theory]
    [InlineData("gone", "gone isn't there anymore. Pick another flow.")]
    [InlineData("off", "Off is turned off, so it didn't run. Turn it on in Flows.")]
    [InlineData("broken", "broken didn't start. It needs fixing.")]
    public async Task ANotRunnableFlowFailsTheStep(string flowId, string error)
    {
        Define(FlowYaml("top", "Top", Call("call", flowId, "onFailure: skip"), Notify("fix", "after: [{ id: call, when: failure }]"))
            + FlowYaml("off", "Off", Notify("s")) + "    enabled: false\n");
        _starter.NeverValid.Add("broken");

        var result = await Run("top");

        Assert.Equal((NodeOutcome.Failed, error), (NodeOf(result, "call").Outcome, NodeOf(result, "call").Error));
        Assert.Equal(NodeOutcome.Succeeded, NodeOf(result, "fix").Outcome);
    }

    [Fact]
    public async Task RetriesRunTheWholeFlowAgain()
    {
        var tries = 0;
        _provider.On("set", (_, _) => Interlocked.Increment(ref tries) == 1 ? FakeProvider.Fail("no") : Task.CompletedTask);
        Define(FlowYaml("top", "Top", Call("call", "mk", "retry: { count: 1, delay: 0s }")) + FlowYaml("mk", "Mk", Notify("first"), Notify("set", "after: [first]")));

        var result = await Run("top");

        Assert.Equal(FlowOutcome.Succeeded, result.Outcome);
        Assert.Equal(2, NodeOf(result, "call").Attempts);
        Assert.Equal(2, _provider.Attempts.Count(a => a.Step == "first"));
    }

    [Fact]
    public async Task NestedEventsCarryTheParentRun()
    {
        DefineCaller(Notify("set"));

        var result = await Run("top");

        List<RunEvent> events;
        lock (_lock)
            events = [.. _events];
        var nested = events.Where(e => e.FlowId == "mk").ToList();
        Assert.Equal(4, nested.Count); // started, node started, node finished, finished
        Assert.All(nested, e => Assert.Equal((result.RunId, "call"), (e.ParentRunId!.Value, e.ParentNodeId!)));
        Assert.All(events.Where(e => e.FlowId == "top"), e => Assert.Null(e.ParentRunId));
        Assert.Equal(NodeOf(result, "call").Called!.RunId, nested[0].RunId);
    }

    [Fact]
    public async Task ACallOfAFlowAlreadyOnTheChainFailsAtOnce()
    {
        // Validation refuses this, but an old valid version beside a new one can make it (D-021).
        Define(FlowYaml("a", "A", Call("call", "b")) + FlowYaml("b", "B", Call("back", "a")));

        var result = await Run("a");

        var inner = NodeOf(result, "call").Called!.Nodes.Single();
        Assert.Equal("Didn't run A: it's already running further up, so that would loop.", inner.Error);
        Assert.Equal(FlowOutcome.Failed, result.Outcome);
    }

    [Fact]
    public async Task ChainsDeeperThanEightStop()
    {
        var yaml = string.Concat(Enumerable.Range(1, 9).Select(i => FlowYaml($"f{i}", $"F{i}", i < 9 ? Call("call", $"f{i + 1}") : Notify("s"))));
        Define(yaml);

        var result = await Run("f1");

        var node = NodeOf(result, "call");
        for (var depth = 2; depth <= 8; depth++)
            node = node.Called!.Nodes.Single();
        Assert.Equal("Flows ran inside each other more than 8 deep, so this one stopped.", node.Error);
        Assert.Null(node.Called);
        Assert.DoesNotContain(_provider.Attempts, a => a.Step == "s");
    }

    [Fact]
    public async Task TwoCallsOfOneFlowRunAtOnce()
    {
        var both = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = 0;
        _provider.On("w", async (_, token) =>
        {
            if (Interlocked.Increment(ref started) == 2)
                both.TrySetResult();
            await both.Task.WaitAsync(token);
        });
        // "w" is a wait-free step type without a lock, so the two nested runs don't queue on "message".
        Define(FlowYaml("top", "Top", Call("one", "mk"), Call("two", "mk")) + FlowYaml("mk", "Mk", "{ id: w, step: flag.set, with: { name: x } }"));
        var flagProvider = new RenamedProvider(_provider, "flag.set");
        var runner = new FlowRunner([_provider, flagProvider], _time) { Flows = _starter };

        var result = await Bound(runner.RunAsync(_flows["top"], Library.Empty, TestContext.Current.CancellationToken));

        Assert.Equal(FlowOutcome.Succeeded, result.Outcome);
        Assert.Equal(2, started);
    }

    [Fact]
    public async Task ANestedStepsLockBlocksATopLevelStep()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var innerRunning = 0;
        var overlapped = false;
        _provider.On("inner", async (_, token) =>
        {
            Volatile.Write(ref innerRunning, 1);
            await release.Task.WaitAsync(token);
            Volatile.Write(ref innerRunning, 0);
        });
        _provider.On("outer", (_, _) =>
        {
            overlapped |= Volatile.Read(ref innerRunning) == 1;
            return Task.CompletedTask;
        });
        // Both start together; whichever takes "message" first, the other waits for it.
        Define(FlowYaml("top", "Top", Call("call", "mk"), Notify("outer")) + FlowYaml("mk", "Mk", Notify("inner")));

        var run = Run("top");
        await _provider.Started("inner");
        await Task.Delay(100, TestContext.Current.CancellationToken);
        release.SetResult();
        var result = await run;

        Assert.Equal(FlowOutcome.Succeeded, result.Outcome);
        Assert.Contains(_provider.Attempts, a => a.Step == "outer");
        Assert.False(overlapped);
    }

    [Fact]
    public async Task StartModeStartsTheFlowAndCarriesOn()
    {
        Define(FlowYaml("top", "Headphones", Call("call", "mk", with: ", wait: false"), Notify("after", "after: [call]")) + FlowYaml("mk", "Mk", Notify("s")));

        var result = await Run("top");

        Assert.Equal(FlowOutcome.Succeeded, result.Outcome);
        Assert.Null(NodeOf(result, "call").Called);
        Assert.Equal([("mk", "Flow · Headphones", "top")], _starter.Started.Select(s => (s.FlowId, s.Trigger, string.Join(">", s.Chain))));
        Assert.DoesNotContain(_provider.Attempts, a => a.Step == "s"); // not nested: the launcher runs it
    }

    [Fact]
    public async Task StartModeIgnoredIsASuccessAndRefusedIsAFailure()
    {
        Define(FlowYaml("top", "Top", Call("ok", "busy", with: ", wait: false"), Call("no", "gone", "onFailure: ignore", ", wait: false"))
            + FlowYaml("busy", "Busy", Notify("s")));
        _starter.Busy.Add("busy");

        var result = await Run("top");

        Assert.Equal(NodeOutcome.Succeeded, NodeOf(result, "ok").Outcome);
        Assert.Equal((NodeOutcome.FailedIgnored, "gone isn't there anymore. Pick another flow."), (NodeOf(result, "no").Outcome, NodeOf(result, "no").Error));
    }

    [Fact]
    public void StartModePassesTheChainOnSoAStartLoopIsCaught()
    {
        var calls = new FlowCalls(() => ConfigSnapshot.Empty);
        Assert.Equal("Didn't run A: it's already running further up, so that would loop.", FlowCalls.Guard(["a", "b"], "a", "A"));
        Assert.Null(FlowCalls.Guard(["a", "b"], "c", "C"));
        Assert.False(calls.Start("a", "x", ["b"], new Dictionary<string, string>(), "Caller").Started); // not in the (empty) config
    }

    [Fact]
    public void AFlowTurnedOffInTheFileNeverRunsItsOlderVersion()
    {
        var old = new Flow("mk", "Mk", []);
        var state = new FlowState("mk", old, [new(Core.Validation.Severity.Error, "flows.mk.nodes", "bad", "mk")])
        {
            Written = old with { Enabled = false },
        };
        var calls = new FlowCalls(() => ConfigSnapshot.Empty with { Flows = [state] });

        var called = calls.Resolve("mk");

        Assert.Null(called.Flow);
        Assert.Equal("Mk is turned off, so it didn't run. Turn it on in Flows.", called.Refusal);
    }

    [Fact]
    public async Task DryRunDoesNotDescend()
    {
        Define(FlowYaml("top", "Top", Call("call", "mk")) + FlowYaml("mk", "Mk", Notify("s")));

        var result = await Bound(EngineController.CreateDryRunner(_time).RunAsync(_flows["top"], Library.Empty, TestContext.Current.CancellationToken));

        Assert.Equal(NodeOutcome.Succeeded, NodeOf(result, "call").Outcome);
        Assert.Null(NodeOf(result, "call").Called);
    }

    private PopupView? Popup()
    {
        var model = new RunPopupModel();
        List<RunEvent> events;
        lock (_lock)
            events = [.. _events];
        foreach (var e in events)
            model.Apply(e, null, new PopupSettings());
        return model.Current;
    }

    [Fact]
    public async Task ThePopUpShowsTheNestedCurrentStepAndOnlyTheTopRun()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _provider.On("connect", (_, token) => release.Task.WaitAsync(token));
        DefineCaller(Notify("set"), "{ id: connect, name: Connecting Sony, step: notify, with: { text: x }, after: [set] }");

        var run = Run("top");
        await _provider.Started("connect");
        var view = Popup()!;
        release.SetResult();
        await run;

        Assert.Equal(("Headphones", "Make it the default · Connecting Sony…", "0 of 3"), (view.Title, view.Detail, view.Status));
        Assert.InRange(view.Progress, 0.15, 0.18); // half of the call step's share (1 of 3 steps)
        Assert.Equal(("Headphones", "Done"), (Popup()!.Title, Popup()!.Status));
    }

    [Fact]
    public async Task APartialCallSaysTheCalledFlowFirst()
    {
        _provider.On("connect", (_, _) => FakeProvider.Fail("no"));
        DefineCaller("{ id: connect, name: Connect, step: notify, with: { text: x }, onFailure: skip }", Notify("more"));

        await Run("top");

        var view = Popup()!;
        Assert.Equal(("Done, with a problem", "Make it the default: Connect didn't work, so it went on without it."), (view.Headline, view.Detail));
    }

    /// <summary>Flows from the test's YAML; "Busy" flows ignore a start; "NeverValid" ones have no runnable version.</summary>
    private sealed class FakeStarter(FlowCallTests test) : IFlowStarter
    {
        public HashSet<string> Busy { get; } = [];

        public Library Library { get; set; } = Library.Empty;

        public HashSet<string> NeverValid { get; } = [];

        public List<(string FlowId, string Trigger, IReadOnlyList<string> Chain)> Started { get; } = [];

        public CalledFlow Resolve(string flowId)
        {
            if (NeverValid.Contains(flowId))
                return new(null, Library.Empty, flowId, $"{flowId} didn't start. It needs fixing.");
            if (!test._flows.TryGetValue(flowId, out var flow))
                return new(null, Library.Empty, flowId, $"{flowId} isn't there anymore. Pick another flow.");
            return flow.Enabled ? new(flow, Library, flow.Name, null)
                : new(null, Library.Empty, flow.Name, $"{flow.Name} is turned off, so it didn't run. Turn it on in Flows.");
        }

        public bool IsRunning(string flowId) => Busy.Contains(flowId);

        public StartAnswer Start(string flowId, string trigger, IReadOnlyList<string> chain, IReadOnlyDictionary<string, string> inputs, string callerName)
        {
            var called = Resolve(flowId);
            if (called.Flow is null)
                return new(false, called.Refusal);
            lock (Started)
                Started.Add((flowId, trigger, chain));
            return Busy.Contains(flowId) ? new(true, $"{called.Name} was already running, so it wasn't started again.") : new(true);
        }
    }

    /// <summary>The fake's scripts under another step type (one without a lock).</summary>
    private sealed class RenamedProvider(FakeProvider inner, string id) : IStepProvider
    {
        public string Id => id;

        public Task ExecuteAsync(StepContext context, CancellationToken cancellationToken) => inner.ExecuteAsync(context, cancellationToken);
    }

    // ---- Repeat (T27.6, D-151) ----

    private int Rounds => _provider.Attempts.Count(a => a.Step == "set");

    [Fact]
    public async Task RepeatUntilItWorksStopsAtTheFirstRoundThatWorks()
    {
        var tries = 0;
        _provider.On("set", (_, _) => Interlocked.Increment(ref tries) < 3 ? FakeProvider.Fail("not yet") : Task.CompletedTask);
        Define(FlowYaml("top", "Top", Call("call", "mk", with: ", repeat: 5")) + FlowYaml("mk", "Make it", Notify("set")));

        var result = await Run("top");

        var call = NodeOf(result, "call");
        Assert.Equal((NodeOutcome.Succeeded, "Worked on round 3 of 5", 3), (call.Outcome, call.Summary, Rounds));
        Assert.Equal(FlowOutcome.Succeeded, call.Called!.Outcome); // the last round's run
        Assert.Equal(FlowOutcome.Succeeded, result.Outcome);
    }

    [Fact]
    public async Task RepeatUntilItWorksFailsWhenNoRoundWorked()
    {
        _provider.On("set", (_, _) => FakeProvider.Fail("no"));
        DefineCaller(Notify("set"));
        _flows["top"] = _flows["top"] with
        {
            Nodes = [.. _flows["top"].Nodes.Select(n => n is StepNode { Id: "call" } s ? s with { With = new(s.With.Append(KeyValuePair.Create("repeat", (ParamValue)new ScalarParam("3")))) } : n)],
        };

        var result = await Run("top");

        var call = NodeOf(result, "call");
        Assert.Equal((NodeOutcome.Failed, "Didn't work in 3 rounds", 3), (call.Outcome, call.Summary, Rounds));
        Assert.Equal("Make it the default didn't finish: no", call.Error);
        Assert.Equal(NodeOutcome.Succeeded, NodeOf(result, "fix").Outcome);
    }

    [Fact]
    public async Task RepeatUntilItFailsStopsAtTheFirstFailure()
    {
        var tries = 0;
        _provider.On("set", (_, _) => Interlocked.Increment(ref tries) == 2 ? FakeProvider.Fail("gone") : Task.CompletedTask);
        Define(FlowYaml("top", "Top", Call("call", "mk", "onFailure: skip", ", repeat: 4, until: fails")) + FlowYaml("mk", "Make it", Notify("set")));

        var result = await Run("top");

        var call = NodeOf(result, "call");
        Assert.Equal((NodeOutcome.Failed, "Stopped at round 2 of 4: it didn't work", 2), (call.Outcome, call.Summary, Rounds));
    }

    [Fact]
    public async Task RepeatUntilItFailsRunsEveryRoundWhenAllWork()
    {
        Define(FlowYaml("top", "Top", Call("call", "mk", with: ", repeat: 3, until: fails")) + FlowYaml("mk", "Make it", Notify("set")));

        var result = await Run("top");

        Assert.Equal((NodeOutcome.Succeeded, "Ran 3 times", 3), (NodeOf(result, "call").Outcome, NodeOf(result, "call").Summary, Rounds));
    }

    [Fact]
    public async Task CancelBetweenRoundsStartsNoFurtherRound()
    {
        _provider.On("set", (_, _) => FakeProvider.Fail("no"));
        Define(FlowYaml("top", "Top", Call("call", "mk", with: ", repeat: 5, pause: 1m")) + FlowYaml("mk", "Make it", Notify("set")));
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        var run = Run("top", cancel.Token);
        await _provider.Started("set");
        await cancel.CancelAsync(); // the pause runs on ManualTime, which never advances: the cancel is what ends it

        var result = await run;
        Assert.Equal((NodeOutcome.Cancelled, 1), (NodeOf(result, "call").Outcome, Rounds));
        Assert.Equal("Stopped after round 1 of 5", NodeOf(result, "call").Summary); // during the pause or inside the round

        Assert.Equal(FlowOutcome.Cancelled, result.Outcome);
    }

    [Fact]
    public async Task ARepeatedCallIsOneHistoryRecordWithItsRoundCount()
    {
        var tries = 0;
        _provider.On("set", (_, _) => Interlocked.Increment(ref tries) < 2 ? FakeProvider.Fail("not yet") : Task.CompletedTask);
        Define(FlowYaml("top", "Top", Call("call", "mk", with: ", repeat: 3")) + FlowYaml("mk", "Make it", Notify("set")));
        var history = new RunHistory(null);
        var launcher = new FlowLauncher(_runner, history);

        await Bound(launcher.TriggerAsync(_flows["top"], Library.Empty, "Tray"));

        var record = Assert.Single(history.Recent);
        Assert.Equal("Worked on round 2 of 3", record.Nodes.Single(n => n.NodeId == "call").Summary);
    }

    [Fact]
    public async Task AnUnusableRepeatFailsTheStepBeforeAnyRound()
    {
        Define(FlowYaml("top", "Top", Call("call", "mk", with: ", repeat: 80")) + FlowYaml("mk", "Make it", Notify("set")));

        var result = await Run("top");

        Assert.Equal((NodeOutcome.Failed, "Repeat must be 1 to 50 times.", 0), (NodeOf(result, "call").Outcome, NodeOf(result, "call").Error, Rounds));
    }

    // ---- For each (T31.4, D-180) ----

    private const string OneYaml = "  one:\n    name: One\n    inputs:\n      item: { kind: text, name: Item, default: none }\n"
        + "    outputs:\n      said: \"did {$item}\"\n    nodes:\n      - { id: do, step: notify, with: { text: \"{$item}\" } }\n";

    private readonly List<string> _did = [];

    /// <summary>Caller "top" runs "one" for each of <paramref name="items"/> (YAML list); <paramref name="fails"/> says which don't work, by item and how often it was tried.</summary>
    private void DefineEach(string items, Func<string, int, bool>? fails = null, string with = "", string extra = "onFailure: skip")
    {
        _provider.On("do", (c, _) =>
        {
            var text = ((ScalarParam)c.Node.With["text"]).Text;
            int tried;
            lock (_did)
            {
                _did.Add(text);
                tried = _did.Count(d => d == text);
            }
            return fails?.Invoke(text, tried) == true ? FakeProvider.Fail("no " + text) : Task.CompletedTask;
        });
        Define(FlowYaml("top", "Top",
            Call("call", "one", extra, $", forEach: {items}, inputs: {{ item: \"{{@item}}\" }}{with}"),
            "{ id: report, step: notify, with: { text: \"{call.itemsWorked}/{call.itemsFailed}/{call.said}\" }, after: [{ id: call, when: always }] }") + OneYaml);
        _provider.On("report", (c, _) =>
        {
            _report = ((ScalarParam)c.Node.With["text"]).Text;
            return Task.CompletedTask;
        });
    }

    private string? _report; // a message is one line, so the lines of a list are joined by spaces there

    [Fact]
    public async Task ForEachRunsTheFlowOncePerItemInOrderAndGivesLists()
    {
        DefineEach("[a, ' b ', '', \"{{ask.answer}\"]");

        var result = await Run("top");

        Assert.Equal(["a", "b", "{ask.answer}"], _did); // what looks like a value in an item is only text
        var call = NodeOf(result, "call");
        Assert.Equal((NodeOutcome.Succeeded, "Ran for 3 items"), (call.Outcome, call.Summary));
        Assert.Equal("a b {ask.answer}//did a did b did {ask.answer}", _report);
    }

    [Fact]
    public async Task ForEachDoesEveryItemThenFailsNamingTheOnesThatDidnt()
    {
        DefineEach("[a, b, c]", (item, _) => item != "b");

        var result = await Run("top");

        Assert.Equal(["a", "b", "c"], _did);
        var call = NodeOf(result, "call");
        Assert.Equal((NodeOutcome.Failed, "1 of 3 worked"), (call.Outcome, call.Summary));
        Assert.Equal("2 of 3 didn't work. a: One didn't finish: no a c: One didn't finish: no c", call.Error);
        Assert.StartsWith("b/a c/", _report, StringComparison.Ordinal);
        Assert.Equal(FlowOutcome.Failed, call.Called!.Outcome); // opens a run that explains the error
    }

    [Theory]
    [InlineData("fails", "a,b", NodeOutcome.Failed, "Stopped at b: One didn't finish: no b")]
    [InlineData("works", "a", NodeOutcome.Succeeded, null)]
    public async Task ForEachCanStopBeforeTheEnd(string stopAt, string did, NodeOutcome outcome, string? error)
    {
        DefineEach("[a, b, c]", (item, _) => item == "b", $", stopAt: {stopAt}");

        var call = NodeOf(await Run("top"), "call");

        Assert.Equal(did, string.Join(',', _did));
        Assert.Equal((outcome, error), (call.Outcome, call.Error));
    }

    [Fact]
    public async Task TheFirstThatWorksIsEnoughAndNoneIsAFailure()
    {
        DefineEach("[a, b, c]", (item, _) => item == "a", ", stopAt: works");
        Assert.Equal((NodeOutcome.Succeeded, "Worked with b"), (NodeOf(await Run("top"), "call").Outcome, NodeOf(await Run("top"), "call").Summary));

        DefineEach("[a, b]", (_, _) => true, ", stopAt: works");
        Assert.StartsWith("None of the 2 worked. a: ", NodeOf(await Run("top"), "call").Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TryAgainOnlyDoesTheItemsThatDidntWork()
    {
        DefineEach("[a, b, c]", (item, tried) => item == "b" && tried == 1, extra: "retry: { count: 2, delay: 0s }");

        var result = await Run("top");

        Assert.Equal(["a", "b", "c", "b"], _did);
        Assert.Equal((NodeOutcome.Succeeded, "Ran for 3 items"), (NodeOf(result, "call").Outcome, NodeOf(result, "call").Summary));
        Assert.Equal("a b c//did a did b did c", _report); // in the list's order, each once
    }

    [Theory]
    [InlineData("", 0, "Nothing in the list")]
    [InlineData("x\r\n\r\n  y \nz", 3, "Ran for 3 items")]
    public async Task AValueGivesOneItemPerLine(string value, int count, string summary)
    {
        DefineEach("[\"{$list}\"]");
        _flows["top"] = _flows["top"] with { Inputs = new([KeyValuePair.Create("list", new FlowInput(null, "List", value))]) };

        var call = NodeOf(await Run("top"), "call");

        Assert.Equal((NodeOutcome.Succeeded, summary, count), (call.Outcome, call.Summary, _did.Count));
    }

    [Fact]
    public async Task ALongerListThanFiftyRunsNothing()
    {
        DefineEach("[\"{$list}\"]", extra: "onFailure: skip, retry: { count: 2, delay: 0s }");
        _flows["top"] = _flows["top"] with { Inputs = new([KeyValuePair.Create("list", new FlowInput(null, "List", string.Join('\n', Enumerable.Range(1, 51))))]) };

        var call = NodeOf(await Run("top"), "call");

        Assert.Equal((NodeOutcome.Failed, "For each takes at most 50 items; this list has 51."), (call.Outcome, call.Error));
        Assert.Empty(_did);
    }

    [Fact]
    public async Task APrivateListIsNeverNamed()
    {
        DefineEach("[\"{$list}\"]", (item, _) => item == "s3cret");
        _flows["top"] = _flows["top"] with { Inputs = new([KeyValuePair.Create("list", new FlowInput(null, "List", ""))]) };

        var result = await Bound(_runner.RunAsync(_flows["top"], Library.Empty, [], TestContext.Current.CancellationToken,
            inputs: new Dictionary<string, string> { ["list"] = "fine1\ns3cret" })); // text from outside may be a secret

        var call = NodeOf(result, "call");
        Assert.StartsWith("1 of 2 didn't work. item 2: ", call.Error, StringComparison.Ordinal);
        Assert.Equal(["fine1", "s3cret"], _did);
        Assert.All(result.Nodes.Concat(call.Called!.Nodes), n => Assert.DoesNotContain("s3cret", $"{n.Error}{n.Summary}{string.Join(' ', (n.Used ?? []).Concat(n.Values ?? []).Select(u => u.Text))}", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhatDidntWorkCanBeTheListOfTheNextForEach()
    {
        DefineEach("[a b, c, d e]", (item, tried) => item != "c" && tried == 1, extra: "onFailure: ignore");
        _flows["top"] = _flows["top"] with
        {
            Nodes = [.. _flows["top"].Nodes, _flows["top"].Nodes.OfType<StepNode>().First() with
            {
                Id = "again", After = [new Edge("call", EdgeWhen.Success)],
                With = new([KeyValuePair.Create("flow", (ParamValue)"one"), KeyValuePair.Create("forEach", (ParamValue)new ListParam([(ParamValue)"{call.itemsFailed}"])),
                    KeyValuePair.Create("inputs", (ParamValue)new MapParam(new([KeyValuePair.Create("item", (ParamValue)"{@item}")])))]),
            }],
        };

        var again = NodeOf(await Run("top"), "again");

        Assert.Equal((NodeOutcome.Succeeded, "Ran for 2 items"), (again.Outcome, again.Summary));
        Assert.Equal(["a b", "c", "d e", "a b", "d e"], _did);
    }

    [Fact]
    public async Task CancelBetweenItemsStartsNoFurtherItem()
    {
        DefineEach("[a, b, c]", with: ", pause: 1m");
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        var run = Run("top", cancel.Token);
        await _provider.Started("do");
        await cancel.CancelAsync();

        var result = await run;
        Assert.Equal((NodeOutcome.Cancelled, 1), (NodeOf(result, "call").Outcome, _did.Count));
        Assert.Equal(FlowOutcome.Cancelled, result.Outcome);
    }

    /// <summary>The use case T31.4 was built for: every program in the list gets closed, and the message names the ones that didn't.</summary>
    [Fact]
    public async Task CloseEveryProgramInAList()
    {
        Define("""
              close-programs:
                nodes:
                  - { id: each, step: flow.run, with: { flow: close-one, forEach: [Spotify, Discord, Steam], inputs: { program: "{@item}" } }, onFailure: skip }
                  - { id: failed, step: notify, with: { text: "Still open: {each.itemsFailed}" }, after: [{ id: each, when: failure }] }
              close-one:
                inputs:
                  program: { kind: text, name: Program, default: "" }
                nodes:
                  - { id: close, step: process.close, with: { program: "{$program}" } }
            """);
        List<string> closed = [];
        string? said = null;
        static string Text(StepContext c, string name) => ((ScalarParam)c.Node.With[name]).Text;
        _provider.On("close", (c, _) =>
            {
                closed.Add(Text(c, "program"));
                return Text(c, "program") == "Discord" ? FakeProvider.Fail("still open") : Task.CompletedTask;
            })
            .On("failed", (c, _) =>
            {
                said = Text(c, "text");
                return Task.CompletedTask;
            });
        var runner = new FlowRunner([_provider, new RenamedProvider(_provider, "process.close"), new FlowProvider(_starter)], _time)
            { Flows = _starter };

        var result = await Bound(runner.RunAsync(_flows["close-programs"], Library.Empty, TestContext.Current.CancellationToken));

        Assert.Equal(["Spotify", "Discord", "Steam"], closed);
        Assert.Equal("Still open: Discord", said);
        Assert.Equal(FlowOutcome.Succeeded, result.Outcome);
    }

    [Fact]
    public async Task ADeviceItemIsFoundByNameOrKeyAndOneThatIsntThereFailsAlone()
    {
        _starter.Library = ConfigYaml.Load("library:\n  bluetooth:\n    buds: { address: \"00:11:22:33:44:55\", name: My buds }\n    sony: { address: \"00:11:22:33:44:66\", name: Sony }\n").Config!.Library;
        Define(FlowYaml("top", "Top", Call("call", "con", "onFailure: skip", ", forEach: [my buds, gone, sony], inputs: { dev: \"{@item}\" }"))
            + "  con:\n    inputs:\n      dev: { kind: bluetooth, name: Device, default: buds }\n    nodes:\n      - { id: bt, step: bluetooth.connect, with: { device: $dev } }\n");
        List<string> devices = [];
        _provider.On("bt", (c, _) =>
        {
            devices.Add(((ScalarParam)c.Node.With["device"]).Text);
            return Task.CompletedTask;
        });
        var runner = new FlowRunner([new RenamedProvider(_provider, "bluetooth.connect"), new FlowProvider(_starter)], _time) { Flows = _starter };

        var call = NodeOf(await Bound(runner.RunAsync(_flows["top"], _starter.Library, TestContext.Current.CancellationToken)), "call");

        Assert.Equal(["buds", "sony"], devices);
        Assert.Equal("2 of 3 worked", call.Summary);
        Assert.StartsWith("1 of 3 didn't work. gone: ", call.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADryRunOfAForEachDoesNothingAndDoesntFail()
    {
        DefineEach("[a, b]");
        var result = await Bound(EngineController.CreateDryRunner(_time).RunAsync(_flows["top"], Library.Empty, TestContext.Current.CancellationToken));
        Assert.Equal(FlowOutcome.Succeeded, result.Outcome);
        Assert.Empty(_did);
    }

    [Fact]
    public async Task AListThatWasCutRunsNothingInsteadOfHalfOfIt()
    {
        DefineEach("[\"{$list}\"]");
        _flows["top"] = _flows["top"] with { Inputs = new([KeyValuePair.Create("list", new FlowInput(null, "List", string.Join('\n', Enumerable.Repeat(new string('x', 60), 20))))]) };

        var call = NodeOf(await Run("top"), "call");

        Assert.Equal((NodeOutcome.Failed, FlowEach.TooLong), (call.Outcome, call.Error));
        Assert.Empty(_did);
    }

    [Fact]
    public async Task OneItemThatWorkedOnlyInPartMakesTheWholePartial()
    {
        _provider.On("maybe", (c, _) => ((ScalarParam)c.Node.With["text"]).Text == "a" ? FakeProvider.Fail("no") : Task.CompletedTask);
        Define(FlowYaml("top", "Top", Call("call", "one", "", ", forEach: [a, b], inputs: { item: \"{@item}\" }"))
            + "  one:\n    inputs:\n      item: { kind: text, name: Item }\n    nodes:\n      - { id: maybe, step: notify, with: { text: \"{$item}\" }, onFailure: skip }\n"
            + "      - { id: more, step: notify, with: { text: x } }\n");

        var result = await Run("top");

        Assert.Equal((NodeOutcome.Succeeded, FlowOutcome.PartiallySucceeded), (NodeOf(result, "call").Outcome, NodeOf(result, "call").Called!.Outcome));
        Assert.Equal(FlowOutcome.PartiallySucceeded, result.Outcome);
    }
}
