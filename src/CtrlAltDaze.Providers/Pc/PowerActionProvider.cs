using System.Globalization;
using System.Runtime.InteropServices;
using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Providers.Basic;
using CtrlAltDaze.Providers.Display;
using CtrlAltDaze.Runtime.Providers;

namespace CtrlAltDaze.Providers.Pc;

/// <summary>The PC's power calls behind a seam: the live ones sleep or shut down the user's PC, so tests use a fake.</summary>
public interface IPowerActions
{
    /// <summary>Does one of <see cref="PowerAfter.Actions"/> now; throws <see cref="StepFailedException"/> when Windows refuses.</summary>
    void Perform(string action);
}

/// <summary>
/// <c>power.control</c> (D-168): sleep, hibernate, shut down, restart, sign out or lock, now or after a delay. A delay arms the
/// one <see cref="PowerTimer"/> and the step ends at once, so the run (and its pop-up) doesn't sit there for hours; a new
/// delay replaces the timer and "cancel" clears it.
/// </summary>
public sealed class PowerActionProvider(PowerTimer timer, IPowerActions power) : IStepProvider
{
    public string Id => Core.Catalog.ProviderCatalog.PowerControlId;

    /// <summary>The engine reads it for the tray's Cancel item.</summary>
    public PowerTimer Timer => timer;

    public async Task ExecuteAsync(StepContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var action = context.Text(PowerAfter.ActionParam)?.Trim() ?? PowerAfter.Sleep;
        if (!PowerAfter.Actions.Contains(action))
            throw new StepFailedException("Do isn't one of Sleep, Hibernate, Shut down, Restart, Sign out or Lock.");
        if (!PowerAfter.TryRead(context.Text(PowerAfter.Param), out var delay, out var problem))
            throw new StepFailedException(problem!);
        context.SetValue("at", "");
        if (delay is not { } after)
        {
            context.SetSummary(timer.Cancel() is { } was ? $"Cancelled the {PowerAfter.Noun(was.Action)} at {timer.Clock(was.At)}." : "No timer was set.");
            return;
        }
        if (after == TimeSpan.Zero && !PowerAfter.ClosesApps(action))
        {
            timer.Cancel(); // "now" wins over a timer set earlier
            // The key or click that started the flow still has its release to come: on a Modern Standby PC that input wakes
            // it straight back (Sleep there is SC_MONITORPOWER, X-022), so wait the same guard as Turn screens off. Stop ends it.
            await Task.Delay(PowerTimer.InputGuard, timer.Time, cancellationToken).ConfigureAwait(false);
            power.Perform(action);
            return;
        }
        // Shut down, restart and sign out "now" still leave a few seconds to cancel from the tray (safe default).
        var at = after == TimeSpan.Zero
            ? timer.Soon(action, context.Flow.Name)
            : timer.Set(action, after, context.Boolean("warn", fallback: true), context.Flow.Name);
        context.SetValue("at", timer.Clock(at));
        context.SetSummary($"The PC {PowerAfter.Phrase(action)} at {timer.Clock(at)}.");
    }
}

/// <summary>What the power timer will do, and when (UTC).</summary>
public readonly record struct PowerPending(string Action, DateTimeOffset At);

/// <summary>
/// The engine's one power timer (D-168). Armed only while set (Idle = zero otherwise): a one-shot timer and an optional warning
/// a minute earlier. When it fires late because the PC slept meanwhile (timers don't count sleep), it does nothing: waking the
/// PC must not send it straight back to sleep. A failure can't reach a run any more, so it is shown as a message.
/// </summary>
public sealed class PowerTimer(IPowerActions power, TimeProvider time, INotifier notifier)
{
    internal static readonly TimeSpan WarnBefore = TimeSpan.FromMinutes(1);

    /// <summary>How long Shut down, Restart and Sign out "now" wait, with a message, so the tray's Cancel can stop them.</summary>
    internal static readonly TimeSpan Grace = TimeSpan.FromSeconds(10);

    /// <summary>"Now" waits this long first, so the release of the key that started the flow can't undo it (as D-164's guard).</summary>
    internal static readonly TimeSpan InputGuard = TimeSpan.FromSeconds(1);

    internal TimeProvider Time => time;

    private const string CancelHint = " Cancel is in the tray menu.";

    /// <summary>A timer this much past its time was asleep: skip it.</summary>
    internal static readonly TimeSpan Late = TimeSpan.FromMinutes(2);

    private readonly Lock _lock = new();
    private Armed? _armed;

    private sealed record Armed(string Action, DateTimeOffset At, string FlowName, ITimer Main, ITimer? Warn);

    /// <summary>Local time, like 01:30; "Mon 01:30" when it isn't today.</summary>
    public string Clock(DateTimeOffset at)
    {
        var local = TimeZoneInfo.ConvertTime(at, time.LocalTimeZone).DateTime;
        var today = TimeZoneInfo.ConvertTime(time.GetUtcNow(), time.LocalTimeZone).Date;
        return local.ToString(local.Date == today ? "HH:mm" : "ddd HH:mm", CultureInfo.CurrentCulture);
    }

    /// <summary>The tray's item while a timer is set, like "Cancel sleep at 01:30"; null when none is.</summary>
    public string? CancelText() => Current is { } p ? $"Cancel {PowerAfter.Noun(p.Action)} at {Clock(p.At)}" : null;

    /// <summary>Shut down, restart or sign out in <see cref="Grace"/>, with a message now.</summary>
    public DateTimeOffset Soon(string action, string flowName)
    {
        var at = Set(action, Grace, warn: false, flowName);
        Show(flowName, $"The PC {PowerAfter.Phrase(action)} in {Grace.TotalSeconds:0} seconds.{CancelHint}");
        return at;
    }

    /// <summary>What is set now, if anything.</summary>
    public PowerPending? Current
    {
        get
        {
            lock (_lock)
                return _armed is { } a ? new PowerPending(a.Action, a.At) : null;
        }
    }

    /// <summary>Arms the timer, replacing one set earlier; returns when it fires (UTC).</summary>
    public DateTimeOffset Set(string action, TimeSpan after, bool warn, string flowName)
    {
        lock (_lock)
        {
            Disarm();
            var at = time.GetUtcNow() + after;
            Armed? armed = null;
            var main = time.CreateTimer(_ => Fire(armed!), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            var warning = warn && after > WarnBefore
                ? time.CreateTimer(_ => Warn(armed!), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan)
                : null;
            armed = new Armed(action, at, flowName, main, warning);
            _armed = armed;
            main.Change(after, Timeout.InfiniteTimeSpan);
            warning?.Change(after - WarnBefore, Timeout.InfiniteTimeSpan);
            return at;
        }
    }

    /// <summary>Clears the timer; returns what was set, if anything.</summary>
    public PowerPending? Cancel()
    {
        lock (_lock)
        {
            var was = _armed is { } a ? new PowerPending(a.Action, a.At) : (PowerPending?)null;
            Disarm();
            return was;
        }
    }

    private void Disarm()
    {
        _armed?.Main.Dispose();
        _armed?.Warn?.Dispose();
        _armed = null;
    }

    private void Warn(Armed armed)
    {
        lock (_lock)
        {
            if (!ReferenceEquals(_armed, armed) || time.GetUtcNow() - (armed.At - WarnBefore) > Late)
                return;
        }
        Show(armed.FlowName, $"The PC {PowerAfter.Phrase(armed.Action)} in a minute.{CancelHint}");
    }

    private void Fire(Armed armed)
    {
        lock (_lock)
        {
            if (!ReferenceEquals(_armed, armed))
                return; // replaced or cancelled meanwhile
            Disarm();
            if (time.GetUtcNow() - armed.At > Late)
                return; // the PC slept past it: don't act on wake
        }
        try
        {
            power.Perform(armed.Action);
        }
        catch (Exception e) // a timer callback: nothing above it may see this (fail-soft)
        {
            Show(armed.FlowName, e is StepFailedException ? e.Message : $"Couldn't do the timed power action ({e.GetType().Name}).");
        }
    }

    private void Show(string flowName, string text)
    {
        try
        {
            notifier.Show(flowName, text, sound: true);
        }
        catch (Exception e) when (e is InvalidOperationException or ObjectDisposedException or ExternalException)
        {
            // The tray is gone (the engine is closing): nothing to tell.
        }
    }
}

/// <summary>
/// The live calls (D-168), no admin: sleep and hibernate are <c>SetSuspendState</c>, shut down, restart and sign out are
/// <c>ExitWindowsEx</c> (both need SeShutdownPrivilege, which every user has but must enable), lock is <c>LockWorkStation</c>.
/// On a Modern Standby PC <c>SetSuspendState</c> can't sleep it; there turning the screens off is the sleep button (X-022).
/// </summary>
public sealed partial class WindowsPowerActions(IMonitorPower monitors) : IPowerActions
{
    private const uint EwxLogoff = 0x0, EwxShutdown = 0x1, EwxReboot = 0x2, EwxPowerOff = 0x8;
    private const uint ReasonPlanned = 0x80000000; // SHTDN_REASON_FLAG_PLANNED | MAJOR_OTHER | MINOR_OTHER
    private const uint TokenAdjustPrivileges = 0x20, TokenQuery = 0x8, SePrivilegeEnabled = 0x2;

    public void Perform(string action)
    {
        switch (action)
        {
            case PowerAfter.Sleep when monitors.TurnOffSleepsThePC:
                monitors.TurnOff();
                break;
            case PowerAfter.Sleep:
                Suspend(hibernate: false);
                break;
            case PowerAfter.Hibernate:
                if (!IsPwrHibernateAllowed())
                    throw new StepFailedException("Hibernate is turned off on this PC (powercfg /hibernate on turns it on).");
                Suspend(hibernate: true);
                break;
            case PowerAfter.ShutDown:
                Exit(EwxShutdown | EwxPowerOff, "shut down");
                break;
            case PowerAfter.Restart:
                Exit(EwxReboot, "restart");
                break;
            case PowerAfter.SignOut:
                Exit(EwxLogoff, "sign out");
                break;
            case PowerAfter.Lock:
                if (!LockWorkStation())
                    throw new StepFailedException($"Windows refused to lock the PC (error {Marshal.GetLastPInvokeError()}).");
                break;
            default:
                throw new StepFailedException("Do isn't one of Sleep, Hibernate, Shut down, Restart, Sign out or Lock.");
        }
    }

    private static void Suspend(bool hibernate)
    {
        EnableShutdownPrivilege();
        if (!SetSuspendState(hibernate, false, false))
            throw new StepFailedException($"Windows refused to {(hibernate ? "hibernate" : "sleep")} (error {Marshal.GetLastPInvokeError()}).");
    }

    private static void Exit(uint flags, string what)
    {
        EnableShutdownPrivilege();
        if (!ExitWindowsEx(flags, ReasonPlanned))
            throw new StepFailedException($"Windows refused to {what} (error {Marshal.GetLastPInvokeError()}).");
    }

    private static void EnableShutdownPrivilege()
    {
        if (!OpenProcessToken(GetCurrentProcess(), TokenAdjustPrivileges | TokenQuery, out var token))
            throw new StepFailedException($"Couldn't read this app's rights (error {Marshal.GetLastPInvokeError()}).");
        try
        {
            var privileges = new TokenPrivileges { PrivilegeCount = 1, Attributes = SePrivilegeEnabled };
            if (!LookupPrivilegeValueW(null, "SeShutdownPrivilege", out privileges.Luid)
                || !AdjustTokenPrivileges(token, false, ref privileges, 0, 0, 0) || Marshal.GetLastPInvokeError() != 0)
                throw new StepFailedException("This Windows account may not shut down or sleep the PC.");
        }
        finally
        {
            CloseHandle(token);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Luid
    {
        public uint Low;
        public int High;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TokenPrivileges
    {
        public uint PrivilegeCount;
        public Luid Luid;
        public uint Attributes;
    }

    [LibraryImport("kernel32.dll")]
    private static partial nint GetCurrentProcess();

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenProcessToken(nint process, uint access, out nint token);

    [LibraryImport("advapi32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool LookupPrivilegeValueW(string? system, string name, out Luid luid);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AdjustTokenPrivileges(nint token, [MarshalAs(UnmanagedType.Bool)] bool disableAll,
        ref TokenPrivileges newState, uint length, nint previous, nint returnLength);

    [LibraryImport("powrprof.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static partial bool SetSuspendState([MarshalAs(UnmanagedType.U1)] bool hibernate,
        [MarshalAs(UnmanagedType.U1)] bool force, [MarshalAs(UnmanagedType.U1)] bool wakeupEventsDisabled);

    [LibraryImport("powrprof.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static partial bool IsPwrHibernateAllowed();

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ExitWindowsEx(uint flags, uint reason);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool LockWorkStation();
}
