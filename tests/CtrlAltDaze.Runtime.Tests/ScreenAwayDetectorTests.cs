using CtrlAltDaze.Runtime.Triggers;

namespace CtrlAltDaze.Runtime.Tests;

/// <summary>T24.4: only a change raises; the value Windows reports on registration is the baseline.</summary>
public sealed class ScreenAwayDetectorTests
{
    private readonly ScreenAwayDetector _detector = new();

    [Fact]
    public void TheFirstReadingsAreBaselines()
    {
        Assert.Null(_detector.Display(0));
        Assert.Null(_detector.Presence(1));
    }

    [Fact]
    public void OnlyAChangeRaisesDisplayEvents()
    {
        Assert.Null(_detector.Display(1));
        Assert.Null(_detector.Display(1));
        Assert.Equal("display.off", _detector.Display(0));
        Assert.Null(_detector.Display(0));
        Assert.Equal("display.on", _detector.Display(1));
    }

    [Fact]
    public void UnderTheScreensOffCoverOnlyTheFirstOffAndTheLastOnRaise()
    {
        _detector.Display(1);
        Assert.Null(_detector.Hold(true)); // the cover goes up before the screens go off
        Assert.Equal("display.off", _detector.Display(0));
        Assert.Null(_detector.Display(1)); // a mouse move wakes the monitors to black
        Assert.Null(_detector.Display(0)); // Windows' display timeout
        Assert.Null(_detector.Display(1));
        Assert.Equal("display.on", _detector.Hold(false)); // a click or key: the desktop is back
        Assert.Null(_detector.Display(1));
    }

    [Fact]
    public void WithTheScreensKeptOnTheCoverItselfIsOffAndOn()
    {
        _detector.Display(1);
        Assert.Equal("display.off", _detector.Hold(true, screensStayOn: true)); // Modern Standby: never powered off
        Assert.Null(_detector.Display(2)); // dimmed or on readings meanwhile change nothing
        Assert.Null(_detector.Display(1));
        Assert.Equal("display.on", _detector.Hold(false));
    }

    [Fact]
    public void ACoverGoneWithTheScreensOffRaisesOnLater()
    {
        _detector.Display(1);
        _detector.Hold(true);
        _detector.Display(0);
        Assert.Null(_detector.Hold(false)); // e.g. the session locked
        Assert.Equal("display.on", _detector.Display(1));
    }

    [Fact]
    public void DimmingIsNotOffOrOn()
    {
        _detector.Display(1);
        Assert.Null(_detector.Display(2));
        Assert.Equal("display.off", _detector.Display(0));
        Assert.Equal("display.on", _detector.Display(2));
        Assert.Null(_detector.Display(1));
    }

    [Fact]
    public void OnlyAChangeRaisesPresenceEvents()
    {
        Assert.Null(_detector.Presence(0));
        Assert.Equal("session.away", _detector.Presence(1));
        Assert.Null(_detector.Presence(2)); // not present -> inactive is still away
        Assert.Equal("session.back", _detector.Presence(0));
        Assert.Null(_detector.Presence(0));
    }

    [Fact]
    public void ResetMakesTheNextReadingABaseline()
    {
        _detector.Display(1);
        _detector.Presence(0);
        _detector.Reset();
        Assert.Null(_detector.Display(0));
        Assert.Null(_detector.Presence(1));
        Assert.Equal("display.on", _detector.Display(1));
    }
}
