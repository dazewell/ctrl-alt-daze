using System.Globalization;
using CtrlAltDaze.Runtime.Providers;

namespace CtrlAltDaze.Runtime.Control;

/// <summary>Something set to happen later.</summary>
/// <param name="Key">One timer per key: setting it again replaces it.</param>
/// <param name="What">What is cancelled: "sleep", or the flow's name.</param>
/// <param name="At">When (UTC).</param>
public readonly record struct LaterItem(string Key, string What, DateTimeOffset At)
{
    /// <summary>Names this very timer, not one set later under the same key: an open tray menu must not cancel what it doesn't show.</summary>
    public string Token => string.Create(CultureInfo.InvariantCulture, $"{At.UtcTicks}|{Key}");
}

/// <summary>What happens later and how it is told.</summary>
/// <param name="Key">One timer per key.</param>
/// <param name="What">The tray says "Cancel {What} at 01:30".</param>
/// <param name="Title">The messages' title: the flow that set it.</param>
/// <param name="Run">Does it, on a pool thread; what it throws is shown as a message.</param>
public sealed record LaterWork(string Key, string What, string Title, Action Run)
{
    /// <summary>The message a minute before; null = none.</summary>
    public string? Warning { get; init; }

    /// <summary>The message when the PC slept past the time, so it was skipped; null = skip silently.</summary>
    public string? Skipped { get; init; }
}

/// <summary>
/// The engine's timers for "After" (D-168, D-179): Control power's one timer and one for each flow that starts later. Armed only while
/// something is set (idle = zero otherwise): a one-shot timer and an optional warning a minute earlier each, in memory only. One that fires late because
/// the PC slept meanwhile (timers don't count sleep) is skipped: waking the PC must not start something meant for an hour ago.
/// </summary>
/// <param name="time">The clock.</param>
/// <param name="show">Shows a message (title, text).</param>
public sealed class LaterTimers(TimeProvider time, Action<string, string> show)
{
    public static readonly TimeSpan WarnBefore = TimeSpan.FromMinutes(1);

    /// <summary>A timer this much past its time was asleep: skip it.</summary>
    public static readonly TimeSpan Late = TimeSpan.FromMinutes(2);

    /// <summary>Ends every message about something that can still be stopped.</summary>
    public const string CancelHint = " Cancel is in the tray menu.";

    private readonly Lock _lock = new();
    private readonly Dictionary<string, Armed> _armed = new(StringComparer.Ordinal);

    private sealed record Armed(LaterWork Work, DateTimeOffset At, ITimer Main, ITimer? Warn)
    {
        public LaterItem Item => new(Work.Key, Work.What, At);
    }

    public TimeProvider Time => time;

    /// <summary>Local time, like 01:30; "Mon 01:30" when it isn't today.</summary>
    public string Clock(DateTimeOffset at)
    {
        var local = TimeZoneInfo.ConvertTime(at, time.LocalTimeZone).DateTime;
        var today = TimeZoneInfo.ConvertTime(time.GetUtcNow(), time.LocalTimeZone).Date;
        return local.ToString(local.Date == today ? "HH:mm" : "ddd HH:mm", CultureInfo.CurrentCulture);
    }

    /// <summary>The tray's words: "Cancel sleep at 01:30".</summary>
    public string CancelText(LaterItem item) => $"Cancel {item.What} at {Clock(item.At)}";

    /// <summary>What is set now, soonest first.</summary>
    public IReadOnlyList<LaterItem> Items
    {
        get
        {
            lock (_lock)
                return [.. _armed.Values.Select(a => a.Item).OrderBy(i => i.At).ThenBy(i => i.Key, StringComparer.Ordinal)];
        }
    }

    public LaterItem? Find(string key)
    {
        lock (_lock)
            return _armed.TryGetValue(key, out var armed) ? armed.Item : null;
    }

    /// <summary>Sets the timer, replacing one with the same key; returns when it fires (UTC).</summary>
    public DateTimeOffset Set(LaterWork work, TimeSpan after)
    {
        ArgumentNullException.ThrowIfNull(work);
        lock (_lock)
        {
            Disarm(work.Key);
            var at = time.GetUtcNow() + after;
            Armed? armed = null;
            var main = time.CreateTimer(_ => Fire(armed!), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            var warning = work.Warning is not null && after > WarnBefore
                ? time.CreateTimer(_ => Warn(armed!), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan)
                : null;
            _armed[work.Key] = armed = new Armed(work, at, main, warning);
            main.Change(after, Timeout.InfiniteTimeSpan);
            warning?.Change(after - WarnBefore, Timeout.InfiniteTimeSpan);
            return at;
        }
    }

    /// <summary>Clears the timer; returns what was set, if anything.</summary>
    public LaterItem? Cancel(string key)
    {
        lock (_lock)
            return Disarm(key)?.Item;
    }

    /// <summary>Clears the timer with this <see cref="LaterItem.Token"/>; null when it fired, was cancelled or replaced meanwhile.</summary>
    public LaterItem? CancelShown(string token)
    {
        lock (_lock)
            return _armed.Values.FirstOrDefault(a => a.Item.Token == token) is { } armed ? Disarm(armed.Work.Key)?.Item : null;
    }

    private Armed? Disarm(string key)
    {
        if (!_armed.Remove(key, out var armed))
            return null;
        armed.Main.Dispose();
        armed.Warn?.Dispose();
        return armed;
    }

    private bool IsSet(Armed armed) => _armed.TryGetValue(armed.Work.Key, out var now) && ReferenceEquals(now, armed);

    private void Warn(Armed armed)
    {
        lock (_lock)
        {
            if (!IsSet(armed) || time.GetUtcNow() - (armed.At - WarnBefore) > Late)
                return;
        }
        Show(armed.Work.Title, armed.Work.Warning!);
    }

    private void Fire(Armed armed)
    {
        bool late;
        lock (_lock)
        {
            if (!IsSet(armed))
                return; // replaced or cancelled meanwhile
            Disarm(armed.Work.Key);
            late = time.GetUtcNow() - armed.At > Late;
        }
        if (late)
        {
            if (armed.Work.Skipped is { } skipped)
                Show(armed.Work.Title, skipped);
            return;
        }
        try
        {
            armed.Work.Run();
        }
#pragma warning disable CA1031 // a timer callback: nothing above it may see this (fail-soft)
        catch (Exception e)
#pragma warning restore CA1031
        {
            Show(armed.Work.Title, e is StepFailedException ? e.Message : $"Couldn't do what was set for {Clock(armed.At)} ({e.GetType().Name}).");
        }
    }

    /// <summary>Shows a message now; a closing engine has nobody to tell.</summary>
    public void Show(string title, string text)
    {
        try
        {
            show(title, text);
        }
        catch (Exception e) when (e is InvalidOperationException or ObjectDisposedException or System.Runtime.InteropServices.ExternalException)
        {
            // The tray is gone (the engine is closing): nothing to tell.
        }
    }
}
