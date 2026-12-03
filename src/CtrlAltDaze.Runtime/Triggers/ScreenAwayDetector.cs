namespace CtrlAltDaze.Runtime.Triggers;

/// <summary>
/// Turns the two power-setting readings into <c>display.off/on</c> and <c>session.away/back</c> (T24.4). Windows sends
/// the current value once on registration; that first reading is the baseline, never an event, so only a change
/// raises. Dimmed counts as "on" (nothing changes for the user), every presence value but 0 counts as "away".
/// Windows calls on its own thread; thread-safe.
/// </summary>
public sealed class ScreenAwayDetector
{
    private readonly Lock _lock = new();
    private int _off = -1; // -1 = no baseline yet; 1 = the screens are off, 0 = on or dimmed
    private int _away = -1; // -1 = no baseline yet; 1 = away, 0 = at the PC
    private int _actual = -1; // the last display reading, also while held
    private bool _held;

    /// <summary>
    /// "Turn screens off" covers the screens (true) or the cover is gone (false), D-164. While held, the monitors waking
    /// to the black cover on a mouse move is no <c>display.on</c> (nor the next <c>display.off</c>); when the cover
    /// goes with the screens on, that is the one <c>display.on</c>. <paramref name="screensStayOn"/> (Modern Standby,
    /// X-022): the monitors are never powered off, so covering is the <c>display.off</c>. Returns the event to raise, or null.
    /// </summary>
    public string? Hold(bool held, bool screensStayOn = false)
    {
        lock (_lock)
        {
            _held = held;
            if (held && screensStayOn && _off == 0)
            {
                _off = 1;
                return "display.off";
            }
            if (held || _off != 1 || _actual != 0)
                return null;
            _off = 0;
            return "display.on";
        }
    }

    /// <summary>Forgets both readings: the next ones are baselines (the source was unloaded and loaded again).</summary>
    public void Reset()
    {
        lock (_lock)
            (_off, _away) = (-1, -1);
    }

    /// <summary>GUID_CONSOLE_DISPLAY_STATE (0 off, 1 on, 2 dimmed). Returns the event to raise, or null.</summary>
    public string? Display(int state)
    {
        var off = state == 0 ? 1 : 0;
        lock (_lock)
        {
            _actual = off;
            if (_held && _off == 1)
                return null; // still "off" for the user: the monitors woke to the black cover
            var previous = _off;
            _off = off;
            return previous == -1 || previous == off ? null : off == 1 ? "display.off" : "display.on";
        }
    }

    /// <summary>GUID_SESSION_USER_PRESENCE (0 present, 1 not present, 2 inactive). Returns the event to raise, or null.</summary>
    public string? Presence(int state)
    {
        var away = state == 0 ? 0 : 1;
        lock (_lock)
        {
            var previous = _away;
            _away = away;
            return previous == -1 || previous == away ? null : away == 1 ? "session.away" : "session.back";
        }
    }
}
