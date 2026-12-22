using CtrlAltDaze.Core.Catalog;
using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Core.Runs;
using CtrlAltDaze.Core.Validation;
using CtrlAltDaze.Core.Yaml;

namespace CtrlAltDaze.Core.Tests;

/// <summary>D-177 to D-179: what steps report, what events name, and "After" on Run flow.</summary>
public class StepReportsTests
{
    private static ProviderDescriptor Type(string id) => ProviderCatalog.Find(id)!;

    private static Configuration Load(string nodes, string more = "")
    {
        var load = ConfigYaml.Load($$"""
            flows:
              a:
                name: A
                nodes:
            {{string.Concat(nodes.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(n => "      - " + n.Trim() + "\n"))}}
            {{more}}
              b:
                name: B
                nodes:
                  - { id: n, step: notify, with: { text: hi } }
            """);
        Assert.Empty(load.Problems);
        return load.Config!;
    }

    [Fact]
    public void EveryReportedSettingIsAValueOfTheSameNameAndEveryNameIsUnique()
    {
        foreach (var type in ProviderCatalog.All)
        {
            Assert.All(type.Reports, name => Assert.NotNull(type.FindParam(name)));
            Assert.All(type.Reports, name => Assert.Contains(type.Values, v => v.Name == name && v.Title == type.FindParam(name)!.Title));
            Assert.Equal(type.Values.Count, type.Values.Select(v => v.Name).Distinct().Count());
            Assert.Equal(type.Values.Count, type.Values.Select(v => v.Title).Distinct().Count()); // the editor finds a value by its title
        }
    }

    [Fact]
    public void AStepReportsWhatItUsedInTheWordsPeopleRead()
    {
        var mute = new StepNode("m", "audio.mute");
        Assert.Equal([("muted", new StepValue(ValueKind.Text, "yes"))], StepReports.Of(Type("audio.mute"), mute)); // the default; no device set
        var topology = new StepNode("t", "display.topology") { With = new([KeyValuePair.Create("mode", (ParamValue)new ScalarParam("external"))]) };
        Assert.Equal([("mode", new StepValue(ValueKind.Text, "Second screen only"))], StepReports.Of(Type("display.topology"), topology));
        var volume = new StepNode("v", "audio.setVolume")
        {
            With = new([KeyValuePair.Create("device", (ParamValue)new ScalarParam("tv")), KeyValuePair.Create("percent", (ParamValue)new ScalarParam("30"))]),
        };
        Assert.Equal([("device", new StepValue(ValueKind.Device, "tv", LibraryKind.Audio)), ("percent", new StepValue(ValueKind.Number, "30"))],
            StepReports.Of(Type("audio.setVolume"), volume));
    }

    [Theory]
    [InlineData("audio.setVolume", "percent", "42")]
    [InlineData("audio.mute", "muted", "yes")]
    [InlineData("audio.mute", "muted", "no")]
    [InlineData("flag.set", "value", "no")]
    [InlineData("pc.setLockKey", "state", "off")]
    [InlineData("display.topology", "mode", "Second screen only")]
    public void WhatWasThereBeforeFitsTheSettingThatPutsItBack(string step, string param, string previous)
    {
        Assert.Contains(Type(step).Values, v => v.Name == StepReports.Previous);
        Assert.NotNull(SettingReader.Read(Type(step).FindParam(param)!, previous, out var problem));
        Assert.Null(problem);
    }

    [Fact]
    public void AReportedSettingMadeFromASensitiveValueIsSensitive()
    {
        var flow = Load("""
            { id: web, step: http.request, with: { url: "https://example.com" } }
            { id: open, step: process.open, with: { target: "{web.body}" }, after: [web] }
            { id: plain, step: process.open, with: { target: "C:\\x" }, after: [web] }
            """).Flows[0];
        ValueSpec Target(string id) => StepValues.Find(flow, (StepNode)flow.FindNode(id)!, Type("process.open"), "target")!;

        Assert.True(Target("open").Sensitive);
        Assert.False(Target("plain").Sensitive);
    }

    [Theory]
    [InlineData("device.added", "Xbox", "device", "Xbox")]
    [InlineData("audio.default-changed", "Speakers", "device", "Speakers")]
    [InlineData("network.connected", "Home", "network", "Home")]
    [InlineData("network.connected", "Home", "device", "")]
    [InlineData("file.created", @"C:\In\a.pdf", "file", @"C:\In\a.pdf")]
    [InlineData("file.created", @"C:\In\a.pdf", "fileName", "a.pdf")]
    [InlineData("flow.finished", "Backup", "endedFlow", "Backup")]
    [InlineData("flow.finished", "Backup", "event", "Backup")]
    [InlineData(null, null, "file", "")]
    public void AnEventNamesWhatItIsAbout(string? name, string? detail, string value, string expected) =>
        Assert.Equal(expected, new RunValues { Event = new(detail, name) }.Run(value));

    [Fact]
    public void OnlyTheValuesTheFlowsEventsBringAreOffered()
    {
        var flow = Load("{ id: n, step: notify, with: { text: x } }").Flows[0];
        Assert.Equal(["flow", "trigger", "time", "date"], StepValues.RunNamesFor(flow));
        Assert.Equal(["flow", "trigger", "file", "fileName", "event", "time", "date"],
            StepValues.RunNamesFor(flow with { Triggers = [new EventTrigger("file.created")] }));
    }

    [Fact]
    public void AfterShowsOnlyWithoutWaitingAndTheWarningOnlyWithATime()
    {
        var type = Type("flow.run");
        bool Shows(string param, params (string, string)[] with) =>
            type.Shows(type.FindParam(param)!, new(with.Select(w => KeyValuePair.Create(w.Item1, (ParamValue)new ScalarParam(w.Item2)))));

        Assert.False(Shows("after"));
        Assert.True(Shows("after", ("wait", "false")));
        Assert.False(Shows("warn", ("wait", "false")));
        Assert.True(Shows("warn", ("wait", "false"), ("after", "{ask.answer}")));
    }

    [Fact]
    public void AFileNameIsWholeEvenWhenThePathWasCut()
    {
        Assert.Equal("report.pdf", new StartedBy(@"C:\Scans\rep", "file.created", "report.pdf").Value("fileName"));
        Assert.Equal("report.pdf", new StartedBy(@"C:\Scans\report.pdf", "file.created").Value("fileName"));
    }

    [Theory]
    [InlineData("wait: false, after: ''", null)]
    [InlineData("wait: false, after: 1h", null)]
    [InlineData("wait: false, after: cancel", null)]
    [InlineData("wait: false, after: \"{x.answer}\"", null)]
    [InlineData("wait: false, after: soon", "After isn't a time")]
    [InlineData("wait: false, after: 25h", "at most 24 hours")]
    [InlineData("after: 1h", "Wait for it to finish")]
    public void AfterOnRunFlowIsCheckedBeforeTheRun(string with, string? expected)
    {
        var config = Load("""
            { id: x, step: prompt.ask, with: { mode: choose, question: When?, choices: ["1 hour = 1h", "Cancel = cancel"] } }
            { id: r, step: flow.run, with: { flow: b, @ }, after: [x] }
            """.Replace("@", with, StringComparison.Ordinal));
        var errors = ConfigValidator.Validate(config).Where(p => p.Severity == Severity.Error).ToList();

        if (expected is null)
            Assert.Empty(errors);
        else
            Assert.Contains(expected, Assert.Single(errors).Message, StringComparison.Ordinal);
    }

    /// <summary>D-177's own use: what was there before goes back into the same kind of step without a warning; anywhere else it is just text.</summary>
    [Theory]
    [InlineData("audio.mute, with: { muted: true }", "audio.mute, with: { muted: \"{was.previous}\" }", 0)]
    [InlineData("audio.mute, with: { muted: true }", "flag.set, with: { name: f, value: \"{was.previous}\" }", 1)]
    [InlineData("display.topology, with: { mode: extend }", "display.topology, with: { mode: \"{was.previous}\" }", 0)]
    [InlineData("process.close, with: { program: a }", "process.close, with: { program: a, force: \"{was.previous}\" }", 1)] // Yes or No is no time
    public void PuttingBackWhatWasThereIsNoProblem(string first, string back, int warnings)
    {
        var load = ConfigYaml.Load($"flows:\n  f:\n    nodes:\n      - {{ id: was, step: {first} }}\n      - {{ id: back, step: {back}, after: [was] }}\n");
        Assert.Empty(load.Problems);
        Assert.Equal(warnings, ConfigValidator.Validate(load.Config!).Count);
    }
}
