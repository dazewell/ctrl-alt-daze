using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Core.Validation;
using CtrlAltDaze.Editor.ViewModels.Canvas;
using CtrlAltDaze.Editor.ViewModels.Config;
using CtrlAltDaze.Editor.ViewModels.Inspector;
using CtrlAltDaze.Ipc;

namespace CtrlAltDaze.Editor.ViewModels.Tests;

/// <summary>D-174: one Ask and one Check in the steps list, with a picker for the way in the panel.</summary>
public sealed class StepFamilyEditorTests : IDisposable
{
    private const string Yaml = """
        version: 1
        library:
          audio: { technics: { match: Technics } }
        flows:
          f:
            name: F
            nodes:
              - { id: ask, step: prompt.ask, with: { question: "Which?" } }
              - { id: say, step: notify, with: { text: "You said {ask.answer}" }, after: [ask] }
              - { id: check, step: value.check, with: { value: "{ask.answer}", to: "Yes" }, after: [say] }
              - { id: vol, step: audio.setVolume, with: { device: technics, percent: 20 } }
              - { id: vol2, step: audio.setVolume, with: { percent: 30 } }
        """;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "CtrlAltDaze.Tests-" + Guid.NewGuid().ToString("N"));
    private readonly ManualTime _time = new();
    private readonly ConfigSession _session;
    private readonly FakeEngine _engine = new() { IsRunning = true };
    private readonly FlowCanvasViewModel _canvas;
    private readonly InspectorViewModel _inspector;

    public StepFamilyEditorTests()
    {
        Directory.CreateDirectory(_folder);
        var path = Path.Combine(_folder, "config.yaml");
        File.WriteAllText(path, Yaml);
        _session = new ConfigSession(new ConfigStore(path, Path.Combine(_folder, "backups"), _time), _time, action => action());
        _session.Load();
        Assert.DoesNotContain(_session.Problems, p => p.Severity == Severity.Error);
        _engine.Answer = _ => new PipeMessage { Ok = true };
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

    private string[] Shown() => [.. _inspector.ShownFields.Select(f => f.Name)];

    [Fact]
    public void ThePanelPicksWhereAnswersComeFrom()
    {
        _canvas.Select("ask");
        Assert.Equal("Answers from", _inspector.WaysTitle);
        Assert.Equal(["Yes or No", "My own list", "My devices", "My flows"], _inspector.Ways);
        Assert.Equal(0, _inspector.WayIndex);
        Assert.Equal(["question", "flag", "timeout", "onTimeout"], Shown()); // the way is the picker, answers have their own section

        _inspector.WayIndex = 1;
        Assert.True(_inspector.Answers.CanWrite);
        Assert.Equal("My own list", _inspector.Ways[_inspector.WayIndex]);

        _inspector.WayIndex = 2;
        Assert.Equal("prompt.pick", Step("ask").Step);
        Assert.Equal("Which?", ((ScalarParam)Step("ask").With["question"]).Text);
        Assert.Contains("kind", Shown());
        Assert.DoesNotContain(_session.Problems, p => p.Severity == Severity.Error); // {ask.answer} still works

        _canvas.Undo();
        Assert.Equal("prompt.ask", Step("ask").Step);
        Assert.Equal(1, _inspector.WayIndex);
    }

    [Fact]
    public void ACheckChangesWhatItChecks()
    {
        _canvas.Select("check");
        Assert.Equal("What to check", _inspector.WaysTitle);
        Assert.Equal("A value", _inspector.Ways[_inspector.WayIndex]);

        _inspector.WayIndex = _inspector.Ways.ToList().IndexOf("The battery level");

        Assert.Equal("power.battery", Step("check").Step);
        Assert.Equal("say", Step("check").After.Single().From);
        Assert.Equal(["percent", "is"], Shown());
    }

    [Fact]
    public void SettingsComeAndGoWithTheOnesTheyDependOn()
    {
        _canvas.Select("ask");
        _inspector.Fields.Single(f => f.Name == "onTimeout").Choice = "use-default"; // "Use the default answer"
        Assert.Contains("default", Shown());
        Assert.Equal("default", Shown()[^1]);
    }

    [Fact]
    public void OtherStepsHaveNoPicker()
    {
        _canvas.Select("ask");
        _canvas.Select("say");
        Assert.False(_inspector.HasWays);
        Assert.Equal(-1, _inspector.WayIndex);
        _canvas.Select("");
        Assert.Empty(_inspector.ShownFields);
    }

    [Fact]
    public void TheListIsShorterAndSearchStillFindsEachWay()
    {
        Assert.Equal(StepPaletteViewModel.All.Count - 27, StepPaletteViewModel.Entries.Count); // 22 checks, 2 ways to ask, 3 Android twins
        Assert.Equal(1, StepPaletteViewModel.Entries.Count(i => i.IsCheck));

        Assert.Equal("Check battery", StepPaletteViewModel.Search("battery").First(i => i.IsCheck).Title);
        Assert.Equal("Check", StepPaletteViewModel.Search("check")[0].Title);
        Assert.Equal("Ask", StepPaletteViewModel.Search("menu")[0].Title is "Show menu" ? StepPaletteViewModel.Search("menu")[1].Title : StepPaletteViewModel.Search("menu")[0].Title);
        Assert.Equal("audio.setVolume", Assert.Single(StepPaletteViewModel.Search("set volume")).Step);
        Assert.Equal("android.setVolume", Assert.Single(StepPaletteViewModel.Search("android set volume")).Step);
    }
}
