using CtrlAltDaze.Core.Input;
using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Editor.ViewModels.Canvas;
using CtrlAltDaze.Editor.ViewModels.Config;
using CtrlAltDaze.Editor.ViewModels.Inspector;
using CtrlAltDaze.Ipc;

namespace CtrlAltDaze.Editor.ViewModels.Tests;

/// <summary>T32.3 (D-194): the rows of "Starts when", the gallery of "Add a way to start", and the window of each.</summary>
public sealed class StartWindowTests : IDisposable
{
    private const string Yaml = """
        version: 1
        library:
          audio:
            technics: { match: Technics }
            sony: { match: Sony }
        flows:
          other:
            name: Other
            hotkeys: [Alt+O]
            nodes:
              - { id: n, step: notify, with: { text: x } }
          night:
            name: Night
            hotkeys: [Alt+N, Alt+M]
            triggers:
              - { at: "22:30", days: weekdays }
              - { on: session.away, onlyIf: [ { step: pc.idle, with: { for: 5m } } ] }
              - { on: audio.default-changed, device: sony }
            nodes:
              - { id: n, step: notify, with: { text: x } }
        """;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "CtrlAltDaze.Tests-" + Guid.NewGuid().ToString("N"));
    private readonly ManualTime _time = new();
    private readonly FakeEngine _engine = new() { IsRunning = true, Answer = _ => new PipeMessage { Ok = true } };
    private readonly ConfigSession _session;
    private readonly FlowCanvasViewModel _canvas;
    private readonly InspectorViewModel _inspector;
    private readonly Flow _before;

    public StartWindowTests()
    {
        Directory.CreateDirectory(_folder);
        var path = Path.Combine(_folder, "config.yaml");
        File.WriteAllText(path, Yaml);
        _session = new ConfigSession(new ConfigStore(path, Path.Combine(_folder, "backups"), _time), _time, action => action());
        _session.Load();
        _canvas = new FlowCanvasViewModel(_session, "night");
        _inspector = new InspectorViewModel(_session, _canvas, _engine, action => action(), _ => true, time: _time);
        _before = _canvas.Flow!;
    }

    public void Dispose()
    {
        _inspector.Dispose();
        _canvas.Dispose();
        _session.Dispose();
        _time.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private Flow Now => _canvas.Flow!;

    private static StartChoice Tile(string title) => StartGallery.Groups.SelectMany(g => g.Choices).Single(c => c.Title == title);

    private (PanelWindowViewModel Window, StartViewModel Start) Add(string? tile = null)
    {
        var window = _inspector.OpenStart()!;
        var start = _inspector.Start!;
        if (tile is not null)
            start.Pick(Tile(tile));
        return (window, start);
    }

    private (PanelWindowViewModel Window, StartViewModel Start) Open(int row) => (_inspector.OpenStart(_inspector.StartRows[row])!, _inspector.Start!);

    private void AssertUntouched()
    {
        Assert.Equal(_before, Now);
        Assert.False(_canvas.HasChanges);
        Assert.False(_canvas.CanUndo);
    }

    // ---- The rows of the panel ----

    [Fact]
    public void EveryWayToStartIsARowInWords()
    {
        Assert.Equal(["Alt+N", "Alt+M", "Weekdays at 22:30", "When you step away", "When the default sound device changes to 'sony'"], _inspector.StartRows.Select(r => r.Title));
        Assert.Equal(["Shortcut", "Shortcut"], _inspector.StartRows.Take(2).Select(r => r.Value));
        Assert.StartsWith("Next: ", _inspector.StartRows[2].Value);
        Assert.StartsWith("Only if ", _inspector.StartRows[3].Value);
        Assert.Contains("4 minutes", _inspector.StartRows[3].Warning);
        Assert.Equal("Event", _inspector.StartRows[4].Value);
        Assert.All(_inspector.StartRows, r => Assert.False(r.IsDefault));
        Assert.Equal(5, _inspector.StartRows.Select(r => r.Glyph).Append("").Distinct().Count()); // both shortcuts share one
    }

    [Fact]
    public void ARowStaysTheSameObjectAndATakenShortcutShowsOnIt()
    {
        var row = _inspector.StartRows[0];
        _inspector.SetShortcut(0, "Alt+O");
        Assert.Same(row, _inspector.StartRows[0]);
        Assert.Equal(("Alt+O", "Alt+O already runs flow \"Other\"."), (row.Title, row.Problem.Replace("\"other\"", "\"Other\"", StringComparison.Ordinal)));
    }

    // ---- The gallery ----

    [Fact]
    public void EveryEventHasATileAndIsFoundByItsSentence()
    {
        var tiles = StartGallery.Groups.SelectMany(g => g.Choices).ToList();
        Assert.Equal(["Time", "You", "This PC", "Around it", "More"], StartGallery.Groups.Select(g => g.Title));
        Assert.Equal(TriggerText.Events.Append(EngineStartTrigger.Name).Order(), tiles.SelectMany(t => t.Events).Order());
        foreach (var choice in WhenThisRuns.EventChoices)
        {
            var found = StartGallery.Search(choice.Sentence).SelectMany(g => g.Choices).Select(c => c.Make!(DateTimeOffset.UnixEpoch));
            Assert.Contains(found, t => (t is EventTrigger e ? e.Name : EngineStartTrigger.Name) == choice.Name);
        }
    }

    [Fact]
    public void AnEventWithNoTileOfItsOwnLandsInMore()
    {
        var more = StartGallery.Build([.. TriggerText.Events, "clipboard.changed"])[^1];
        Assert.Equal("More", more.Title);
        Assert.Equal(["clipboard.changed"], more.Choices[^1].Events);
        Assert.Equal(new EventTrigger("clipboard.changed"), more.Choices[^1].Make!(default));
    }

    [Theory]
    [InlineData("lock", "When the PC is locked")]
    [InlineData("WI-FI", "When Wi-Fi connects")]
    [InlineData("cable", "When a cable is plugged in")]
    [InlineData("file", "When a file appears in a folder")]
    [InlineData("hotkey", "A shortcut")]
    [InlineData("idle", "When you step away")]
    [InlineData("bluetooth", "When a device is connected")]
    [InlineData("22:30", "Every day at 22:30")]
    [InlineData("daily 7:05", "Every day at 07:05")]
    public void TheSearchFindsWhatPeopleCallIt(string query, string first) =>
        Assert.Contains(first, StartGallery.Search(query).SelectMany(g => g.Choices).Select(c => c.Title).Take(4));

    [Fact]
    public void ASearchThatFindsNothingSaysSoAndEnterPicksOnlyWhatIsSearched()
    {
        var (window, start) = Add();
        Assert.Equal((InspectorViewModel.AddStartText, false, false, false), (window.Title, window.HasSentence, window.HasDone, window.CanFinish));
        start.PickFirst(); // nothing typed
        Assert.True(start.IsPicking);
        start.Query = "zebra";
        Assert.True(start.FoundNothing);
        start.PickFirst();
        Assert.True(start.IsPicking);
        start.Query = "6:15";
        start.PickFirst();
        Assert.Equal(new TimeOnly(6, 15), Assert.IsType<AtTrigger>(Now.Triggers[^1]).Time);
        Assert.Equal("Starts every day at 06:15.", window.Sentence);
    }

    // ---- Adding ----

    [Fact]
    public void CancelInTheGalleryOrInTheSettingsAddsNothing()
    {
        var (window, _) = Add();
        Assert.True(window.Escape()); // nothing to ask about
        AssertUntouched();

        foreach (var tile in StartGallery.Groups.SelectMany(g => g.Choices))
        {
            (window, _) = Add(tile.Title);
            window.Cancel();
            AssertUntouched();
            Assert.Null(_inspector.Start);
            Assert.DoesNotContain(_inspector.Shortcuts, s => s.Hotkey.Length == 0);
            Assert.Equal(5, _inspector.StartRows.Count);
        }
    }

    [Fact]
    public void DoneAddsItWithItsSettingsAsOneUndo()
    {
        var (window, start) = Add("A file appears");
        Assert.True(window.HasDone);
        var missing = start.Problem;
        Assert.Contains("folder", missing, StringComparison.OrdinalIgnoreCase);
        var row = start.Row!;
        row.FolderText = @"C:\In-no-such-folder";
        row.FilterText = "*.pdf";
        Assert.Same(row, start.Row);
        Assert.NotEqual(missing, start.Problem); // about the folder that is there now (or not)
        Assert.Equal("Starts when a file appears in 'In-no-such-folder' (*.pdf).", window.Sentence);
        Assert.True(window.Done());

        Assert.Equal(new EventTrigger("file.created") { Path = @"C:\In-no-such-folder", Filter = "*.pdf" }, Now.Triggers[^1]);
        Assert.Equal(6, _inspector.StartRows.Count);
        _canvas.Undo();
        Assert.Equal(_before, Now);
        Assert.False(_canvas.CanUndo);
    }

    [Fact]
    public void BackTakesOutWhatWasPicked()
    {
        var (window, start) = Add("Power changes");
        start.Row!.Conditions.Add(ConditionsEditorTests.Way("power.source"));
        Assert.True(start.CanGoBack);
        start.BackCommand.Execute(null);
        Assert.Equal((true, false, InspectorViewModel.AddStartText, ""), (start.IsPicking, window.HasChanges, window.Title, window.Sentence));
        Assert.Equal(_before, Now);

        start.Pick(Tile("Another flow finishes"));
        Assert.Empty(start.Row!.Conditions.Rows); // not those of the one before
        start.BackCommand.Execute(null);
        start.Pick(Tile("A shortcut"));
        start.SetShortcut("Alt+K");
        start.BackCommand.Execute(null);
        Assert.Equal(_before, Now);
        window.Cancel();
        AssertUntouched();
    }

    [Fact]
    public void ANewShortcutNeedsKeysBeforeDone()
    {
        var (window, start) = Add("A shortcut");
        Assert.Equal((false, "No keys yet.", false), (window.CanFinish, window.Sentence, window.HasChanges));
        start.RejectShortcut(HotkeyRejection.NeedsModifier);
        Assert.StartsWith("Add Win", start.Shortcut!.Note);
        start.SetShortcut("Alt+O");
        Assert.Contains("already runs flow", start.Shortcut!.Note);
        start.SetShortcut("Alt+K");
        Assert.False(start.Shortcut!.HasNote);
        Assert.Equal((true, "Starts when you press Alt+K, in any app."), (window.CanFinish, window.Sentence));
        start.SetShortcut("");
        Assert.False(window.CanFinish);
        start.SetShortcut("Alt+J");
        Assert.True(window.Done());
        Assert.Equal(["Alt+N", "Alt+M", "Alt+J"], Now.Hotkeys);
        _canvas.Undo();
        Assert.Equal(_before, Now);
    }

    // ---- One the flow has ----

    [Fact]
    public void AnExistingOneOpensOnItsSettings()
    {
        var (window, start) = Open(3);
        Assert.Equal(("When you step away", "Night", false, true), (window.Title, window.Subject, start.CanGoBack, start.CanRemove));
        Assert.StartsWith("Starts when you step away, only if ", window.Sentence);
        var condition = Assert.Single(start.Row!.Conditions.Rows);
        Assert.True(condition.HasWarning);
        condition.FixCommand.Execute(null);
        Assert.False(Assert.Single(start.Row.Conditions.Rows).HasWarning);
        window.Done();
        Assert.False(_inspector.StartRows[3].HasWarning);
        _canvas.Undo();
        Assert.Equal(_before, Now);

        (window, start) = Open(2);
        Assert.StartsWith("Next: ", window.SentenceNote);
        start.Row!.KindIndex = WhenThisRuns.EventKind;
        Assert.Equal(("When the PC is unlocked", ""), (window.Title, window.SentenceNote));
        Assert.True(start.Row.IsEvent);
        window.Cancel();
        AssertUntouched();
        Assert.Equal("Weekdays at 22:30", _inspector.StartRows[2].Title);
    }

    [Fact]
    public void AListThatChangesUnderItsBoxKeepsTheChoice()
    {
        var (window, start) = Open(4);
        var row = start.Row!;
        Assert.Equal("sony", row.SoundDevices[row.SoundDevice]);
        // What a box does when its list is another one: it drops its choice, and asks the row again.
        List<string?> seen = [];
        row.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(row.SoundDevices))
                row.SoundDevice = -1;
            seen.Add(e.PropertyName);
        };
        _session.Update(c => c with { Library = c.Library with { Audio = [.. c.Library.Audio.Reverse()] } });
        Assert.Equal("sony", row.SoundDevices[row.SoundDevice]);
        Assert.True(seen.LastIndexOf(nameof(row.SoundDevice)) > seen.IndexOf(nameof(row.SoundDevices)));
        Assert.Equal("sony", Assert.IsType<EventTrigger>(Now.Triggers[2]).Device);
        window.Cancel();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    public void RemoveClosesTheWindowAsOneUndo(int row)
    {
        var titles = _inspector.StartRows.Select(r => r.Title).ToList();
        var (window, start) = Open(row);
        var closed = false;
        window.Finished += () => closed = true;
        start.RemoveCommand.Execute(null);
        Assert.True(closed);
        titles.RemoveAt(row);
        Assert.Equal(titles, _inspector.StartRows.Select(r => r.Title));
        _canvas.Undo();
        Assert.Equal(_before, Now);
        Assert.False(_canvas.CanUndo);
    }

    [Fact]
    public void AClearedShortcutGoesWithDoneOrTakesOtherKeys()
    {
        var (window, start) = Open(0);
        start.SetShortcut("");
        Assert.True(start.Shortcut!.Hotkey.Length == 0 && window.CanFinish);
        Assert.Contains("removes", window.SentenceNote);
        window.Cancel();
        AssertUntouched();
        Assert.Equal(["Alt+N", "Alt+M"], _inspector.Shortcuts.Select(s => s.Hotkey));

        (window, start) = Open(0);
        start.SetShortcut("");
        window.Done();
        Assert.Equal(["Alt+M"], Now.Hotkeys);

        (window, start) = Open(0);
        start.SetShortcut("");
        start.SetShortcut("Alt+K");
        window.Done();
        Assert.Equal(["Alt+K"], Now.Hotkeys);
    }

    [Fact]
    public async Task TestSaysThatItRunsTheSavedFlow()
    {
        var (window, start) = Open(2);
        Assert.Equal((true, ""), (start.CanTest, start.TestNote));
        await start.TestCommand.ExecuteAsync(null);
        Assert.StartsWith("Started", start.Row!.TestResult);
        start.Row.Time = new TimeSpan(7, 0, 0);
        Assert.Null(start.Row.TestResult); // it was about the one before
        Assert.Contains("saved flow", start.TestNote);
        Assert.Equal(1, _engine.Requests.Count(r => r.Op == Ops.Run));
        window.Cancel();
        Open(0);
        Assert.False(_inspector.Start!.CanTest);
    }

    [Fact]
    public void AFlowThatChangesOutsideStopsTheWindowAndWins()
    {
        var (window, start) = Open(4);
        File.WriteAllText(_session.Path, Yaml.Replace("      - { on: audio.default-changed, device: sony }", "", StringComparison.Ordinal));
        _session.Load();
        Assert.True(window.IsBlocked);
        start.RemoveCommand.Execute(null);
        window.Cancel();
        Assert.Equal(2, Now.Triggers.Count);
        Assert.Equal(4, _inspector.StartRows.Count);
    }
}
