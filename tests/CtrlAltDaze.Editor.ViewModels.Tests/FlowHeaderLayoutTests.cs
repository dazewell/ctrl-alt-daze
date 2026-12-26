namespace CtrlAltDaze.Editor.ViewModels.Tests;

/// <summary>Widths as measured on ZenBoo with the flow "Desk setup (simulated)"; 200 of the window is the menu, 52 the margins.</summary>
public sealed class FlowHeaderLayoutTests
{
    [Theory]
    [InlineData(388, 362, 194, 2.25, true)] // 640 wide, 225%: the reported case
    [InlineData(648, 362, 194, 2.25, true)] // 900 wide, 225%: the commands were gone here too
    [InlineData(388, 170, 160, 1, true)] // 640 wide, 100%
    [InlineData(848, 170, 160, 1, false)] // the default window stays one row
    public void TheNameGetsItsOwnRowWhenTheCommandsWouldNotFit(double width, double name, double buttons, double scale, bool wraps) =>
        Assert.Equal(wraps, FlowHeaderLayout.Wraps(width, name, buttons, 16, scale));

    [Fact]
    public void OneRowAlwaysLeavesTheCommandsWhatTheyNeed()
    {
        foreach (var scale in new[] { 1, 1.5, 2.25 })
            for (var width = 300d; width < 2000; width++)
                if (!FlowHeaderLayout.Wraps(width, 300, 180, 16, scale))
                    Assert.True(width - 300 - 180 - 32 >= FlowHeaderLayout.CommandsNeed(scale));
    }

    /// <summary>Exactly enough room is enough: no second row for nothing.</summary>
    [Fact]
    public void ItWrapsOnePixelBelowTheNeed()
    {
        var need = 300 + 180 + 32 + FlowHeaderLayout.CommandsNeed(1);
        Assert.False(FlowHeaderLayout.Wraps(need, 300, 180, 16, 1));
        Assert.True(FlowHeaderLayout.Wraps(need - 1, 300, 180, 16, 1));
    }
}
