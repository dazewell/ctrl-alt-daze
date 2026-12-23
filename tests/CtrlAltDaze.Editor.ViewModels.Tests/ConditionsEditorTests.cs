using CtrlAltDaze.Core.Catalog;
using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Core.Runs;
using CtrlAltDaze.Editor.ViewModels.Canvas;
using CtrlAltDaze.Editor.ViewModels.Config;
using CtrlAltDaze.Editor.ViewModels.Inspector;
using CtrlAltDaze.Editor.ViewModels.Runs;

namespace CtrlAltDaze.Editor.ViewModels.Tests;

/// <summary>T14.7: the "Only if" row's choices, check wording, the chip, and how a skipped step looks after a run (D-081).</summary>
public sealed class ConditionsEditorTests : IDisposable
{
    private static readonly ConditionSpec[] Specs =
    [
        new("disconnected", "It isn't connected", "bluetooth.connected", false),
        new("connected", "It's connected", "bluetooth.connected", true),
    ];

    internal static StepNode OnBattery { get; } = new("if1", "power.source") { With = new([new("is", new ScalarParam("onBattery"))]) };

    /// <summary>The row of the "Add a condition" menu that makes a check of this type.</summary>
    internal static int Way(string step) => StepFamilies.Check.Variants.ToList().FindIndex(v => v.Step == step);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "CtrlAltDaze.Tests-" + Guid.NewGuid().ToString("N"));
    private readonly ManualTime _time = new();
    private readonly ConfigSession _session;
    private readonly FlowCanvasViewModel _canvas;
    private readonly InspectorViewModel _inspector;

    public ConditionsEditorTests()
    {
        Directory.CreateDirectory(_folder);
        var path = Path.Combine(_folder, "config.yaml");
        File.WriteAllText(path, FlowCanvasViewModelTests.Yaml);
        _session = new ConfigSession(new ConfigStore(path, Path.Combine(_folder, "backups"), _time), _time, action => action());
        _session.Load();
        _canvas = new FlowCanvasViewModel(_session, "f");
        _inspector = new InspectorViewModel(_session, _canvas, new FakeEngine { IsRunning = true }, action => action(), _ => true);
    }

    public void Dispose()
    {
        _inspector.Dispose();
        _canvas.Dispose();
        _session.Dispose();
        _time.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void RowChoicesComeFromTheConditionsAndAlwaysStoresNoKey()
    {
        Assert.Equal([InspectorViewModel.AlwaysText, "It isn't connected", "It's connected"], InspectorViewModel.OnlyChoices(Specs));
        Assert.Equal(0, InspectorViewModel.OnlyIndex(Specs, null));
        Assert.Equal(0, InspectorViewModel.OnlyIndex(Specs, StepNode.OnlyAlways));
        Assert.Equal(2, InspectorViewModel.OnlyIndex(Specs, "connected"));
        Assert.Null(InspectorViewModel.OnlyAt(Specs, 0));
        Assert.Equal("disconnected", InspectorViewModel.OnlyAt(Specs, 1));
    }

    [Fact]
    public void AConditionMayNameWhatItsEventsBring()
    {
        var flow = _canvas.Flow! with { Triggers = [new EventTrigger("device.added"), new EventTrigger("file.created")] };
        Assert.Contains("device", StepValues.RunNamesFor(InspectorViewModel.ConditionValues(flow, flow.OnlyIf, flow.Triggers)));
        var one = StepValues.RunNamesFor(InspectorViewModel.ConditionValues(flow, [OnBattery], [flow.Triggers[1]]));
        Assert.Contains("file", one);
        Assert.DoesNotContain("device", one);
    }

    [Fact]
    public void ATypeWithoutConditionsHasNoRowAndNoCheckWords()
    {
        _canvas.Select("w1");
        Assert.False(_inspector.HasOnlyIf);
        Assert.False(_inspector.IsCheck);
        Assert.Equal("If it fails", _inspector.PolicySectionTitle);
        Assert.Equal("If it fails, run…", _inspector.FallbackText);
    }

    [Fact]
    public void AnOnlyIfStepGetsAChipAndAlwaysDoesNot()
    {
        var bt = (StepNode)_canvas.Flow!.FindNode("bt")!;
        var node = new CanvasNodeViewModel("bt");
        node.Update(bt with { Only = "disconnected" }, _session.Current, false);
        Assert.Contains(node.Badges, b => b.Text == "Only if…" && b.Glyph == "");

        node.Update(bt with { Only = StepNode.OnlyAlways }, _session.Current, false);
        Assert.DoesNotContain(node.Badges, b => b.Text == "Only if…");
    }

    private StepNode Bt => (StepNode)_canvas.Flow!.FindNode("bt")!;

    /// <summary>D-175: any check on any step, with that check's own settings.</summary>
    [Fact]
    public void AStepTakesAnyCheckAsACondition()
    {
        _canvas.Select("bt");
        var list = _inspector.StepConditions;
        Assert.Empty(list.Rows);
        Assert.Equal(23, ConditionsViewModel.Choices.Count);

        list.Add(Way("network.wifi"));
        var row = Assert.Single(list.Rows);
        Assert.Equal(["network", "is"], row.ShownFields.Select(f => f.Name));
        row.ShownFields[0].Text = "Home";
        Assert.Same(row, Assert.Single(list.Rows)); // the box that was typed in stays

        list.Add(Way("power.battery"));
        Assert.Equal(["network.wifi", "power.battery"], Bt.OnlyIf.Select(c => c.Step));
        Assert.Equal(["if1", "if2"], Bt.OnlyIf.Select(c => c.Id));
        Assert.Contains("Wi-Fi: Home, connected and the battery level: 20, at least this much", _inspector.StepMoreText);

        _canvas.Undo();
        Assert.Equal("Home", Assert.IsType<ScalarParam>(Assert.Single(Bt.OnlyIf).With["network"]).Text);
    }

    [Fact]
    public void AConditionCanChangeWhatItChecksAndGo()
    {
        _canvas.Select("bt");
        var list = _inspector.StepConditions;
        list.Add(Way("network.cable"));
        list.Add(Way("flag.check"));
        list.Rows[0].ShownFields.Single(f => f.Name == "is").Choice = "disconnected";

        list.Rows[0].WayIndex = Way("network.wifi");
        Assert.Equal("network.wifi", Bt.OnlyIf[0].Step);
        Assert.Contains(list.Rows[0].ShownFields, f => f.Name == "network");

        var gone = list.Rows[0];
        gone.RemoveCommand.Execute(null);
        Assert.Equal(("if1", "flag.check"), (Assert.Single(Bt.OnlyIf).Id, Bt.OnlyIf[0].Step)); // by place again, so it stays out of the file
        gone.ShownFields[0].Text = "Late"; // a box that loses its focus after the row went
        Assert.Equal("flag.check", Assert.Single(Bt.OnlyIf).Step);
        Assert.Single(list.Rows);
    }

    [Fact]
    public void AConditionSaysWhatIsMissing()
    {
        _canvas.Select("bt");
        _inspector.StepConditions.Add(Way("file.check"));
        Assert.Equal("Fill this in.", _inspector.StepConditions.Rows[0].ShownFields.Single(f => f.Name == "path").Error);
        Assert.False(_inspector.StepConditions.Rows[0].HasProblem);
        _inspector.StepConditions.Rows[0].ShownFields.Single(f => f.Name == "path").Text = @"C:\x.txt";
        Assert.False(_inspector.StepConditions.Rows[0].ShownFields.Single(f => f.Name == "path").HasError);
    }

    /// <summary>D-186: a Wait waits for a time, or until the same list of checks holds.</summary>
    [Fact]
    public void AWaitCanWaitForConditions()
    {
        StepNode Wait() => (StepNode)_canvas.Flow!.FindNode("w1")!;
        _canvas.Select("w1");
        Assert.Equal(["For a time", "Until something is true"], _inspector.Ways);
        Assert.Equal((0, false), (_inspector.WayIndex, _inspector.HasUntil));
        Assert.Equal(["duration"], _inspector.ShownFields.Select(f => f.Name));

        _inspector.WayIndex = 1;
        Assert.True(_inspector.HasUntil);
        Assert.Equal(["limit"], _inspector.ShownFields.Select(f => f.Name));
        Assert.Equal("Add a condition to wait for.", _inspector.UntilConditions.Problem);

        _inspector.UntilConditions.Add(Way("network.wifi"));
        _inspector.UntilConditions.Rows[0].ShownFields[0].Text = "Home";
        Assert.False(_inspector.UntilConditions.HasProblem);
        Assert.False(_inspector.StepConditions.HasRows);
        Assert.Equal("Home", Assert.IsType<ScalarParam>(Assert.Single(Wait().Until).With["network"]).Text);
        Assert.Equal("Until Wi-Fi: Home, connected", _canvas.Find("w1")!.Summary);

        _inspector.WayIndex = 0;
        Assert.Empty(Wait().Until);
        Assert.False(_inspector.HasUntil);
        _canvas.Undo();
        Assert.Single(Wait().Until);

        _canvas.Select("bt");
        Assert.False(_inspector.HasUntil);
        Assert.False(_inspector.UntilConditions.CanAdd);
    }

    [Fact]
    public void TheListStopsAtItsLimitAndFollowsTheSelection()
    {
        _canvas.Select("bt");
        for (var i = 0; i < FlowChecks.Max + 1; i++)
            _inspector.StepConditions.Add(Way("pc.locked"));
        Assert.Equal(FlowChecks.Max, Bt.OnlyIf.Count);
        Assert.False(_inspector.StepConditions.CanAdd);

        _canvas.Select("w1");
        Assert.False(_inspector.StepConditions.HasRows);
        Assert.True(_inspector.StepConditions.CanAdd);
    }

    [Fact]
    public void TheFlowTakesConditionsAndCanAskThemByHandToo()
    {
        _canvas.ClearSelection();
        _inspector.FlowConditions.Add(Way("power.source"));
        _inspector.FlowOnlyIfByHand = true;
        Assert.True(_canvas.Flow!.OnlyIfByHand);
        Assert.StartsWith("Only if plugged in", _inspector.FlowMoreText);

        _inspector.FlowConditions.Remove(0);
        Assert.False(_canvas.Flow.OnlyIfByHand); // nothing left to ask
        Assert.False(_inspector.FlowOnlyIfByHand);
    }

    [Fact]
    public void AStepWithConditionsGetsTheChipAndSaysThem()
    {
        var node = new CanvasNodeViewModel("bt");
        node.Update(Bt with { OnlyIf = [OnBattery] }, _session.Current, false);
        Assert.Contains(node.Badges, b => b is { Text: "Only if…", Inherited: false });
        Assert.Contains("Only if on battery", node.OutlineDetail);
    }

    [Fact]
    public void ASkippedStepIsSucceededWithADashedRingAndACaption()
    {
        var view = RunWords.View(new NodeResult("bt", NodeOutcome.Succeeded) { SkippedBecause = "already connected" });
        Assert.Equal(NodeRunState.Succeeded, view.State);
        Assert.True(view.ConditionSkipped);
        Assert.Equal("Skipped: already connected", view.Text);

        var node = new CanvasNodeViewModel("bt");
        node.ShowRun(view);
        Assert.True(node.RunConditionSkipped);
        Assert.Equal("Skipped: already connected", node.ShownSummary);
        Assert.Contains("Skipped: already connected", node.AutomationName);

        node.ShowRun(RunWords.View(new NodeResult("bt", NodeOutcome.Succeeded, Duration: TimeSpan.FromSeconds(1))));
        Assert.False(node.RunConditionSkipped);
    }

    [Fact]
    public void TestThisStepAnswersYesOrNoForAChecksAndNamesASkip()
    {
        Assert.Equal("Yes: Technics is connected",
            InspectorViewModel.ExplainTest("bluetooth.check", new NodeResult("c", NodeOutcome.Succeeded) { Summary = "Technics is connected" }));
        Assert.Equal("No: Technics isn't connected",
            InspectorViewModel.ExplainTest("bluetooth.check", new NodeResult("c", NodeOutcome.Failed, Error: "Technics isn't connected\nmore")));
        Assert.Equal("Skipped: Technics was already connected",
            InspectorViewModel.ExplainTest("bluetooth.connect", new NodeResult("c", NodeOutcome.Succeeded) { SkippedBecause = "Technics was already connected" }));
        Assert.StartsWith("Worked", InspectorViewModel.ExplainTest("bluetooth.connect", new NodeResult("c", NodeOutcome.Succeeded)));
    }

    [Fact]
    public void AHandledCheckLeadsWithTheProbesWords()
    {
        var flow = _canvas.Flow!;
        var fix = ("bt", "out");
        var title = (string id) => id == "out" ? "Speakers" : id;
        // A normal step keeps the old sentence (#48).
        Assert.Equal("bt didn't work, so Speakers ran instead.", Outcomes.FixSentence(flow, [], fix, title));

        var checkFlow = flow with
        {
            Nodes = [new StepNode("bt", "bluetooth.check"), .. flow.Nodes.Where(n => n.Id != "bt")],
        };
        var failed = new NodeResult("bt", NodeOutcome.Failed, Error: "Technics isn't connected.");
        Assert.Equal("Technics isn't connected, so Speakers ran instead.", Outcomes.FixSentence(checkFlow, [failed], fix, title));
    }

    [Fact]
    public void PaletteSearchForCheckFindsTheCheckSteps()
    {
        var hits = StepPaletteViewModel.Search("check");
        Assert.Contains(hits, h => h.Step == "flag.check" && h.IsCheck);
        Assert.All(hits.Where(h => h.IsCheck), h => Assert.True(Outcomes.IsCheck(h.Step)));
    }
}
