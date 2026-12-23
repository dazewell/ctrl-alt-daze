using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Core.Runs;

namespace CtrlAltDaze.Core.Tests;

public class FailureEffectTests
{
    private static StepNode Step(string id, params Edge[] after) => new(id, "notify") { After = [.. after] };

    private static StepNode Step(string id, FailurePolicy policy, params Edge[] after) => Step(id, after) with { OnFailure = policy };

    private static Edge Fails(string from) => new(from, EdgeWhen.Failure);

    private static Edge Always(string from) => new(from, EdgeWhen.Always);

    private static Edge For(string from, params string[] answers) => new(from) { Answers = [.. answers] };

    private static FailureEffect Of(string id, params Node[] nodes) => FailureEffect.Of(new Flow("f", "F", [.. nodes]), id);

    /// <summary>The headphones flow of the user: connect, else the other ones; both set their device.</summary>
    private static readonly Node[] Headphones =
    [
        Step("technics"), Step("sony", Fails("technics")),
        Step("setTechnics", new Edge("technics")), Step("setSony", new Edge("sony")),
        Step("volume", new Edge("setTechnics"), new Edge("setSony")),
    ];

    [Fact]
    public void AFallbackRunsAndTheStepAfterBothWaysToo()
    {
        var effect = Of("technics", Headphones);

        Assert.Equal(["sony", "setSony", "volume"], effect.Runs);
        Assert.Equal(["setTechnics"], effect.DoesntRun);
        Assert.True(effect.HasLine);
        Assert.False(effect.Stops);
    }

    [Theory]
    [InlineData("setTechnics")]
    [InlineData("setSony")] // the way there needs the first step to fail
    public void TheOtherWayIsNotBesideIt(string id)
    {
        var effect = Of(id, Headphones);

        Assert.Empty(effect.Beside);
        Assert.Equal(["volume"], effect.DoesntRun);
        Assert.True(effect.Stops);
    }

    [Theory]
    [InlineData(FailurePolicy.Stop, true)]
    [InlineData(FailurePolicy.Skip, false)]
    public void WhatRunsBesideItIsWhatStoppingChanges(FailurePolicy policy, bool stops)
    {
        var effect = Of("a", Step("first"), Step("a", policy, new Edge("first")), Step("b", new Edge("a")), Step("c", new Edge("first")), Step("d", new Edge("c")));

        Assert.Equal(["c", "d"], effect.Beside);
        Assert.Equal(["b"], effect.DoesntRun);
        Assert.Empty(effect.Runs);
        Assert.Equal(stops, effect.Stops);
    }

    [Fact]
    public void AnAlwaysLineRunsAndNothingStops()
    {
        var effect = Of("a", Step("a"), Step("tell", Always("a")), Step("b", new Edge("a")), Step("other"));

        Assert.Equal(["tell"], effect.Runs);
        Assert.Equal(["b"], effect.DoesntRun);
        Assert.False(effect.Stops);
    }

    [Fact]
    public void AnIgnoredFailureRunsWhatFollows()
    {
        var effect = Of("a", Step("a", FailurePolicy.Ignore), Step("b", new Edge("a")), Step("sony", Fails("a")));

        Assert.True(effect.Ignored);
        Assert.Equal(["b", "sony"], effect.Runs);
        Assert.Empty(effect.DoesntRun);
    }

    [Fact]
    public void AQuestionThatFailsRunsNoneOfItsAnswers()
    {
        var effect = Of("ask", Step("ask"), Step("yes", For("ask", "Yes")), Step("no", For("ask", "No")), Step("other", new Edge("ask")));

        Assert.Equal(["yes", "no", "other"], effect.DoesntRun);
        Assert.Empty(effect.Runs);
    }

    [Fact]
    public void AnswersStillToComeAreNotPromised()
    {
        var effect = Of("a", Step("a"), Step("ask", Fails("a")), Step("yes", For("ask", "Yes")), Step("else", new Edge("ask")), Step("oops", Fails("ask")));

        Assert.Equal(["ask"], effect.Runs);
        Assert.Empty(effect.DoesntRun);
    }

    [Fact]
    public void AnotherAnswersStepsAreNotBesideIt() =>
        Assert.Empty(Of("yes", Step("ask"), Step("yes", For("ask", "Yes")), Step("no", For("ask", "No")), Step("else", new Edge("ask"))).Beside);

    [Fact]
    public void BehindAnAlwaysLineTheFallbackCanRunBesideIt() =>
        Assert.Equal(["ok", "sony"], Of("tell", Step("a"), Step("tell", Always("a")), Step("ok", new Edge("a")), Step("sony", Fails("a"))).Beside);

    [Fact]
    public void EveryMixOfAlwaysLinesOnTheWayCounts() =>
        Assert.Contains("x", Of("target", Step("a"), Step("b", Always("a")), Step("target", Always("b")), Step("x", Fails("a"), new Edge("b"))).Beside);

    [Fact]
    public void AnAnswerOfAStepBesideItIsNotPromisedEither()
    {
        var effect = Of("a", Step("a"), Step("ask"), Step("yes", For("ask", "Yes")), Step("tell", Always("a"), new Edge("ask")));

        Assert.Empty(effect.Runs);
        Assert.Empty(effect.DoesntRun);
    }

    [Fact]
    public void AMemberFailsItsCard()
    {
        Node[] nodes = [new GroupNode("card", ["m1", "m2"]), Step("m1"), Step("m2"), Step("after", new Edge("card")), Step("other")];

        var member = Of("m1", nodes);
        Assert.Equal("card", member.Unit);
        Assert.Equal(["after"], member.DoesntRun);
        Assert.Equal(["other"], member.Beside);
        Assert.True(member.Stops);

        nodes[1] = Step("m1", FailurePolicy.Ignore);
        Assert.Equal(["after"], Of("m1", nodes).Runs);
        Assert.Equal(["after"], Of("card", nodes).DoesntRun);
    }

    [Fact]
    public void StepsThatAreOffAreLeftOutAndTheAskedOneIsPlayedAsOn()
    {
        var effect = Of("a", Step("a") with { Enabled = false }, Step("b", new Edge("a")) with { Enabled = false }, Step("c", new Edge("b")));

        Assert.Equal(["c"], effect.DoesntRun);
    }

    [Fact]
    public void TheTypesDefaultCounts()
    {
        var flow = new Flow("f", "F", [Step("a"), Step("b")]);

        Assert.False(FailureEffect.Of(flow, "a", new([new("notify", new StepDefault { OnFailure = FailurePolicy.Skip })])).Stops);
        Assert.True(FailureEffect.Of(flow, "a").Stops);
    }

    [Fact]
    public void ADraftWithALoopOrAMissingStepStillAnswers()
    {
        Assert.Equal(["b"], Of("a", Step("a", new Edge("gone")), Step("b", new Edge("a")), new GroupNode("card", ["nobody"])).DoesntRun);
        Assert.NotNull(Of("a", Step("a", new Edge("b")), Step("b", new Edge("a"))));
        Assert.Empty(Of("nobody", Step("a")).Runs);
    }

    [Fact]
    public void AStepNoWayLeadsToIsPlayedFromItself() =>
        Assert.Equal(["next"], Of("both", Step("a"), Step("ok", new Edge("a")), Step("bad", Fails("a")),
            Step("both", For("ask", "Yes"), For("ask2", "No")), Step("ask"), Step("ask2") with { Enabled = false }, Step("next", new Edge("both"))).DoesntRun);
}
