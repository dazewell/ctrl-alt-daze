using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Core.Runs;
using CtrlAltDaze.Core.Validation;
using CtrlAltDaze.Core.Yaml;
using CtrlAltDaze.Providers.Basic;
using CtrlAltDaze.Runtime;
using CtrlAltDaze.Runtime.Control;
using CtrlAltDaze.Runtime.Providers;

namespace CtrlAltDaze.Providers.Tests;

/// <summary>D-186: the real Wait step in the real runner, with a scripted check and a hand-moved clock.</summary>
public sealed class WaitUntilRunTests : IDisposable
{
    private sealed class Step(string id, Func<StepContext, CancellationToken, Task> act) : IStepProvider
    {
        public string Id => id;

        public Task ExecuteAsync(StepContext context, CancellationToken cancellationToken) => act(context, cancellationToken);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private readonly ManualTime _time = new();
    private readonly List<string> _said = [];
    private Func<int, string> _internet = _ => "up";
    private int _looks;

    public void Dispose() => _time.Dispose();

    private FlowRunner Runner() => new(
    [
        new WaitProvider(_time),
        new Step("network.internet", async (_, token) =>
        {
            switch (_internet(++_looks))
            {
                case "down": throw new CheckNotMetException("The internet isn't connected");
                case "broken": throw new InvalidOperationException("can't read it");
                case "slow": await Task.Delay(TimeSpan.FromSeconds(9), _time, token); break;
                case "hangs": await Task.Delay(Timeout.Infinite, token); break;
            }
        }),
        new Step("notify", (c, _) =>
        {
            _said.Add(((ScalarParam)c.Node.With["text"]).Text);
            return Task.CompletedTask;
        }),
    ], _time);

    /// <summary>Runs the flow, moving the clock a second at a time while it isn't done.</summary>
    private async Task<RunResult> Run(string wait, FlowRunner? runner = null, CancellationToken? cancel = null)
    {
        var load = ConfigYaml.Load($"flows:\n  f:\n    nodes:\n      - {{ id: w, step: wait, {wait} }}\n"
            + "      - { id: then, step: notify, with: { text: \"after {w.waited}\" }, after: [w] }\n"
            + "      - { id: else, step: notify, with: { text: \"{w.error}\" }, after: [{ id: w, when: failure }] }\n");
        Assert.Empty(load.Problems);
        Assert.DoesNotContain(ConfigValidator.Validate(load.Config!), p => p.Severity == Severity.Error);
        var run = (runner ?? Runner()).RunAsync(load.Config!.Flows[0], Library.Empty, cancel ?? Token);
        for (var i = 0; i < 1000 && !run.IsCompleted; i++)
        {
            await Task.Delay(5, Token); // lets the step arm its next timer
            _time.Advance(TimeSpan.FromSeconds(1));
        }
        return await run.WaitAsync(TimeSpan.FromSeconds(10), Token);
    }

    private const string Until = "with: { mode: until, limit: 20s }, until: [{ step: network.internet }]";

    [Fact]
    public async Task WhatIsTrueAlreadyGoesOnAtOnce()
    {
        var run = await Run(Until);
        Assert.Equal((FlowOutcome.Succeeded, 1, "Already true"), (run.Outcome, _looks, run.Nodes[0].Summary));
    }

    [Theory]
    [InlineData("down")]
    [InlineData("broken")] // an error is no yes: a network that comes up answers with one first
    public async Task ItLooksAgainUntilItIsTrue(string first)
    {
        _internet = look => look < 4 ? first : "up";
        var run = await Run(Until);
        Assert.Equal((FlowOutcome.Succeeded, 4), (run.Outcome, _looks));
        Assert.StartsWith("after ", Assert.Single(_said), StringComparison.Ordinal);
        Assert.StartsWith("True after ", run.Nodes[0].Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PastTheLimitItFailsAndSaysWhatWasStillWrong()
    {
        _internet = _ => "down";
        var run = await Run(Until);
        Assert.Equal(NodeOutcome.Failed, run.Nodes[0].Outcome);
        Assert.Equal("Still not true after 20s: The internet isn't connected", run.Nodes[0].Error);
        Assert.Equal([run.Nodes[0].Error!], _said); // a failure line works as for any step
    }

    [Fact]
    public async Task ACheckThatHangsDoesNotOutliveTheLimitByMuch()
    {
        _internet = _ => "hangs";
        var run = await Run(Until);
        Assert.Contains("Still not true after 20s", run.Nodes[0].Error, StringComparison.Ordinal);
        Assert.InRange(run.Nodes[0].Duration, TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task SlowChecksShareTheTimeThatIsLeft()
    {
        _internet = look => look < 3 ? "slow" : "hangs";
        const string check = "{ step: network.internet, timeout: 20s }";
        var run = await Run($"with: {{ mode: until, limit: 20s }}, until: [{check}, {check}, {check}]");
        Assert.Equal(3, _looks);
        Assert.InRange(run.Nodes[0].Duration, TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task NoLimitToSpeakOfLooksOnce()
    {
        _internet = _ => "down";
        var run = await Run("with: { mode: until, limit: 0s }, until: [{ step: network.internet }]");
        Assert.Equal((1, "Not true: The internet isn't connected"), (_looks, run.Nodes[0].Error));
    }

    [Fact]
    public async Task StoppingTheFlowEndsTheWait()
    {
        using var stop = new CancellationTokenSource();
        _internet = look =>
        {
            if (look == 3)
                stop.Cancel();
            return "down";
        };
        var run = await Run(Until, cancel: stop.Token);
        Assert.Equal((NodeOutcome.Cancelled, 3), (run.Nodes[0].Outcome, _looks));
    }

    [Fact]
    public async Task ALimitPastTheUsualHourIsKept()
    {
        _internet = _ => "down";
        var load = ConfigYaml.Load("flows:\n  f:\n    nodes: [{ id: w, step: wait, with: { mode: until, limit: 2h }, until: [{ step: network.internet }] }]\n");
        var run = Runner().RunAsync(load.Config!.Flows[0], Library.Empty, Token);
        for (var i = 0; i < 1000 && !run.IsCompleted; i++)
        {
            await Task.Delay(5, Token);
            _time.Advance(TimeSpan.FromSeconds(30));
        }
        Assert.StartsWith("Still not true after 2h", (await run.WaitAsync(TimeSpan.FromSeconds(10), Token)).Nodes[0].Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AWaitForATimeIsWhatItWas()
    {
        var run = await Run("with: { duration: 3s }");
        Assert.Equal((FlowOutcome.Succeeded, 0), (run.Outcome, _looks));
        Assert.Equal(["after 3s"], _said);
    }

    [Fact]
    public async Task ADryRunAsksNothing()
    {
        var run = await Run(Until, EngineController.CreateDryRunner(_time));
        Assert.Equal((0, "Would wait until it's true, at most 20s"), (_looks, run.Nodes[0].Summary));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(60, 6)]
    [InlineData(3600, 30)]
    public void LooksAreSpacedByHowLongItHasWaited(int waited, int pause) =>
        Assert.Equal(TimeSpan.FromSeconds(pause), WaitProvider.Pause(TimeSpan.FromSeconds(waited)));
}
