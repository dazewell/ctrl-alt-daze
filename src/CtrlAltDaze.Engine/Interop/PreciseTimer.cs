using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace CtrlAltDaze.Engine.Interop;

/// <summary>
/// A timer that keeps to the millisecond, for the menu's frames and the pad's polls: an ordinary wait is rounded up to
/// Windows' 15.6 ms tick, so "16 ms" lands every 16 or 31 ms. A high-resolution waitable timer needs no faster system tick,
/// so nothing here calls <c>timeBeginPeriod</c>, which froze the engine for many seconds (D-201, X-028).
/// Exists only while something animates or polls (D-009). One use per instance: <see cref="Start"/> or <see cref="Wait"/>.
/// </summary>
internal sealed partial class PreciseTimer : WaitHandle
{
    private const uint HighResolution = 0x2; // CREATE_WAITABLE_TIMER_HIGH_RESOLUTION; auto-reset without the manual-reset flag
    private const uint Access = 0x0010_0000 | 0x2; // SYNCHRONIZE | TIMER_MODIFY_STATE

    private RegisteredWaitHandle? _ticks;

    public PreciseTimer()
    {
        var handle = CreateWaitableTimerEx(0, 0, HighResolution, Access);
        if (handle == 0)
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        SafeWaitHandle = new SafeWaitHandle(handle, ownsHandle: true);
    }

    /// <summary>Calls <paramref name="tick"/> on a pool thread every <paramref name="period"/> until disposed; one more may still be under way then.</summary>
    public void Start(TimeSpan period, Action tick)
    {
        Set(period, (int)period.TotalMilliseconds);
        _ticks = ThreadPool.RegisterWaitForSingleObject(this, (_, _) => tick(), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    /// <summary>Waits for <paramref name="wake"/>, at most <paramref name="delay"/>; true when it was set.</summary>
    public bool Wait(WaitHandle wake, TimeSpan delay)
    {
        Set(delay, 0); // also clears a time that ran out unnoticed while the last wait was woken
        return WaitAny([wake, this]) == 0;
    }

    private void Set(TimeSpan due, int period)
    {
        var relative = -due.Ticks; // negative: from now, in 100 ns
        if (!SetWaitableTimer(SafeWaitHandle, in relative, period, 0, 0, false))
            throw new Win32Exception(Marshal.GetLastPInvokeError());
    }

    protected override void Dispose(bool explicitDisposing)
    {
        if (explicitDisposing)
            _ticks?.Unregister(null);
        base.Dispose(explicitDisposing);
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateWaitableTimerExW", SetLastError = true)]
    private static partial nint CreateWaitableTimerEx(nint attributes, nint name, uint flags, uint access);

    [LibraryImport("kernel32.dll", EntryPoint = "SetWaitableTimer", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWaitableTimer(SafeWaitHandle timer, in long due, int period, nint routine, nint argument,
        [MarshalAs(UnmanagedType.Bool)] bool resume);
}
