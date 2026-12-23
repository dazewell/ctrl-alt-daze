using CtrlAltDaze.Core.Catalog;
using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Core.Validation;
using CtrlAltDaze.Core.Yaml;

namespace CtrlAltDaze.Core.Tests;

/// <summary>D-186: a Wait lasts for a time or until its checks hold; written like "Only if", and every edit reaches the checks.</summary>
public class WaitUntilTests
{
    private static Configuration Load(string nodes)
    {
        var load = ConfigYaml.Load("version: 1\nlibrary: { bluetooth: { buds: { address: \"B8:20:8E:3F:09:07\" } } }\nflows:\n  f:\n    inputs: { site: { kind: text, default: nas } }\n    nodes:\n" + nodes);
        Assert.Empty(load.Problems);
        return load.Config!;
    }

    private static List<Problem> Errors(string nodes) => [.. ConfigValidator.Validate(Load(nodes)).Where(p => p.Severity == Severity.Error)];

    private const string Good = "    - { id: ask, step: prompt.ask, with: { question: Q, mode: choose, choices: [1m, 2m] } }\n"
        + "    - { id: w, step: wait, with: { mode: until, limit: \"{ask.answer}\" }, after: [ask], until: [{ step: bluetooth.check, with: { device: buds } }, { step: network.reach, with: { address: \"{$site}\" } }, { step: value.check, with: { value: \"{ask.answer}\", to: 1m } }] }\n";

    [Fact]
    public void ItLoadsValidatesAndSavesTheSame()
    {
        var config = Load(Good);
        Assert.DoesNotContain(ConfigValidator.Validate(config), p => p.Severity == Severity.Error);
        var wait = (StepNode)config.Flows[0].FindNode("w")!;
        Assert.True(WaitUntil.IsOn(wait));
        Assert.Equal(["if1", "if2", "if3"], wait.Until.Select(c => c.Id));
        var text = ConfigYaml.Save(config);
        Assert.DoesNotContain("if1", text);
        Assert.Equal(config.Flows[0], ConfigYaml.Load(text).Config!.Flows[0]);
    }

    [Theory]
    [InlineData("with: { mode: until }", "until", "Add a condition")]
    [InlineData("with: { duration: 5s }, until: [{ step: pc.locked }]", "until", "mode: until")]
    [InlineData("with: { mode: until }, until: [{ step: notify, with: { text: x } }]", "until.if1.step", "takes checks only")]
    [InlineData("with: { mode: until }, until: [{ step: network.wifi, with: { is: sideways } }]", "until.if1.with.is", "")]
    [InlineData("with: { mode: until, limit: 25h }, until: [{ step: pc.locked }]", "with.limit", "24 hours")]
    [InlineData("with: { mode: until }, timeout: 30s, until: [{ step: pc.locked }]", "timeout", "longer than the wait")] // the default limit counts too
    [InlineData("with: { mode: time }", "with", "How long is missing")]
    [InlineData("with: { }", "with", "How long is missing")]
    public void WhatIsWrongIsSaidWhereItIsWritten(string wait, string at, string says)
    {
        var problem = Assert.Single(Errors($"    - {{ id: w, step: wait, {wait} }}\n"));
        Assert.Equal(("f", $"flows.f.nodes.w.{at}"), (problem.FlowId, problem.Path));
        Assert.Contains(says, problem.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ACheckBesideAnOnlyIfOfTheSameStepIsKeptApart()
    {
        var problem = Assert.Single(Errors("    - { id: w, step: wait, with: { mode: until }, onlyIf: [{ step: pc.locked }], until: [{ step: pc.locked, with: { is: x } }] }\n"));
        Assert.Equal("flows.f.nodes.w.until.if1.with.is", problem.Path);
    }

    [Fact]
    public void ANestedListIsRefused()
    {
        var load = ConfigYaml.Load("flows:\n  f:\n    nodes: [{ id: w, step: wait, with: { mode: until }, until: [{ step: pc.locked, until: [{ step: pc.locked }] }] }]\n");
        Assert.Contains(load.Problems, p => p.Path == "flows.f.nodes.w.until.if1");
    }

    [Fact]
    public void RenamesInputsAndValuesReachTheChecks()
    {
        var config = Load(Good);
        var (renamed, _) = LibraryEdits.Rename(config, LibraryKind.Bluetooth, "buds", "earbuds");
        Assert.Equal(new ScalarParam("earbuds"), ((StepNode)renamed.Flows[0].FindNode("w")!).Until[0].With["device"]);
        Assert.True(FlowInputs.IsUsed(config.Flows[0], "site"));
        Assert.Contains(("ask", "answer"), StepValues.Wanted(config.Flows[0]));
        var rewritten = StepValues.RewriteRefs(config.Flows[0], (step, r) => step.Id == "w" && r.Name == "ask" ? "{q.answer}" : null);
        Assert.Equal(new ScalarParam("{q.answer}"), ((StepNode)rewritten.FindNode("w")!).Until[2].With["value"]);
    }

    [Fact]
    public void SwitchingTheWayKeepsOnlyWhatItsWayUses()
    {
        var step = new StepNode("w", "wait") { With = new([new("duration", new ScalarParam("5s"))]), Name = "Hold" };
        Assert.Equal("For a time", StepFamilies.VariantOf(step)!.Label);
        var until = StepFamilies.Switch(step, StepFamilies.Wait.Variants[1]) with { Until = [new("if1", "pc.locked")] };
        Assert.Equal(("Hold", true, false), (until.Name, WaitUntil.IsOn(until), until.With.ContainsKey("duration")));
        var back = StepFamilies.Switch(until, StepFamilies.Wait.Variants[0]);
        Assert.Equal((0, 0), (back.Until.Count, back.With.Count));
    }
}
