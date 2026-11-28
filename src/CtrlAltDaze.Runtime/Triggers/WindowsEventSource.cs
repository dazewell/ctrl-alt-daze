using System.Globalization;
using System.Text;
using CtrlAltDaze.Core.Model;

namespace CtrlAltDaze.Runtime.Triggers;

/// <summary>
/// Opens a subscription to the future events of one Windows log query (the engine's is <c>EvtSubscribe</c>; tests use a fake).
/// <paramref name="onEvent"/> gets each event's rendered XML, on any thread; it must be quick. Throws with a plain sentence
/// when Windows refuses the log or the query. Disposing the result stops the callbacks.
/// </summary>
public interface IEventLogWatcher
{
    IDisposable Watch(string? log, string query, Action<string> onEvent);
}

/// <summary>
/// <c>windows.event</c> (D-160): an event Windows writes to one of its logs, as Task Scheduler's "On an event" trigger reads it.
/// Idle = zero (D-009): nothing is subscribed until a flow names the event; one subscription per distinct log + query, opened on
/// the pool (never on the message thread), closed when no flow wants it. Windows pushes each event; there is no polling.
/// A log or query Windows refuses disables only that subscription with a log line, tried again on the next configuration change
/// (D-021). Events written while the engine wasn't running are not replayed.
/// </summary>
public sealed class WindowsEventSource : IConfiguredTriggerSource
{
    public static readonly IReadOnlyList<string> Names = [TriggerText.WindowsEvent];

    /// <summary>Longest <c>{@event}</c> text.</summary>
    public const int MaxDetail = 1000;

    private readonly IEventLogWatcher _watcher;
    private readonly Action<string> _log;
    private readonly Lock _lock = new();
    private readonly Dictionary<string, Entry> _open = new(StringComparer.Ordinal);
    private readonly HashSet<Task> _tasks = [];
    private Dictionary<string, (string? Log, string Query)> _wanted = new(StringComparer.Ordinal);
    private bool _loaded;
    private bool _disposed;

    public WindowsEventSource(IEventLogWatcher watcher, Action<string>? log = null)
    {
        _watcher = watcher;
        _log = log ?? (_ => { });
    }

    public IReadOnlyList<string> Events => Names;

    public event Action<TriggerEvent>? Raised;

    /// <summary>Subscriptions open now (tests, status).</summary>
    public int OpenSubscriptions
    {
        get
        {
            lock (_lock)
                return _open.Values.Count(e => e.Handle is not null);
        }
    }

    /// <summary>Waits for subscriptions being opened (tests).</summary>
    public Task SettledAsync()
    {
        lock (_lock)
            return Task.WhenAll([.. _tasks]);
    }

    public void Subscribe(IReadOnlyList<EventTrigger> triggers)
    {
        ArgumentNullException.ThrowIfNull(triggers);
        Dictionary<string, (string? Log, string Query)> wanted = new(StringComparer.Ordinal);
        foreach (var trigger in triggers)
        {
            if (TriggerText.WindowsEventQuery(trigger) is { } q)
                wanted[TriggerText.WindowsEventKey(q.Log, q.Query)] = q;
        }
        List<IDisposable> toClose;
        lock (_lock)
        {
            _wanted = wanted;
            // A subscription Windows refused is tried again on each configuration change.
            foreach (var failed in _open.Where(p => p.Value.Failed).Select(p => p.Key).ToList())
                _open.Remove(failed);
            toClose = SyncLocked();
        }
        Close(toClose);
    }

    public void Load()
    {
        List<IDisposable> toClose;
        lock (_lock)
        {
            if (_disposed || _loaded)
                return;
            _loaded = true;
            toClose = SyncLocked();
        }
        Close(toClose);
    }

    public void Unload()
    {
        List<IDisposable> toClose;
        lock (_lock)
        {
            _loaded = false;
            toClose = SyncLocked();
        }
        Close(toClose);
    }

    public void Dispose()
    {
        List<IDisposable> toClose;
        lock (_lock)
        {
            _disposed = true;
            _loaded = false;
            toClose = SyncLocked();
        }
        Close(toClose);
    }

    /// <summary>Under the lock: opens what is wanted and not open, retires what is open and not wanted; returns handles to close outside it.</summary>
    private List<IDisposable> SyncLocked()
    {
        List<IDisposable> toClose = [];
        var want = _loaded && !_disposed ? _wanted : [];
        foreach (var (key, entry) in _open.Where(p => !want.ContainsKey(p.Key)).ToList())
        {
            entry.Retired = true;
            if (entry.Handle is { } handle)
                toClose.Add(handle);
            entry.Handle = null;
            _open.Remove(key);
        }
        foreach (var (key, (log, query)) in want)
        {
            if (_open.ContainsKey(key))
                continue;
            var entry = new Entry(key);
            _open[key] = entry;
            var task = Task.Run(() => Open(entry, log, query));
            _tasks.Add(task);
            _ = task.ContinueWith(t =>
            {
                lock (_lock)
                    _tasks.Remove(t);
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
        return toClose;
    }

    private void Open(Entry entry, string? log, string query)
    {
        IDisposable? handle = null;
        try
        {
            handle = _watcher.Watch(log, query, xml => OnEvent(entry, xml));
        }
        catch (Exception failure) when (failure is not OutOfMemoryException)
        {
            _log($"trigger: windows.event: {log ?? "query"}: {failure.Message} This event is ignored until the flows change.");
        }
        var close = false;
        lock (_lock)
        {
            if (handle is null)
                entry.Failed = true;
            else if (entry.Retired)
                close = true;
            else
                entry.Handle = handle;
        }
        if (close)
            Close([handle!]);
    }

    private void OnEvent(Entry entry, string xml)
    {
        lock (_lock)
        {
            if (entry.Retired || !_loaded)
                return;
        }
        string detail;
        try
        {
            detail = Summarize(xml);
        }
        catch (Exception failure) when (failure is not OutOfMemoryException)
        {
            _log($"trigger: windows.event: couldn't read an event: {failure.Message}");
            detail = "";
        }
        Raised?.Invoke(new TriggerEvent(TriggerText.WindowsEvent, Detail: detail, Kind: entry.Key));
    }

    private void Close(List<IDisposable> handles)
    {
        foreach (var handle in handles)
        {
            try
            {
                handle.Dispose();
            }
            catch (Exception failure) when (failure is not OutOfMemoryException)
            {
                _log($"trigger: windows.event: closing a subscription failed: {failure.Message}");
            }
        }
    }

    /// <summary>
    /// The <c>{@event}</c> text of one rendered event: "Microsoft-Windows-Power-Troubleshooter 1: WakeSourceText=Power Button; …"
    /// (source, number, then each named data value that isn't empty), capped at <see cref="MaxDetail"/>. A plain scan of the
    /// XML Windows renders (<c>&lt;Provider Name=…&gt;</c>, <c>&lt;EventID&gt;</c>, <c>&lt;Data Name=…&gt;</c>), so the engine needs no XML library.
    /// </summary>
    public static string Summarize(string xml)
    {
        ArgumentNullException.ThrowIfNull(xml);
        var text = new StringBuilder();
        if (Attribute(xml, "<Provider ", "Name") is { Length: > 0 } provider)
            text.Append(provider);
        if (Element(xml, "EventID", 0) is { Value: { Length: > 0 } id })
            text.Append(text.Length > 0 ? " " : "").Append(id);
        var data = new List<string>();
        var at = 0;
        while (data.Count < 64 && Element(xml, "Data", at) is { } item)
        {
            at = item.End;
            if (item.Value.Length == 0)
                continue;
            data.Add(item.Name is { Length: > 0 } name ? $"{name}={item.Value}" : item.Value);
        }
        if (data.Count > 0)
            text.Append(text.Length > 0 ? ": " : "").AppendJoin("; ", data);
        // Classic events pack tabs and line breaks into their data: one space each, so {@event} is one readable line.
        var result = new StringBuilder(Math.Min(text.Length, MaxDetail));
        var space = false;
        foreach (var c in text.ToString())
        {
            if (result.Length == MaxDetail)
                break;
            if (char.IsWhiteSpace(c))
            {
                space = result.Length > 0;
                continue;
            }
            if (space)
                result.Append(' ');
            space = false;
            if (result.Length < MaxDetail)
                result.Append(c);
        }
        return result.ToString();
    }

    /// <summary>The first <paramref name="name"/> attribute of the first tag starting with <paramref name="tag"/>.</summary>
    private static string? Attribute(string xml, string tag, string name)
    {
        var start = xml.IndexOf(tag, StringComparison.Ordinal);
        if (start < 0)
            return null;
        var end = xml.IndexOf('>', start);
        return end < 0 ? null : AttributeIn(xml.AsSpan(start, end - start), name);
    }

    private static string? AttributeIn(ReadOnlySpan<char> tag, string name)
    {
        var at = tag.IndexOf(" " + name + "=", StringComparison.Ordinal);
        if (at < 0)
            return null;
        var rest = tag[(at + name.Length + 2)..];
        if (rest.Length == 0 || rest[0] is not ('\'' or '"'))
            return null;
        var close = rest[1..].IndexOf(rest[0]);
        return close < 0 ? null : Decode(rest.Slice(1, close));
    }

    /// <summary>The next <c>&lt;tag …&gt;value&lt;/tag&gt;</c> (or <c>&lt;tag …/&gt;</c>) from <paramref name="from"/>: its Name attribute and decoded text.</summary>
    private static (string? Name, string Value, int End)? Element(string xml, string tag, int from)
    {
        while (true)
        {
            var start = xml.IndexOf("<" + tag, from, StringComparison.Ordinal);
            if (start < 0)
                return null;
            var after = start + tag.Length + 1;
            if (after >= xml.Length || xml[after] is not (' ' or '>' or '/'))
            {
                from = after; // <DataItem> isn't <Data>
                continue;
            }
            var open = xml.IndexOf('>', after);
            if (open < 0)
                return null;
            var name = AttributeIn(xml.AsSpan(start, open - start), "Name");
            if (xml[open - 1] == '/')
                return (name, "", open + 1);
            var close = xml.IndexOf("</" + tag + ">", open, StringComparison.Ordinal);
            if (close < 0)
                return null;
            return (name, Decode(xml.AsSpan(open + 1, close - open - 1)).Trim(), close + tag.Length + 3);
        }
    }

    private static string Decode(ReadOnlySpan<char> text)
    {
        if (text.IndexOf('&') < 0)
            return text.ToString();
        var result = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '&' || text[i..].IndexOf(';') is not (> 1 and <= 10 and var semi))
            {
                result.Append(text[i]);
                continue;
            }
            var entity = text.Slice(i + 1, semi - 1);
            char? decoded = entity switch
            {
                "amp" => '&',
                "lt" => '<',
                "gt" => '>',
                "quot" => '"',
                "apos" => '\'',
                _ when entity.Length > 1 && entity[0] == '#' => Numeric(entity[1..]),
                _ => null,
            };
            if (decoded is { } c)
            {
                result.Append(c);
                i += semi;
            }
            else
                result.Append('&');
        }
        return result.ToString();
    }

    private static char? Numeric(ReadOnlySpan<char> digits)
    {
        var ok = digits.Length > 1 && digits[0] is 'x' or 'X'
            ? int.TryParse(digits[1..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value)
            : int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out value);
        return ok && value is > 0 and < 0xD800 ? (char)value : null;
    }

    private sealed class Entry(string key)
    {
        public string Key { get; } = key;

        public IDisposable? Handle { get; set; }

        public bool Retired { get; set; }

        public bool Failed { get; set; }
    }
}
