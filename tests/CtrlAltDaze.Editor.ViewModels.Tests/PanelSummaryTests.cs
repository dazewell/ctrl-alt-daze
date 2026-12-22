using CtrlAltDaze.Core.Input;
using CtrlAltDaze.Core.Layout;
using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Core.Runs;
using CtrlAltDaze.Core.Yaml;
using CtrlAltDaze.Editor.ViewModels.Canvas;
using CtrlAltDaze.Editor.ViewModels.Config;
using CtrlAltDaze.Editor.ViewModels.Inspector;
using CtrlAltDaze.Ipc;

namespace CtrlAltDaze.Editor.ViewModels.Tests;

/// <summary>D-172: the line that stands for the folded settings says everything they are set to.</summary>
public sealed class PanelSummaryTests : IDisposable
{
    private const string Yaml = """
        version: 1
        settings:
          stepDefaults: { notify: { retry: { count: 1 } } }
        flows:
          f:
            name: F
            nodes:
              - { id: plain, step: audio.setVolume, with: { percent: 30 } }
              - { id: set, step: audio.setVolume, with: { percent: 30 }, onFailure: ignore, retry: { count: 3, delay: 1s }, timeout: 5s }
              - { id: note, step: notify, with: { text: Hi } }
              - { id: check, step: audio.check, with: { }, onFailure: skip }
              - { id: long, step: wait, with: { duration: 2h } }
              - { id: both, group: [a, b] }
              - { id: a, step: wait, with: { duration: 1s } }
              - { id: b, step: wait, with: { duration: 1s } }
        """;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "CtrlAltDaze.Tests-" + Guid.NewGuid().ToString("N"));
    private readonly ManualTime _time = new();
    private readonly ConfigSession _session;
    private readonly FlowCanvasViewModel _canvas;
    private readonly InspectorViewModel _inspector;

    public PanelSummaryTests()
    {
        Directory.CreateDirectory(_folder);
        var path = Path.Combine(_folder, "config.yaml");
        File.WriteAllText(path, Yaml);
        _session = new ConfigSession(new ConfigStore(path, Path.Combine(_folder, "backups"), _time), _time, action => action());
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

    [Theory]
    [InlineData("plain", "If it fails: stop the flow · no retries · 10 s")]
    [InlineData("set", "If it fails: run the next steps anyway · tries again 3 times · 5 s")]
    [InlineData("note", "If it fails: stop the flow · tries again 1 time · 10 s")] // from the type's default
    [InlineData("long", "If it fails: stop the flow · no retries")] // a Wait lasts as long as it says
    [InlineData("both", "If it fails: stop the flow")]
    public void AStepsLineSaysWhatIsFolded(string id, string line)
    {
        _canvas.Select(id);

        Assert.Equal(line, _inspector.StepMoreText);
    }

    [Fact]
    public void ACheckSaysIfItIsntAndTheLineFollowsEdits()
    {
        _canvas.Select("check");
        Assert.StartsWith("If it isn't: skip what follows", _inspector.StepMoreText);

        _inspector.PolicyIndex = 0;

        Assert.StartsWith("If it isn't: stop the flow", _inspector.StepMoreText);
    }

    [Fact]
    public void TheLineStaysOpenFromStepToStep()
    {
        _canvas.Select("plain");
        Assert.False(_inspector.StepMoreOpen);
        _inspector.StepMoreOpen = true;

        _canvas.Select("set");

        Assert.True(_inspector.StepMoreOpen);
        Assert.False(_inspector.FlowMoreOpen);
    }

    [Fact]
    public void TheFlowsLineSaysWhatIsFolded()
    {
        Assert.Equal("If it's already running: ignore it · shows the pop-up", _inspector.FlowMoreText);

        _inspector.WhenRunningIndex = 1;
        _inspector.ShowPopup = false;
        _inspector.AddInputCommand.Execute(null);
        _inspector.AddOutputCommand.Execute(null);

        Assert.Equal("If it's already running: run it after · no pop-up · 1 input · gives back 1 value", _inspector.FlowMoreText);
    }
}
