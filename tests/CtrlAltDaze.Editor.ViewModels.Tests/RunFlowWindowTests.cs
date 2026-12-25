using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Core.Validation;
using CtrlAltDaze.Editor.ViewModels.Canvas;
using CtrlAltDaze.Editor.ViewModels.Config;
using CtrlAltDaze.Editor.ViewModels.Inspector;
using CtrlAltDaze.Ipc;

namespace CtrlAltDaze.Editor.ViewModels.Tests;

/// <summary>T32.5, D-198: the windows "Run flow" and "Open larger".</summary>
public sealed class RunFlowWindowTests : IDisposable
{
    private const string Yaml = """
        version: 1
        library:
          audio:
            technics: { match: Technics }
            sony: { match: Sony }
        flows:
          one:
            name: Close one
            inputs:
              how: { kind: audio, name: Say it on, default: sony }
              program: { kind: text, name: Program, default: notepad }
            nodes: [{ id: x, step: process.close, with: { program: "{$program}" } }]
          night: { name: Night, nodes: [{ id: n, step: notify, with: { text: x } }] }
          f:
            name: Many
            nodes:
              - { id: ask, name: Pick, step: prompt.ask, with: { mode: choose, question: "Which?", choices: [Work, Games] } }
              - { id: once, step: flow.run, with: { flow: one }, after: [ask] }
              - { id: start, step: flow.run, with: { flow: one, wait: false }, after: [ask] }
              - { id: each, step: flow.run, with: { flow: one, forEach: [spotify, discord], stopAt: fails, pause: 5s, inputs: { program: "{@item}", how: technics } }, after: [ask] }
              - { id: lines, step: flow.run, with: { flow: one, forEach: ["{ask.answer}"], inputs: { program: "{@item}" } }, after: [ask] }
              - { id: again, step: flow.run, with: { flow: night, repeat: 5, until: fails }, after: [ask] }
              - { id: later, step: flow.run, with: { flow: night, wait: false, after: 2h, warn: false }, after: [ask] }
              - { id: stop, step: flow.run, with: { flow: night, wait: false, after: cancel }, after: [ask] }
              - { id: said, step: flow.run, with: { flow: night, wait: false, after: "{ask.answer}" }, after: [ask] }
              - { id: none, step: flow.run }
              - { id: script, name: Log it, step: script.powershell, with: { script: "one\ntwo\n" } }
              - { id: say, step: text.make, with: { text: "First line\nSecond line" }, after: [ask] }
        """;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "CtrlAltDaze.Tests-" + Guid.NewGuid().ToString("N"));
    private readonly ManualTime _time = new();
    private readonly FakeEngine _engine = new() { IsRunning = true };
    private readonly ConfigSession _session;
    private readonly FlowCanvasViewModel _canvas;
    private readonly InspectorViewModel _inspector;

    public RunFlowWindowTests()
    {
        Directory.CreateDirectory(_folder);
        var path = Path.Combine(_folder, "config.yaml");
        File.WriteAllText(path, Yaml);
        _engine.Answer = _ => new PipeMessage { Ok = true };
        _session = new ConfigSession(new ConfigStore(path, Path.Combine(_folder, "backups"), _time), _time, action => action());
        _session.Load();
        Assert.True(_session.CanEdit, string.Join("; ", _session.Problems));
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

    private StepNode Step(string id) => (StepNode)_canvas.Flow!.FindNode(id)!;

    private string? With(string id, string name) => Step(id).With.TryGetValue(name, out var v) ? v is ScalarParam s ? s.Text : "…" : null;

    private string? Passed(string id, string input) => FlowInputs.Given(Step(id)).GetValueOrDefault(input);

    private ParamFieldViewModel Field(string name) => _inspector.Fields.Single(f => f.Name == name);

    private IEnumerable<string> Shown => _inspector.OftenFields.Select(f => f.Name);

    private IEnumerable<string> Others => _inspector.OftenOthers.Select(f => f.Name);

    private PanelWindowViewModel Open(string id)
    {
        _canvas.Select(id);
        return _inspector.OpenRunFlow()!;
    }

    [Theory]
    [InlineData("once", "Once", "Its defaults", "Runs “Close one” once and waits for it to finish.", "")]
    [InlineData("start", "Once", "Its defaults", "Starts “Close one” once and carries on at once.", "")]
    [InlineData("each", "For each of 2 items, until one fails", "Say it on: Technics · Program: the item", "Runs “Close one” once for each of 2 items, one after another.", "Stops when one fails. Waits 5 seconds between.")]
    [InlineData("lines", "For each line of Answer from Pick", "Program: the item", "Runs “Close one” once for each line of Answer from Pick, one after another.", "Carries on if one fails.")]
    [InlineData("again", "Up to 5 times, until one fails", "Night takes no inputs.", "Runs “Night” up to 5 times, until one fails.", "")]
    [InlineData("later", "In 2 hours", "Night takes no inputs.", "Starts “Night” in 2 hours.", "This flow doesn't wait for it.")]
    [InlineData("stop", "Stops its timer", "Night takes no inputs.", "Stops the timer that would start “Night”.", "Nothing happens if none is set.")]
    [InlineData("said", "After the time Answer from Pick says", "Night takes no inputs.", "Starts “Night” after the time Answer from Pick says.", "This flow doesn't wait for it.")]
    [InlineData("none", "Once", "Choose a flow first.", "Doesn't know which flow to run yet.", "Choose one under Flow.")]
    public void TheRowsAndTheSentenceSayWhatIsSet(string id, string often, string needs, string sentence, string note)
    {
        var window = Open(id);

        Assert.Equal((often, needs), (_inspector.OftenRow.Value, _inspector.NeedsRow.Value));
        Assert.Equal((sentence, note), (window.Sentence, window.SentenceNote));
        Assert.Equal(["flow", "wait"], _inspector.ShownFields.Select(f => f.Name));
        Assert.True(window.CanFinish);
    }

    [Theory]
    [InlineData("once", OftenKind.Once)]
    [InlineData("start", OftenKind.Once)]
    [InlineData("each", OftenKind.Each)]
    [InlineData("again", OftenKind.Repeat)]
    [InlineData("later", OftenKind.Later)]
    public void EachChoiceComesBackAsItWasAfterTryingTheOthers(string id, OftenKind kind)
    {
        var before = _canvas.Flow;
        var window = Open(id);
        Assert.Equal(kind, _inspector.Often);

        foreach (var other in Enum.GetValues<OftenKind>().Append(kind))
            _inspector.ChooseOften(other);

        Assert.Equal(before, _canvas.Flow);
        Assert.False(window.HasChanges);
        Assert.True(window.Done());
        Assert.False(_canvas.CanUndo);
    }

    [Fact]
    public void AChoiceKeepsOnlyItsOwnSettingsAndIsOneUndo()
    {
        var before = _canvas.Flow;
        var window = Open("each");
        Assert.Equal(["forEach", "stopAt", "pause"], Shown);

        _inspector.ChooseOften(OftenKind.Later);
        Assert.Equal(["after", "warn"], Shown);
        Assert.Equal(("false", "30m"), (With("each", "wait"), With("each", "after")));
        _inspector.ChooseOften(OftenKind.Repeat);
        Assert.Equal((null, "3", "5s"), (With("each", "wait"), With("each", "repeat"), With("each", "pause"))); // the pause goes along
        Assert.Equal((null, null, null), (With("each", "after"), With("each", "forEach"), With("each", "stopAt")));
        Assert.Equal((null, "technics"), (Passed("each", "program"), Passed("each", "how"))); // no item without a list
        Assert.DoesNotContain(_session.Problems, p => p.Severity == Severity.Error && p.Path.Contains(".each.", StringComparison.Ordinal));

        Assert.True(window.Done());
        _canvas.Undo();
        Assert.Equal(before, _canvas.Flow);
        Assert.False(_canvas.CanUndo);
    }

    [Fact]
    public void AnInputChangedMeanwhileIsNotOverwrittenByComingBack()
    {
        Open("each");
        _inspector.ChooseOften(OftenKind.Once);
        var program = Field("inputs").CallInputs.Single(c => c.Name == "program");
        program.Text = "steam";

        _inspector.ChooseOften(OftenKind.Each);

        Assert.Equal("steam", Passed("each", "program"));
        Assert.True(FlowEach.IsOn(Step("each")));
    }

    [Fact]
    public void ForEachItemNeedsAListBeforeDone()
    {
        var window = Open("once");
        _inspector.ChooseOften(OftenKind.Each);
        Assert.Equal(["forEach", "stopAt", "pause"], Shown);
        Assert.False(window.CanFinish);
        Assert.Equal("Doesn't know what to run it for yet.", window.Sentence);

        Field("forEach").Text = "spotify";

        Assert.True(window.CanFinish);
        Assert.Equal("Runs “Close one” once for 1 item.", window.Sentence);
        Assert.Equal("{@item}", Passed("once", "program"));
        Field("forEach").Text = "";
        Assert.Equal(OftenKind.Each, _inspector.Often); // still what was chosen
        Assert.False(window.CanFinish);
        window.Cancel();
        Assert.False(_canvas.CanUndo);
    }

    [Fact]
    public void SettingsThatDontGoTogetherAllShowAndStay()
    {
        var later = Step("later");
        _canvas.Edit(f => f with { Nodes = [.. f.Nodes.Select(n => n.Id == "later" ? later with { With = new([.. later.With, new("forEach", new ListParam([new ScalarParam("a")]))]) } : n)] });
        var before = _canvas.Flow;
        _canvas.Select("later");
        Assert.True(_inspector.OftenRow.HasProblem);

        var window = _inspector.OpenRunFlow()!;

        Assert.Equal(OftenKind.Later, _inspector.Often); // it doesn't wait, so that was meant
        Assert.Equal(["after", "warn"], Shown);
        Assert.Equal(["forEach", "stopAt", "pause"], Others);
        _inspector.ChooseOften(OftenKind.Each);
        Assert.False(_inspector.HasOftenOthers);
        Assert.Equal((null, null), (With("later", "after"), With("later", "wait")));
        _inspector.ChooseOften(OftenKind.Later);
        Assert.Equal(before, _canvas.Flow);
        Assert.True(window.Done());
        Assert.Equal(before, _canvas.Flow);
    }

    [Fact]
    public void AWaitThatContradictsTheChoiceShowsWithIt()
    {
        _canvas.Select("each");
        Field("wait").IsOn = false;
        Assert.True(_inspector.OftenRow.HasProblem);

        Open("each");
        Assert.Equal(["wait"], Others);
        Field("wait").IsOn = true;

        Assert.False(_inspector.HasOftenOthers);
        Assert.False(_inspector.OftenRow.HasProblem);
    }

    [Fact]
    public void ATimeThatCantBeReadTurnsDoneOff()
    {
        var window = Open("later");
        Field("after").Text = "nonsense";
        Assert.True(Field("after").HasError);
        Assert.False(window.CanFinish);

        Field("after").Text = "3h";

        Assert.True(window.CanFinish);
    }

    [Fact]
    public void ALaterThatWaitsSaysWhatToTurnOffAndCanStayAsItWas()
    {
        _canvas.Select("later");
        Field("wait").IsOn = true;

        var window = Open("later");

        Assert.Equal((OftenKind.Later, true), (_inspector.Often, window.CanFinish));
        Assert.StartsWith("Turn “Wait for it to finish” off", window.SentenceNote, StringComparison.Ordinal);
        Field("wait").IsOn = false;
        Assert.StartsWith("This flow doesn't wait for it.", window.SentenceNote, StringComparison.Ordinal);
    }

    [Fact]
    public void ClosingTheAppWithAChoiceHalfMadeKeepsTheOneBefore()
    {
        var before = _canvas.Flow;
        var window = Open("later");
        _inspector.ChooseOften(OftenKind.Each); // no list yet

        window.Keep();

        Assert.Equal(before, _canvas.Flow);
        window = Open("each");
        Field("forEach").Text = ""; // the same choice, emptied
        window.Keep();
        Assert.Equal(before, _canvas.Flow);
        window = Open("later");
        _inspector.ChooseOften(OftenKind.Repeat);
        window.Keep();
        Assert.Equal("3", With("later", "repeat"));
    }

    [Fact]
    public void ComingBackAfterAnotherFlowWasPickedPassesNothingItDoesntTake()
    {
        Open("each");
        _inspector.ChooseOften(OftenKind.Once);
        Field("flow").Device = Field("flow").Devices.Single(d => d.Key == "night");

        _inspector.ChooseOften(OftenKind.Each);

        Assert.True(FlowEach.IsOn(Step("each")));
        Assert.Empty(FlowInputs.Given(Step("each")));
    }

    [Fact]
    public void ComingBackKeepsWhatAnotherFlowWasGivenUnderTheSameName()
    {
        _session.Update(c => c with
        {
            Flows = [.. c.Flows, new Flow("other", "Other", [new StepNode("x", "notify") { With = new([new("text", (ParamValue)"x")]) }])
            {
                Inputs = new([KeyValuePair.Create("program", new FlowInput(LibraryKind.Audio, "Program", "sony"))]), // a text in "one"
            }],
        });
        Open("each");
        _inspector.ChooseOften(OftenKind.Once);
        Field("flow").Device = Field("flow").Devices.Single(d => d.Key == "other");
        var program = Field("inputs").CallInputs.Single(c => c.Name == "program");
        program.Device = program.Devices.Single(d => d.Key == "technics");

        _inspector.ChooseOften(OftenKind.Each);

        Assert.Equal("technics", Passed("each", "program"));
    }

    [Fact]
    public void OpenThatFlowKeepsTheEditsAndClosesTheWindowFirst()
    {
        string? opened = null;
        _inspector.OpenFlowRequested += id => opened = _inspector.Window is null ? id : "still open";
        Open("again");
        _inspector.ChooseOften(OftenKind.Each);
        _inspector.FinishAndOpenCalledFlow();
        Assert.Null(opened); // no list yet, so there is no Done
        _inspector.ChooseOften(OftenKind.Later);

        _inspector.FinishAndOpenCalledFlow();

        Assert.Equal("night", opened);
        Assert.Equal("30m", With("again", "after"));
    }

    [Fact]
    public void OtherStepsHaveNoSuchWindow()
    {
        _canvas.Select("ask");
        Assert.False(_inspector.RunsFlow);
        Assert.Null(_inspector.OpenRunFlow());
        Assert.False(_canvas.IsWindowOpen);
    }

    // ---- Open larger ----

    [Fact]
    public void SeveralLinesOpenLargerWithTheExamplesThere()
    {
        _canvas.Select("script");
        var script = Field("script");
        Assert.Equal((true, true, false), (script.OpensLarger, script.HasExamples, script.ShowsExamples));

        var window = _inspector.OpenText(script)!;

        Assert.Equal(("Script", "Log it (one)"), (window.Title, window.Subject));
        Assert.False(window.HasSentence); // not what another window says
        script.Text = "one\ntwo\nthree";
        window.Cancel();
        Assert.Equal("one\ntwo\n", With("script", "script"));
        Assert.False(_canvas.CanUndo);
    }

    [Fact]
    public void AValueGoesInAtTheCaretAndIsOneUndoWithTheRest()
    {
        var before = _canvas.Flow;
        _canvas.Select("say");
        var text = Field("text");
        var window = _inspector.OpenText(text)!;
        var answer = text.ValueGroups.SelectMany(g => g.Rows).First(r => r.Stored == "{ask.answer}");

        // The box counts a line end as one character: the text it holds, not the stored one, is what the caret is in.
        var box = text.Text.ReplaceLineEndings("\r");
        text.Text = ValueText.Insert(box, "First line\rSecond ".Length, "line".Length, answer.Display, out var caret);

        Assert.Equal("First line\nSecond {ask.answer}", With("say", "text"));
        Assert.Equal("First line\rSecond ".Length + answer.Display.Length, caret);
        // The value shows on its own line, after what is written there.
        Assert.Equal([("First line", false), ("Second ", true), ("Answer · Pick", false)], text.Pills.Select(p => (p.Text, p.StartsLine)));
        Assert.Equal("Shows: First line Second Answer from Pick", text.PillsName);
        text.Text += "!";
        Assert.True(window.Done());
        _canvas.Undo();
        Assert.Equal(before, _canvas.Flow);
        Assert.False(_canvas.CanUndo);
    }

    [Fact]
    public void OneLineAndWhatIsInAWindowDontOpenLarger()
    {
        _canvas.Select("ask");
        Assert.All(_inspector.Fields, f => Assert.False(f.OpensLarger));
        _canvas.Select("each");
        var list = Field("forEach");
        Assert.Equal((true, false, true), (list.IsMultiline, list.OpensLarger, list.ShowsExamples));
        Assert.Null(_inspector.OpenText(list));
        Assert.False(_canvas.IsWindowOpen);
    }

    [Theory]
    [InlineData("Headphones", "Takes headphones")]
    [InlineData("Address", "Takes an address")]
    public void AFlowTakesThingsInPlainEnglish(string label, string expected) =>
        Assert.Equal(expected, InspectorViewModel.Takes(new Flow("one", "One", [])
        {
            Inputs = new([KeyValuePair.Create("it", new FlowInput(LibraryKind.Bluetooth, label, "sony"))]),
        }));
}
