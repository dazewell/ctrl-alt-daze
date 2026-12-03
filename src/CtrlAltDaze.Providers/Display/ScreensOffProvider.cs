using System.Runtime.InteropServices;
using CtrlAltDaze.Runtime.Providers;

namespace CtrlAltDaze.Providers.Display;

/// <summary>Monitor power behind a seam: the live call blanks the user's screens, so tests use a fake.</summary>
public interface IMonitorPower
{
    /// <summary>Puts every screen into power-off; the PC stays on and any input wakes it again.</summary>
    void TurnOff();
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
}

/// <summary>
/// Black covers over every screen while they are off (D-164): Windows wakes the monitors on any mouse move and an
/// input hook can't stop it (X-021), so a move wakes them to black only. A click or key press takes the covers away.
/// The engine's covers never take focus; all three calls are safe from any thread and return at once.
/// </summary>
public interface IScreenCover
{
    /// <summary>Covers every screen in black now; input doesn't take it away yet (the guard).</summary>
    /// <param name="keepAwake">Also keep the PC from sleeping until the cover goes (a system-required power request).</param>
    /// <param name="black">False: no cover, only keep the PC awake until any input, a mouse move included.</param>
    void Show(bool keepAwake, bool black);

    /// <summary>From now on the next click or key press takes the covers away.</summary>
    void Arm();

    void Hide();
}

/// <summary>
/// <c>display.screensOff</c>: turns the screens off, the PC keeps running. A short guard delay first, so the key or
/// click that started the flow (its release counts as input) doesn't wake them again at once. Unless "Moving the
/// mouse wakes them" is on, the screens are covered in black first, so a move wakes them to black (D-164).
/// </summary>
public sealed class DisplayScreensOffProvider(IMonitorPower power, TimeProvider time) : IStepProvider
{
    internal static readonly TimeSpan Guard = TimeSpan.FromSeconds(1);

    public string Id => "display.screensOff";

    /// <summary>Set by the engine (it owns the windows); none = any input wakes the screens, as before.</summary>
    public IScreenCover? Cover { get; set; }

    public async Task ExecuteAsync(StepContext context, CancellationToken cancellationToken)
    {
        var black = !context.Boolean("mouseWakes", fallback: false);
        var keepAwake = context.Boolean("keepAwake", fallback: true);
        var cover = black || keepAwake ? Cover : null; // mouse wakes and no keep-awake: nothing to hold
        cover?.Show(keepAwake, black);
        try
        {
            await Task.Delay(Guard, time, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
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
