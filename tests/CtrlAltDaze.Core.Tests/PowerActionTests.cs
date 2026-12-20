using CtrlAltDaze.Core.Catalog;
using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Core.Validation;
using CtrlAltDaze.Core.Yaml;

namespace CtrlAltDaze.Core.Tests;

/// <summary>D-168: Power's "After", in the reader the step uses and in the validator.</summary>
public class PowerActionTests
{
    private static List<Problem> Validate(string with, string before = "")
    {
        var load = ConfigYaml.Load("flows:\n  f:\n    nodes:\n" + before
            + "      - { id: p, step: power.control" + (before.Length > 0 ? ", after: [ask]" : "") + ", with: { " + with + " } }\n");
        Assert.Empty(load.Problems);
        return [.. ConfigValidator.Validate(load.Config!).Where(p => p.Severity == Severity.Error)];
    }

    [Theory]
    [InlineData("1h", 60)]
    [InlineData("1h30m", 90)]
    [InlineData("1h 30m", 90)]
    [InlineData("90", 90)]
    [InlineData("45 min", 45)]
    [InlineData("30 minutes", 30)]
    [InlineData("2 hours", 120)]
    [InlineData("1 hour 15 minutes", 75)]
    [InlineData("1.5h", 90)]
    [InlineData("2,5 h", 150)]
    [InlineData(" 4H ", 240)]
    [InlineData("24h", 1440)]
    [InlineData("now", 0)]
    [InlineData("0", 0)]
    public void ReadsWhatAPersonWouldWriteInAMenu(string text, int minutes)
    {
        Assert.True(PowerAfter.TryRead(text, out var delay, out var problem), problem);
        Assert.Equal(TimeSpan.FromMinutes(minutes), delay);
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("Off")]
    [InlineData(" stop ")]
    public void CancelWordsCancel(string text)
    {
        Assert.True(PowerAfter.TryRead(text, out var delay, out _));
        Assert.Null(delay);
    }

    [Theory]
    [InlineData("", "After is empty")]
    [InlineData("soon", "After isn't a time")]
    [InlineData("25h", "at most 24 hours")]
    [InlineData("1m1h", "After isn't a time")]
    [InlineData("-1h", "After isn't a time")]
    public void RefusesWithASentenceThatNeverRepeatsTheText(string text, string says)
    {
        Assert.False(PowerAfter.TryRead(text, out _, out var problem));
        Assert.Contains(says, problem, StringComparison.Ordinal);
        if (text.Trim().Length > 1)
            Assert.DoesNotContain(text.Trim(), problem, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("after: 2h")]
    [InlineData("action: shutDown, after: cancel")]
    [InlineData("action: lock, after: 0, warn: false")]
    public void WrittenTimesThatReadAreValid(string with) => Assert.Empty(Validate(with));

    [Fact]
    public void AWrittenTimeThatDoesntReadIsAnError() =>
        Assert.Equal("flows.f.nodes.p.with.after", Assert.Single(Validate("after: soon")).Path);

    [Fact]
    public void AnUnknownActionIsAnError() =>
        Assert.Equal("flows.f.nodes.p.with.action", Assert.Single(Validate("action: explode")).Path);

    [Fact]
    public void AnAskAnswerIsReadWhenTheStepRuns() =>
        Assert.Empty(Validate("after: '{ask.answer}'",
            "      - { id: ask, step: prompt.ask, with: { mode: choose, question: Sleep in, choices: [1h, 2h, 4h, Cancel] } }\n"));

    [Fact]
    public void TheStepIsInTheCatalogWithEveryActionCaptioned()
    {
        var d = ProviderCatalog.Find(ProviderCatalog.PowerControlId)!;
        Assert.Equal("Control power", d.Title);
        var action = d.FindParam(PowerAfter.ActionParam)!;
        Assert.Equal(PowerAfter.Actions, action.Choices);
        Assert.Equal(action.Choices.Count, action.Captions.Count);
        Assert.True(StepValues.Takes(d.FindParam(PowerAfter.Param)!));
    }
}
