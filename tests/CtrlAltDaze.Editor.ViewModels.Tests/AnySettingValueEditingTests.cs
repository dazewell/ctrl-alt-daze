using CtrlAltDaze.Core.Catalog;
using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Core.Yaml;
using CtrlAltDaze.Editor.ViewModels.Inspector;

namespace CtrlAltDaze.Editor.ViewModels.Tests;

/// <summary>D-171 in the editor: the one value button beside every setting that can use a value, and what it does to each control.</summary>
public class AnySettingValueEditingTests
{
    private static readonly Flow Flow = ConfigYaml.Load("""
        flows:
          f:
            name: F
            nodes:
              - { id: ask, step: prompt.ask, name: How long, with: { mode: choose, question: Q, choices: [1h, 2h] } }
              - { id: x, step: wait, after: [ask], with: { duration: 5m } }
        """).Config!.Flows[0];

    private readonly List<ParamValue?> _writes = [];

    private ParamFieldViewModel Field(string step, string name, ParamValue? value)
    {
        var field = new ParamFieldViewModel(ProviderCatalog.Find(step)!.FindParam(name)!, (_, v) => _writes.Add(v), _ => true);
        field.SetValueContext(Flow, "x");
        field.Load(value, null);
        return field;
    }

    private static ValueChoice Answer(ParamFieldViewModel field) => field.ValueGroups.SelectMany(g => g.Rows).First(r => r.Title == "Answer");

    [Theory]
    [InlineData("wait", "duration", "5m")]
    [InlineData("power.control", "action", "lock")]
    [InlineData("audio.mute", "muted", "false")]
    [InlineData("audio.setVolume", "percent", "40")]
    public void AValueTakesTheControlsPlaceInOneWriteAndRemovingItBringsItBack(string step, string name, string written)
    {
        var field = Field(step, name, new ScalarParam(written));
        bool Control() => field.ShowsTimeBox || field.ShowsChoiceBox || field.ShowsSwitch || field.ShowsNumberBox;
        Assert.True(field.ShowsValueButton);
        Assert.True(Control());

        field.UseValue(Answer(field));

        Assert.Equal("{ask.answer}", Assert.Single(_writes)!.ToString());
        Assert.True(field.UsesValue);
        Assert.False(Control());
        Assert.Equal("Answer · How long", Assert.Single(field.Pills, p => p.IsPill).Text);

        field.RemovePill(field.Pills.Single(p => p.IsPill));

        Assert.Equal(2, _writes.Count);
        Assert.Null(_writes[1]);
        Assert.True(Control());
        if (field.IsChoice)
            Assert.Equal(field.Spec.Default, field.Choice);
        if (field.IsBoolean)
            Assert.True(field.IsOn); // "Muted" is on by default
    }

    [Theory]
    [InlineData("wait", "duration")]
    [InlineData("power.control", "action")]
    [InlineData("audio.mute", "muted")]
    public void AStoredValueLoadsAsAPillAndWritesNothing(string step, string name)
    {
        var field = Field(step, name, new ScalarParam("{ask.answer}"));

        Assert.True(field.UsesValue);
        Assert.True(field.HasPills);
        Assert.Empty(_writes);
    }

    [Theory]
    [InlineData("2 hours", "2h", "2h")]
    [InlineData("90", "1h30m", "1h30m")]
    [InlineData("20s", "20s", "20s")]
    [InlineData("soon", "soon", "soon")] // kept, so the problem under the box is about what was typed
    public void ATimeBoxShowsAndStoresWhatWasMeant(string typed, string shown, string stored)
    {
        var field = Field("wait", "duration", new ScalarParam("5m"));

        field.Text = typed;

        Assert.Equal(shown, field.Text);
        Assert.Equal(stored, Assert.Single(_writes)!.ToString());
    }

    [Fact]
    public void AKeyOrScreenListGetsTheValueAsOneMoreRow()
    {
        var keys = Field("pc.keys", "keys", new ListParam([new ScalarParam("Ctrl+C")]));
        keys.UseValue(Answer(keys));
        Assert.Equal(["Ctrl+C", "Answer · How long"], keys.Tokens.Select(t => t.Text));
        Assert.Equal(["Ctrl+C", "{ask.answer}"], ((ListParam)_writes[^1]!).Items.Select(i => i.ToString()));

        var screens = Field("display.outputs", "outputs", new ListParam([new ScalarParam("DELL")]));
        screens.UseValue(Answer(screens));
        var row = screens.Screens.Single(s => s.Title == "Answer · How long");
        Assert.True(row.IsChecked);
        row.IsChecked = false;
        Assert.Equal(["DELL"], ((ListParam)_writes[^1]!).Items.Select(i => i.ToString()));
    }

    [Fact]
    public void AnArgumentLineAndAHeaderShowTheStepsNameAndStoreItsId()
    {
        var args = Field("process.run", "args", new ListParam([new ScalarParam("--for"), new ScalarParam("{ask.answer}")]));
        Assert.Equal(["--for", "{How long: Answer}"], args.Text.ReplaceLineEndings("\n").Split('\n'));
        args.Text += Environment.NewLine + "{How long: Answer}";
        Assert.Equal(["--for", "{ask.answer}", "{ask.answer}"], ((ListParam)_writes[^1]!).Items.Select(i => i.ToString()));

        var headers = Field("http.request", "headers", null);
        headers.Text = "X-For: {How long: Answer}";
        Assert.Equal("{ask.answer}", ((MapParam)_writes[^1]!).Entries["X-For"].ToString());
    }

    [Theory]
    [InlineData("process.run", "path")]
    [InlineData("script.powershell", "script")]
    [InlineData("http.request", "credential")]
    [InlineData("flow.run", "flow")]
    public void AFixedSettingHasNoButton(string step, string name) => Assert.False(Field(step, name, null).ShowsValueButton);

    [Fact]
    public void OnlyATextKeepsARowForItsValues()
    {
        Assert.True(Field("notify", "text", null).ShowsSlot);
        Assert.False(Field("wait", "duration", null).ShowsSlot);
        Assert.False(Field("pc.keys", "keys", null).ShowsSlot);
    }
}
