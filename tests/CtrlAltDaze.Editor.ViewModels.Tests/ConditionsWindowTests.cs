using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Core.Runs;
using CtrlAltDaze.Core.Yaml;
using CtrlAltDaze.Editor.ViewModels.Canvas;
using CtrlAltDaze.Editor.ViewModels.Config;
using CtrlAltDaze.Editor.ViewModels.Inspector;
using CtrlAltDaze.Ipc;

namespace CtrlAltDaze.Editor.ViewModels.Tests;

/// <summary>T32.2, D-195: the "Only if" window of a step, a Wait and the flow, "Check now", and the clash warnings.</summary>
public sealed class ConditionsWindowTests : IDisposable
{
    private const string Yaml = """
        version: 1
        flows:
          f:
            name: Evening
            triggers:
              - { on: session.away, onlyIf: [ { step: pc.idle, with: { for: 5m } } ] }
            nodes:
              - { id: vol, step: audio.setVolume, with: { percent: 30 } }
              - { id: until, step: wait, with: { mode: until, limit: 2m } }
              - { id: next, step: notify, with: { text: Hi }, after: [vol] }
        """;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "CtrlAltDaze.Tests-" + Guid.NewGuid().ToString("N"));
    private readonly ManualTime _time = new();
    private readonly FakeEngine _engine = new() { IsRunning = true };
    private readonly ConfigSession _session;
    private readonly FlowCanvasViewModel _canvas;
    private readonly InspectorViewModel _inspector;

    public ConditionsWindowTests()
    {
        Directory.CreateDirectory(_folder);
        var path = Path.Combine(_folder, "config.yaml");
        File.WriteAllText(path, Yaml);
        _session = new ConfigSession(new ConfigStore(path, Path.Combine(_folder, "backups"), _time), _time, action => action());
        _session.Load();
        _canvas = new FlowCanvasViewModel(_session, "f");
        _inspector = new InspectorViewModel(_session, _canvas, _engine, action => action(), _ => true);
    }

    public void Dispose()
    {
        _inspector.Dispose();
        _canvas.Dispose();
        _session.Dispose();
        _time.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private static int Way(string step) => ConditionsEditorTests.Way(step);

    private StepNode Step(string id) => (StepNode)_canvas.Flow!.FindNode(id)!;

    private ConditionsViewModel OpenStep(params string[] checks)
    {
        _canvas.Select("vol");
        Assert.NotNull(_inspector.OpenConditions(_inspector.StepConditions));
        foreach (var check in checks)
            _inspector.StepConditions.Add(Way(check));
        return _inspector.StepConditions;
    }

    /// <summary>The engine's answer to a test: yes, no, or it couldn't tell.</summary>
    private static PipeMessage Says(PipeRequest request, bool? state, string words) => new()
    {
        Ok = true, State = state,
        Run = new RunRecord(Guid.NewGuid(), "test:f", "Evening", "Test", DateTimeOffset.UnixEpoch, TimeSpan.Zero, FlowOutcome.Succeeded,
            [new NodeResult(request.Node!, state == true ? NodeOutcome.Succeeded : NodeOutcome.Failed, Error: state == true ? null : words) { Summary = state == true ? words : null }]),
    };

    // ---- The window ----

    [Fact]
    public void ATimeThatCannotBeReadTurnsDoneOff()
    {
        var list = OpenStep("pc.idle");
        var window = _inspector.Window!;
        var time = list.Rows[0].ShownFields.First(f => f.IsTime);
        Assert.True(window.CanFinish);
        time.Text = "abc";
        Assert.True(time.HasError);
        Assert.False(window.CanFinish);
        time.Text = "7m";
        Assert.True(window.CanFinish);
    }

    [Fact]
    public void ATimeOfAStartsConditionThatCannotBeReadTurnsDoneOff()
    {
        _canvas.ClearSelection();
        Assert.NotNull(_inspector.OpenStart(_inspector.StartRows[0]));
        var window = _inspector.Window!;
        var time = _inspector.Start!.Row!.Conditions.Rows[0].ShownFields.First(f => f.IsTime);
        Assert.True(window.CanFinish);
        time.Text = "abc";
        Assert.False(window.CanFinish);
        time.Text = "7m";
        Assert.True(window.CanFinish);
    }

    /// <summary>A mistake the flow already had in one way to start is not another one's.</summary>
    [Fact]
    public void AMistakeInOneWayToStartLeavesTheOthersDoneOn()
    {
        _canvas.ClearSelection();
        _inspector.OpenStart(_inspector.StartRows[0]);
        _inspector.Start!.Row!.Conditions.Rows[0].ShownFields.First(f => f.IsTime).Text = "abc";
        _inspector.Window!.Keep();

        var window = _inspector.OpenStart()!;
        _inspector.Start!.Query = "22:30";
        _inspector.Start.PickFirst();
        Assert.True(window.CanFinish);
    }

    [Fact]
    public void WhatIsOnlyMissingLeavesDoneOn()
    {
        OpenStep("file.check");
        Assert.True(_inspector.Window!.CanFinish);
    }

    [Fact]
    public void ANumberIsSaidWithWhatItCounts()
    {
        OpenStep("file.space");
        Assert.Contains("10 GB", _inspector.Window!.Sentence);
    }

    [Fact]
    public void AStepsConditionsAreOneUndoOrNone()
    {
        var before = _canvas.Flow;
        OpenStep("power.source", "network.wifi");
        Assert.Equal("Runs only if plugged in and Wi-Fi: connected.", _inspector.Window!.Sentence);
        Assert.Contains("skipped", _inspector.Window.SentenceNote);
        _inspector.Window.Cancel();
        Assert.Equal(before, _canvas.Flow);
        Assert.False(_canvas.CanUndo);

        OpenStep("power.source", "network.wifi");
        Assert.True(_inspector.Window!.Done());
        Assert.Null(_inspector.Window);
        Assert.Equal(2, Step("vol").OnlyIf.Count);
        _canvas.Undo();
        Assert.Equal(before, _canvas.Flow);
    }

    [Fact]
    public void AWaitAndTheFlowUseTheSameWindow()
    {
        _canvas.Select("until");
        Assert.Equal(("Nothing yet", "Add a condition to wait for."), (_inspector.UntilRow.Value, _inspector.UntilRow.Problem));
        Assert.Null(_inspector.OpenConditions(_inspector.FlowConditions)); // not on the panel now
        var window = _inspector.OpenConditions(_inspector.UntilConditions)!;
        Assert.Equal("Until", window.Title);
        _inspector.UntilConditions.Add(Way("power.source"));
        Assert.Equal("Waits until plugged in, for up to 2 minutes.", window.Sentence);
        window.Done();
        Assert.Equal(("Plugged in", ""), (_inspector.UntilRow.Value, _inspector.UntilRow.Problem));
        Assert.Single(Step("until").Until);

        _canvas.ClearSelection();
        Assert.Equal(("Always", true), (_inspector.FlowOnlyIfRow.Value, _inspector.FlowOnlyIfRow.IsDefault));
        window = _inspector.OpenConditions(_inspector.FlowConditions)!;
        Assert.Equal(("Only run if", "Evening", "Starts every time."), (window.Title, window.Subject, window.Sentence));
        _inspector.FlowConditions.Add(Way("power.source"));
        Assert.Equal("Starts only if plugged in.", window.Sentence);
        _inspector.FlowOnlyIfByHand = true;
        Assert.Contains("start it yourself", window.SentenceNote);
        window.Done();
        Assert.Equal("Plugged in · also when you start it yourself", _inspector.FlowOnlyIfRow.Value);
    }

    [Fact]
    public void OneConditionIsOpenAtATimeAndANewOneOpens()
    {
        var list = OpenStep("power.source", "network.wifi", "pc.locked");
        Assert.Equal([false, false, true], list.Rows.Select(r => r.IsOpen));

        list.Rows[1].IsOpen = true;
        Assert.Equal([false, true, false], list.Rows.Select(r => r.IsOpen));

        list.Remove(0); // the open one moves up
        Assert.Equal([true, false], list.Rows.Select(r => r.IsOpen));
        Assert.Equal(["network.wifi", "pc.locked"], list.Rows.Select(r => r.Check.Step));
        list.Rows[0].IsOpen = false;
        Assert.DoesNotContain(list.Rows, r => r.IsOpen);
    }

    [Fact]
    public void TheSearchFindsChecksOnly()
    {
        Assert.Equal(ConditionsViewModel.Choices, ConditionsViewModel.Search("").Select(i => i.Title));
        Assert.Equal("The battery level", ConditionsViewModel.Search("battery lev")[0].Title);
        Assert.Empty(ConditionsViewModel.Search("telegram"));

        var list = OpenStep();
        list.Add(ConditionsViewModel.Search("wi-fi")[0]);
        Assert.Equal("network.wifi", Assert.Single(Step("vol").OnlyIf).Step);
    }

    [Fact]
    public void WhatIsTypedCountsBeforeTheBoxIsLeft()
    {
        var percent = OpenStep("power.battery").Rows[0].ShownFields.Single(f => f.Name == "percent");
        percent.TakeTyped("250");
        Assert.Equal("100", ((ScalarParam)Step("vol").OnlyIf[0].With["percent"]).Text);
        percent.TakeTyped("x");
        Assert.Equal("100", ((ScalarParam)Step("vol").OnlyIf[0].With["percent"]).Text);
    }

    // ---- Check now ----

    [Fact]
    public async Task CheckNowAsksEachConditionOnceAndOnlyWhenAsked()
    {
        var list = OpenStep("power.source", "power.battery", "network.wifi");
        list.Rows[2].ShownFields.Single(f => f.Name == "network").Text = "Home";
        Assert.DoesNotContain(_engine.Requests, r => r.Op == Ops.TestStep);
        _engine.Answer = r => r.Op != Ops.TestStep ? new PipeMessage { Ok = true }
            : r.Node switch { "if1" => Says(r, true, "Plugged in"), "if2" => Says(r, false, "The battery is at 12%"), _ => Says(r, null, "Windows didn't say.") };

        await list.CheckNowCommand.ExecuteAsync(null);

        Assert.Equal(["Now: yes. Plugged in", "Now: no. The battery is at 12%", "Now: can't tell. Windows didn't say."], list.Rows.Select(r => r.Now));
        Assert.Equal("Not all of them are true now.", list.CheckNote);
        var asked = _engine.Requests.Where(r => r.Op == Ops.TestStep).ToList();
        Assert.Equal(["if1", "if2", "if3"], asked.Select(r => r.Node));
        var sent = ConfigYaml.Load(asked[2].Config!);
        Assert.Equal("network.wifi", Assert.IsType<StepNode>(Assert.Single(Assert.Single(sent.Config!.Flows).Nodes)).Step);

        // An answer goes with its condition, and is old once that changes.
        list.Remove(0);
        Assert.Equal(["Now: no. The battery is at 12%", "Now: can't tell. Windows didn't say."], list.Rows.Select(r => r.Now));
        list.Rows[0].ShownFields.Single(f => f.Name == "percent").Number = 10;
        Assert.False(list.Rows[0].HasNow);
        Assert.True(list.Rows[1].HasNow);
        Assert.Equal(3, _engine.Requests.Count(r => r.Op == Ops.TestStep));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhatWasFoundInAllGoesWhenOneIsAddedOrChanged(bool add)
    {
        var list = OpenStep("power.source", "power.battery");
        _engine.Answer = r => Says(r, true, "Yes");
        await list.CheckNowCommand.ExecuteAsync(null);
        Assert.Equal("All of them are true now.", list.CheckNote);

        if (add)
            list.Add(Way("network.wifi"));
        else
            list.Rows[1].ShownFields.Single(f => f.Name == "percent").Number = 10;

        Assert.True(list.Rows[0].HasNow);
        Assert.False(list.HasCheckNote);
    }

    [Fact]
    public async Task ChangedWhileItAsksSaysNothingOfAll()
    {
        var list = OpenStep("power.battery", "power.source");
        _engine.Answer = r =>
        {
            if (r.Op == Ops.TestStep && r.Node == "if2")
                list.Rows[0].ShownFields.Single(f => f.Name == "percent").Number = 10;
            return Says(r, true, "Yes");
        };

        await list.CheckNowCommand.ExecuteAsync(null);

        Assert.False(list.HasCheckNote);
    }

    [Fact]
    public async Task WhatOnlyARunKnowsIsntAsked()
    {
        var list = OpenStep("value.check", "file.check");
        list.Rows[0].ShownFields[0].Text = "{next.error}";
        _engine.Answer = r => Says(r, true, "Yes");

        await list.CheckNowCommand.ExecuteAsync(null);

        Assert.DoesNotContain(_engine.Requests, r => r.Op == Ops.TestStep);
        Assert.Contains("can't tell", list.Rows[1].Now); // no file chosen yet
        Assert.Equal("Not all of them can be told now.", list.CheckNote);
    }

    [Fact]
    public async Task AValueOfAnEarlierStepIsKnownWhenTheFlowRuns()
    {
        _canvas.Select("next");
        _inspector.OpenConditions(_inspector.StepConditions);
        var list = _inspector.StepConditions;
        list.Add(Way("file.check"));
        list.Rows[0].ShownFields.Single(f => f.Name == "path").Text = @"C:\{vol.percent}.txt";
        Assert.False(list.Rows[0].HasMistake);

        await list.CheckNowCommand.ExecuteAsync(null);

        Assert.Equal("Known when the flow runs.", list.Rows[0].Now);
    }

    [Fact]
    public void WithoutTheEngineCheckNowIsOffAndSaysWhy()
    {
        var list = OpenStep("power.source");
        Assert.True(list.CheckNowCommand.CanExecute(null));
        _engine.SetRunning(false);
        Assert.False(list.CheckNowCommand.CanExecute(null));
        Assert.Contains("engine isn't running", list.CheckNote);
        _engine.SetRunning(true);
        Assert.True(list.CheckNowCommand.CanExecute(null));
        Assert.False(list.HasCheckNote);
    }

    // ---- Clashes ----

    [Fact]
    public void SteppingAwayWithFiveIdleMinutesWarnsOnTheRowAndItsFixClearsIt()
    {
        _canvas.ClearSelection();
        var row = Assert.Single(_inspector.Triggers);
        Assert.StartsWith("This may never start the flow. Windows usually says you stepped away after about 4 minutes", row.Warning);
        var condition = Assert.Single(row.Conditions.Rows);
        Assert.Equal((row.Warning, "Use 3 minutes"), (condition.Warning, condition.FixText));

        condition.FixCommand.Execute(null);

        Assert.False(Assert.Single(_inspector.Triggers).Warning.Length > 0);
        Assert.Equal("3m", ((ScalarParam)_canvas.Flow!.Triggers[0].OnlyIf[0].With["for"]).Text);
        Assert.DoesNotContain(_session.Problems, p => p.Path.Contains("triggers", StringComparison.Ordinal)); // a warning of the editor's, never the file's
    }

    [Fact]
    public void TheFlowsOwnConditionWarnsOnItsRowAndInTheWindow()
    {
        _canvas.ClearSelection();
        _inspector.OpenConditions(_inspector.FlowConditions);
        _inspector.FlowConditions.Add(Way("pc.idle"));

        Assert.StartsWith("“When you step away” may never start this flow.", _inspector.FlowConditions.Rows[0].Warning);
        Assert.Equal(_inspector.FlowConditions.Rows[0].Warning, _inspector.FlowOnlyIfRow.Warning);
        Assert.Contains("Warning: ", _inspector.FlowOnlyIfRow.AutomationName);

        _inspector.Window!.Cancel();
        Assert.False(_inspector.FlowOnlyIfRow.HasWarning);
    }
}
