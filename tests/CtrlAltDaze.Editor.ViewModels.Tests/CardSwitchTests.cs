using CtrlAltDaze.Core.Catalog;
using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Editor.ViewModels.Canvas;

namespace CtrlAltDaze.Editor.ViewModels.Tests;

/// <summary>A switch on a step's card is said in words, and only when it isn't at its usual setting.</summary>
public sealed class CardSwitchTests
{
    private static string Card(string step, params (string Name, string Value)[] with) =>
        CanvasNodeViewModel.Summarize(new StepNode("s", step) { With = new(with.ToDictionary(w => w.Name, w => (ParamValue)new ScalarParam(w.Value))) },
            ProviderCatalog.Find(step), Configuration.Empty);

    [Theory]
    [InlineData("false", "Tea is ready · No sound")]
    [InlineData("False", "Tea is ready · No sound")]
    [InlineData("true", "Tea is ready")]
    [InlineData("{ask.answer}", "Tea is ready · Play the notification sound: {ask.answer}")]
    public void ShowMessageSaysNoSound(string sound, string says) =>
        Assert.Equal(says, Card("notify", ("text", "Tea is ready"), ("sound", sound)));

    [Fact]
    public void ASwitchThatIsUsuallyOffReadsAsItsTitleWhenOn()
    {
        Assert.Equal("quiet · Keep after a restart", Card("flag.set", ("name", "quiet"), ("remember", "true")));
        Assert.Equal("quiet · Off", Card("flag.set", ("name", "quiet"), ("value", "false")));
    }

    [Fact]
    public void EverySwitchThatIsUsuallyOnHasWordsForOff() =>
        Assert.Empty(ProviderCatalog.All.SelectMany(d => d.Params.Select(p => (Step: d.Id, Spec: p)))
            .Where(p => p.Spec is { Kind: ParamKind.Boolean, Default: "true", OffCaption: null }).Select(p => $"{p.Step}.{p.Spec.Name}"));
}
