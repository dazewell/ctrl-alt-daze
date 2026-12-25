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

/// <summary>D-172, D-194: the rows of a step and the line of a flow say everything behind them.</summary>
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
    [InlineData("plain", "Stop the flow", true)]
    [InlineData("set", "Up to 4 tries, then count it as done · 5s per try", false)]
    [InlineData("note", "Up to 2 tries, then stop the flow", false)] // from the type's default
    [InlineData("long", "Stop the flow", true)] // a Wait lasts as long as it says
    [InlineData("both", "Stop the flow", true)]
    public void TheRowSaysWhatHappensWhenItFails(string id, string value, bool isDefault)
    {
        _canvas.Select(id);

        Assert.Equal((value, isDefault), (_inspector.FailRow.Value, _inspector.FailRow.IsDefault));
        Assert.Equal("If it fails: " + value, _inspector.FailRow.AutomationName);
    }

    [Fact]
    public void ACheckSaysIfItIsntAndTheRowFollowsEdits()
    {
        _canvas.Select("check");
        Assert.Equal(("If it isn't", "Don't stop the flow"), (_inspector.FailRow.Title, _inspector.FailRow.Value));

        _inspector.PolicyIndex = 0;

        Assert.Equal("Stop the flow", _inspector.FailRow.Value);
        _canvas.Select("plain");
        Assert.Equal("If it fails", _inspector.FailRow.Title);
    }

    [Fact]
    public void ARowStaysOpenFromStepToStep()
    {
        _canvas.Select("plain");
        Assert.False(_inspector.ConnectionsRow.IsOpen);
        _inspector.ConnectionsRow.IsOpen = true;

        _canvas.Select("set");

        Assert.True(_inspector.ConnectionsRow.IsOpen);
        Assert.False(_inspector.OnlyIfRow.IsOpen);
    }

    [Fact]
    public void RowsWithNothingSetStayAndStepBack()
    {
        _canvas.Select("plain");

        Assert.Equal(("Always", true), (_inspector.OnlyIfRow.Value, _inspector.OnlyIfRow.IsDefault));
        Assert.Equal(("None", true), (_inspector.ConnectionsRow.Value, _inspector.ConnectionsRow.IsDefault));

        _canvas.AddFallback("plain", "notify");
        _canvas.Select("plain");

        Assert.Equal(("First step · 1 step after it", false), (_inspector.ConnectionsRow.Value, _inspector.ConnectionsRow.IsDefault));
        Assert.StartsWith("Run Show", _inspector.FailRow.Value);
    }

    [Fact]
    public void AProblemShowsOnTheRowItIsBehind()
    {
        _canvas.Select("plain");
        _canvas.Edit(f => f with { Nodes = [.. f.Nodes.Select(n => n is StepNode { Id: "plain" } s ? s with { RetryFor = TimeSpan.FromHours(25) } : n)] });

        Assert.Equal("Keep trying for 0 s to 24h.", _inspector.FailRow.Problem);
        Assert.False(_inspector.OnlyIfRow.HasProblem);
        Assert.Contains("Problem: Keep trying", _inspector.FailRow.AutomationName);
    }

    [Fact]
    public void TheFlowsRowsSayWhatIsSet()
    {
        Assert.Equal(("If it's already running: ignore it · shows the pop-up", true), (_inspector.OptionsRow.Value, _inspector.OptionsRow.IsDefault));
        Assert.Equal(("None", true), (_inspector.InputsRow.Value, _inspector.InputsRow.IsDefault));
        Assert.Equal(("None", true), (_inspector.OutputsRow.Value, _inspector.OutputsRow.IsDefault));

        _inspector.WhenRunningIndex = 1;
        _inspector.ShowPopup = false;
        _inspector.AddOutputCommand.Execute(null);

        Assert.Equal(("If it's already running: run it after · no pop-up", false), (_inspector.OptionsRow.Value, _inspector.OptionsRow.IsDefault));
        Assert.Equal(("value", false), (_inspector.OutputsRow.Value, _inspector.OutputsRow.IsDefault));
    }
}
