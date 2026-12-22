using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Core.Runs;
using CtrlAltDaze.Core.Validation;
using CtrlAltDaze.Core.Yaml;
using CtrlAltDaze.Runtime.Control;
using CtrlAltDaze.Runtime.Providers;
using static CtrlAltDaze.Runtime.Tests.FlowRunnerTests;

namespace CtrlAltDaze.Runtime.Tests;

/// <summary>D-177 and D-179 in a run: steps report back, and any flow starts after a delay. The stage's proof: mute for a chosen time, then restore.</summary>
public sealed class LaterFlowTests : IDisposable
{
    private const string Yaml = """
        library:
          audio:
            speakers: { match: Speakers }
            dock: { match: Dock }
        flows:
          mute:
            name: Mute for a while
            nodes:
              - { id: ask, step: prompt.ask, with: { mode: choose, question: How long?, choices: ["1 hour = 1h", "Not now = cancel"] } }
              - { id: mute, step: audio.mute, after: [ask] }
              - { id: later, step: flow.run, with: { flow: restore, wait: false, after: "{ask.answer}", inputs: { was: "{mute.previous}", out: "$result:mute.device" } }, after: [mute] }
              - { id: note, step: notify, with: { text: "Muted: {mute.muted}, back at {later.at|never}" }, after: [later] }
          restore:
            name: Restore sound
            inputs:
              was: { kind: text, default: "no" }
              out: { kind: audio, name: Output, default: dock }
            nodes:
              - { id: back, step: audio.mute, with: { device: "$out", muted: "{$was}" } }
          inline:
            name: Mute, wait, restore
            nodes:
              - { id: mute, step: audio.mute }
              - { id: wait, step: wait, with: { duration: 5m }, after: [mute] }
              - { id: back, step: audio.mute, with: { muted: "{mute.previous}" }, after: [wait] }
        """;

    private readonly ManualTime _manual = new();
    private readonly Clock _time;
    private readonly List<string> _said = [];
    private readonly List<string> _messages = [];
    private readonly List<(string Flow, IReadOnlyDictionary<string, string> Inputs)> _started = [];
    private readonly Dictionary<string, Flow> _flows;
    private readonly LaterTimers _later;
    private readonly FlowRunner _runner;
    private string _answer = "1h";
    private bool _muted;
    private Library _library = Library.Empty;
    private string _device = "";

    public LaterFlowTests()
    {
        var load = ConfigYaml.Load(Yaml);
        Assert.Empty(load.Problems);
        Assert.DoesNotContain(ConfigValidator.Validate(load.Config!), p => p.Severity == Severity.Error);
        _library = load.Config!.Library;
        _flows = load.Config!.Flows.ToDictionary(f => f.Id);
        _time = new Clock(_manual);
        _later = new LaterTimers(_time, (title, text) => _messages.Add($"{title}: {text}"));
        var starter = new Starter(this);
        _runner = new FlowRunner(
        [
            new PromptRunTests.Recorder("prompt.ask", c => c.SetAnswer(new StepAnswer(_answer, _answer))),
            new PromptRunTests.Recorder("audio.mute", c =>
            {
                _device = c.Node.With.TryGetValue("device", out var to) ? ((ScalarParam)to).Text : "speakers"; // the default output now
                c.SetDevice("device", _device, LibraryKind.Audio);
                c.SetValue(StepReports.Previous, StepReports.YesNo(_muted));
                _muted = !c.Node.With.TryGetValue("muted", out var on) || ((ScalarParam)on).Text == "true";
            }),
            new PromptRunTests.Recorder("wait", _ => { }),
            new PromptRunTests.Recorder("notify", c => _said.Add(((ScalarParam)c.Node.With["text"]).Text)),
            new FlowProvider(starter, _later),
        ], _manual) { Flows = starter };
    }

    public void Dispose() => _manual.Dispose();

    private Task<RunResult> Run(string flow) => Bound(_runner.RunAsync(_flows[flow], _library, TestContext.Current.CancellationToken));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MuteForAChosenTimeThenRestoreWhatWasThere(bool wasMuted)
    {
        _muted = wasMuted;
        Assert.Equal(FlowOutcome.Succeeded, (await Run("mute")).Outcome);

        Assert.True(_muted);
        Assert.Equal(["Muted: yes, back at 23:00"], _said);
        var item = Assert.Single(_later.Items);
        Assert.Equal("Cancel Restore sound at 23:00", _later.CancelText(item));
        Assert.Empty(_started);

        _manual.Advance(TimeSpan.FromMinutes(59));
        Assert.Equal(["Mute for a while: Restore sound starts in a minute. Cancel is in the tray menu."], _messages);
        _manual.Advance(TimeSpan.FromMinutes(1));

        // The value is the one of the run that set the timer, already filled in.
        var (flow, inputs) = Assert.Single(_started);
        Assert.Equal(("restore", wasMuted ? "yes" : "no"), (flow, inputs["was"]));
        // ... and so is the output it muted: another default by then must not get the restore.
        Assert.Equal("speakers", inputs["out"]);
        Assert.Empty(_later.Items);
        await Bound(_runner.RunAsync(_flows["restore"], _library, [], TestContext.Current.CancellationToken, inputs: inputs));
        Assert.Equal((wasMuted, "speakers"), (_muted, _device));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheSameFitsInOneFlow(bool wasMuted)
    {
        _muted = wasMuted;
        Assert.Equal(FlowOutcome.Succeeded, (await Run("inline")).Outcome);
        Assert.Equal(wasMuted, _muted);
    }

    [Fact]
    public async Task ANewTimeReplacesTheOldOneAndCancelClearsIt()
    {
        await Run("mute");
        _manual.Advance(TimeSpan.FromMinutes(30));
        await Run("mute");
        _manual.Advance(TimeSpan.FromMinutes(30));
        Assert.Empty(_started);
        Assert.Single(_later.Items);

        _answer = "cancel";
        var result = await Run("mute");
        Assert.Equal("Cancelled Restore sound at 23:30.", result.Nodes.Single(n => n.NodeId == "later").Summary);
        _manual.Advance(TimeSpan.FromHours(2));
        Assert.Empty(_started);
    }

    [Fact]
    public async Task TheTraysCancelStopsIt()
    {
        await Run("mute");
        Assert.NotNull(_later.CancelShown(Assert.Single(_later.Items).Token));
        _manual.Advance(TimeSpan.FromHours(2));
        Assert.Empty(_started);
        Assert.Empty(_messages);
    }

    [Fact]
    public async Task AnOldTrayMenuDoesNotCancelTheTimerThatReplacedItsOwn()
    {
        await Run("mute");
        var shown = Assert.Single(_later.Items).Token;
        _manual.Advance(TimeSpan.FromMinutes(5));
        await Run("mute");
        Assert.Null(_later.CancelShown(shown));
        Assert.Single(_later.Items);
    }

    [Fact]
    public async Task ATextIsNeverRepeatedWhenItsInputBecameADevice()
    {
        await Run("mute");
        var restore = _flows["restore"];
        _flows["restore"] = restore with { Inputs = new([KeyValuePair.Create("was", restore.Inputs["was"] with { Kind = LibraryKind.Audio })]) };
        _manual.Advance(TimeSpan.FromHours(1));
        Assert.Empty(_started);
        Assert.Equal("Mute for a while: Restore sound didn't start: its inputs changed after this was set.", _messages[^1]);
    }

    [Fact]
    public async Task AStartWithoutAfterClearsTheTimerToo()
    {
        await Run("mute");
        var mute = _flows["mute"];
        _flows["mute"] = mute with { Nodes = [.. mute.Nodes.Select(n => n is StepNode { Id: "later" } s
            ? s with { With = new(s.With.Where(w => w.Key != "after")) } : n)] };
        await Run("mute");
        Assert.Single(_started);
        Assert.Empty(_later.Items);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("")]
    public async Task ZeroOrEmptyStartsItNowAndClearsTheTimer(string now)
    {
        await Run("mute");
        _answer = now;
        await Run("mute");
        Assert.Single(_started);
        Assert.Empty(_later.Items);
    }

    [Fact]
    public async Task ATimeThePCSleptPastIsSkippedAndSaid()
    {
        await Run("mute");
        _time.Slept = TimeSpan.FromHours(3);
        _manual.Advance(TimeSpan.FromHours(1));
        Assert.Empty(_started);
        Assert.Equal(["Mute for a while: Restore sound didn't start: the PC was asleep at its time."], _messages);
    }

    [Fact]
    public async Task AFlowGoneByThenSaysSo()
    {
        await Run("mute");
        _flows.Remove("restore");
        _manual.Advance(TimeSpan.FromHours(1));
        Assert.Empty(_started);
        Assert.Contains("Mute for a while: restore isn't there anymore.", _messages);
    }

    [Fact]
    public async Task AFlowThatCannotStartFailsTheStepNow()
    {
        _flows.Remove("restore");
        var result = await Run("mute");
        Assert.Equal("restore isn't there anymore.", result.Nodes.Single(n => n.NodeId == "later").Error);
        Assert.Empty(_later.Items);
    }

    [Fact]
    public async Task AStartedFlowGetsItsTextInputs()
    {
        // FlowCalls is what the engine uses: a start used to drop text inputs and run with their defaults.
        var restore = _flows["restore"];
        var snapshot = ConfigSnapshot.Empty with { Flows = [new FlowState(restore.Id, restore, []) { Written = restore }] };
        var calls = new FlowCalls(() => snapshot);
        var seen = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        calls.Launcher = new FlowLauncher(new FlowRunner(
            [new PromptRunTests.Recorder("audio.mute", c => seen.SetResult(((ScalarParam)c.Node.With["muted"]).Text == "true"))], _manual), null);

        Assert.True(calls.Start("restore", "x", [], new Dictionary<string, string> { ["was"] = "yes" }, "Caller").Started);
        Assert.True(await seen.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ATextAStartedFlowGetsIsMaskedThereLikeASensitiveValue()
    {
        // The starter hands over plain text, so the runner treats all of it as Sensitive (D-014), whatever it was filled from.
        var restore = _flows["restore"];
        restore = restore with { Nodes = [new StepNode("say", "notify") { With = new([KeyValuePair.Create("text", (ParamValue)new ScalarParam("{$was}"))]) }] };
        var snapshot = ConfigSnapshot.Empty with { Flows = [new FlowState(restore.Id, restore, []) { Written = restore }] };
        var calls = new FlowCalls(() => snapshot);
        var history = new RunHistory(null);
        var done = new TaskCompletionSource<RunFinished>(TaskCreationOptions.RunContinuationsAsynchronously);
        calls.Launcher = new FlowLauncher(new FlowRunner(
            [new PromptRunTests.Recorder("notify", c => throw new StepFailedException($"Got {((ScalarParam)c.Node.With["text"]).Text}."))], _manual), history);
        calls.Launcher.RunCompleted += r => done.TrySetResult(r);

        Assert.True(calls.Start("restore", "x", [], new Dictionary<string, string> { ["was"] = "hunter2-token" }, "Caller").Started);
        await done.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        var node = Assert.Single(Assert.Single(history.Recent).Nodes);
        Assert.StartsWith("Got ", node.Error);
        Assert.DoesNotContain("hunter2", System.Text.Json.JsonSerializer.Serialize(node), StringComparison.Ordinal);
    }

    /// <summary>The manual clock with a wall clock on top (UTC, starting 22:00) that can jump ahead, as when the PC sleeps.</summary>
    private sealed class Clock(ManualTime inner) : TimeProvider
    {
        public TimeSpan Slept { get; set; }

        public override long TimestampFrequency => inner.TimestampFrequency;

        public override long GetTimestamp() => inner.GetTimestamp();

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

        public override DateTimeOffset GetUtcNow() => new DateTimeOffset(2026, 12, 20, 22, 0, 0, TimeSpan.Zero) + TimeSpan.FromTicks(inner.GetTimestamp()) + Slept;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) => inner.CreateTimer(callback, state, dueTime, period);
    }

    private sealed class Starter(LaterFlowTests test) : IFlowStarter
    {
        public CalledFlow Resolve(string flowId) => test._flows.TryGetValue(flowId, out var flow) ? new(flow, test._library, flow.Name, null)
            : new(null, Library.Empty, flowId, $"{flowId} isn't there anymore.");

        public bool IsRunning(string flowId) => false;

        public StartAnswer Start(string flowId, string trigger, IReadOnlyList<string> chain, IReadOnlyDictionary<string, string> inputs, string callerName)
        {
            if (Resolve(flowId) is { Flow: null, Refusal: var refusal })
                return new(false, refusal);
            test._started.Add((flowId, inputs));
            return new(true);
        }
    }
}
