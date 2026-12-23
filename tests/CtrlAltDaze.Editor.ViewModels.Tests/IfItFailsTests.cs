using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Editor.ViewModels.Canvas;
using CtrlAltDaze.Editor.ViewModels.Config;
using CtrlAltDaze.Editor.ViewModels.Inspector;

namespace CtrlAltDaze.Editor.ViewModels.Tests;

/// <summary>"If Connect (Technics) fails" and its one switch (D-191).</summary>
public sealed class IfItFailsTests : IDisposable
{
    private const string Yaml = """
        version: 1
        library:
          bluetooth:
            technics: { address: "00:11:22:33:44:55", name: Technics }
            sony: { address: "00:11:22:33:44:66", name: SONY }
          audio:
            technics: { match: Technics }
            sony: { match: SONY }
        flows:
          f:
            name: F
            nodes:
              - { id: bt, step: bluetooth.connect, with: { device: technics } }
              - { id: setSony, step: audio.setDefault, with: { device: sony }, after: [{ id: bt, when: failure }] }
              - { id: setTechnics, step: audio.setDefault, with: { device: technics }, after: [bt], onFailure: skip }
              - { id: last, step: notify, name: Tell me, with: { text: Hi }, after: [setTechnics] }
          beside:
            name: Beside
            nodes:
              - { id: first, step: notify, name: First, with: { text: Hi } }
              - { id: a, step: notify, name: A, with: { text: Hi }, after: [first] }
              - { id: b, step: notify, name: B, with: { text: Hi }, after: [first] }
              - { id: card, group: [m1, m2], after: [first] }
              - { id: m1, step: wait, name: One, with: { duration: 1s } }
              - { id: m2, step: wait, name: Two, with: { duration: 1s } }
        """;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "CtrlAltDaze.Tests-" + Guid.NewGuid().ToString("N"));
    private readonly ManualTime _time = new();
    private readonly ConfigSession _session;
    private FlowCanvasViewModel _canvas;
    private InspectorViewModel _inspector;

    public IfItFailsTests()
    {
        Directory.CreateDirectory(_folder);
        var path = Path.Combine(_folder, "config.yaml");
        File.WriteAllText(path, Yaml);
        _session = new ConfigSession(new ConfigStore(path, Path.Combine(_folder, "backups"), _time), _time, action => action());
        _session.Load();
        (_canvas, _inspector) = Open("f");
    }

    public void Dispose()
    {
        _inspector.Dispose();
        _canvas.Dispose();
        _session.Dispose();
        _time.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private (FlowCanvasViewModel, InspectorViewModel) Open(string flow)
    {
        var canvas = new FlowCanvasViewModel(_session, flow);
        return (canvas, new InspectorViewModel(_session, canvas, new FakeEngine(), action => action(), _ => true));
    }

    private void Reopen(string flow)
    {
        _inspector.Dispose();
        _canvas.Dispose();
        (_canvas, _inspector) = Open(flow);
    }

    private FailurePolicy? Saved(string id) => _canvas.Flow!.FindNode(id)!.OnFailure;

    [Fact]
    public void ThePanelNamesTheStepsThatRunAndDont()
    {
        _canvas.Select("bt");

        Assert.Equal("If Connect (Technics) fails", _inspector.FailTitle);
        Assert.Equal("Runs: Set default device (SONY)\nDoesn't run: Set default device (Technics), Tell me (Hi)", _inspector.FailText);
        Assert.False(_inspector.ShowsStopSwitch);
        Assert.StartsWith("If it fails: runs Set default device (SONY)", _inspector.StepMoreText);
    }

    [Fact]
    public void ASavedValueThatOnlyChangesHowTheRunEndsStaysInViewAndUnchanged()
    {
        _canvas.Select("setTechnics");

        Assert.True(_inspector.ShowsStopSwitch);
        Assert.False(_inspector.StopsFlow);
        Assert.Contains("Done, with a problem", _inspector.StopSwitchNote);
        Assert.False(_canvas.HasChanges);
    }

    [Fact]
    public void AHiddenSwitchWritesNothing()
    {
        _canvas.Select("bt");
        _inspector.StopsFlow = false;

        Assert.Null(Saved("bt"));
        Assert.False(_canvas.HasChanges);
    }

    [Fact]
    public void TheSwitchSaysWhatItStops()
    {
        Reopen("beside");
        _canvas.Select("a");
        Assert.True(_inspector.ShowsStopSwitch);
        Assert.True(_inspector.StopsFlow);
        Assert.Equal("Nothing comes after it.", _inspector.FailText);
        Assert.Equal("Stops these too: B (Hi), Run together", _inspector.StopSwitchNote);

        _inspector.StopsFlow = false;

        Assert.Equal(FailurePolicy.Skip, Saved("a"));
        Assert.Equal("These keep going: B (Hi), Run together", _inspector.StopSwitchNote);
        Assert.Contains(_canvas.Find("a")!.Badges, b => b.Text == "Doesn't stop the flow");
        _inspector.StopsFlow = true;
        Assert.Null(Saved("a"));
    }

    [Fact]
    public void TurningTheSwitchUpdatesWhatTheCanvasDims()
    {
        Reopen("beside");
        _canvas.Select("a");
        _inspector.PreviewPolicy(_inspector.PolicyIndex);
        Assert.True(_canvas.Find("b")!.IsDimmed);

        _inspector.StopsFlow = false;
        Assert.False(_canvas.Find("b")!.IsDimmed);

        _inspector.PreviewPolicy(null);
        _inspector.StopsFlow = true;
        Assert.False(_canvas.Find("b")!.IsDimmed);
    }

    [Fact]
    public void AStepInACardPointsToTheCard()
    {
        Reopen("beside");
        _canvas.Select("m1");
        Assert.False(_inspector.ShowsStopSwitch);
        Assert.StartsWith("The other steps in Run together still finish, then the card fails.\nStops too: A (Hi), B (Hi).", _inspector.FailText);

        _canvas.Select("card");
        Assert.True(_inspector.ShowsStopSwitch);
        Assert.Equal("If Run together fails", _inspector.FailTitle);
    }

    [Fact]
    public void ALineTakesTheSwitchAwayAndBringsItBackAsItWas()
    {
        Reopen("beside");
        _canvas.Select("a");
        _inspector.StopsFlow = false;

        Assert.NotNull(_canvas.AddFallback("a", "notify"));
        _canvas.Select("a");
        Assert.False(_inspector.ShowsStopSwitch);
        Assert.DoesNotContain(_canvas.Find("a")!.Badges, b => b.Text == "Doesn't stop the flow");
        Assert.Equal(FailurePolicy.Skip, Saved("a"));

        _canvas.Disconnect(_canvas.Edges.Single(e => e.From == "a"));
        Assert.True(_inspector.ShowsStopSwitch);
        Assert.False(_inspector.StopsFlow);
    }

    [Fact]
    public void SeveralStepsOfferItOnlyWhereItChangesSomething()
    {
        _canvas.SelectOnly(["bt", "last"]);
        Assert.False(_inspector.ManyShowsPolicy);
        _canvas.SelectOnly(["bt", "setTechnics"]);
        Assert.True(_inspector.ManyShowsPolicy);
    }
}
