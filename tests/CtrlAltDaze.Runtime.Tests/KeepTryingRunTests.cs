using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Core.Runs;
using CtrlAltDaze.Core.Yaml;
using CtrlAltDaze.Runtime.Control;
using CtrlAltDaze.Runtime.Providers;

namespace CtrlAltDaze.Runtime.Tests;

/// <summary>D-188: "Keep trying for" starts a step again until it works or the time for all its tries is over.</summary>
public sealed class KeepTryingRunTests : IDisposable
{
    private sealed class Step(string id, Func<StepContext, CancellationToken, Task> act) : IStepProvider
    {
        public string Id => id;

        public Task ExecuteAsync(StepContext context, CancellationToken cancellationToken) => act(context, cancellationToken);
    }

    private readonly ManualTime _time = new();
    private int _tries;
    private Func<int, string> _phone = _ => "up";

    public void Dispose() => _time.Dispose();

    private async Task Try(StepContext context, CancellationToken token)
    {
        switch (_phone(++_tries))
        {
            case "down": throw new StepFailedException("The phone is off");
            case "hangs": await Task.Delay(Timeout.Infinite, token); break;
        }
    }

    /// <summary>Runs flow "f", moving the clock a second at a time while it isn't done.</summary>
    private async Task<NodeResult> Run(string step, string more = "", CancellationToken? cancel = null)
    {
        var load = ConfigYaml.Load($"flows:\n  f:\n    nodes:\n      - {{ id: a, {step} }}\n{more}");
        Assert.Empty(load.Problems);
        var starter = new Starter(load.Config!);
        var runner = new FlowRunner([new Step("android.connect", Try), new Step("telegram.send", Try)], _time) { Flows = starter };
        var run = runner.RunAsync(load.Config!.Flows[0], Library.Empty, cancel ?? TestContext.Current.CancellationToken);
        for (var i = 0; i < 1000 && !run.IsCompleted; i++)
        {
            await Task.Delay(5, TestContext.Current.CancellationToken); // lets the step arm its next timer
            _time.Advance(TimeSpan.FromSeconds(1));
        }
        return (await FlowRunnerTests.Bound(run)).Nodes[0];
    }

    private const string Connect = "step: android.connect, ";

    [Fact]
    public async Task ItTriesUntilThePhoneIsThere()
    {
        _phone = n => n < 8 ? "down" : "up";
        var a = await Run(Connect + "retry: { for: 1m, delay: 3s }");
        Assert.Equal((NodeOutcome.Succeeded, 8), (a.Outcome, a.Attempts));
    }

    [Fact]
    public async Task WhenTheTimeIsOverItFailsWithTheLastReason()
    {
        _phone = _ => "down";
        var a = await Run(Connect + "retry: { for: 20s, delay: 5s }");
        Assert.Equal((NodeOutcome.Failed, "Kept trying for 20s: The phone is off"), (a.Outcome, a.Error));
        Assert.InRange(a.Attempts, 3, 4);
        Assert.InRange(a.Duration, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20)); // no pause that no try can follow
    }

    [Fact]
    public async Task TheTimeEndsARunningTryAndKeepsTheReasonBefore()
    {
        _phone = n => n == 1 ? "down" : "hangs";
        var a = await Run(Connect + "timeout: 5m, retry: { for: 20s }");
        Assert.Equal(("Kept trying for 20s: The phone is off", 2), (a.Error, a.Attempts));
        Assert.InRange(a.Duration, TimeSpan.FromSeconds(19), TimeSpan.FromSeconds(23));
    }

    [Fact]
    public async Task EachTryStillGivesUpAfterItsOwnLimit()
    {
        _phone = n => n < 3 ? "hangs" : "up";
        var a = await Run(Connect + "timeout: 5s, retry: { for: 1m }");
        Assert.Equal((NodeOutcome.Succeeded, 3), (a.Outcome, a.Attempts));
    }

    [Fact]
    public async Task WithACountWhicheverEndsFirstDecides()
    {
        _phone = _ => "down";
        var a = await Run(Connect + "retry: { count: 2, for: 10m }");
        Assert.Equal((3, "The phone is off"), (a.Attempts, a.Error));
    }

    [Fact]
    public async Task ANoughtPauseDoesNotSpin()
    {
        _phone = _ => "down";
        var a = await Run(Connect + "retry: { for: 5s, delay: 0s }");
        Assert.InRange(a.Attempts, 2, 5);
    }

    [Fact]
    public async Task ALongTryingKeepsTheHistorySmall()
    {
        _phone = n => n < 80 ? "down" : "up";
        var a = await Run(Connect + "retry: { for: 1h }");
        Assert.Equal((80, 50), (a.Attempts, a.Retries!.Length));
    }

    [Fact]
    public async Task StoppingTheFlowEndsTheTrying()
    {
        using var stop = new CancellationTokenSource();
        _phone = n =>
        {
            if (n == 3)
                stop.Cancel();
            return "down";
        };
        var a = await Run(Connect + "retry: { for: 1h }", cancel: stop.Token);
        Assert.Equal((NodeOutcome.Cancelled, 3), (a.Outcome, _tries));
    }

    [Theory]
    [InlineData("hangs", "for: 5m", 1)] // it may have been sent
    [InlineData("down", "for: 5m", 2)] // it surely wasn't
    [InlineData("hangs", "count: 1", 2)] // a count does what it always did
    public async Task AMessageThatMayHaveBeenSentIsNotSentAgain(string first, string retry, int tries)
    {
        _phone = n => n == 1 ? first : "up";
        var a = await Run($"step: telegram.send, timeout: 5s, with: {{ text: Hi }}, retry: {{ {retry} }}");
        Assert.Equal(tries, _tries);
        Assert.Equal(tries == 1, a.Error?.Contains("It may have worked all the same", StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task ACalledFlowSharesTheTime()
    {
        _phone = _ => "hangs";
        var a = await Run("step: flow.run, with: { flow: g, repeat: 10 }, retry: { for: 20s }",
            "  g:\n    nodes:\n      - { id: b, step: android.connect, timeout: 8s }\n");
        Assert.Equal(NodeOutcome.Failed, a.Outcome);
        Assert.StartsWith("Kept trying for 20s: ", a.Error, StringComparison.Ordinal);
        Assert.InRange(a.Duration, TimeSpan.FromSeconds(18), TimeSpan.FromSeconds(25));
    }

    [Theory]
    [InlineData("flow: g")]
    [InlineData("flow: g, repeat: 10")]
    [InlineData("flow: g, forEach: x")]
    public async Task ACalledFlowThatIsCutShortKeepsTheReasonBefore(string call)
    {
        _phone = n => n == 1 ? "down" : "hangs";
        var a = await Run($"step: flow.run, with: {{ {call} }}, retry: {{ for: 20s }}",
            "  g:\n    nodes:\n      - { id: b, step: android.connect, timeout: 5m }\n");
        Assert.StartsWith("Kept trying for 20s: ", a.Error, StringComparison.Ordinal);
        Assert.Contains("The phone is off", a.Error, StringComparison.Ordinal);
    }

    private sealed class Starter(Configuration config) : IFlowStarter
    {
        public CalledFlow Resolve(string flowId) => new(config.Flows.Single(f => f.Id == flowId), Library.Empty, flowId, null);

        public bool IsRunning(string flowId) => false;

        public StartAnswer Start(string flowId, string trigger, IReadOnlyList<string> chain, IReadOnlyDictionary<string, string> inputs, string callerName) =>
            throw new NotSupportedException();
    }
}
