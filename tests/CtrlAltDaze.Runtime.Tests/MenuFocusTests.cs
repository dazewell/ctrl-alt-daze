using CtrlAltDaze.Core.Input;
using CtrlAltDaze.Runtime.Menus;
using CtrlAltDaze.Runtime.Triggers;

namespace CtrlAltDaze.Runtime.Tests;

/// <summary>The menu is in front while it is open, and the press that ends it never reaches the app underneath (D-199).</summary>
public sealed class MenuFocusTests : IDisposable
{
    private const nint Menu = 10, Game = 20, Other = 30;

    private readonly ManualTime _time = new();
    private readonly Screen _screen = new() { Current = Game };
    private readonly Queue<Action> _posted = new();
    private readonly MenuFocus _focus;
    private int _ended;

    public MenuFocusTests() => _focus = new MenuFocus(_screen, _time, _posted.Enqueue);

    public void Dispose() => _time.Dispose();

    private sealed class Screen : IForeground
    {
        public bool Refuses;
        public nint Current { get; set; }

        public bool Activate(nint window)
        {
            if (Refuses)
                return false;
            Current = window;
            return true;
        }
    }

    private static readonly PadReading Idle = new(GamepadButtons.None), PressA = new(GamepadButtons.A);

    private void RunPosted()
    {
        while (_posted.TryDequeue(out var action))
            action();
    }

    /// <summary>What the answer's flow finds in front is what matters: record it when the menu ends.</summary>
    private nint _inFrontAtEnd;

    private void End()
    {
        _ended++;
        _inFrontAtEnd = _screen.Current;
    }

    [Fact]
    public void ThePressThatPicksIsLetGoBeforeTheGameIsInFrontAgain()
    {
        Assert.True(_focus.Take(Menu));
        Assert.Equal(Menu, _screen.Current);
        _focus.OnReading(Idle);
        _focus.OnReading(PressA);
        _focus.Release(End);
        _focus.OnReading(PressA);
        RunPosted();
        Assert.Equal((0, Menu), (_ended, _screen.Current));

        _focus.OnReading(Idle);
        RunPosted();

        Assert.Equal((1, Game), (_ended, _inFrontAtEnd));
        _time.Advance(MenuFocus.LongestWait);
        RunPosted();
        Assert.Equal(1, _ended);
    }

    [Fact]
    public void WithNothingHeldTheFocusGoesBackAtOnce()
    {
        _focus.Take(Menu);
        _focus.OnReading(PressA);
        _focus.OnReading(Idle);

        _focus.Release(End);

        Assert.Equal((1, Game), (_ended, _inFrontAtEnd));
    }

    [Fact]
    public void AStickHeldOverKeepsTheFocusTooAndRestingOffCentreDoesNot()
    {
        _focus.Take(Menu);
        _focus.OnReading(new PadReading(GamepadButtons.None, 0, -0.9f));
        _focus.Release(End);
        Assert.Equal(0, _ended);

        _focus.OnReading(new PadReading(GamepadButtons.None, 0.1f, -0.1f));
        RunPosted();

        Assert.Equal((1, Game), (_ended, _inFrontAtEnd));
    }

    [Fact]
    public void AStuckButtonHoldsTheAnswerForTwoSecondsAtMost()
    {
        _focus.Take(Menu);
        _focus.OnReading(PressA);
        _focus.Release(End);

        _time.Advance(MenuFocus.LongestWait - TimeSpan.FromMilliseconds(1));
        RunPosted();
        Assert.Equal(0, _ended);
        _time.Advance(TimeSpan.FromMilliseconds(1));
        RunPosted();

        Assert.Equal((1, Game), (_ended, _inFrontAtEnd));
    }

    [Fact]
    public void AnotherAppPutInFrontMeanwhileKeepsTheFocusAndNothingWaits()
    {
        _focus.Take(Menu);
        _focus.OnReading(PressA);
        _screen.Current = Other;

        _focus.Release(End);

        Assert.Equal((1, Other), (_ended, _screen.Current));
    }

    [Fact]
    public void WhenWindowsRefusesTheFocusTheMenuEndsAsBefore()
    {
        _screen.Refuses = true;
        Assert.False(_focus.Take(Menu));
        _focus.OnReading(PressA);

        _focus.Release(End);

        Assert.Equal((1, Game), (_ended, _screen.Current));
    }

    [Fact]
    public void AMenuOpenedDuringTheWaitEndsItAndTheGameStillGetsTheFocusBack()
    {
        _focus.Take(Menu);
        _focus.OnReading(PressA);
        _focus.Release(End);

        _focus.Take(Menu);
        Assert.Equal((1, Menu), (_ended, _screen.Current));
        _time.Advance(MenuFocus.LongestWait);
        RunPosted();
        Assert.Equal(Menu, _screen.Current); // the first wait's timer leaves the second menu alone

        _focus.Release(End);
        Assert.Equal((2, Game), (_ended, _inFrontAtEnd));
    }

    [Fact]
    public void UnderneathIsTheAppTheMenuCoversNotTheMenu()
    {
        Assert.Equal(Game, _focus.Underneath);
        _focus.Take(Menu);
        Assert.Equal(Game, _focus.Underneath);
        _screen.Current = Other;
        Assert.Equal(Other, _focus.Underneath);
    }
}
