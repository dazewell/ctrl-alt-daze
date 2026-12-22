using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Core.Runs;
using CtrlAltDaze.Core.Yaml;
using CtrlAltDaze.Runtime.Control;
using CtrlAltDaze.Runtime.Menus;
using CtrlAltDaze.Runtime.Providers;
using CtrlAltDaze.Runtime.Scheduling;
using static CtrlAltDaze.Runtime.Tests.FlowRunnerTests;

namespace CtrlAltDaze.Runtime.Tests;

/// <summary>D-172: links that name the answer they are for, so a menu branches without a check per choice.</summary>
public sealed class AnswerLinkRunTests : IDisposable
{
    private readonly ManualTime _time = new();
    private readonly PromptRunTests.FakePrompt _presenter = new();
    private readonly List<string> _ran = [];

    public void Dispose() => _time.Dispose();

    private async Task<RunResult> Run(string nodes, int? pick)
    {
        _presenter.Script = r => pick is { } at ? new(r.Items[at].FlowId, MenuCloseReason.Picked) : new(null, MenuCloseReason.TimedOut);
        var load = ConfigYaml.Load("""
            library:
              audio: { technics: { match: Technics }, sony: { match: Sony } }
            flows:
              f:
                nodes:

            """ + nodes);
        Assert.Empty(load.Problems);
        Assert.DoesNotContain(CtrlAltDaze.Core.Validation.ConfigValidator.Validate(load.Config!), p => p.Severity == CtrlAltDaze.Core.Validation.Severity.Error);
        var runner = new FlowRunner([new PromptProvider(_presenter), new PickProvider(_presenter),
            new PromptRunTests.Recorder("notify", c => { lock (_ran) _ran.Add(((ScalarParam)c.Node.With["text"]).Text); })], _time);
        return await Bound(runner.RunAsync(load.Config!.Flows[0], load.Config.Library, [], TestContext.Current.CancellationToken));
    }

    private static string Say(string id, string after, string text = "") =>
        $"      - {{ id: {id}, step: notify, with: {{ text: \"{(text.Length > 0 ? text : id)}\" }}, after: [{after}] }}\n";

    private const string Menu = "      - { id: q, step: prompt.ask, with: { mode: choose, question: When?, choices: [1 hour = 1h, 2 hours = 2h, Never] } }\n";

    /// <summary>The proof of stage 2: three answers, three ways, no check steps, and the ways meet again.</summary>
    [Theory]
    [InlineData(0, "one 1h 1 hour")]
    [InlineData(1, "two")]
    [InlineData(2, "never")]
    public async Task EachAnswerRunsItsOwnWayAndTheWaysMeetAgain(int pick, string ran)
    {
        var result = await Run(Menu + Say("one", "{ id: q, answer: 1h }", "one {q.answer} {q.answerText}") + Say("two", "{ id: q, answer: 2H }") + Say("never", "{ id: q, answer: Never }")
            + Say("end", "one, two, never"), pick);

        Assert.Equal([ran, "end"], _ran);
        Assert.Equal(FlowOutcome.Succeeded, result.Outcome);
        Assert.Equal(2, result.Nodes.Count(n => n.Outcome == NodeOutcome.NotNeeded));
    }

    [Theory]
    [InlineData(0, "short")]
    [InlineData(1, "short")]
    [InlineData(2, "other")]
    public async Task OneLinkTakesSeveralAnswersAndAPlainLinkTakesTheRest(int pick, string ran)
    {
        await Run(Menu + Say("short", "{ id: q, answer: [1h, 2h] }") + Say("other", "q"), pick);

        Assert.Equal([ran], _ran);
    }

    [Fact]
    public async Task CarryingOnWithoutAnAnswerTakesOnlyThePlainLink()
    {
        await Run("      - { id: q, step: prompt.ask, with: { mode: choose, question: When?, choices: [A, B], onTimeout: skip } }\n"
            + Say("a", "{ id: q, answer: A }") + Say("other", "q"), pick: null);

        Assert.Equal(["other"], _ran);
    }

    [Theory]
    [InlineData(0, "yes")]
    [InlineData(1, "no")]
    public async Task NoWithALinkOfItsOwnIsAnAnswerNotAFailure(int pick, string ran)
    {
        var result = await Run("      - { id: q, step: prompt.ask, with: { question: Shut down? } }\n"
            + Say("yes", "q") + Say("no", "{ id: q, answer: No }"), pick);

        Assert.Equal([ran], _ran);
        Assert.Equal(FlowOutcome.Succeeded, result.Outcome);
    }

    [Fact]
    public async Task NoWithoutALinkNeverRunsWhatWaitsForYes()
    {
        var result = await Run("      - { id: q, step: prompt.ask, with: { question: Shut down? } }\n" + Say("yes", "{ id: q, answer: Yes }"), pick: 1);

        Assert.Empty(_ran);
        Assert.Equal(NodeOutcome.Failed, result.Nodes.Single(n => n.NodeId == "q").Outcome);
    }

    /// <summary>A step behind an answer and an unrelated step is held back by the other answer, however the unrelated one ends.</summary>
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task AnAnswerIsAConditionBesideAnUnrelatedStep(int pick, bool runs)
    {
        await Run(Menu + "      - { id: other, step: notify, with: { text: other } }\n" + Say("both", "{ id: q, answer: 1h }, other"), pick);

        Assert.Equal(runs, _ran.Contains("both"));
    }

    /// <summary>"2 hours" does something first, "1 hour" goes straight on: both ways lead to the same step.</summary>
    [Theory]
    [InlineData(0, "end")]
    [InlineData(1, "extra end")]
    [InlineData(2, "")]
    public async Task AWayStraightToTheMeetingStepCounts(int pick, string ran)
    {
        await Run(Menu + Say("extra", "{ id: q, answer: 2h }") + Say("end", "{ id: q, answer: 1h }, extra"), pick);

        Assert.Equal(ran, string.Join(" ", _ran));
    }

    [Fact]
    public async Task APickedDeviceHasItsOwnWay()
    {
        await Run("      - { id: q, step: prompt.pick, with: { kind: audio } }\n" + Say("t", "{ id: q, answer: technics }") + Say("s", "{ id: q, answer: sony }"), pick: 1);

        Assert.Equal(["s"], _ran);
    }

    [Fact]
    public async Task EachLineOfAnEarlierStepsValueCanBeAnAnswerWithItsOwnValue()
    {
        var load = ConfigYaml.Load("""
            flows:
              f:
                nodes:
                  - { id: list, step: text.make, with: { text: "Movie night = movie\nWork = desk" } }
                  - { id: q, step: prompt.ask, with: { mode: choose, question: Which?, choices: ["{list.text}"] }, after: [list] }
                  - { id: desk, step: notify, with: { text: "{q.answer}" }, after: [{ id: q, answer: desk }] }
                  - { id: other, step: notify, with: { text: other }, after: [q] }
            """);
        _presenter.Script = r => new(r.Items[1].FlowId, MenuCloseReason.Picked);
        var runner = new FlowRunner([new PromptProvider(_presenter), new MakeText(),
            new PromptRunTests.Recorder("notify", c => _ran.Add(((ScalarParam)c.Node.With["text"]).Text))], _time);

        await Bound(runner.RunAsync(load.Config!.Flows[0], load.Config.Library, [], TestContext.Current.CancellationToken));

        Assert.Equal(["Movie night", "Work"], _presenter.Shown[0].Items.Select(i => i.Name));
        Assert.Equal(["desk"], _ran);
    }

    [Fact]
    public void ADryRunFollowsTheAnswerItAssumes()
    {
        var flow = SchedulerTests.Flow("{ id: q, step: prompt.ask, with: { mode: choose, question: Q, choices: [A = a, B = b], default: B } }",
            SchedulerTests.Step("a", "after: [{ id: q, answer: a }]"), SchedulerTests.Step("b", "after: [{ id: q, answer: b }]"));
        var step = (StepNode)flow.FindNode("q")!;
        var context = new StepContext(flow, step, CtrlAltDaze.Core.Catalog.ProviderCatalog.Find(step.Step)!, Library.Empty, 1);

        Assert.Equal("Would ask \"Q\", assuming B", PromptProvider.DryRun(context));
        Assert.Equal("b", context.Answer);
    }

    [Fact]
    public void ARunFromALaterStepTreatsTheMenuAsUnanswered()
    {
        var flow = SchedulerTests.Flow("{ id: q, step: prompt.ask, with: { mode: choose, question: Q, choices: [A, B] } }",
            SchedulerTests.Step("a", "after: [{ id: q, answer: A }]"), SchedulerTests.Step("b", "after: [{ id: q, answer: B }]"), SchedulerTests.Step("c", "after: [a]"));
        var scheduler = new Scheduler(flow, "a");

        Assert.Equal(["a"], scheduler.Start());
        Assert.Equal(["c"], scheduler.Complete("a", StepResult.Succeeded));
        scheduler.Complete("c", StepResult.Succeeded);
        Assert.True(scheduler.IsFinished);
        Assert.Equal(FlowOutcome.Succeeded, scheduler.Result);
    }

    private sealed class MakeText : IStepProvider
    {
        public string Id => "text.make";

        public Task ExecuteAsync(StepContext context, CancellationToken cancellationToken)
        {
            context.SetValue("text", ((ScalarParam)context.Node.With["text"]).Text);
            return Task.CompletedTask;
        }
    }
}
