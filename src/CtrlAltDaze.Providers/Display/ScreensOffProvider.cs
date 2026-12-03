using System.Runtime.InteropServices;
using CtrlAltDaze.Runtime.Providers;

namespace CtrlAltDaze.Providers.Display;

/// <summary>Monitor power behind a seam: the live call blanks the user's screens, so tests use a fake.</summary>
public interface IMonitorPower
{
    /// <summary>Puts every screen into power-off; the PC stays on and any input wakes it again.</summary>
    void TurnOff();

    /// <summary>
    /// True on Modern Standby PCs (S0 low power idle): there Windows takes <c>SC_MONITORPOWER</c> as the sleep button
    /// and the PC goes to standby, whatever power requests say (X-022).
    /// </summary>
    bool TurnOffSleepsThePC { get; }
}

/// <summary>
/// <c>WM_SYSCOMMAND / SC_MONITORPOWER 2</c> posted to the desktop window (Program Manager) only: no admin, no focus, no
/// window of ours. Not broadcast: every top-level window then turns the screens off whenever it gets to the message,
/// so they flash back off for seconds after input woke them (X-021). Broadcast only when Explorer's desktop is gone.
/// </summary>
public sealed partial class WindowsMonitorPower : IMonitorPower
{
    private const uint WmSysCommand = 0x0112;
    private const nint ScMonitorPower = 0xF170;
    private const nint MonitorOff = 2;
    private const nint HwndBroadcast = 0xFFFF;

    private static readonly Lazy<bool> s_modernStandby = new(ReadModernStandby);

    public bool TurnOffSleepsThePC => s_modernStandby.Value;

    /// <summary><c>SYSTEM_POWER_CAPABILITIES.AoAc</c> (byte 20): the PC uses Modern Standby.</summary>
    private static unsafe bool ReadModernStandby()
    {
        var capabilities = stackalloc byte[128]; // the struct is 76 bytes
        return GetPwrCapabilities(capabilities) && capabilities[20] != 0;
    }

    public void TurnOff()
    {
        var desktop = FindWindowW("Progman", null);
        // Posted, not sent: a hung window can't block the step.
        if (!PostMessageW(desktop != 0 ? desktop : HwndBroadcast, WmSysCommand, ScMonitorPower, MonitorOff))
            throw new StepFailedException($"Windows refused to turn the screens off (error {Marshal.GetLastPInvokeError()}).");
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessageW(nint hWnd, uint message, nint wParam, nint lParam);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindWindowW(string? className, string? windowName);

    [LibraryImport("powrprof.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static unsafe partial bool GetPwrCapabilities(byte* capabilities);
}

/// <summary>How the engine's screens-off cover behaves (D-164).</summary>
/// <param name="KeepAwake">Hold a system-required power request until the cover goes.</param>
/// <param name="Black">Show the black cover; false = a hidden window that only holds the PC awake.</param>
/// <param name="AnyInputCloses">A mouse move takes it away too ("Moving the mouse wakes them").</param>
/// <param name="KeepScreensOn">The screens are not powered off (Modern Standby, X-022): also hold display-required, so
/// Windows' own display timeout doesn't send the PC to standby either.</param>
public readonly record struct CoverOptions(bool KeepAwake, bool Black, bool AnyInputCloses, bool KeepScreensOn);

/// <summary>
/// Black covers over every screen while they are off (D-164): Windows wakes the monitors on any mouse move and an
/// input hook can't stop it (X-021), so a move wakes them to black only. A click or key press takes the covers away.
/// The engine's covers never take focus; all three calls are safe from any thread and return at once.
/// </summary>
public interface IScreenCover
{
    /// <summary>
    /// Covers every screen in black now (or holds the PC awake, see <see cref="CoverOptions"/>); input doesn't take it
    /// away yet (the guard). True once it is up; false when its window couldn't be made.
    /// </summary>
    Task<bool> ShowAsync(CoverOptions options);

    /// <summary>From now on the next click or key press takes the covers away.</summary>
    void Arm();

    void Hide();
}

/// <summary>
/// <c>display.screensOff</c>: turns the screens off, the PC keeps running. A short guard delay first, so the key or
/// click that started the flow (its release counts as input) doesn't wake them again at once. Unless "Moving the
/// mouse wakes them" is on, the screens are covered in black first, so a move wakes them to black (D-164). On a Modern
/// Standby PC with "Keep the PC awake" on, the screens are not powered off at all (that would be the sleep button,
/// X-022): the black cover holds them on and black, which on OLED leaves the pixels off.
/// </summary>
public sealed class DisplayScreensOffProvider(IMonitorPower power, TimeProvider time) : IStepProvider
{
    internal static readonly TimeSpan Guard = TimeSpan.FromSeconds(1);

    public string Id => "display.screensOff";

    /// <summary>Set by the engine (it owns the windows); none = any input wakes the screens, as before.</summary>
    public IScreenCover? Cover { get; set; }

    public async Task ExecuteAsync(StepContext context, CancellationToken cancellationToken)
    {
        var mouseWakes = context.Boolean("mouseWakes", fallback: false);
        var keepAwake = context.Boolean("keepAwake", fallback: true);
        var stayOn = keepAwake && Cover is not null && power.TurnOffSleepsThePC;
        var black = !mouseWakes || stayOn;
        var cover = black || keepAwake ? Cover : null; // mouse wakes and no keep-awake: nothing to hold
        try
        {
            if (cover is not null
                && !await cover.ShowAsync(new CoverOptions(keepAwake, black, AnyInputCloses: mouseWakes, KeepScreensOn: stayOn))
                    .WaitAsync(cancellationToken).ConfigureAwait(false))
            {
                cover = null;
                stayOn = false; // no cover to hold the screens black: power them off after all (the PC sleeps there)
            }
            await Task.Delay(Guard, time, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (!stayOn)
                power.TurnOff();
        }
        catch
        {
            cover?.Hide(); // a stopped or failed step leaves the desktop as it was
            throw;
        }
        cover?.Arm();
    }
}
