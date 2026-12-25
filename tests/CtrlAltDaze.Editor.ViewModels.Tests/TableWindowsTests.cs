using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Core.Validation;
using CtrlAltDaze.Editor.ViewModels.Canvas;
using CtrlAltDaze.Editor.ViewModels.Config;
using CtrlAltDaze.Editor.ViewModels.Inspector;
using CtrlAltDaze.Ipc;

namespace CtrlAltDaze.Editor.ViewModels.Tests;

/// <summary>T32.4, D-197: the windows "Answers", "Inputs" and "Values it gives back", and the table of answers two of them share.</summary>
public sealed class TableWindowsTests : IDisposable
{
    private const string Yaml = """
        version: 1
        library:
          audio:
            technics: { match: Technics }
            sony: { match: Sony }
        flows:
          other: { name: Movie night, nodes: [{ id: say, step: notify, with: { text: Hi } }] }
          f:
            name: Quiet evening
            inputs:
              long: { kind: text, name: How long, default: 1h, ask: true, onTimeout: use-default, choices: ["1 hour =  1h", "2 hours = 2h", "a = b = a = b"] }
              output: { kind: audio, name: Headphones, default: technics }
              word: { kind: text, name: Word, default: Hi }
            outputs: { device: "{ask.answer}" }
            nodes:
              - { id: ask, name: How long, step: prompt.ask, with: { question: "Quiet for?", mode: choose, choices: ["1 hour =  1h", "2 hours = 2h", "Not today"], timeout: 1m, onTimeout: use-default, default: 1h } }
              - { id: timer, name: Timer, step: notify, with: { text: "{$long}" }, after: [ask] }
              - { id: say, name: Say no, step: notify, with: { text: Fine }, after: [{ id: ask, answer: Not today }] }
              - { id: sure, name: Sure, step: prompt.ask, with: { question: "Sure?" } }
              - { id: menu, name: Run one, step: menu.show, with: { items: [other] } }
              - { id: set, step: audio.setDefault, with: { device: $output } }
        """;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "CtrlAltDaze.Tests-" + Guid.NewGuid().ToString("N"));
    private readonly ManualTime _time = new();
    private readonly FakeEngine _engine = new() { IsRunning = true };
    private readonly ConfigSession _session;
    private readonly FlowCanvasViewModel _canvas;
    private readonly InspectorViewModel _inspector;

    public TableWindowsTests()
    {
        Directory.CreateDirectory(_folder);
        var path = Path.Combine(_folder, "config.yaml");
        File.WriteAllText(path, Yaml);
        _engine.Answer = _ => new PipeMessage { Ok = true };
        _session = new ConfigSession(new ConfigStore(path, Path.Combine(_folder, "backups"), _time), _time, action => action());
        _session.Load();
        Assert.DoesNotContain(_session.Problems, p => p.Severity == Severity.Error);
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

    private StepNode Ask => (StepNode)_canvas.Flow!.FindNode("ask")!;

    private string[] Written => [.. ((ListParam)Ask.With["choices"]).Items.Cast<ScalarParam>().Select(i => i.Text)];

    private FlowInput Long => _canvas.Flow!.Inputs["long"];

    private AnswerTableViewModel OpenAsk()
    {
        _canvas.Select("ask");
        Assert.NotNull(_inspector.OpenAnswers());
        return _inspector.Answers;
    }

    // ---- Answers ----

    [Fact]
    public void TheRowAndTheWindowSayWhatIsAsked()
    {
        var table = OpenAsk();

        Assert.Equal(("1 hour, 2 hours, Not today", false), (_inspector.AnswersRow.Value, _inspector.AnswersRow.IsDefault));
        Assert.Equal("Asks “Quiet for?” with 3 answers.", _inspector.Window!.Sentence);
        Assert.Equal("After 1 minute without an answer it uses 1 hour.", _inspector.Window.SentenceNote);
        Assert.Equal(["Same as the others", "Same as the others", "Say no"], table.Rows.Select(r => r.Runs));
        Assert.Equal([("1 hour", true), ("2 hours", false), ("Not today", false)], _inspector.AnswersLook.Select(l => (l.Text, l.IsFirst)));
        Assert.True(table.ShowsRuns);
    }

    [Theory]
    [InlineData("sure", "Asks “Sure?” with Yes or No.", 2)]
    [InlineData("menu", "Shows a menu of 1 flow.", 0)]
    public void GivenAnswersOnlySayWhatTheyRun(string step, string sentence, int look)
    {
        _canvas.Select(step);
        Assert.NotNull(_inspector.OpenAnswers());

        Assert.Equal(sentence, _inspector.Window!.Sentence);
        Assert.False(_inspector.Answers.CanWrite);
        Assert.False(_inspector.Answers.AddCommand.CanExecute(null));
        Assert.All(_inspector.Answers.Rows, r => Assert.True(r.OffersRun));
        Assert.Equal(look, _inspector.AnswersLook.Count);
    }

    [Fact]
    public void OnlyAStepThatAsksOpensIt()
    {
        _canvas.Select("timer");
        Assert.Null(_inspector.OpenAnswers());
        Assert.False(_canvas.IsWindowOpen);
    }

    [Fact]
    public void AddingWordingAndAStepAreOneUndoOrNone()
    {
        var before = _canvas.Flow;
        void Change()
        {
            var table = OpenAsk();
            table.AddCommand.Execute(null);
            (table.Rows[3].Text, table.Rows[3].Gives) = ("Until morning", "8h");
            Assert.NotNull(_inspector.AddAnswerStep(table.Rows[3], "notify"));
            Assert.Equal("ask", _inspector.NodeId); // the window's own step stays
            Assert.StartsWith("Show", table.Rows[3].Runs);
        }

        Change();
        _inspector.Window!.Cancel();
        Assert.Equal(before, _canvas.Flow);
        Assert.False(_canvas.CanUndo);

        Change();
        Assert.True(_inspector.Window!.Done());
        Assert.Equal("Until morning = 8h", Written[3]);
        _canvas.Undo();
        Assert.Equal(before, _canvas.Flow);
        Assert.False(_canvas.CanUndo);
    }

    /// <summary>The file's own spelling stays for every answer that isn't touched.</summary>
    [Fact]
    public void LookingWritesNothingAndAnEditOnlyItsOwnAnswer()
    {
        var before = _canvas.Flow;
        OpenAsk();
        Assert.True(_inspector.Window!.Done());
        _canvas.ClearSelection();
        Assert.NotNull(_inspector.OpenInputs());
        foreach (var input in _inspector.Inputs)
            _inspector.SelectedInput = input;
        Assert.True(_inspector.Window!.Done());
        Assert.Equal(before, _canvas.Flow);
        Assert.False(_canvas.HasChanges);

        OpenAsk().Rows[1].Gives = "120m";
        Assert.Equal(["1 hour =  1h", "2 hours = 120m", "Not today"], Written);
    }

    [Fact]
    public void RowsMoveAnyDistanceAndStopAtTheEnds()
    {
        var table = OpenAsk();
        var rows = table.Rows.ToList();

        Assert.Equal(2, table.Move(table.Rows[0], 5));
        Assert.Equal(["2 hours = 2h", "Not today", "1 hour =  1h"], Written);
        Assert.Equal(2, table.Move(table.Rows[2], 1));
        Assert.Equal(1, table.Move(table.Rows[2], -1));
        Assert.Equal(["2 hours = 2h", "1 hour =  1h", "Not today"], Written);
        Assert.Equal(rows, table.Rows); // filled again in place, so the focus has where to stay
    }

    [Theory]
    [InlineData("1h", "60m", "60m")]
    [InlineData("1 hour", "60m", "1 hour")]
    [InlineData("2h", "60m", "2h")]
    public void TheDefaultFollowsTheAnswerItNames(string usual, string gives, string then)
    {
        _canvas.Edit(f => f with { Nodes = [.. f.Nodes.Select(n => n is StepNode { Id: "ask" } s ? s with { With = new(s.With.Select(e => e.Key == "default" ? new("default", (ParamValue)usual) : e)) } : n)] });

        OpenAsk().Rows[0].Gives = gives;

        Assert.Equal(new ScalarParam(then), Ask.With["default"]);
    }

    [Fact]
    public void ADefaultGivenByItsWordsFollowsThem()
    {
        Assert.Equal("One", InspectorViewModel.Follow("1 hour", new("1 hour", "1h"), new("One", "1h"), shared: false));
        Assert.Equal("1h", InspectorViewModel.Follow("1h", new("1 hour", "1h"), new("1 hour", "60m"), shared: true));
        Assert.Equal("1h", InspectorViewModel.Follow("1h", new("1 hour", "1h"), new("", ""), shared: false));
    }

    // ---- Inputs ----

    [Fact]
    public void TheInputsRowNamesEachWithWhatItUses()
    {
        Assert.Equal("How long: asks, 1 hour if nobody answers · Headphones: Technics · Word: Hi", _inspector.InputsRow.Value);
        Assert.Equal(["Text, asks", "Audio device · Technics", "Text · Hi"], _inspector.Inputs.Select(i => i.Summary));
    }

    [Fact]
    public void TheSentenceIsAboutTheSelectedInput()
    {
        var window = _inspector.OpenInputs()!;
        Assert.Equal("How long", _inspector.SelectedInput!.Label);
        Assert.Equal("When this flow runs it asks for “How long” with 3 answers, and uses 1 hour if nobody answers for 30 seconds.", window.Sentence);

        _inspector.SelectedInput.OnTimeoutIndex = 0;
        Assert.Equal("When this flow runs it asks for “How long” with 3 answers.", window.Sentence);
        Assert.Contains("stops when a schedule", window.SentenceNote);

        _inspector.SelectedInput = _inspector.Inputs[1];
        Assert.Equal("Steps get Technics as “Headphones”, unless what runs this flow gives another one.", window.Sentence);
    }

    [Fact]
    public void ATextInputsAnswersUseTheSameTableWithoutWhatTheyRun()
    {
        _inspector.OpenInputs();
        var input = _inspector.SelectedInput!;
        Assert.Equal([("1 hour", "1h"), ("2 hours", "2h"), ("a = b", "")], input.Answers.Rows.Select(r => (r.Text, r.Gives)));
        Assert.All(input.Answers.Rows, r => Assert.False(r.OffersRun || r.ExplainsRun));

        input.Answers.Rows[0].Gives = "60m";
        Assert.Equal(("1 hour = 60m", "60m"), (Long.Choices[0], Long.Default)); // the default follows
        input.Answers.Move(input.Answers.Rows[2], -2);
        Assert.Equal(["a = b = a = b", "1 hour = 60m", "2 hours = 2h"], Long.Choices);
        Assert.Equal(1, input.DefaultIndex);
        input.DefaultIndex = 2;
        Assert.Equal("2h", Long.Default);
        input.Answers.Remove(input.Answers.Rows[2]);
        Assert.Equal("2h (not one of the answers)", input.DefaultOptions[input.DefaultIndex]);
        Assert.Contains("make that one of its answers", input.Error);
        _inspector.Window!.Done();
        _canvas.Undo();
        Assert.False(_canvas.CanUndo);
    }

    [Fact]
    public void ADefaultIsTypedOnlyWhileThereAreNoAnswers()
    {
        var word = _inspector.Inputs[2];
        Assert.True(word is { TypesDefault: true, PicksDefault: false, ShowsAnswers: false });
        word.Ask = true;
        Assert.True(word.ShowsAnswers);
        word.Answers.AddCommand.Execute(null);
        Assert.True(word is { TypesDefault: false, PicksDefault: true });
    }

    [Fact]
    public void ANewInputIsSelectedAndARemovedOneGivesItsPlaceToTheNext()
    {
        _inspector.OpenInputs();
        _inspector.AddInputCommand.Execute(null);
        Assert.Equal("audio", _inspector.SelectedInput!.Name);

        _inspector.SelectedInput = _inspector.Inputs[1];
        _inspector.SelectedInput.Remove();

        Assert.Equal("word", _inspector.SelectedInput!.Name);
        Assert.Equal("Steps that used Headphones now use Technics.", _inspector.InputTip);
        while (_inspector.SelectedInput is { } input)
            input.Remove();
        Assert.Equal("Takes nothing from outside.", _inspector.Window!.Sentence);
        _inspector.Window.Cancel();
        Assert.Equal(3, _inspector.Inputs.Count);
    }

    // ---- Values it gives back ----

    [Fact]
    public void ARenamedValueKeepsItsRowAndTheWindowIsOneUndo()
    {
        var window = _inspector.OpenOutputs()!;
        Assert.Equal("Gives back device.", window.Sentence);
        var row = _inspector.Outputs[0];

        row.EditName = "length";
        row.Text = "Long";

        Assert.Same(row, _inspector.Outputs.Single());
        Assert.Equal("Name of the value length", row.NameBoxName);
        Assert.Equal("Long", _canvas.Flow!.Outputs["length"]);
        Assert.True(window.Done());
        _canvas.Undo();
        Assert.Equal("device", _inspector.Outputs.Single().Name);
        Assert.False(_canvas.CanUndo);
    }

    [Fact]
    public void AnInputWithAnswersCanHaveNoDefault()
    {
        Assert.NotNull(_inspector.OpenInputs());
        var input = _inspector.Inputs.Single(i => i.Name == "long");
        Assert.True(input.PicksDefault);

        input.DefaultIndex = input.DefaultOptions.ToList().IndexOf("Nothing");

        Assert.Equal("", Long.Default);
        Assert.Equal("Nothing", input.DefaultOptions[input.DefaultIndex]);
        input.DefaultIndex = 0;
        Assert.Equal("1h", Long.Default);
        Assert.Equal(0, input.DefaultIndex);
    }
}
