using CtrlAltDaze.Runtime.Triggers;

namespace CtrlAltDaze.Runtime.Tests;

/// <summary>Modern Standby sends only display on/off; classic S3 sends a resume message. Both must raise once per wake-up.</summary>
public sealed class ResumeDetectorTests : IDisposable
{
    private readonly ManualTime _time = new();
    private int _count;
    private readonly ResumeDetector _detector;

    public ResumeDetectorTests() => _detector = new ResumeDetector(_time, () => _count++);

    public void Dispose() => _time.Dispose();

    [Fact]
    public void TheFirstDisplayReadingIsABaseline()
    {
        _detector.DisplayState(1);
        _detector.DisplayState(0);
        Assert.Equal(0, _count);
    }

    [Fact]
    public void DisplayOffThenOnRaises()
    {
        _detector.DisplayState(1);
        _detector.DisplayState(0);
        _detector.DisplayState(1);
        Assert.Equal(1, _count);
    }

    [Fact]
    public void ABaselineOfOffThenOnRaises()
    {
        _detector.DisplayState(0); // registered while the screen was off: still a wake when it comes back
        _detector.DisplayState(1);
        Assert.Equal(1, _count);
    }

    [Fact]
    public void MouseWakesUnderTheScreensOffCoverDoNotRaise()
    {
        _detector.DisplayState(1);
        _detector.HoldScreens(true);
        _detector.DisplayState(0); // Turn screens off
        _detector.DisplayState(1); // a mouse move wakes the monitors to the black cover
        _detector.DisplayState(0); // Windows' display timeout
        _detector.DisplayState(1);
        _detector.HoldScreens(false); // a click or key took the cover away; the screens are already on
        Assert.Equal(0, _count);
    }

    [Fact]
    public void AClassicResumeStillRaisesUnderTheCover()
    {
        _detector.HoldScreens(true);
        _detector.ResumeAutomatic();
        Assert.Equal(1, _count);
    }

    [Fact]
    public void AfterTheCoverGoesDisplayWakesRaiseAgain()
    {
        _detector.DisplayState(1);
        _detector.HoldScreens(true);
        _detector.DisplayState(0);
        _detector.HoldScreens(false); // e.g. the session locked with the screens off
        _detector.DisplayState(1);
        Assert.Equal(1, _count);
    }

    [Fact]
    public void RepeatedOnReadingsDoNotRaise()
    {
        _detector.DisplayState(1);
        _detector.DisplayState(1);
        _detector.DisplayState(2);
        _detector.DisplayState(1);
        Assert.Equal(0, _count);
    }

    [Fact]
    public void ClassicResumeRaises()
    {
        _detector.ResumeAutomatic();
        Assert.Equal(1, _count);
    }

    [Fact]
    public void ClassicResumeAndDisplayOnForOneWakeRaiseOnce()
    {
        _detector.DisplayState(1);
        _detector.DisplayState(0);
        _time.Advance(TimeSpan.FromSeconds(3));
        _detector.ResumeAutomatic();
        _time.Advance(TimeSpan.FromSeconds(1));
        _detector.DisplayState(1);
        Assert.Equal(1, _count);
    }

    [Fact]
    public void ASecondWakeLaterRaisesAgain()
    {
        _detector.DisplayState(1);
        _detector.DisplayState(0);
        _detector.DisplayState(1);
        _time.Advance(ResumeDetector.Window + TimeSpan.FromSeconds(1));
        _detector.DisplayState(0);
        _detector.DisplayState(1);
        Assert.Equal(2, _count);
    }

    [Fact]
    public void ResetMakesTheNextReadingABaseline()
    {
        _detector.DisplayState(0);
        _detector.Reset();
        _detector.DisplayState(1);
        Assert.Equal(0, _count);
    }
}
