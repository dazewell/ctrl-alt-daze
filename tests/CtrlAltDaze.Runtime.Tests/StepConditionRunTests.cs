using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Core.Runs;
using CtrlAltDaze.Core.Yaml;
using CtrlAltDaze.Runtime.Control;
using CtrlAltDaze.Runtime.Providers;

namespace CtrlAltDaze.Runtime.Tests;

/// <summary>D-175: a step's "Only if" takes any check, which may use what earlier steps gave.</summary>
public sealed class StepConditionRunTests : IDisposable
{
    private sealed class Step(string id, Action<StepContext> act) : IStepProvider
    {
        public string Id => id;

        public int Runs { get; private set; }

        public Task ExecuteAsync(StepContext context, CancellationToken cancellationToken)
        {
            Runs++;
            act(context);
            return Task.CompletedTask;
        }
    }

    private readonly ManualTime _time = new();
    private readonly List<string> _said = [];
    private readonly Step _flag;
    private readonly List<RunEvent> _events = [];
    private string _flagIs = "on";

    public StepConditionRunTests() => _flag = new Step("flag.check", _ =>
    {
        if (_flagIs == "broken")
            throw new InvalidOperationException("can't read it");
        if (_flagIs == "off")
            throw new CheckNotMetException("Gaming is off");
    });

    public void Dispose() => _time.Dispose();

    private Task<RunResult> Run(string nodes, bool dry = false)
    {
        var load = ConfigYaml.Load("flows:\n  f:\n    nodes:\n" + nodes);
        Assert.Empty(load.Problems);
        Assert.DoesNotContain(Core.Validation.ConfigValidator.Validate(load.Config!), p => p.Severity == Core.Validation.Severity.Error);
        IStepProvider[] steps =
        [
            new Step("text.make", c => c.SetValue("text", ((ScalarParam)c.Node.With["text"]).Text)),
            new Step("notify", c => _said.Add(((ScalarParam)c.Node.With["text"]).Text)),
            new Step("value.check", c =>
            {
                if (((ScalarParam)c.Node.With["value"]).Text != ((ScalarParam)c.Node.With["to"]).Text)
                    throw new CheckNotMetException("It isn't");
            }),
            _flag,
        ];
        var runner = dry ? EngineController.CreateDryRunner(_time) : new FlowRunner(steps, _time, events: _events.Add);
        return FlowRunnerTests.Bound(runner.RunAsync(load.Config!.Flows[0], Library.Empty, TestContext.Current.CancellationToken));
    }

    private const string Say = "    - { id: say, step: notify, with: { text: Hi }, onlyIf: [{ step: flag.check, with: { name: gaming } }] }\n"
        + "    - { id: then, step: notify, with: { text: Then }, after: [say] }\n"
        + "    - { id: else, step: notify, with: { text: Else }, after: [{ id: say, when: failure }] }\n";

    [Fact]
    public async Task MetRunsTheStep()
    {
        var run = await Run(Say);
        Assert.Equal(["Hi", "Then"], _said);
        Assert.Null(run.Nodes[0].SkippedBecause);
        Assert.Single(_events.OfType<NodeStarted>(), e => e.NodeId == "say");
    }

    [Fact]
    public async Task UnmetSkipsItSaysWhyAndCarriesOn()
    {
        _flagIs = "off";
        var run = await Run(Say);
        Assert.Equal(["Then"], _said);
        Assert.Equal((NodeOutcome.Succeeded, "Gaming is off"), (run.Nodes[0].Outcome, run.Nodes[0].SkippedBecause));
        Assert.Equal(FlowOutcome.Succeeded, run.Outcome);
    }

    [Fact]
    public async Task ACheckThatCantAnswerLetsItRun()
    {
        _flagIs = "broken";
        await Run(Say);
        Assert.Equal(["Hi", "Then"], _said);
    }

    [Theory]
    [InlineData("night", new string[0])]
    [InlineData("day", new[] { "It is day" })]
    public async Task AConditionReadsWhatAnEarlierStepGave(string text, string[] said)
    {
        var run = await Run($"    - {{ id: when, step: text.make, with: {{ text: {text} }} }}\n"
            + "    - { id: say, step: notify, with: { text: \"It is {when.text}\" }, after: [when], onlyIf: [{ step: value.check, with: { value: \"{when.text}\", to: day } }] }\n");
        Assert.Equal(said, _said);
        Assert.Equal(said.Length == 0, run.Nodes.Single(n => n.NodeId == "say").SkippedBecause is not null);
    }

    [Fact]
    public async Task AllMustHoldAndTheFirstNoEndsTheAsking()
    {
        _flagIs = "off";
        await Run("    - { id: say, step: notify, with: { text: Hi }, onlyIf: [{ step: flag.check, with: { name: a } }, { step: flag.check, with: { name: b } }] }\n");
        Assert.Empty(_said);
        Assert.Equal(1, _flag.Runs);
    }

    [Fact]
    public async Task ADryRunShowsTheStepWithoutAsking()
    {
        _flagIs = "off";
        var run = await Run(Say, dry: true);
        Assert.Null(run.Nodes[0].SkippedBecause);
        Assert.Equal(0, _flag.Runs);
    }
}
