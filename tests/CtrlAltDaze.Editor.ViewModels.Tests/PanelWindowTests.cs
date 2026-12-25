using CtrlAltDaze.Core.Catalog;
using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Editor.ViewModels.Canvas;
using CtrlAltDaze.Editor.ViewModels.Config;
using CtrlAltDaze.Editor.ViewModels.Inspector;

namespace CtrlAltDaze.Editor.ViewModels.Tests;

/// <summary>D-194: a window of the panel is one undo step or none, and "If it fails" is the first one.</summary>
public sealed class PanelWindowTests : IDisposable
{
    private const string Yaml = """
        version: 1
        flows:
          f:
            name: F
            nodes:
              - { id: vol, step: audio.setVolume, with: { percent: 30 } }
              - { id: next, step: notify, with: { text: Hi }, after: [vol] }
              - { id: keys, step: pc.keys, with: { keys: [a] }, retry: { for: 1m } }
              - { id: long, step: wait, with: { duration: 2h } }
              - { id: check, step: audio.check, with: { } }
              - { id: old, step: wait, with: { duration: 1s }, onFailure: ignore }
              - { id: card, group: [m1, m2] }
              - { id: m1, step: wait, with: { duration: 1s } }
              - { id: m2, step: wait, with: { duration: 1s } }
        """;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "CtrlAltDaze.Tests-" + Guid.NewGuid().ToString("N"));
    private readonly string _path;
    private readonly ManualTime _time = new();
    private readonly ConfigSession _session;
    private readonly FlowCanvasViewModel _canvas;
    private readonly InspectorViewModel _inspector;

    public PanelWindowTests()
    {
        Directory.CreateDirectory(_folder);
        _path = Path.Combine(_folder, "config.yaml");
        File.WriteAllText(_path, Yaml);
        _session = new ConfigSession(new ConfigStore(_path, Path.Combine(_folder, "backups"), _time), _time, action => action());
        _session.Load();
        _canvas = new FlowCanvasViewModel(_session, "f");
        _inspector = new InspectorViewModel(_session, _canvas, new FakeEngine(), action => action(), _ => true);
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

    private PanelWindowViewModel Open(string id)
    {
        _canvas.Select(id);
        return _inspector.OpenIfItFails()!;
    }

    [Fact]
    public void ANumberOfTriesLeavesThePauseOfATimeLimitAtItsDefault()
    {
        Open("vol");
        _inspector.KeepsTryingOn = true;
        var pause = _inspector.PauseBox.Text;

        _inspector.TriesBox.Text = "3";

        Assert.Null(Step("vol").RetryDelay);
        Assert.False(_inspector.PauseBox.IsSet);
        Assert.Equal(pause, _inspector.PauseBox.Text);
    }

    // ---- The edit session ----

    [Fact]
    public void TheStopSwitchAndKeepTryingWorkTogether()
    {
        // As in the editor's own check in CI: a step beside others, whose failure stops them.
        File.WriteAllText(_path, """
            version: 1
            flows:
              f:
                name: F
                nodes:
                  - { id: stop, step: wait, with: { duration: 10ms } }
                  - { id: chain, step: wait, with: { duration: 10ms }, after: [stop, beside] }
                  - { id: beside, step: wait, with: { duration: 10ms } }
            """);
        _session.Load();
        var window = Open("stop");
        Assert.True(_inspector.ShowsStopSwitch);

        _inspector.StopsFlow = false;
        Assert.Equal(FailurePolicy.Skip, Step("stop").OnFailure);
        _inspector.KeepsTryingOn = true;

        Assert.Equal(FailurePolicy.Skip, Step("stop").OnFailure);
        Assert.Equal(TimeSpan.FromMinutes(1), Step("stop").RetryFor);
        Assert.True(window.Done());
    }

    [Fact]
    public void KeepTryingALimitAndAFallbackAreOneUndo()
    {
        var before = _canvas.Flow;
        var window = Open("vol");

        _inspector.KeepsTryingOn = true;
        _inspector.TriesBox.Text = "3";
        _inspector.TimeoutBox.Text = "5 s";
        var added = _inspector.AddFallback("notify");

        Assert.Equal((TimeSpan.FromMinutes(1), 2, TimeSpan.FromSeconds(5)), (Step("vol").RetryFor!.Value, Step("vol").RetryCount!.Value, Step("vol").Timeout!.Value));
        Assert.Equal(["vol"], _canvas.SelectedIds); // the window belongs to its step
        Assert.False(_canvas.CanUndo);
        Assert.True(window.Done());

        Assert.Null(_inspector.Window);
        Assert.Equal(["vol"], _canvas.SelectedIds);
        Assert.Equal(1, _canvas.EditCount);
        var after = _canvas.Flow;
        _canvas.Undo();
        Assert.Equal(before, _canvas.Flow);
        Assert.False(_canvas.HasChanges);
        _canvas.Redo();
        Assert.Equal(after, _canvas.Flow);
        Assert.NotNull(_canvas.Flow!.FindNode(added!));
    }

    [Fact]
    public void CancelLeavesTheFlowUndoRedoAndUnsavedAsTheyWere()
    {
        _canvas.Select("vol");
        _inspector.Timeout = 7;
        _inspector.Timeout = 8;
        _canvas.Undo();
        var before = _canvas.Flow;

        var window = Open("vol");
        _inspector.KeepsTryingOn = true;
        _inspector.AddFallback("notify");
        window.Cancel();

        Assert.Equal(before, _canvas.Flow);
        Assert.True(_canvas.HasChanges);
        Assert.True(_canvas.CanUndo);
        _canvas.Redo();
        Assert.Equal(TimeSpan.FromSeconds(8), Step("vol").Timeout);
        _canvas.Undo();
        _canvas.Undo();
        Assert.False(_canvas.HasChanges);

        window = Open("vol");
        _inspector.KeepsTryingOn = true;
        Assert.True(_canvas.HasChanges);
        window.Cancel();
        Assert.False(_canvas.HasChanges);
    }

    [Fact]
    public void DoneWithNothingChangedLeavesNoUndoStepAndKeepsRedo()
    {
        _canvas.Select("vol");
        _inspector.Timeout = 7;
        _canvas.Undo();

        Assert.True(Open("vol").Done());

        Assert.False(_canvas.CanUndo);
        Assert.True(_canvas.CanRedo);
    }

    [Fact]
    public void WhileItIsOpenUndoSaveDiscardAndASecondWindowDoNothing()
    {
        _canvas.Select("vol");
        _inspector.Timeout = 7;
        var window = Open("vol");
        _inspector.KeepsTryingOn = true;
        var now = _canvas.Flow;

        _canvas.Undo();
        _canvas.Discard();
        Assert.False(_canvas.Save());
        Assert.Null(_inspector.OpenIfItFails());

        Assert.Equal(now, _canvas.Flow);
        window.Keep();
        Assert.True(_canvas.Save());
        Assert.Contains("for: 1m", File.ReadAllText(_path));
    }

    [Fact]
    public void EscClosesAnUnchangedWindowAndAsksAboutAChangedOne()
    {
        Assert.True(Open("vol").Escape());

        var window = Open("vol");
        _inspector.KeepsTryingOn = true;
        Assert.False(window.Escape());
        Assert.True(window.IsAsking);
        Assert.False(window.ShowsButtons);
        Assert.False(window.Escape()); // keep editing
        Assert.False(window.IsAsking);

        window.Cancel(); // the button doesn't ask
        Assert.False(window.IsOpen);
        Assert.Null(Step("vol").RetryFor);
    }

    [Fact]
    public void ClosingTheAppKeepsTheEdits()
    {
        var window = Open("vol");
        _inspector.KeepsTryingOn = true;

        window.Keep();

        Assert.NotNull(Step("vol").RetryFor);
        Assert.True(_canvas.HasChanges);
        Assert.True(_canvas.CanUndo);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFlowChangedOutsideIsNeverOverwrittenWithTheOldOne(bool keep)
    {
        var window = Open("vol");
        _inspector.KeepsTryingOn = true;
        File.WriteAllText(_path, Yaml.Replace("percent: 30", "percent: 55", StringComparison.Ordinal));
        _session.CheckOutsideChange();

        Assert.Equal(PanelWindowViewModel.StaleText, window.BlockedText);
        Assert.True(window.ShowsClose);
        Assert.False(window.CanFinish);
        _inspector.TimeoutBox.Text = "9 s"; // off
        if (keep)
            window.Keep();
        else
            window.Cancel();

        Assert.Equal("55", ((ScalarParam)Step("vol").With["percent"]).Text);
        Assert.Null(Step("vol").RetryFor);
        Assert.Null(Step("vol").Timeout);
        Assert.False(_canvas.HasChanges);
        Assert.True(_canvas.CanEdit);
    }

    [Fact]
    public void UnsavedEditsFromBeforeTheWindowSurviveAnOutsideChange()
    {
        _canvas.Select("vol");
        _inspector.Timeout = 7;
        var before = _canvas.Flow;
        var window = Open("vol");
        _inspector.KeepsTryingOn = true;
        File.WriteAllText(_path, Yaml.Replace("percent: 30", "percent: 55", StringComparison.Ordinal));
        _session.CheckOutsideChange();

        Assert.True(window.IsBlocked);
        window.Cancel();

        Assert.Equal(before, _canvas.Flow);
        Assert.True(_canvas.HasChanges);
    }

    [Fact]
    public void AWindowThatTookBackTheUnsavedEditsNeverHidesANewerFile()
    {
        _canvas.Select("vol");
        _inspector.Timeout = 7;
        var window = Open("vol");
        _inspector.TimeoutBox.ResetCommand.Execute(null); // as saved again: nothing is unsaved now
        File.WriteAllText(_path, Yaml.Replace("percent: 30", "percent: 55", StringComparison.Ordinal));
        _session.CheckOutsideChange();
        window.Cancel();

        Assert.Equal("55", ((ScalarParam)Step("vol").With["percent"]).Text);
        Assert.False(_canvas.HasChanges);
    }

    [Fact]
    public void ClosingTheAppSavesNoDefaultForOtherSteps()
    {
        var window = Open("vol");
        _inspector.TimeoutBox.Text = "5s";
        _inspector.AlsoForAll = true;

        window.Keep();

        Assert.Empty(_session.Current.Settings.StepDefaults);
        Assert.Equal(TimeSpan.FromSeconds(5), Step("vol").Timeout);
    }

    [Fact]
    public void ATimeTooShortToStoreIsRefused()
    {
        Open("vol");
        _inspector.KeepsTryingOn = true;
        _inspector.TimeoutBox.Text = "0.0001s";
        _inspector.ForBox.Text = "0.0001s";

        Assert.True(_inspector.TimeoutBox.HasError);
        Assert.True(_inspector.ForBox.HasError);
        Assert.Null(Step("vol").Timeout);
        Assert.Equal(TimeSpan.FromMinutes(1), Step("vol").RetryFor);
    }

    [Fact]
    public void ResettingOneLimitClearsWhatTheOtherMissed()
    {
        new StepDefaultsEditor(_session).Set("audio.setVolume", new StepDefault { RetryFor = TimeSpan.FromMinutes(1) });
        _canvas.Edit(f => f with { Nodes = [.. f.Nodes.Select(n => n is StepNode { Id: "vol" } v ? v with { RetryFor = TimeSpan.Zero, RetryCount = 2 } : n)] });
        var window = Open("vol");
        _inspector.TriesBox.Text = "";
        Assert.True(_inspector.TriesBox.HasError);

        _inspector.ForBox.ResetCommand.Execute(null);

        Assert.False(_inspector.TriesBox.HasError);
        Assert.True(window.CanFinish);
    }

    [Fact]
    public void AStepWithAbsurdTimesStillOpens()
    {
        _canvas.Edit(f => f with { Nodes = [.. f.Nodes.Select(n => n is StepNode { Id: "vol" } v ? v with { Timeout = TimeSpan.FromHours(200_000_000), RetryCount = int.MaxValue } : n)] });
        _canvas.Select("vol");

        Assert.Null(_inspector.Tries);
    }

    [Fact]
    public void TakingAwayTheTypesTimeCountsTheStepsThatFollowIt()
    {
        new StepDefaultsEditor(_session).Set("wait", new StepDefault { RetryFor = TimeSpan.FromMinutes(1) });
        _canvas.Edit(f => f with { Nodes = [.. f.Nodes.Select(n => n is StepNode { Step: "wait" } v
            ? v with { Timeout = TimeSpan.FromHours(3), RetryCount = 1, RetryDelay = TimeSpan.Zero, OnFailure = FailurePolicy.Stop, RetryFor = v.Id == "m1" ? null : TimeSpan.Zero } : n)] });
        _canvas.Select("long");

        Assert.StartsWith("Applies to 1 other step in 1 flow", _inspector.UseForAllApplies);
    }

    [Fact]
    public void AnotherPartOfTheFileMayChangeUnderAWindow()
    {
        var window = Open("vol");
        _inspector.KeepsTryingOn = true;
        File.WriteAllText(_path, Yaml + "\n  other:\n    name: Other\n    nodes:\n      - { id: a, step: wait, with: { duration: 1s } }\n");
        _session.CheckOutsideChange();

        Assert.False(window.IsBlocked);
        Assert.True(window.Done());
        Assert.NotNull(Step("vol").RetryFor);
    }

    [Fact]
    public void ARunOfTheFlowLocksTheWindowUntilItEndsAndLosesNothing()
    {
        var window = Open("vol");
        _inspector.KeepsTryingOn = true;
        _canvas.IsRunLocked = true;

        Assert.Equal(PanelWindowViewModel.LockedText, window.BlockedText);
        _inspector.KeepsTryingOn = false;
        Assert.NotNull(Step("vol").RetryFor);

        _canvas.IsRunLocked = false;
        Assert.True(window.ShowsButtons);
        _canvas.IsRunLocked = true;
        window.Cancel(); // Close
        Assert.NotNull(Step("vol").RetryFor);
        _canvas.IsRunLocked = false;
        _canvas.Undo();
        Assert.Null(Step("vol").RetryFor);
    }

    [Fact]
    public void ANoteOfTheCanvasWaitsForDoneAndGoesWithCancel()
    {
        List<CanvasNote> notes = [];
        _canvas.Noted += (_, note) => notes.Add(note);
        var window = Open("old");
        _inspector.AddFallback("notify"); // its ignored failure moves onto its lines
        Assert.Empty(notes);
        window.Cancel();
        Assert.Empty(notes);

        window = Open("old");
        _inspector.AddFallback("notify");
        window.Done();
        Assert.Equal(FlowCanvasViewModel.OntoLinesNote, Assert.Single(notes).Text);
    }

    // ---- If it fails ----

    [Fact]
    public void TheSentenceFollowsTheSettings()
    {
        var window = Open("vol");
        Assert.Equal(("If it fails", "Set volume (30)"), (window.Title, window.Subject));
        Assert.Equal("Tries once, for up to 10 seconds. If it fails, the flow stops.", window.Sentence);
        Assert.False(window.HasSentenceNote);

        _inspector.KeepsTryingOn = true;
        _inspector.ForBox.Text = "2 min";
        _inspector.PauseBox.Text = "10 s";
        Assert.Equal("Tries again 10 seconds after each failure, for up to 2 minutes. If it still fails, the flow stops.", window.Sentence);
        Assert.Equal("About 6 tries, if each one takes its full 10 seconds.", window.SentenceNote);
        Assert.Equal(("2m", "10s"), (_inspector.ForBox.Text, _inspector.PauseBox.Text));
        Assert.Equal("Keep trying for 2 minutes, then stop the flow", _inspector.FailRow.Value);

        _inspector.TriesBox.Text = "3";
        Assert.Contains("for up to 2 minutes, at most 3 tries in all.", window.Sentence);
        Assert.Contains("whichever comes first", _inspector.KeepTryingNote);
        Assert.Equal(3, _inspector.Tries!.Tries);
        window.Cancel();

        window = Open("check");
        Assert.EndsWith("If it isn't, the flow stops.", window.Sentence);
        window.Cancel();
        window = Open("card");
        Assert.Equal("If it fails, the flow stops.", window.Sentence);
        Assert.Null(_inspector.Tries);
        window.Cancel();
        window = Open("old");
        Assert.EndsWith("it counts as done.", window.Sentence);
        window.Cancel();
    }

    [Fact]
    public void TurningKeepTryingOffClearsTheFieldsOrWritesZeroOverADefault()
    {
        Open("vol");
        _inspector.KeepsTryingOn = true;
        _inspector.TriesBox.Text = "4";
        _inspector.PauseBox.Text = "3s";
        _inspector.KeepsTryingOn = false;
        Assert.Equal((null, null, null), (Step("vol").RetryFor, Step("vol").RetryCount, Step("vol").RetryDelay));
        _inspector.Window!.Cancel();

        using (var defaults = new StepDefaultsEditor(_session))
            defaults.Set("audio.setVolume", new StepDefault { RetryFor = TimeSpan.FromMinutes(1), RetryCount = 2 });
        Open("vol");
        Assert.True(_inspector.KeepsTryingOn);
        Assert.False(_inspector.ForBox.IsSet);
        _inspector.KeepsTryingOn = false;
        Assert.Equal((TimeSpan.Zero, 0), (Step("vol").RetryFor, Step("vol").RetryCount));
        Assert.False(_inspector.KeepsTryingOn);
    }

    [Fact]
    public void OneOfTheTwoLimitsStays()
    {
        var window = Open("vol");
        _inspector.KeepsTryingOn = true;
        _inspector.ForBox.Text = "";
        Assert.True(_inspector.ForBox.HasError);
        Assert.False(window.CanFinish);
        Assert.False(window.Done());
        Assert.NotNull(Step("vol").RetryFor);

        _inspector.TriesBox.Text = "3"; // now the time isn't needed
        Assert.False(_inspector.ForBox.HasError);
        Assert.Equal((null, 2, TimeSpan.FromSeconds(1)), (Step("vol").RetryFor, Step("vol").RetryCount, Step("vol").RetryDelay));

        _inspector.TriesBox.Text = "";
        Assert.True(_inspector.TriesBox.HasError);
        _inspector.ForBox.Text = "1m";
        Assert.False(_inspector.TriesBox.HasError);
        Assert.Equal((TimeSpan.FromMinutes(1), null), (Step("vol").RetryFor, Step("vol").RetryCount));
        Assert.True(window.Done());
    }

    [Theory]
    [InlineData("soon")]
    [InlineData("25h")]
    [InlineData("0s")]
    public void ARefusedTimeStaysToBePutRight(string typed)
    {
        var window = Open("vol");
        _inspector.TimeoutBox.Text = typed;

        Assert.True(_inspector.TimeoutBox.HasError);
        Assert.Equal(typed, _inspector.TimeoutBox.Text);
        Assert.Null(Step("vol").Timeout);
        Assert.False(window.CanFinish);
        _inspector.KeepsTryingOn = true; // another edit doesn't wipe it
        Assert.Equal(typed, _inspector.TimeoutBox.Text);

        _inspector.TimeoutBox.Text = "1 min";
        Assert.Equal(TimeSpan.FromMinutes(1), Step("vol").Timeout);
        Assert.True(window.CanFinish);
        _inspector.TimeoutBox.ResetCommand.Execute(null);
        Assert.Null(Step("vol").Timeout);
        Assert.Equal("10s", _inspector.TimeoutBox.Text);
    }

    [Fact]
    public void AStepThatMayDoItTwiceGetsAWarningInsteadOfAStrip()
    {
        Open("keys");
        Assert.Contains("do it twice", _inspector.KeepTryingNote);
        Assert.Null(_inspector.Tries);
    }

    [Fact]
    public void AWaitWithoutALimitSaysSo()
    {
        var window = Open("long");
        Assert.Equal(("", "No limit"), (_inspector.TimeoutBox.Text, _inspector.TimeoutBox.Placeholder));
        _inspector.KeepsTryingOn = true;
        Assert.Null(_inspector.Tries);
        Assert.StartsWith("Tries again 1 second after each failure, for up to 1 minute.", window.Sentence);
    }

    [Fact]
    public void AlsoForAllIsDoneOnDoneAndHasItsOwnUndo()
    {
        var window = Open("vol");
        _inspector.TimeoutBox.Text = "5s";
        _inspector.AlsoForAll = true;
        window.Cancel();
        Assert.Empty(_session.Current.Settings.StepDefaults);

        window = Open("vol");
        Assert.False(_inspector.AlsoForAll);
        _inspector.AlsoForAll = true;
        Assert.True(window.HasChanges);
        _inspector.TimeoutBox.Text = "5s";
        Assert.Empty(_session.Current.Settings.StepDefaults);
        window.Done();

        Assert.Equal(TimeSpan.FromSeconds(5), _session.Current.Settings.StepDefaults["audio.setVolume"].Timeout);
        Assert.True(_inspector.HasDefaultsNotice);
        Assert.True(_canvas.CanUndo);
        _inspector.UndoDefaultsCommand.Execute(null);
        Assert.Empty(_session.Current.Settings.StepDefaults);
        Assert.Equal(TimeSpan.FromSeconds(5), Step("vol").Timeout);
    }

    [Fact]
    public void TheFallbackNoteNamesWhatRuns()
    {
        Open("vol");
        Assert.StartsWith("Nothing yet.", _inspector.FallbackNote);
        _inspector.LinkFallback("next");
        Assert.StartsWith("Now: ", _inspector.FallbackNote);
    }

    // ---- The strip ----

    private static StepSettings Tries(double timeout, int count, double pause, double? all = null) =>
        new(TimeSpan.FromSeconds(timeout), count, TimeSpan.FromSeconds(pause), FailurePolicy.Stop) { RetryFor = all is { } s ? TimeSpan.FromSeconds(s) : null };

    [Theory]
    [InlineData(10, 0, 10, 120.0, 6, 110)] // 0, 20 … 100
    [InlineData(10, 0, 10, 105.0, 6, 105)] // the last one is cut
    [InlineData(10, 0, 10, 100.0, 5, 90)] // no time left after the pause: no sixth
    [InlineData(10, 2, 5, null, 3, 40)]
    [InlineData(10, 2, 5, 20.0, 2, 20)]
    [InlineData(10, 0, 0, 22.0, 2, 21)] // a pause of 1 s at least
    [InlineData(30, 0, 1, 20.0, 1, 20)]
    public void TheStripCountsTriesAsTheRunnerDoes(double timeout, int count, double pause, double? all, int tries, double total)
    {
        var strip = TryStrip.Of(Tries(timeout, count, pause, all))!;

        Assert.Equal((tries, TimeSpan.FromSeconds(total)), (strip.Tries, strip.Total));
        Assert.Equal(total, strip.Blocks.Sum(b => b.Length.TotalSeconds));
        Assert.Equal(tries, strip.Blocks.Count(b => b.IsTry));
        Assert.False(strip.More);
    }

    [Fact]
    public void TheStripStopsAtEightTriesAndIsLeftOutWithNothingToDraw()
    {
        var strip = TryStrip.Of(Tries(0.1, 0, 0, 24 * 3600))!;
        Assert.True(strip.More);
        Assert.Equal(TryStrip.MaxTries, strip.Blocks.Count(b => b.IsTry));

        Assert.Null(TryStrip.Of(Tries(10, 0, 0)));
        Assert.Null(TryStrip.Of(Tries(10, 2, 0), hasLimit: false));
    }
}
