using CtrlAltDaze.Core.Layout;
using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Core.Validation;
using CtrlAltDaze.Core.Yaml;

namespace CtrlAltDaze.Core.Tests;

/// <summary>D-173: written answers with a value of their own, and links that name an answer.</summary>
public class StepAnswersTests
{
    private const string Library = """
        library:
          audio: { technics: { match: Technics }, sony: { match: Sony } }

        """;

    private static Configuration Load(string nodes)
    {
        var load = ConfigYaml.Load(Library + "flows:\n  f:\n    name: F\n    nodes:\n" + nodes + "  g:\n    name: Movie\n    nodes:\n      - { id: n, step: notify, with: { text: x } }\n");
        Assert.Empty(load.Problems);
        return load.Config!;
    }

    private static string[] Problems(string nodes) => [.. ConfigValidator.Validate(Load(nodes)).Select(p => $"{p.Severity}: {p.Message}")];

    private const string Ask = "      - { id: q, step: prompt.ask, with: { mode: choose, question: Q, choices: [1 hour = 1h, 2 hours = 2h] } }\n";

    private static string Say(string after, string text = "x") => $"      - {{ id: s, step: notify, with: {{ text: \"{text}\" }}, after: [{after}] }}\n";

    [Theory]
    [InlineData("1 hour = 1h", "1 hour", "1h")]
    [InlineData(" Never ", "Never", "Never")]
    [InlineData("a = b = c", "a = b", "c")]
    [InlineData("x=1", "x=1", "x=1")]
    [InlineData("Off = ", "Off", "Off")]
    [InlineData("Empty =  ", "Empty", "Empty")]
    public void AWrittenAnswerShowsOneThingAndMayGiveAnother(string written, string text, string value) =>
        Assert.Equal(new StepAnswer(text, value), StepAnswers.Parse(written));

    [Theory]
    [InlineData("1 hour", "1h")]
    [InlineData("Never", "Never")]
    [InlineData("a = b", "a = b")]
    public void AnAnswerReadsBackAsItWasFormatted(string text, string value) =>
        Assert.Equal(new StepAnswer(text, value), StepAnswers.Parse(StepAnswers.Format(new(text, value))));

    [Theory]
    [InlineData("{ id: q, answer: 1h }")]
    [InlineData("{ id: q, answer: [1h, 2h] }")]
    [InlineData("{ id: q, answer: \"No\" }")]
    [InlineData("{ id: q, answer: \"1\" }")]
    public void ALinksAnswersSurviveSaving(string after)
    {
        var config = Load(Ask + Say(after));

        Assert.Equal(config.Flows[0], ConfigYaml.Load(ConfigYaml.Save(config)).Config!.Flows[0]);
        Assert.NotEmpty(config.Flows[0].FindNode("s")!.After[0].Answers);
    }

    [Fact]
    public void ALinkIsCheckedAgainstWhatTheStepCanAnswer()
    {
        Assert.Empty(Problems(Ask + Say("{ id: q, answer: 1H }")));
        Assert.Contains("Warning: \"3h\" isn't one of the answers of \"Ask\", so this link never runs.", Problems(Ask + Say("{ id: q, answer: 3h }")));
        Assert.Contains(Problems(Ask + Say("{ id: q, answer: 1h, when: failure }")), p => p.StartsWith("Error: A link for an answer", StringComparison.Ordinal));
        Assert.Contains(Problems("      - { id: q, step: notify, with: { text: x } }\n" + Say("{ id: q, answer: 1h }")),
            p => p.StartsWith("Error: \"q\" doesn't end with an answer", StringComparison.Ordinal));
        Assert.Contains("Error: Say which answer this link is for.", Problems(Ask + Say("{ id: q, answer: \"\" }")));
    }

    [Fact]
    public void AnswersThatComeFromAValueAreNotGuessed() => Assert.DoesNotContain(
        Problems("      - { id: t, step: text.make, with: { text: x } }\n      - { id: q, step: prompt.ask, with: { mode: choose, question: Q, choices: [\"{t.text}\"] }, after: [t] }\n"
            + Say("{ id: q, answer: anything }")), p => p.Contains("isn't one of the answers", StringComparison.Ordinal));

    /// <summary>Whichever way was taken, the menu ran first: its answer is there when the ways meet again.</summary>
    [Fact]
    public void TheAnswerIsKnownBehindALinkAndWhereTheWaysMeet() => Assert.Empty(Problems(Ask
        + "      - { id: a, step: notify, with: { text: \"{q.answer}\" }, after: [{ id: q, answer: 1h }] }\n"
        + "      - { id: b, step: notify, with: { text: x }, after: [{ id: q, answer: 2h }] }\n"
        + Say("a, b", "{q.answerText}")));

    [Fact]
    public void AValueFromOneWayMayBeMissingWhereTheWaysMeet() => Assert.Contains(Problems(Ask
        + "      - { id: a, step: text.make, with: { text: x }, after: [{ id: q, answer: 1h }] }\n"
        + "      - { id: b, step: notify, with: { text: x }, after: [{ id: q, answer: 2h }] }\n"
        + Say("a, b", "{a.text}")), p => p.Contains("can be empty", StringComparison.Ordinal));

    [Fact]
    public void RenamingADeviceOrAFlowKeepsTheLinksThatNameIt()
    {
        var pick = Load("      - { id: q, step: prompt.pick, with: { kind: audio } }\n" + Say("{ id: q, answer: sony }"));
        var menu = Load("      - { id: q, step: menu.show, with: { items: [g] } }\n" + Say("{ id: q, answer: g }"));

        var renamed = LibraryEdits.Rename(pick, LibraryKind.Audio, "sony", "headphones").Config.Flows[0];
        var moved = FlowRefs.Rename(menu, "g", "movie").Flows[0];

        Assert.Equal(["headphones"], renamed.FindNode("s")!.After[0].Answers);
        Assert.Equal(["movie"], moved.FindNode("s")!.After[0].Answers);
    }

    [Fact]
    public void AStepWithAnswerLinksCannotGoIntoACard()
    {
        var flow = Load(Ask + "      - { id: x, step: notify, with: { text: x } }\n" + Say("{ id: q, answer: 1h }")).Flows[0];

        Assert.Equal(ConnectRefusal.AnswerLinks, FlowEdits.Group(flow, ["q", "x"]).Refusal);
        Assert.Equal(ConnectRefusal.None, FlowEdits.Group(FlowGraph.SetAnswers(flow, "q", "s", []), ["q", "x"]).Refusal);
    }

    [Fact]
    public void SettingAnswersAndSettingWhenReplaceEachOther()
    {
        var flow = Load(Ask + Say("{ id: q, when: failure }")).Flows[0];

        var answered = FlowGraph.SetAnswers(flow, "q", "s", ["1h", "1H", "2h"]);
        Assert.Equal(new Edge("q") { Answers = ["1h", "2h"] }, answered.FindNode("s")!.After[0]);
        Assert.Equal(new Edge("q", EdgeWhen.Always), FlowGraph.SetWhen(answered, "q", "s", EdgeWhen.Always).FindNode("s")!.After[0]);
    }
}
