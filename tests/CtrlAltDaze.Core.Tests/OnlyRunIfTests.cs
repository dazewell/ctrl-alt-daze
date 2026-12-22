using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Core.Validation;
using CtrlAltDaze.Core.Yaml;

namespace CtrlAltDaze.Core.Tests;

/// <summary>T25.1 (D-150): a flow's "Only run if" list loads, saves and validates like steps, under <c>onlyIf</c>.</summary>
public class OnlyRunIfTests
{
    private const string Guarded = """
        flows:
          f:
            onlyIf:
            - step: network.wifi
              with:
                is: connected
                network: Home
            - id: late
              step: time.check
              with:
                days: weekdays
              timeout: 3s
            onlyIfByHand: true
            nodes:
            - id: a
              step: notify
              with:
                text: Hi
        """;

    [Fact]
    public void TheListLoadsWithIdsAndSavesBackTheSame()
    {
        var load = ConfigYaml.Load(Guarded);
        Assert.Empty(load.Problems);
        var flow = Assert.Single(load.Config!.Flows);
        Assert.Equal(["if1", "late"], flow.OnlyIf.Select(c => c.Id));
        Assert.Equal("network.wifi", flow.OnlyIf[0].Step);
        Assert.Equal(TimeSpan.FromSeconds(3), flow.OnlyIf[1].Timeout);
        Assert.True(flow.OnlyIfByHand);

        var saved = ConfigYaml.Save(load.Config);
        Assert.DoesNotContain("id: if1", saved, StringComparison.Ordinal); // the place-given id isn't written
        Assert.Contains("id: late", saved, StringComparison.Ordinal);
        Assert.Equal(saved, ConfigYaml.Save(ConfigYaml.Load(saved).Config!));
        Assert.Empty(string.Join(" | ", ConfigValidator.Validate(load.Config).Where(p => p.Severity == Severity.Error).Select(p => p.Path + ": " + p.Message)));
    }

    [Fact]
    public void AFlowWithoutTheListWritesNothingNew()
    {
        var saved = ConfigYaml.Save(ConfigYaml.Load("flows:\n  f:\n    nodes:\n    - id: a\n      step: notify\n      with:\n        text: Hi\n").Config!);
        Assert.DoesNotContain("onlyIf", saved, StringComparison.Ordinal);
    }

    [Fact]
    public void OnlyChecksMayGuard()
    {
        var load = ConfigYaml.Load("flows:\n  f:\n    onlyIf:\n    - step: notify\n      with: { text: Hi }\n    nodes: []\n");
        var problem = Assert.Single(ConfigValidator.Validate(load.Config!), p => p.Severity == Severity.Error);
        Assert.Equal("flows.f.onlyIf.if1.step", problem.Path);
        Assert.Equal("f", problem.FlowId);
    }

    [Fact]
    public void ACheckIsValidatedLikeAStepUnderItsOwnPath()
    {
        var load = ConfigYaml.Load("flows:\n  f:\n    onlyIf:\n    - step: network.wifi\n      with: { is: sideways }\n    - step: power.source\n      with: { nope: x }\n    nodes: []\n");
        var errors = ConfigValidator.Validate(load.Config!).Where(p => p.Severity == Severity.Error).Select(p => p.Path).ToList();
        Assert.Contains("flows.f.onlyIf.if1.with.is", errors);
        Assert.Contains("flows.f.onlyIf.if2.with.nope", errors);
        Assert.DoesNotContain(errors, p => p.Contains(".nodes.", StringComparison.Ordinal));
    }

    [Fact]
    public void EdgesAndCardsAreRefusedOnLoad()
    {
        var load = ConfigYaml.Load("flows:\n  f:\n    onlyIf:\n    - id: c\n      step: power.source\n      after: [x]\n    nodes: []\n");
        Assert.Contains(load.Problems, p => p.Path == "flows.f.onlyIf.c");
        Assert.Empty(load.Config!.Flows[0].OnlyIf);
    }

    // ---- D-175: the same list on a step and on an event ----

    private const string Everywhere = """
        version: 1
        library:
          bluetooth: { buds: { address: "B8:20:8E:ED:48:FC" } }
          audio: { sony: { match: Sony }, technics: { match: Technics } }
        flows:
          f:
            inputs: { out: { kind: audio, name: Output, default: sony } }
            triggers:
            - { on: session.unlock, onlyIf: [{ step: bluetooth.check, with: { device: buds } }] }
            - { at: "08:00", onlyIf: [{ step: audio.check, with: { device: $out } }] }
            onlyIf: [{ step: bluetooth.check, with: { device: buds } }]
            nodes:
            - { id: ask, step: prompt.ask, with: { question: "Q" } }
            - id: say
              step: notify
              with: { text: Hi }
              after: [ask]
              onlyIf:
              - { step: value.check, with: { value: "{ask.answer}", to: "Yes" } }
              - { step: bluetooth.check, with: { device: buds } }
        """;

    private static Configuration LoadGood(string yaml)
    {
        var load = ConfigYaml.Load(yaml);
        Assert.Empty(load.Problems);
        Assert.Empty(string.Join(" | ", ConfigValidator.Validate(load.Config!).Where(p => p.Severity == Severity.Error).Select(p => p.Path + ": " + p.Message)));
        return load.Config!;
    }

    [Fact]
    public void StepsAndEventsTakeTheSameListAndSaveIt()
    {
        var config = LoadGood(Everywhere);
        var flow = config.Flows[0];
        Assert.Equal(["value.check", "bluetooth.check"], ((StepNode)flow.FindNode("say")!).OnlyIf.Select(c => c.Step));
        Assert.Equal("if1", Assert.Single(flow.Triggers[0].OnlyIf).Id);

        var again = ConfigYaml.Load(ConfigYaml.Save(config));
        Assert.Empty(again.Problems);
        Assert.Equal(config, again.Config);
    }

    [Theory]
    [InlineData("- { step: notify, with: { text: x } }", "if1.step", "takes checks only")]
    [InlineData("- { step: network.wifi, with: { is: sideways } }", "if1.with.is", "")]
    [InlineData("- { step: value.check, with: { value: \"{later.answer}\", to: a } }", "if1.with.value", "")]
    public void AProblemInACheckIsReportedWhereItIsWritten(string check, string at, string says)
    {
        foreach (var (yaml, path) in new[]
        {
            ($"nodes: [{{ id: a, step: notify, with: {{ text: Hi }}, onlyIf: [{check[2..]}] }}, {{ id: later, step: prompt.ask, with: {{ question: Q }}, after: [a] }}]", "nodes.a.onlyIf."),
            ($"triggers: [{{ on: session.lock }}, {{ on: session.unlock, onlyIf: [{check[2..]}] }}]\n    nodes: [{{ id: later, step: prompt.ask, with: {{ question: Q }} }}]", "triggers[1].onlyIf."),
        })
        {
            var load = ConfigYaml.Load($"flows:\n  f:\n    {yaml}\n");
            Assert.Empty(load.Problems);
            var problem = Assert.Single(ConfigValidator.Validate(load.Config!), p => p.Path == $"flows.f.{path}{at}");
            Assert.Equal("f", problem.FlowId);
            Assert.Contains(says, problem.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ALibraryRenameReachesEveryCondition()
    {
        var (config, refusal) = LibraryEdits.Rename(LoadGood(Everywhere), LibraryKind.Bluetooth, "buds", "earbuds");

        Assert.Equal(RenameRefusal.None, refusal);
        var checks = FlowChecks.Steps(config.Flows[0]).Where(s => s.Step == "bluetooth.check").ToList();
        Assert.Equal(3, checks.Count);
        Assert.All(checks, c => Assert.Equal(new ScalarParam("earbuds"), c.With["device"]));
    }

    [Fact]
    public void AConditionCountsAsAUse()
    {
        var config = LoadGood("version: 1\nlibrary: { audio: { sony: { match: Sony } } }\nflows:\n  f:\n    nodes: [{ id: a, step: notify, with: { text: Hi }, onlyIf: [{ step: audio.check, with: { device: sony } }] }]\n");
        Assert.True(LibraryEdits.Uses(config.Flows[0], config, LibraryKind.Audio, "sony"));
    }

    [Fact]
    public void InputsAndValuesInConditionsFollowEdits()
    {
        var flow = LoadGood(Everywhere).Flows[0];
        Assert.True(FlowInputs.IsUsed(flow, "out"));
        Assert.Equal(new ScalarParam("sony"), FlowInputs.Detach(flow, "out").Triggers[1].OnlyIf[0].With["device"]);
        Assert.Contains(("ask", "answer"), StepValues.Wanted(flow));

        var renamed = StepValues.RewriteRefs(flow, (step, r) => step.Id == "say" && r.Name == "ask" ? "{question.answer}" : null);
        Assert.Equal(new ScalarParam("{question.answer}"), ((StepNode)renamed.FindNode("say")!).OnlyIf[0].With["value"]);
        Assert.Equal("if1", ((StepNode)renamed.FindNode("say")!).OnlyIf[0].Id);
        Assert.Same(flow, StepValues.RewriteRefs(flow, (_, _) => null));
    }

    [Fact]
    public void TheOldEventConditionSaysWhatToWrite()
    {
        var load = ConfigYaml.Load("flows:\n  f:\n    triggers: [{ on: session.unlock, only: onBattery }]\n    nodes: []\n");
        Assert.Contains("onlyIf", Assert.Single(load.Problems).Message, StringComparison.Ordinal);
    }
}
