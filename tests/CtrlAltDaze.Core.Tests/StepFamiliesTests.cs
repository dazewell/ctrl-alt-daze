using CtrlAltDaze.Core.Catalog;
using CtrlAltDaze.Core.Model;

namespace CtrlAltDaze.Core.Tests;

/// <summary>D-174: one entry for steps that do one job in several ways, and settings that show only when they matter.</summary>
public class StepFamiliesTests
{
    private static StepNode Step(string step, params (string Name, string Value)[] with) =>
        new("s", step) { With = new(with.Select(w => new KeyValuePair<string, ParamValue>(w.Name, new ScalarParam(w.Value)))) };

    private static Dictionary<string, string> With(StepNode step) => step.With.ToDictionary(e => e.Key, e => ((ScalarParam)e.Value).Text);

    [Fact]
    public void EveryCheckIsAWayOfCheckAndEveryWayIsAStepOnce()
    {
        Assert.Equal(ProviderCatalog.Checks.Order(), StepFamilies.Check.Variants.Select(v => v.Step).Order());
        var ways = StepFamilies.All.SelectMany(f => f.Variants).ToList();
        Assert.All(ways, w => Assert.NotNull(ProviderCatalog.Find(w.Step)));
        Assert.Equal(ways.Count, ways.Select(w => (w.Step, w.Value)).Distinct().Count());
        Assert.All(StepFamilies.All, f => Assert.Equal(f.Variants.Count, f.Variants.Select(v => v.Label).Distinct().Count()));
        Assert.Equal(ProviderCatalog.All.Where(d => d.Answers).Select(d => d.Id).Order(), StepFamilies.Ask.Variants.Select(v => v.Step).Distinct().Order());
    }

    [Fact]
    public void EveryStepThatAsksGivesTheSameTwoValues()
    {
        foreach (var d in ProviderCatalog.All.Where(d => d.Answers))
            Assert.Equal([Prompts.AnswerValue, Prompts.AnswerTextValue], d.Values.Select(v => v.Name).Where(n => n.StartsWith("answer", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("prompt.ask", null, "Yes or No")]
    [InlineData("prompt.ask", "confirm", "Yes or No")]
    [InlineData("prompt.ask", "choose", "My own list")]
    [InlineData("prompt.pick", null, "My devices")]
    [InlineData("menu.show", null, "My flows")]
    public void TheWayIsReadFromTheStep(string step, string? mode, string label) =>
        Assert.Equal(label, StepFamilies.VariantOf(mode is null ? Step(step) : Step(step, ("mode", mode)))!.Label);

    [Fact]
    public void ANewWayKeepsWhatMeansTheSame()
    {
        var ask = Step("prompt.ask", ("question", "Which one?"), ("timeout", "1m"), ("onTimeout", "use-default"), ("default", "no"), ("flag", "f")) with { Name = "Mine", OnFailure = FailurePolicy.Skip };

        var pick = StepFamilies.Switch(ask, StepFamilies.Ask.Variants[2]);
        Assert.Equal(("prompt.pick", "Mine", FailurePolicy.Skip), (pick.Step, pick.Name, pick.OnFailure));
        Assert.Equal(new() { ["question"] = "Which one?", ["timeout"] = "1m", ["onTimeout"] = "use-default" }, With(pick));

        var menu = StepFamilies.Switch(pick, StepFamilies.Ask.Variants[3]);
        Assert.Equal(new() { ["title"] = "Which one?", ["closeAfter"] = "1m" }, With(menu));

        Assert.Equal(new() { ["mode"] = "choose", ["question"] = "Which one?", ["timeout"] = "1m" }, With(StepFamilies.Switch(menu, StepFamilies.Ask.Variants[1])));
    }

    [Fact]
    public void AValueTheNewWayCantHoldGoes()
    {
        var pick = StepFamilies.Switch(Step("prompt.ask", ("question", "Q"), ("onTimeout", "skip")), StepFamilies.Ask.Variants[2]);
        Assert.Equal(["question"], pick.With.Keys);

        var volume = StepFamilies.All.Single(f => f.Title == "Set volume");
        var android = StepFamilies.Switch(Step("audio.setVolume", ("device", "technics"), ("percent", "{ask.answer}")), volume.Variants[1]);
        Assert.Equal(new() { ["percent"] = "{ask.answer}" }, With(android)); // an audio device is no Android device

        var service = StepFamilies.Check.Variants.Single(v => v.Step == "service.check");
        Assert.Empty(StepFamilies.Switch(Step("flag.check", ("name", "gaming")), service).With); // "name" is a flag there, a service here
    }

    [Fact]
    public void TheSameWayChangesNothing()
    {
        var step = Step("prompt.ask", ("question", "Q"));
        Assert.Same(step, StepFamilies.Switch(step, StepFamilies.Ask.Variants[0]));
    }

    [Theory]
    [InlineData("value.check", "to", "is", "contains", true)]
    [InlineData("value.check", "to", "is", "isEmpty", false)]
    [InlineData("value.check", "to", "is", "{ask.answer}", true)]
    [InlineData("prompt.ask", "choices", "mode", "choose", true)]
    [InlineData("prompt.ask", "choices", "mode", "confirm", false)]
    [InlineData("prompt.ask", "default", "onTimeout", "stop", false)]
    [InlineData("text.extract", "until", "by", "between", true)]
    [InlineData("text.extract", "until", "by", "line", false)]
    [InlineData("flow.run", "until", "repeat", "3", true)]
    [InlineData("flow.run", "until", "repeat", "1", false)]
    [InlineData("flow.run", "until", "wait", "false", false)]
    public void SettingsShowWhenTheyMatter(string step, string setting, string by, string value, bool shown)
    {
        var d = ProviderCatalog.Find(step)!;
        Assert.Equal(shown, d.Shows(d.FindParam(setting)!, Step(step, (by, value)).With));
        Assert.True(d.Shows(d.FindParam(setting)!, Step(step, (by, value), (setting, "x")).With)); // written ones are never hidden
    }

    [Fact]
    public void EveryShownWhenNamesASettingOfItsStep()
    {
        foreach (var d in ProviderCatalog.All)
        {
            foreach (var when in d.Params.Select(p => p.When).OfType<ShownWhen>())
            {
                var decides = d.FindParam(when.Param);
                Assert.True(decides is not null, $"{d.Id}: {when.Param}");
                if (decides.Kind == ParamKind.Choice)
                    Assert.All(when.Values, v => Assert.Contains(v, decides.Choices));
            }
        }
    }
}
