using CtrlAltDaze.Core.Layout;
using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Core.Validation;
using CtrlAltDaze.Editor.ViewModels.Canvas;
using CtrlAltDaze.Editor.ViewModels.Config;
using CtrlAltDaze.Editor.ViewModels.Inspector;
using CtrlAltDaze.Ipc;

namespace CtrlAltDaze.Editor.ViewModels.Tests;

/// <summary>D-173: the "Answers" section, and links that say which answer they are for.</summary>
public sealed class AnswerLinksEditorTests : IDisposable
{
    private const string Yaml = """
        version: 1
        library:
          audio:
            technics: { match: Technics }
            sony: { match: Sony }
        flows:
          other:
            name: Movie night
            nodes: [{ id: say, step: notify, with: { text: Hi } }]
          sleep:
            name: Sleep menu
            nodes:
              - { id: ask, name: How long, step: prompt.ask, with: { question: "Sleep in?", mode: choose, choices: ["1 hour = 1h", "2 hours = 2h", "Not today"] } }
              - { id: timer, name: Timer, step: power.control, with: { action: sleep, after: "{ask.answer}" }, after: [ask] }
              - { id: say, name: Say no, step: notify, with: { text: Fine }, after: [{ id: ask, answer: Not today }] }
              - { id: sure, name: Sure, step: prompt.ask, with: { question: "Sure?" } }
              - { id: yes, name: Go, step: notify, with: { text: Go }, after: [sure] }
              - { id: pick, name: Speakers, step: prompt.pick, with: { kind: audio } }
              - { id: menu, name: Run one, step: menu.show, with: { items: [other] } }
              - { id: loose, name: Loose, step: notify, with: { text: Loose } }
        """;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "CtrlAltDaze.Tests-" + Guid.NewGuid().ToString("N"));
    private readonly ManualTime _time = new();
    private readonly ConfigSession _session;
    private readonly FakeEngine _engine = new() { IsRunning = true };
    private readonly FlowCanvasViewModel _canvas;
    private readonly InspectorViewModel _inspector;

    public AnswerLinksEditorTests()
    {
        Directory.CreateDirectory(_folder);
        var path = Path.Combine(_folder, "config.yaml");
        File.WriteAllText(path, Yaml);
        _session = new ConfigSession(new ConfigStore(path, Path.Combine(_folder, "backups"), _time), _time, action => action());
        _session.Load();
        Assert.DoesNotContain(_session.Problems, p => p.Severity == Severity.Error);
        _engine.Answer = _ => new PipeMessage { Ok = true };
        _canvas = new FlowCanvasViewModel(_session, "sleep");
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

    private StepNode Step(string id) => (StepNode)_canvas.Flow!.FindNode(id)!;

    private Edge Link(string from, string to) => _canvas.Flow!.FindNode(to)!.After.Single(e => e.From == from);

    private CanvasEdgeViewModel Line(string from, string to) => _canvas.Edges.Single(e => e.From == from && e.To == to);

    private string[] Written() => [.. ((ListParam)Step("ask").With["choices"]).Items.Cast<ScalarParam>().Select(i => i.Text)];

    [Fact]
    public void AnAsksOwnAnswersAreRowsWithWhatTheyGiveAndRun()
    {
        _canvas.Select("ask");

        Assert.True(_inspector.HasAnswers);
        Assert.True(_inspector.Answers.CanWrite);
        Assert.Equal([("1 hour", "1h"), ("2 hours", "2h"), ("Not today", "")], _inspector.Answers.Rows.Select(a => (a.Text, a.Gives)));
        Assert.Equal("Runs Timer, like any other answer", _inspector.Answers.Rows[0].Does);
        Assert.Equal("Runs Say no", _inspector.Answers.Rows[2].Does);
        Assert.All(_inspector.Answers.Rows, a => Assert.True(a.CanEdit && a.CanRun));
    }

    [Theory]
    [InlineData("sure", new[] { "Yes", "No" })]
    [InlineData("pick", new[] { "Technics", "Sony" })]
    [InlineData("menu", new[] { "Movie night" })]
    public void EveryStepThatAsksShowsItsAnswers(string step, string[] answers)
    {
        _canvas.Select(step);

        Assert.True(_inspector.HasAnswers);
        Assert.False(_inspector.Answers.CanWrite);
        Assert.Equal(answers, _inspector.Answers.Rows.Select(a => a.Text), StringComparer.OrdinalIgnoreCase);
        Assert.All(_inspector.Answers.Rows, a => Assert.True(a.CanRun && !a.CanEdit));
    }

    [Fact]
    public void AStepThatDoesNotAskHasNoAnswers()
    {
        _canvas.Select("ask");
        _canvas.Select("loose");

        Assert.False(_inspector.HasAnswers);
        Assert.Empty(_inspector.Answers.Rows);
    }

    [Fact]
    public void NoSaysItEndsTheStepUntilALinkIsForIt()
    {
        _canvas.Select("sure");
        Assert.Equal("Ends the step as failed", _inspector.Answers.Rows[1].Does);

        Assert.Equal(ConnectRefusal.None, _inspector.LinkAnswer(_inspector.Answers.Rows[1], "loose"));

        Assert.Equal("Runs Loose", _inspector.Answers.Rows[1].Does);
        Assert.Equal(["Yes", "No"], new[] { Line("sure", "yes").Chip, Line("sure", "loose").Chip });
    }

    [Fact]
    public void LinksFollowAnAnswersNewValueInOneUndo()
    {
        _canvas.Select("ask");

        _inspector.Answers.Rows[2].Gives = "never";

        Assert.Equal("Not today = never", Written()[2]);
        Assert.Equal(["never"], Link("ask", "say").Answers);
        Assert.Equal("Not today", Line("ask", "say").Chip);
        _canvas.Undo();
        Assert.Equal("Not today", Written()[2]);
        Assert.Equal(["Not today"], Link("ask", "say").Answers);
    }

    [Fact]
    public void AnswersAreAddedMovedAndRemoved()
    {
        _canvas.Select("ask");
        var focus = -1;
        _inspector.Answers.Added += i => focus = i;

        _inspector.Answers.AddCommand.Execute(null);
        Assert.Equal(3, focus);
        Assert.Equal("Answer 4", _inspector.Answers.Rows[3].Text);

        _inspector.Answers.Move(_inspector.Answers.Rows[3], -1);
        Assert.Equal(["1 hour = 1h", "2 hours = 2h", "Answer 4", "Not today"], Written());
        _inspector.Answers.Move(_inspector.Answers.Rows[0], -1);
        Assert.Equal("1 hour = 1h", Written()[0]);

        _inspector.Answers.Remove(_inspector.Answers.Rows[2]);
        Assert.Equal(["1 hour = 1h", "2 hours = 2h", "Not today"], Written());
    }

    /// <summary>Dropping the answer's link would make its steps run for every answer.</summary>
    [Fact]
    public void ARemovedAnswerKeepsItsLinkAndSaysSo()
    {
        _canvas.Select("ask");

        _inspector.Answers.Remove(_inspector.Answers.Rows[2]);

        Assert.Equal(["Not today"], Link("ask", "say").Answers);
        Assert.Contains(_session.Problems, p => p.Message.Contains("Not today", StringComparison.Ordinal));
    }

    [Fact]
    public void AnAnswerGetsANewStepOfItsOwn()
    {
        _canvas.Select("ask");

        var added = _inspector.AddAnswerStep(_inspector.Answers.Rows[0], "notify");

        Assert.NotNull(added);
        Assert.Equal(["1h"], Link("ask", added).Answers);
        Assert.Equal(added, _inspector.NodeId);
        Assert.Equal(("1 hour", "2 hours"), (Line("ask", added).Chip, Line("ask", "timer").Chip)); // one answer is left: it is named
        _canvas.Undo();
        Assert.Null(_canvas.Flow!.FindNode(added));
    }

    [Fact]
    public void AStepCanRunForSeveralAnswers()
    {
        _canvas.Select("ask");
        Assert.DoesNotContain(_inspector.AnswerTargets(_inspector.Answers.Rows[2]), t => t.Id == "say");
        Assert.Contains(_inspector.AnswerTargets(_inspector.Answers.Rows[0]), t => t.Id == "say");

        _inspector.LinkAnswer(_inspector.Answers.Rows[0], "say");

        Assert.Equal(["1h", "Not today"], Link("ask", "say").Answers.Order());
        Assert.Contains(" or ", Line("ask", "say").Chip, StringComparison.Ordinal);
    }

    [Fact]
    public void TheChipSaysAnyOtherAnswerOnlyWhenAnswersHaveTheirOwnWay()
    {
        Assert.Equal("Any other answer", Line("ask", "timer").Chip);

        _canvas.SetAnswers(Line("ask", "say"), []);

        Assert.Null(Line("ask", "timer").Chip);
        Assert.Null(Line("ask", "say").Chip);
    }

    [Fact]
    public void ConnectionsOfferEachAnswer()
    {
        _canvas.Select("say");
        var link = _inspector.Connections.Single();
        Assert.Equal(["Any other answer", "1 hour", "2 hours", "Not today", "Failure", "Always"], link.Options);
        Assert.Equal(3, link.WhenIndex);

        link.WhenIndex = 1;
        Assert.Equal(["1h"], Link("ask", "say").Answers);

        _inspector.Connections.Single().WhenIndex = 4;
        Assert.Equal((EdgeWhen.Failure, 0), (Link("ask", "say").When, Link("ask", "say").Answers.Count));

        _inspector.Connections.Single().WhenIndex = 0;
        Assert.Equal((EdgeWhen.Success, 0), (Link("ask", "say").When, Link("ask", "say").Answers.Count));
        Assert.Equal("Any answer", _inspector.Connections.Single().Options[0]);
    }

    [Fact]
    public void ALinkFromAPlainStepKeepsItsThreeWords()
    {
        Assert.Equal(ConnectRefusal.None, _canvas.Connect("loose", "yes"));
        _canvas.Select("loose");

        Assert.Equal(ConnectionViewModel.Conditions, _inspector.Connections.Single().Options);
    }

    /// <summary>D-184, the case it came from: an Ask with a step per answer and one for "Any other answer".</summary>
    [Fact]
    public void TheWordsOnALineFitBetweenTheSteps()
    {
        _canvas.Arrange(LayoutShape.LeftToRight);
        _canvas.MeasureChip = text => text == AnswerWords.Other ? 130 : 60;

        var (ask, timer) = (_canvas.Find("ask")!, _canvas.Find("timer")!);
        Assert.Equal(AnswerWords.Other, Line("ask", "timer").Chip);
        Assert.Equal(130 + 2 * EdgeLabels.Stub, timer.X - (ask.X + ask.Width));
        Assert.All(_canvas.Edges.Where(e => e.From == "ask"), e => Assert.True(_canvas.Scene.ChipRoom(e.From, e.To, e.Curve) >= 130));
    }

    [Fact]
    public void AStepMovedCloserCutsTheWords()
    {
        _canvas.Arrange(LayoutShape.LeftToRight);
        _canvas.MeasureChip = _ => 130;
        _canvas.MoveBy(["timer"], -80, 0);

        var line = Line("ask", "timer");
        Assert.InRange(_canvas.Scene.ChipRoom("ask", "timer", line.Curve), EdgeLabels.MinWidth, 129);
    }

    [Fact]
    public void TheStepSearchCanLookThroughSomeStepTypesOnly()
    {
        var some = StepPaletteViewModel.All.Where(i => i.Step is "display.off" or "audio.setVolume" or "android.setVolume").ToList();

        Assert.Equal(some, StepPaletteViewModel.Search(" ", some));
        Assert.Equal(["android.setVolume"], StepPaletteViewModel.Search("android volume", some).Select(i => i.Step));
        Assert.Empty(StepPaletteViewModel.Search("wait", some));
    }
}
