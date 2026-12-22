using CtrlAltDaze.Core.Catalog;
using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Core.Runs;
using CtrlAltDaze.Core.Validation;
using CtrlAltDaze.Core.Yaml;

namespace CtrlAltDaze.Core.Tests;

/// <summary>D-170: every setting that isn't fixed can use a value of an earlier step; a time, choice or on/off reads it as people write it.</summary>
public class AnySettingValueTests
{
    private const string Ask = "{ id: ask, step: prompt.ask, with: { mode: choose, question: Which?, choices: [CHOICES] } }";

    private static Flow Load(params string[] nodes)
    {
        var load = ConfigYaml.Load("flows:\n  f:\n    name: F\n    nodes:\n" + string.Concat(nodes.Select(n => $"      - {n}\n")));
        Assert.Empty(load.Problems);
        return load.Config!.Flows[0];
    }

    private static string AskFor(string choices) => Ask.Replace("CHOICES", choices, StringComparison.Ordinal);

    private static string Step(string step, string with) => $"{{ id: x, step: {step}, after: [ask], with: {{ {with} }} }}";

    private static List<Problem> Problems(params string[] nodes) =>
        [.. ConfigValidator.Validate(new Configuration { Flows = [Load(nodes)] }).Where(p => p.Path.Contains(".x.", StringComparison.Ordinal))];

    private static ParamSpec Spec(string step, string name) => ProviderCatalog.Find(step)!.FindParam(name)!;

    [Theory]
    [InlineData("wait", "duration", "2 hours", "2h")]
    [InlineData("wait", "duration", "1.5h", "1h30m")]
    [InlineData("wait", "duration", "45", "45m")]
    [InlineData("wait", "duration", "20s", "20s")]
    [InlineData("wait", "duration", "Now", "0s")]
    [InlineData("power.control", "action", "Shut down", "shutDown")]
    [InlineData("power.control", "action", "RESTART", "restart")]
    [InlineData("android.switchInput", "input", "HDMI 2", "hdmi2")]
    [InlineData("android.switchInput", "input", "hdmi1", "hdmi1")]
    [InlineData("audio.mute", "muted", "Yes", "true")]
    [InlineData("audio.mute", "muted", "off", "false")]
    [InlineData("audio.setVolume", "percent", " 42.0 ", "42")]
    public void AValueIsReadTheWayPeopleWriteIt(string step, string setting, string text, string stored)
    {
        Assert.Equal(stored, SettingReader.Read(Spec(step, setting), text, out var problem));
        Assert.Null(problem);
    }

    [Theory]
    [InlineData("wait", "duration", "later", "isn't a time")]
    [InlineData("wait", "duration", "-5m", "isn't a time")]
    [InlineData("wait", "duration", "99999999999", "isn't a time")]
    [InlineData("power.control", "action", "Explode", "isn't one of: Sleep, Hibernate, Shut down, Restart, Sign out, Lock")]
    [InlineData("audio.mute", "muted", "perhaps", "isn't on or off")]
    [InlineData("audio.setVolume", "percent", "140", "must be 0 to 100")]
    [InlineData("wait", "duration", "  ", "was empty")]
    public void AValueThatDoesntFitSaysWhyWithoutRepeatingIt(string step, string setting, string text, string expected)
    {
        Assert.Null(SettingReader.Read(Spec(step, setting), text, out var problem));
        Assert.Contains(expected, problem, StringComparison.Ordinal);
        if (text.Trim().Length > 0)
            Assert.DoesNotContain(text, problem, StringComparison.Ordinal); // it may be a Sensitive value (D-014)
    }

    [Fact]
    public void AMenuOfTimesInATimeSettingIsClean() =>
        Assert.Empty(Problems(AskFor("1h, 2 hours, 30 min"), Step("wait", "duration: \"{ask.answer}\"")));

    [Fact]
    public void AMenuOfActionsInAChoiceSettingIsClean() =>
        Assert.Empty(Problems(AskFor("Sleep, Shut down"), Step("power.control", "action: \"{ask.answer}\"")));

    [Fact]
    public void AnAnswerThatDoesntFitIsNamedBeforeTheRun()
    {
        var problem = Assert.Single(Problems(AskFor("1h, Later"), Step("wait", "duration: \"{ask.answer}\"")));

        Assert.Equal(Severity.Warning, problem.Severity);
        Assert.Contains("The answer \"Later\" doesn't fit How long", problem.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("wait", "duration: \"about {ask.answer}\"", "not text around it")]
    [InlineData("wait", "duration: \"{ask.answer|soon}\"", "\"soon\" isn't a time")]
    [InlineData("wait", "duration: soon", "isn't a duration")]
    [InlineData("power.control", "action: \"{ask.nope}\"", "gives no value called \"nope\"")]
    [InlineData("audio.mute", "muted: \"{later.text}\"", null)] // no such step: only a warning, as in text
    public void ABrokenReferenceIsAnErrorOnThatSetting(string step, string with, string? expected)
    {
        var problems = Problems(AskFor("1h, 2h"), Step(step, with));

        if (expected is null)
            Assert.DoesNotContain(problems, p => p.Severity == Severity.Error);
        else
            Assert.Contains(expected, Assert.Single(problems, p => p.Severity == Severity.Error).Message, StringComparison.Ordinal);
    }

    private static StepNode Filled(Flow flow, string answer)
    {
        var values = new RunValues();
        values.SetText("ask", "answer", answer);
        var step = (StepNode)flow.FindNode("x")!;
        return StepValues.Settle(step, StepValues.Fill(flow, step, values, Library.Empty, out _), ProviderCatalog.Find(step.Step)!, out _);
    }

    [Fact]
    public void AValueIsCaughtInItsStoredFormForTheStep()
    {
        var flow = Load(AskFor("a, b"), Step("power.control", "action: \"{ask.answer}\""));

        Assert.Equal("shutDown", Filled(flow, "Shut down").With["action"].ToString());
    }

    [Fact]
    public void AListItemThatIsOneValueBecomesOneItemPerLineButAnArgumentStaysOne()
    {
        var list = Load(AskFor("a, b"), Step("prompt.ask", "mode: choose, question: Q, choices: [First, \"{ask.answer}\"]"));
        var args = Load(AskFor("a, b"), Step("process.run", "path: x.exe, args: [\"{ask.answer}\"]"));

        Assert.Equal(["First", "one", "two"], ((ListParam)Filled(list, "one\r\n two \n\n").With["choices"]).Items.Select(i => i.ToString()));
        Assert.Equal(["one\ntwo"], ((ListParam)Filled(args, "one\ntwo").With["args"]).Items.Select(i => i.ToString()));
    }

    [Fact]
    public void AValueInAJsonBodyCantBreakOutOfItsString()
    {
        var json = Load(AskFor("a, b"), Step("http.request", "url: \"https://h/\", body: '{ \"name\": \"{ask.answer}\" }'"));
        var whole = Load(AskFor("a, b"), Step("http.request", "url: \"https://h/\", body: \"{ask.answer}\""));

        Assert.Equal("{ \"name\": \"a\\\", \\\"admin\\\": \\\"1\" }", Filled(json, "a\", \"admin\": \"1").With["body"].ToString());
        Assert.Equal("{\"a\":1}", Filled(whole, "{\"a\":1}").With["body"].ToString());
    }

    [Fact]
    public void AHeaderTakesAValueOnOneLine()
    {
        var flow = Load(AskFor("a, b"), Step("http.request", "url: \"https://h/\", headers: { X-Room: \"{ask.answer}\" }"));

        Assert.Equal("den Evil: 1", ((MapParam)Filled(flow, "den\nEvil: 1").With["headers"]).Entries["X-Room"].ToString());
    }

    [Fact]
    public void AProgramNameFromAValueNeverExpandsVariables()
    {
        var flow = Load(AskFor("a, b"), Step("process.close", "program: \"{ask.answer}\""));

        Assert.Equal("%WINDIR%", StepValues.Unguard(Filled(flow, "%WINDIR%").With["program"].ToString()!));
        Assert.DoesNotContain("%", Filled(flow, "%WINDIR%").With["program"].ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void DeletingTheProducerDropsReferencesInListsAndHeadersToo()
    {
        var flow = Load(AskFor("a, b"), Step("http.request", "url: \"https://h/\", headers: { X-Room: \"{ask.answer|den}\" }"),
            "{ id: y, step: process.run, after: [ask], with: { path: x.exe, args: [\"--room\", \"{ask.answer}\"] } }");

        var after = StepValues.DropRefsTo(flow, new HashSet<string> { "ask" });

        Assert.Equal("den", ((MapParam)((StepNode)after.FindNode("x")!).With["headers"]).Entries["X-Room"].ToString());
        Assert.Equal(["--room", ""], ((ListParam)((StepNode)after.FindNode("y")!).With["args"]).Items.Select(i => i.ToString()));
    }

    [Fact]
    public void ACheckThatNamesASensitiveValueGivesASensitiveResult()
    {
        var flow = Load("{ id: p, step: process.run, with: { path: x.exe } }", "{ id: c, step: file.check, after: [p], with: { path: \"{p.output}\" } }");
        var check = (StepNode)flow.FindNode("c")!;

        Assert.True(StepValues.Find(flow, check, ProviderCatalog.Find("file.check")!, "result")!.Sensitive);
    }
}
