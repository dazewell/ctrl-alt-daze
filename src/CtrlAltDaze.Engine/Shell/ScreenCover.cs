using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CtrlAltDaze.Engine.Diagnostics;
using CtrlAltDaze.Providers.Display;

namespace CtrlAltDaze.Engine.Shell;

/// <summary>
/// The black cover "Turn screens off" puts over every screen (D-164): one topmost, never-activated <c>WS_POPUP</c>
/// over the whole virtual screen, painted by its black class brush, the cursor hidden over it. Windows wakes the
/// monitors on any mouse move (X-021); they then show black, which on OLED leaves the pixels off. Once armed, a click
/// or tap on it (<c>WM_MOUSEACTIVATE</c>, eaten: it doesn't reach the app below), the wheel or a key press (Raw Input
/// with <c>RIDEV_INPUTSINK</c>: read-only, no hook, nothing swallowed; the key still reaches the app in front) takes it
/// away; so does a lock or any other session change. The window, the raw-input registration and
/// the session notification exist only while it is shown. With "Moving the mouse wakes them" on there is no cover:
/// the same hidden window only holds the PC awake until any input (a move too), as the screens wake on it anyway. On a
/// Modern Standby PC with keep-awake the screens are never powered off (X-022): the cover is all there is, and the
/// request also holds the display on. "Keep the PC awake" holds a <c>PowerRequestSystemRequired</c>
/// power request for as long (shows in <c>powercfg /requests</c>); lid and power button still sleep. Calls are safe from any thread; the work runs on the
/// message thread.
/// </summary>
internal sealed unsafe partial class ScreenCover(MessageWindow window) : IScreenCover, IDisposable
{
    private const string ClassName = "CtrlAltDaze.ScreenCover";

    private const uint WS_POPUP = 0x80000000;
    private const uint WS_EX_TOPMOST = 0x8, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    private const uint WM_DESTROY = 0x0002, WM_CLOSE = 0x0010, WM_SETCURSOR = 0x0020, WM_MOUSEACTIVATE = 0x0021,
        WM_DISPLAYCHANGE = 0x007E, WM_INPUT = 0x00FF, WM_WTSSESSION_CHANGE = 0x02B1, WM_POINTERACTIVATE = 0x024B;
    private const int MA_NOACTIVATEANDEAT = 4, PA_NOACTIVATE = 3;
    private const uint SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40;
    private const int SM_XVIRTUALSCREEN = 76, SM_YVIRTUALSCREEN = 77, SM_CXVIRTUALSCREEN = 78, SM_CYVIRTUALSCREEN = 79;
    private const uint RIDEV_REMOVE = 0x1, RIDEV_INPUTSINK = 0x100;
    private const uint RID_INPUT = 0x10000003, RIM_TYPEMOUSE = 0, RIM_TYPEKEYBOARD = 1;
    private const ushort RI_KEY_BREAK = 1;
    /// <summary>
    /// The wheel and the tilt wheel (RI_MOUSE_*). Button downs are not here: a click or tap on the cover closes it in
    /// <c>WM_MOUSEACTIVATE</c>, so the cover is still there to eat it (closing on the raw button first could let the
    /// click reach the app below). Touch and pen arrive the same way.
    /// </summary>
    private const ushort WakingButtons = 0x0400 | 0x0800;
    private const int BLACK_BRUSH = 4;
    private const int RawHeaderSize = 24; // RAWINPUTHEADER on x64

    private static ScreenCover? s_current;
    private static bool s_registered;
    private nint _hwnd;
    private bool _armed, _rawInput, _sessionNotify;
    private bool _black = true; // false: no cover, only keeping the PC awake until any input ("Moving the mouse wakes them")
    private bool _anyInput; // a mouse move takes it away too
    private nint _awake; // power request handle while keeping the PC awake
    private bool _awakeDisplay; // the request also holds the display on (Modern Standby, X-022)

    /// <summary>
    /// Told (true, screensStayOn) while covered, (false, false) when the cover goes: the triggers ignore display changes
    /// meanwhile; with the screens kept on (Modern Standby) the cover itself is the screens going off and on.
    /// </summary>
    public Action<bool, bool>? Holding { get; set; }

    public Task<bool> ShowAsync(CoverOptions options)
    {
        var shown = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Post(() => shown.TrySetResult(ShowNow(options)));
        return shown.Task;
    }

    public void Arm() => window.Post(ArmNow);

    public void Hide() => window.Post(() => Close("the step was stopped"));

    private bool ShowNow(CoverOptions options)
    {
        var black = options.Black;
        s_current = this;
        _armed = false; // a second "Turn screens off" restarts the guard
        if (_hwnd == 0 && !Create())
            return false;
        if (_black && !black)
        {
            _ = ShowWindow(_hwnd, 0 /* SW_HIDE */); // a black run was still up: this run asked for no cover
            Holding?.Invoke(false, false);
        }
        _black = black;
        _anyInput = options.AnyInputCloses || !black;
        if (black)
        {
            Place();
            Holding?.Invoke(true, options.KeepScreensOn);
        }
        ReleaseAwake(); // a second run may ask for something else
        if (options.KeepAwake)
            StayAwake(options.KeepScreensOn);
        return true;
    }

    private void ArmNow()
    {
        if (_hwnd == 0 || _armed)
            return;
        _armed = true;
        var devices = stackalloc RawInputDevice[2];
        devices[0] = new RawInputDevice { UsagePage = 1, Usage = 2, Flags = RIDEV_INPUTSINK, Target = _hwnd }; // mouse
        devices[1] = new RawInputDevice { UsagePage = 1, Usage = 6, Flags = RIDEV_INPUTSINK, Target = _hwnd }; // keyboard
        _rawInput = RegisterRawInputDevices(devices, 2, (uint)sizeof(RawInputDevice));
        if (!_rawInput && !_black)
        {
            // Without the cover, raw input is the only way to know the user is back: don't hold the PC awake blind.
            Log.Warn($"screens off: raw input not registered, error {Marshal.GetLastPInvokeError()}: the PC is not kept awake");
            Close("no raw input");
            return;
        }
        if (!_rawInput)
            Log.Warn($"screens off: raw input not registered, error {Marshal.GetLastPInvokeError()}: only a click on the black screen brings the desktop back");
        Log.Info("screens off: black cover armed, a click or a key brings the desktop back");
    }

    private bool Create()
    {
        var instance = GetModuleHandleW(null);
        fixed (char* className = ClassName)
        {
            if (!s_registered)
            {
                var windowClass = new WindowClass
                {
                    Size = (uint)sizeof(WindowClass),
                    WndProc = &WndProc,
                    Instance = instance,
                    Background = GetStockObject(BLACK_BRUSH),
                    ClassName = className,
                };
                if (RegisterClassExW(&windowClass) == 0)
                {
                    Log.Warn($"screens off: cover class not registered, error {Marshal.GetLastPInvokeError()}; any input wakes the screens");
                    return false;
                }
                s_registered = true;
            }
            _hwnd = CreateWindowExW(WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE, className, null, WS_POPUP,
                0, 0, 0, 0, 0, 0, instance, null);
        }
        if (_hwnd == 0)
        {
            Log.Warn($"screens off: cover not created, error {Marshal.GetLastPInvokeError()}; any input wakes the screens");
            return false;
        }
        _sessionNotify = WTSRegisterSessionNotification(_hwnd, 0 /* NOTIFY_FOR_THIS_SESSION */);
        return true;
    }

    /// <summary>Over the whole virtual screen (all monitors), topmost, shown without activating.</summary>
    private void Place() =>
        SetWindowPos(_hwnd, -1 /* HWND_TOPMOST */, GetSystemMetrics(SM_XVIRTUALSCREEN), GetSystemMetrics(SM_YVIRTUALSCREEN),
            GetSystemMetrics(SM_CXVIRTUALSCREEN), GetSystemMetrics(SM_CYVIRTUALSCREEN), SWP_NOACTIVATE | SWP_SHOWWINDOW);

    private void Close(string why)
    {
        if (_hwnd == 0)
            return;
        if (_rawInput)
        {
            var devices = stackalloc RawInputDevice[2];
            devices[0] = new RawInputDevice { UsagePage = 1, Usage = 2, Flags = RIDEV_REMOVE };
            devices[1] = new RawInputDevice { UsagePage = 1, Usage = 6, Flags = RIDEV_REMOVE };
            _ = RegisterRawInputDevices(devices, 2, (uint)sizeof(RawInputDevice));
            _rawInput = false;
        }
        if (_sessionNotify)
            _ = WTSUnRegisterSessionNotification(_hwnd);
        _sessionNotify = false;
        var hwnd = _hwnd;
        _hwnd = 0;
        _armed = false;
        _ = DestroyWindow(hwnd);
        if (_black)
            Holding?.Invoke(false, false);
        ReleaseAwake();
        Log.Info($"screens off: black cover closed ({why})");
    }

    private void StayAwake(bool screensOn)
    {
        fixed (char* reason = "Ctrl Alt Daze: the screens are off, the PC keeps working")
        {
            var context = new ReasonContext { Version = 0 /* POWER_REQUEST_CONTEXT_VERSION */, Flags = 0x1 /* SIMPLE_STRING */, Reason = reason };
            var request = PowerCreateRequest(&context);
            if (request == -1 || request == 0)
            {
                Log.Warn($"screens off: keep-awake request not created, error {Marshal.GetLastPInvokeError()}; the PC may sleep on its own");
                return;
            }
            if (!PowerSetRequest(request, 1 /* PowerRequestSystemRequired */))
            {
                Log.Warn($"screens off: keep-awake request refused, error {Marshal.GetLastPInvokeError()}; the PC may sleep on its own");
                _ = CloseHandle(request);
                return;
            }
            // Modern Standby: the screens stay on (black), else Windows' display timeout is a standby too.
            _awakeDisplay = screensOn && PowerSetRequest(request, 0 /* PowerRequestDisplayRequired */);
            _awake = request;
        }
    }

    private void ReleaseAwake()
    {
        if (_awake == 0)
            return;
        _ = PowerClearRequest(_awake, 1);
        if (_awakeDisplay)
            _ = PowerClearRequest(_awake, 0);
        _awakeDisplay = false;
        _ = CloseHandle(_awake);
        _awake = 0;
    }

    /// <summary>
    /// True for a key press or the wheel (clicks close a black cover in WM_MOUSEACTIVATE). With any input (no cover, or
    /// "Moving the mouse wakes them"): any mouse input too, moves included.
    /// </summary>
    private static bool Wakes(nint rawInput, bool anyInput)
    {
        var buffer = stackalloc byte[64];
        var size = 64u;
        if (GetRawInputData(rawInput, RID_INPUT, buffer, &size, RawHeaderSize) is 0 or uint.MaxValue)
            return false;
        var type = *(uint*)buffer;
        return type switch
        {
            RIM_TYPEMOUSE => anyInput || (*(ushort*)(buffer + RawHeaderSize + 4) & WakingButtons) != 0,
            RIM_TYPEKEYBOARD => (*(ushort*)(buffer + RawHeaderSize + 2) & RI_KEY_BREAK) == 0,
            _ => false,
        };
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint WndProc(nint hwnd, uint message, nint wParam, nint lParam)
    {
        try
        {
            if (s_current is { } self && hwnd == self._hwnd)
            {
                switch (message)
                {
                    case WM_POINTERACTIVATE:
                        return PA_NOACTIVATE; // a tap: its promoted mouse click closes the cover below
                    case WM_MOUSEACTIVATE:
                        // A click or tap on the armed cover is the way back; it is eaten, so it doesn't reach the app below.
                        if (self._armed)
                            self.Close("a click");
                        return MA_NOACTIVATEANDEAT; // never take focus
                    case WM_SETCURSOR:
                        _ = SetCursor(0);
                        return 1;
                    case WM_INPUT:
                        if (self._armed && Wakes(lParam, self._anyInput))
                        {
                            self.Close("a click or a key");
                            return 0; // the window is gone
                        }
                        break; // DefWindowProc frees the raw input
                    case WM_WTSSESSION_CHANGE:
                        self.Close("the session changed");
                        return 0;
                    case WM_DISPLAYCHANGE:
                        if (self._black)
                            self.Place(); // a screen came or went: cover the new virtual screen
                        return 0;
                    case WM_CLOSE:
                        return 0; // only we close it
                }
            }
        }
        catch (Exception e)
        {
            Log.Error($"screens off: cover message 0x{message:X}", e); // never unwind into user32
        }
        return message == WM_DESTROY ? 0 : DefWindowProcW(hwnd, message, wParam, lParam);
    }

    public void Dispose()
    {
        if (_hwnd != 0)
            Close("the engine stopped");
        if (ReferenceEquals(s_current, this))
            s_current = null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ReasonContext
    {
        public uint Version, Flags;
        public char* Reason; // SimpleReasonString; the union's larger member is 2 pointers + 2 ints, padded below
        private nint _pad0, _pad1;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputDevice
    {
        public ushort UsagePage, Usage;
        public uint Flags;
        public nint Target;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowClass
    {
        public uint Size, Style;
        public delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nint> WndProc;
        public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Background;
        public char* MenuName, ClassName;
        public nint SmallIcon;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial ushort RegisterClassExW(WindowClass* windowClass);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial nint CreateWindowExW(uint exStyle, char* className, char* title, uint style, int x, int y,
        int width, int height, nint parent, nint menu, nint instance, void* param);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyWindow(nint hwnd);

    [LibraryImport("user32.dll")]
    private static partial nint DefWindowProcW(nint hwnd, uint message, nint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int index);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(nint hwnd, int command);

    [LibraryImport("user32.dll")]
    private static partial nint SetCursor(nint cursor);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterRawInputDevices(RawInputDevice* devices, uint count, uint size);

    [LibraryImport("user32.dll")]
    private static partial uint GetRawInputData(nint rawInput, uint command, void* data, uint* size, uint headerSize);

    [LibraryImport("gdi32.dll")]
    private static partial nint GetStockObject(int index);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint GetModuleHandleW(string? name);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint PowerCreateRequest(ReasonContext* context);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PowerSetRequest(nint request, int type);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PowerClearRequest(nint request, int type);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);

    [LibraryImport("wtsapi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WTSRegisterSessionNotification(nint hwnd, uint flags);

    [LibraryImport("wtsapi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WTSUnRegisterSessionNotification(nint hwnd);
}
