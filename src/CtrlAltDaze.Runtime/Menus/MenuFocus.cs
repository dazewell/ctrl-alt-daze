using CtrlAltDaze.Core.Input;
using CtrlAltDaze.Runtime.Triggers;

namespace CtrlAltDaze.Runtime.Menus;

/// <summary>The window in front, as Windows sees it (the engine binds user32; tests fake it). A window is its handle, 0 = none.</summary>
public interface IForeground
{
    nint Current { get; }

    /// <summary>Asks Windows to put <paramref name="window"/> in front; false when it refuses (the foreground lock).</summary>
    bool Activate(nint window);
}

/// <summary>
/// The open menu's hold on the focus (D-199). Windows can't hide a controller from other apps, but many ignore it while
/// they aren't in front, so the menu is in front while it is open. It gives the focus back only once the pad is let go:
/// the press that picked or closed must not land in the app underneath. When Windows refuses the focus the menu works
/// without it. One thread (the message thread) owns it; only <see cref="OnReading"/> may come from any thread.
/// </summary>
/// <param name="foreground">The window in front.</param>
/// <param name="time">For <see cref="LongestWait"/>.</param>
/// <param name="post">Runs an action on the owning thread, later.</param>
public sealed class MenuFocus(IForeground foreground, TimeProvider time, Action<Action> post)
{
    /// <summary>A button held longer than this (or stuck) no longer keeps the answer waiting.</summary>
    public static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(2);

    private const float StickCentred = 0.3f; // as MenuModel's stick: under it the stick counts as let go

    private nint _own, _before;
    private bool _held;
    private Action? _then;
    private ITimer? _timer;
    private volatile bool _padDown;

    /// <summary>The app the menu is over: the one it took the focus from while it has it, else the one in front.</summary>
    public nint Underneath
    {
        get
        {
            var current = foreground.Current;
            return current != 0 && current == _own ? _before : current;
        }
    }

    /// <summary>Puts <paramref name="own"/> in front and remembers what was there; false when Windows refuses.</summary>
    public bool Take(nint own)
    {
        Settle();
        var current = foreground.Current;
        if (current != own)
            _before = current;
        _own = own;
        _padDown = false;
        return _held = foreground.Activate(own);
    }

    /// <summary>Every controller reading while the menu is open or waiting for the buttons.</summary>
    public void OnReading(PadReading reading)
    {
        var down = reading.Buttons != GamepadButtons.None
            || Math.Max(Math.Abs(reading.StickX), Math.Abs(reading.StickY)) >= StickCentred;
        var letGo = _padDown && !down;
        _padDown = down;
        if (letGo)
            post(() =>
            {
                if (!_padDown)
                    Settle();
            });
    }

    /// <summary>The menu ended: gives the focus back, then runs <paramref name="then"/>, at once or when the pad is let go.</summary>
    public void Release(Action then)
    {
        ArgumentNullException.ThrowIfNull(then);
        Settle();
        _then = then;
        if (!_held || !_padDown || foreground.Current != _own)
        {
            Settle();
            return;
        }
        // A timer that fires late must not end a later wait: it settles only its own.
        _timer = time.CreateTimer(_ => post(() =>
        {
            if (ReferenceEquals(_then, then))
                Settle();
        }), null, LongestWait, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Ends a wait for the buttons now; does nothing without one.</summary>
    public void Settle()
    {
        if (_then is not { } then)
            return;
        _then = null;
        _timer?.Dispose();
        _timer = null;
        // Someone else in front already (a click outside, Alt+Tab, a program that opened) keeps the focus.
        if (_held && _before != 0 && foreground.Current == _own)
            foreground.Activate(_before);
        _held = false;
        then();
    }
}
