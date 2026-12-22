using CtrlAltDaze.Core.Catalog;
using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Core.Validation;
using CtrlAltDaze.Core.Yaml;

namespace CtrlAltDaze.Core.Tests;

/// <summary>T31.4 (D-180): "For each" on Run flow, in the validator and in the reader the runner uses. And D-181's check of Save value.</summary>
public class FlowEachTests
{
    private const string Library = """
        library:
          bluetooth:
            buds: { address: "00:11:22:33:44:55", name: My buds }
            over-ear: { address: "00:11:22:33:44:66", name: Over ear }
            twin: { address: "00:11:22:33:44:77", name: Twins }
            twin-2: { address: "00:11:22:33:44:88", name: Twins }

        """;

    private static Configuration Config(string with, string extra = "", string call = "")
    {
        var load = ConfigYaml.Load(Library + "flows:\n  f:\n    nodes:\n      - { id: ask, step: prompt.ask, with: { mode: choose, question: q, choices: [x, y] } }\n"
            + "      - { id: c, step: flow.run, with: { flow: g" + with + " }, after: [ask]" + call + " }\n" + extra
            + "  g:\n    name: One\n    inputs:\n      name: { kind: text, name: Name, default: x }\n      dev: { kind: bluetooth, name: Device, default: buds }\n"
            + "    nodes:\n      - { id: n, step: notify, with: { text: \"{$name}\" } }\n      - { id: b, step: bluetooth.connect, with: { device: $dev } }\n");
        Assert.Empty(load.Problems);
        return load.Config!;
    }

    private static List<string> Validate(string with, string extra = "") => [.. ConfigValidator.Validate(Config(with, extra)).Select(p => p.ToString())];

    private static StepNode Step(string with) => (StepNode)Config(with).Flows[0].Nodes[1];

    [Theory]
    [InlineData(", forEach: [a, b], inputs: { name: \"{@item}\" }")]
    [InlineData(", forEach: [\"{ask.answer}\", c], stopAt: works, pause: 5s, inputs: { name: \"Item {@item} of {ask.answer}\" }")]
    [InlineData(", forEach: [buds, OVER EAR], stopAt: fails, inputs: { dev: \"{@item}\" }")]
    [InlineData(", forEach: [\"{ask.answer}\"], inputs: { dev: \"{@item}\" }")] // only known when it runs
    [InlineData(", forEach: [], wait: false")] // an empty list is no list
    [InlineData(", forEach: [a], repeat: 1, inputs: { name: \"{@item}\" }")]
    public void ListsThatCanRunHaveNothingToFix(string with) => Assert.Equal([], Validate(with));

    [Theory]
    [InlineData(", forEach: [a], wait: false, inputs: { name: \"{@item}\" }", "error", "Wait for it to finish")]
    [InlineData(", forEach: [a], repeat: 3, inputs: { name: \"{@item}\" }", "error", "not both")]
    [InlineData(", forEach: [buds, nope], inputs: { dev: \"{@item}\" }", "error", "nope")]
    [InlineData(", forEach: [Twins], inputs: { dev: \"{@item}\" }", "error", "Twins")] // two devices have that name
    [InlineData(", forEach: [buds], inputs: { dev: \"my {@item}\" }", "error", "{@item} on its own")]
    [InlineData(", inputs: { dev: \"{@item}\" }", "error", "only works in the inputs")]
    [InlineData(", forEach: [\"{@item}\"], inputs: { name: \"{@item}\" }", "error", "only works in the inputs")]
    [InlineData(", forEach: [a], stopAt: sometimes, inputs: { name: \"{@item}\" }", "error", "sometimes")]
    [InlineData(", forEach: [a, b]", "warning", "No input of One gets the item")]
    [InlineData(", forEach: [a, b], inputs: { name: \"always this\" }", "warning", "No input of One gets the item")]
    public void ListsThatCantRunSayWhy(string with, string severity, string words)
    {
        var problem = Assert.Single(Validate(with));
        Assert.StartsWith(severity + ": flows.f.nodes.c.with.", problem, StringComparison.Ordinal);
        Assert.Contains(words, problem, StringComparison.Ordinal);
    }

    [Fact]
    public void FiftyIsTheMost()
    {
        static string List(int count) => $", forEach: [{string.Join(", ", Enumerable.Range(1, count))}], inputs: {{ name: \"{{@item}}\" }}";

        Assert.Empty(Validate(List(50)));
        Assert.Contains("at most 50 items; this list has 51", Assert.Single(Validate(List(51))), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("      - { id: n, step: notify, with: { text: \"{@item}\" } }\n")]
    [InlineData("    outputs:\n      last: \"{@item}\"\n")]
    public void TheItemIsNowhereElse(string extra) =>
        Assert.Contains(Validate(", forEach: [a], inputs: { name: \"{@item}\" }", extra), p => p.Contains("only works in the inputs", StringComparison.Ordinal));

    [Fact]
    public void TheOutputsAreListsAndSayWhichItemsWorked()
    {
        var config = Config(", forEach: [\"{ask.answer}\"], inputs: { name: \"{@item}\" }",
            "      - { id: n, step: notify, with: { text: \"{c.itemsFailed} and {c.itemsWorked}\" }, after: [c] }\n", ", onFailure: ignore");
        Assert.Equal([], ConfigValidator.Validate(config).Select(p => p.ToString()));

        // Without the list the step doesn't give them.
        Assert.NotEmpty(Validate("", "      - { id: n, step: notify, with: { text: \"{c.itemsFailed}\" }, after: [c] }\n"));
        // What feeds a list is kept whole, not cut in the middle of an item.
        Assert.Contains(("ask", "answer"), StepValues.LongValues(config.Flows[0]));
    }

    [Fact]
    public void ItemsAreTrimmedAndEmptyOnesLeftOut()
    {
        Assert.Equal(["a", "b c"], FlowEach.Items(Step(", forEach: [' a ', '', 'b c']")));
        Assert.True(FlowEach.IsOn(Step(", forEach: ['']")));
        Assert.False(FlowEach.IsOn(Step("")));
        Assert.Equal(FlowEach.Never, FlowEach.StopAt(Step("")));
        Assert.False(FlowEach.IsOn(new StepNode("n", "notify") { With = Step(", forEach: [a]").With }));
    }

    [Fact]
    public void AnItemIsPassedAsPlainTextOrAsTheDevicesKey()
    {
        var config = Config("");
        var called = config.Flows[1];
        Dictionary<string, string> given = new() { ["name"] = "Say {@item} {ask.answer}", ["dev"] = "{@item}" };

        var passed = FlowEach.Pass(given, called, config.Library, "my BUDS", out var problem);
        Assert.Null(problem);
        Assert.Equal(("Say my BUDS {ask.answer}", "buds"), (passed["name"], passed["dev"]));

        // An item that looks like a value is only text.
        given.Remove("dev");
        Assert.Empty(StepValues.Parse(FlowEach.Pass(new Dictionary<string, string> { ["name"] = "{@item}" }, called, config.Library, "{ask.answer}", out _)["name"]));

        given["dev"] = "{@item}";
        FlowEach.Pass(given, called, config.Library, "s3cret", out problem);
        Assert.NotNull(problem);
        Assert.DoesNotContain("s3cret", problem, StringComparison.Ordinal);
        Assert.Null(FlowEach.KeyOf(config.Library, LibraryKind.Bluetooth, "twins"));
        Assert.Equal("twin-2", FlowEach.KeyOf(config.Library, LibraryKind.Bluetooth, "TWIN-2"));
    }

    [Fact]
    public void ThePanelShowsWhatMattersForTheListAndForRepeat()
    {
        var run = ProviderCatalog.Find(ProviderCatalog.RunFlowId)!;
        bool Shown(string param, string with) => run.Shows(run.FindParam(param)!, Step(with).With);

        Assert.Equal((false, true, false), (Shown("stopAt", ""), Shown("repeat", ""), Shown("pause", "")));
        Assert.Equal((true, false, true), (Shown("stopAt", ", forEach: [a]"), Shown("repeat", ", forEach: [a]"), Shown("pause", ", forEach: [a]")));
        Assert.Equal((false, true, true), (Shown("stopAt", ", repeat: 2"), Shown("until", ", repeat: 2"), Shown("pause", ", repeat: 2")));
        Assert.Equal((false, false), (Shown("forEach", ", wait: false"), Shown("repeat", ", wait: false")));
    }

    [Theory]
    [InlineData("value.save, with: { name: x, value: \"{web.body}\", remember: true }", 1)]
    [InlineData("value.save, with: { name: x, value: \"{web.body}\", remember: false }", 0)]
    [InlineData("value.save, with: { name: \"{web.body}\", value: x, remember: true }", 1)] // the name is in the file too
    [InlineData("flag.set, with: { name: \"{web.body}\", remember: true }", 1)]
    [InlineData("flag.set, with: { name: x, remember: true }", 0)]
    public void KeepingSomethingPrivateOnDiskIsAWarning(string step, int warnings)
    {
        var load = ConfigYaml.Load("flows:\n  f:\n    nodes:\n      - { id: web, step: http.request, with: { url: \"https://h.example\" } }\n"
            + "      - { id: s, step: " + step + ", after: [web] }\n");
        Assert.Empty(load.Problems);
        Assert.Equal(warnings, ConfigValidator.Validate(load.Config!).Count(p => p.Message.Contains("isn't written to disk", StringComparison.Ordinal)));
    }

    /// <summary>A name that looks like a value is written with "{{", as anywhere else; the check reads it the way the run does.</summary>
    [Fact]
    public void AnItemWrittenAsPlainTextIsCheckedAsTheRunReadsIt()
    {
        var config = Config(", forEach: [\"{{ask.answer}\"], inputs: { dev: \"{@item}\" }");
        config = config with { Library = config.Library with { Bluetooth = [.. config.Library.Bluetooth.Select(b => b.Key == "buds" ? b with { Name = "{ask.answer}" } : b)] } };

        Assert.Equal([], ConfigValidator.Validate(config).Select(p => p.ToString()));
    }
}
