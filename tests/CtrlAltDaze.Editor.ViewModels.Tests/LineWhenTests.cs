using CtrlAltDaze.Core.Layout;
using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Core.Validation;
using CtrlAltDaze.Editor.ViewModels.Canvas;
using CtrlAltDaze.Editor.ViewModels.Config;
using CtrlAltDaze.Editor.ViewModels.Inspector;

namespace CtrlAltDaze.Editor.ViewModels.Tests;

/// <summary>When a line runs is set on the line (D-185); a step that still ignores failures keeps working and says so.</summary>
public sealed class LineWhenTests : IDisposable
{
    // The user's Connect Headphones flow: both ways ran when the Technics didn't connect, and nothing on the canvas said so.
    private const string Yaml = """
        version: 1
        settings:
          stepDefaults:
            network.internet: { onFailure: ignore }
        flows:
          f:
            name: F
            nodes:
              - { id: old, step: wait, with: { duration: 1s }, onFailure: ignore }
              - { id: out, step: wait, with: { duration: 1s }, after: [old] }
              - { id: sony, step: wait, with: { duration: 1s }, after: [{ id: old, when: failure }] }
              - { id: last, step: wait, with: { duration: 1s }, after: [out], onFailure: ignore }
              - { id: plain, step: wait, with: { duration: 1s }, after: [sony] }
              - { id: typed, step: network.internet, after: [sony] }
              - { id: typedNext, step: wait, with: { duration: 1s }, after: [typed] }
              - { id: card, group: [m1, m2], after: [plain] }
              - { id: m1, step: wait, with: { duration: 1s } }
              - { id: m2, step: wait, with: { duration: 1s } }
              - { id: end, step: wait, with: { duration: 1s }, after: [card] }
        """;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "CtrlAltDaze.Tests-" + Guid.NewGuid().ToString("N"));
    private readonly ManualTime _time = new();
    private readonly ConfigSession _session;
    private readonly FlowCanvasViewModel _canvas;
    private readonly InspectorViewModel _inspector;
    private readonly List<string> _notes = [];

    public LineWhenTests()
    {
        Directory.CreateDirectory(_folder);
        var path = Path.Combine(_folder, "config.yaml");
        File.WriteAllText(path, Yaml);
        _session = new ConfigSession(new ConfigStore(path, Path.Combine(_folder, "backups"), _time), _time, action => action());
        _session.Load();
        _canvas = new FlowCanvasViewModel(_session, "f");
        _canvas.Noted += (_, note) => _notes.Add(note.Text);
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

    private CanvasEdgeViewModel Line(string from, string to) => _canvas.Edges.Single(e => e.From == from && e.To == to);

    private Node Step(string id) => _canvas.Flow!.FindNode(id)!;

    private EdgeWhen When(string from, string to) => Step(to).After.Single(e => e.From == from).When;

    [Fact]
    public void LinesSayWhenTheyRun()
    {
        Assert.Equal("Even if it fails", Line("old", "out").Chip);
        Assert.Equal("Only if it fails", Line("old", "sony").Chip);
        Assert.Equal("Even if it fails", Line("typed", "typedNext").Chip); // from the type's default
        Assert.Null(Line("sony", "plain").Chip); // nothing to tell apart

        _canvas.SetWhen(Line("sony", "typed"), EdgeWhen.Always);

        Assert.Equal("Always", Line("sony", "typed").Chip);
        Assert.Equal("When it works", Line("sony", "plain").Chip);
    }

    [Fact]
    public void OpeningAStepThatIgnoresFailuresChangesNothing()
    {
        foreach (var id in new[] { "old", "last", "typed" })
        {
            _canvas.Select(id);
            Assert.Equal(2, _inspector.PolicyIndex);
            Assert.True(_inspector.OffersDoesntMatter);
        }

        Assert.False(_canvas.HasChanges);
    }

    [Fact]
    public void SettingOneLineMovesTheOldSettingOntoTheOthersInOneUndoStep()
    {
        var original = _canvas.Flow;

        _canvas.SetWhen(Line("old", "sony"), EdgeWhen.Success);

        Assert.Equal(FailurePolicy.Skip, Step("old").OnFailure);
        Assert.Equal(EdgeWhen.Always, When("old", "out"));
        Assert.Equal(EdgeWhen.Success, When("old", "sony"));
        Assert.Equal([FlowCanvasViewModel.OntoLinesNote], _notes);
        _canvas.Undo();
        Assert.Equal(original, _canvas.Flow);
    }

    [Fact]
    public void WhenItWorksCanBePickedOnALineThatRanEvenIfItFails()
    {
        _canvas.Select("old");
        var line = _inspector.Connections.Single(c => c.To == "out");
        Assert.Equal(["Even if it fails", "When it works", "Only if it fails", "Always"], line.Options);
        Assert.Equal(0, line.WhenIndex);

        line.WhenIndex = 1;

        Assert.Equal(EdgeWhen.Success, When("old", "out"));
        Assert.Equal(FailurePolicy.Skip, Step("old").OnFailure);
        Assert.Equal("When it works", Line("old", "out").Chip);
        Assert.Equal(["When it works", "Only if it fails", "Always"], _inspector.Connections.Single(c => c.To == "out").Options);
    }

    [Fact]
    public void AStepWhoseTypeIgnoresFailuresGetsItsOwnSkip()
    {
        _canvas.SetWhen(Line("typed", "typedNext"), EdgeWhen.Always);

        Assert.Equal(FailurePolicy.Skip, Step("typed").OnFailure);
        Assert.Equal(EdgeWhen.Always, When("typed", "typedNext"));
    }

    [Fact]
    public void ItDoesntMatterShowsOnlyWhereItIsSet()
    {
        bool Offered(string id)
        {
            _canvas.Select(id);
            return _inspector.OffersDoesntMatter;
        }

        Assert.False(Offered("sony"));
        Assert.False(Offered("card"));
        Assert.False(Offered("end"));
        Assert.False(Offered("m1"));
        Assert.True(Offered("last"));
        Assert.True(Offered("typed")); // from the type's default
        _canvas.SelectOnly(["old", "last"]);
        Assert.True(_inspector.ManyOffersDoesntMatter);
        _canvas.SelectOnly(["last", "end"]);
        Assert.False(_inspector.ManyOffersDoesntMatter);

        _canvas.Select("last");
        _inspector.PolicyIndex = 1;
        Assert.False(_inspector.OffersDoesntMatter);
    }

    [Fact]
    public void TheFirstLineOfAStepWhoseFailureDidntMatterIsAlways()
    {
        var original = _canvas.Flow;

        Assert.Equal(ConnectRefusal.None, _canvas.Connect("last", "end"));

        Assert.Equal(EdgeWhen.Always, When("last", "end"));
        Assert.Equal(FailurePolicy.Skip, Step("last").OnFailure);
        Assert.Equal([FlowCanvasViewModel.OntoLinesNote], _notes);
        _canvas.Undo();
        Assert.Equal(original, _canvas.Flow);
    }

    [Fact]
    public void AnAlwaysLineSwitchesStopToSkip()
    {
        _canvas.SetWhen(Line("card", "end"), EdgeWhen.Always);

        Assert.Equal(FailurePolicy.Skip, Step("card").OnFailure);
        Assert.Equal([FlowCanvasViewModel.AlwaysPolicyNote], _notes);
    }

    [Fact]
    public void AFailureThatDoesntMatterIsNotSavedForEveryStepOfTheType()
    {
        _canvas.Select("last");
        Assert.DoesNotContain("It doesn't matter", _inspector.UseForAllValues);

        _inspector.ApplyUseForAllCommand.Execute(null);

        Assert.Null(_session.Current.Settings.StepDefaults["wait"].OnFailure);
    }

    [Fact]
    public void ValidateWarnsWhenBothWaysRun()
    {
        var problems = ConfigValidator.Validate(_session.Current).Where(p => p.Path.EndsWith(".onFailure", StringComparison.Ordinal));

        Assert.Equal("flows.f.nodes.old.onFailure", Assert.Single(problems).Path);
    }
}
