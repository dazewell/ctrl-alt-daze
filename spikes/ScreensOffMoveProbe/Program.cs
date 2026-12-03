// Spike: turn the screens off (SC_MONITORPOWER 2), swallow mouse moves in a WH_MOUSE_LL hook, and log what the
// console display state does. Question: do swallowed moves still wake the screens? Clicks and keys pass through.
// Usage: dotnet run -- [seconds=30] [--pass] [--broadcast]   (--pass = don't swallow; --broadcast = HWND_BROADCAST, not Progman)
// The hook comes off as soon as the display state says ON, so a woken screen never has a frozen cursor.
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

unsafe
{
    var seconds = args.FirstOrDefault(a => int.TryParse(a, out _)) is { } s ? int.Parse(s) : 30;
    Probe.Swallow = !args.Contains("--pass");
    var target = args.Contains("--broadcast") ? 0xFFFF : Native.FindWindowW("Progman", null);
    Probe.Clock.Start();
    var mainThread = Native.GetCurrentThreadId();

    Guid displayState = new("6fe69556-704a-47a0-8f24-c28d936fda47");
    var parameters = new Native.DeviceNotifySubscribeParameters { Callback = &Probe.OnPower };
    var power = 0;
    var err = Native.PowerSettingRegisterNotification(&displayState, 2 /* DEVICE_NOTIFY_CALLBACK */, &parameters, &power);
    Probe.Log($"power registration: {err} (0 = ok)");

    var hook = Native.SetWindowsHookExW(14, &Probe.OnMouse, Native.GetModuleHandleW(null), 0);
    var keys = Native.SetWindowsHookExW(13, &Probe.OnKey, Native.GetModuleHandleW(null), 0);
    Probe.Log($"hooks: mouse {hook != 0}, keyboard {keys != 0}; swallow moves: {Probe.Swallow}; running {seconds} s");

    new Thread(() =>
    {
        Thread.Sleep(1500);
        Probe.Log($"turning screens off via 0x{target:X}");
        Probe.Armed = true;
        _ = Native.PostMessageW(target, 0x0112, 0xF170, 2);
        Thread.Sleep(seconds * 1000);
        _ = Native.PostThreadMessageW(mainThread, 0x0012 /* WM_QUIT */, 0, 0);
    }) { IsBackground = true }.Start();

    Native.Msg msg;
    while (Native.GetMessageW(&msg, 0, 0, 0) > 0)
        Native.DispatchMessageW(&msg);

    _ = Native.UnhookWindowsHookEx(hook);
    _ = Native.UnhookWindowsHookEx(keys);
    _ = Native.PowerSettingUnregisterNotification(power);
    Probe.Log($"done: swallowed {Probe.Moves} moves, {Probe.Clicks} clicks, {Probe.Keys} keys");
}

static unsafe class Probe
{
    public static readonly Stopwatch Clock = new();
    public static bool Swallow;
    public static volatile bool Armed;
    public static int Moves, Clicks, Keys;
    private static int s_lastLoggedMoves;

    public static void Log(string text) => Console.WriteLine($"{Clock.Elapsed.TotalSeconds,7:F2}s  {text}");

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    public static nint OnMouse(int code, nint wParam, nint lParam)
    {
        if (code >= 0)
        {
            var flags = ((uint*)lParam)[3];
            if (wParam == 0x0200 /* WM_MOUSEMOVE */)
            {
                Moves++;
                if (Moves - s_lastLoggedMoves >= 25 || Moves == 1)
                {
                    s_lastLoggedMoves = Moves;
                    Log($"move #{Moves} (flags 0x{flags:X}) {(Swallow && Armed ? "swallowed" : "passed")}");
                }
                if (Swallow && Armed)
                    return 1;
            }
            else
            {
                Clicks++;
                Log($"mouse message 0x{wParam:X} (flags 0x{flags:X}) passed");
            }
        }
        return Native.CallNextHookEx(0, code, wParam, lParam);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    public static nint OnKey(int code, nint wParam, nint lParam)
    {
        if (code >= 0 && wParam is 0x0100 or 0x0104)
        {
            Keys++;
            Log($"key down vk 0x{*(uint*)lParam:X}");
        }
        return Native.CallNextHookEx(0, code, wParam, lParam);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    public static uint OnPower(nint context, uint type, nint setting)
    {
        if (type == 0x8013 && setting != 0)
        {
            var value = *(int*)((byte*)setting + 20);
            if (value == 1 && Armed)
            {
                Armed = false;
                Log("screens on: no longer swallowing moves");
            }
            Log($"display state -> {value switch { 0 => "OFF", 1 => "ON", 2 => "dimmed", _ => value.ToString() }}");
        }
        return 0;
    }
}

static unsafe partial class Native
{
    [StructLayout(LayoutKind.Sequential)]
    public struct DeviceNotifySubscribeParameters
    {
        public delegate* unmanaged[Stdcall]<nint, uint, nint, uint> Callback;
        public nint Context;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Msg { public nint Hwnd; public uint Message; public nint WParam, LParam; public uint Time; public int X, Y; }

    [LibraryImport("powrprof.dll")] public static partial uint PowerSettingRegisterNotification(Guid* setting, uint flags, void* recipient, int* handle);
    [LibraryImport("powrprof.dll")] public static partial uint PowerSettingUnregisterNotification(int handle);
    [LibraryImport("user32.dll")] public static partial nint SetWindowsHookExW(int id, delegate* unmanaged[Stdcall]<int, nint, nint, nint> fn, nint module, uint thread);
    [LibraryImport("user32.dll")] public static partial int UnhookWindowsHookEx(nint hook);
    [LibraryImport("user32.dll")] public static partial nint CallNextHookEx(nint hook, int code, nint wParam, nint lParam);
    [LibraryImport("user32.dll")] public static partial int PostMessageW(nint hwnd, uint message, nint wParam, nint lParam);
    [LibraryImport("user32.dll")] public static partial int PostThreadMessageW(uint thread, uint message, nint wParam, nint lParam);
    [LibraryImport("user32.dll")] public static partial int GetMessageW(Msg* msg, nint hwnd, uint min, uint max);
    [LibraryImport("user32.dll")] public static partial nint DispatchMessageW(Msg* msg);
    [LibraryImport("kernel32.dll")] public static partial uint GetCurrentThreadId();
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)] public static partial nint FindWindowW(string? className, string? windowName);
    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)] public static partial nint GetModuleHandleW(string? name);
}
