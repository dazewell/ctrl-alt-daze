using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Core.Runs;
using CtrlAltDaze.Runtime.Control;
using CtrlAltDaze.Runtime.Triggers;
using static CtrlAltDaze.Runtime.Tests.SchedulerTests;

namespace CtrlAltDaze.Runtime.Tests;

internal sealed class FakeEventLog : IEventLogWatcher
{
    private readonly Lock _lock = new();
    private readonly List<Handle> _open = [];

    /// <summary>Logs Windows refuses (like a log that isn't there).</summary>
    public HashSet<string> Refused { get; } = new(StringComparer.OrdinalIgnoreCase);

    public int Opened { get; private set; }

    public IReadOnlyList<(string? Log, string Query)> Open
    {
        get
        {
            lock (_lock)
                return [.. _open.Select(h => (h.Log, h.Query))];
        }
    }

    public IDisposable Watch(string? log, string query, Action<string> onEvent)
    {
        if (log is not null && Refused.Contains(log))
            throw new InvalidOperationException($"There is no Windows log named {log} on this PC.");
        var handle = new Handle(this, log, query, onEvent);
        lock (_lock)
        {
            _open.Add(handle);
            Opened++;
        }
        return handle;
    }

    /// <summary>Delivers an event to every open subscription on that query, as the event log service would.</summary>
    public void Write(string query, string xml)
    {
        Handle[] targets;
        lock (_lock)
            targets = [.. _open.Where(h => h.Query == query)];
        foreach (var target in targets)
            target.OnEvent(xml);
    }

    internal sealed class Handle(FakeEventLog owner, string? log, string query, Action<string> onEvent) : IDisposable
    {
        public string? Log { get; } = log;

        public string Query { get; } = query;

        public Action<string> OnEvent { get; } = onEvent;

        public void Dispose()
        {
            lock (owner._lock)
                owner._open.Remove(this);
        }
    }
}

/// <summary>D-160: <c>windows.event</c>: lazy subscriptions per query, matching, cooldown, the <c>{@event}</c> text.</summary>
public sealed class WindowsEventTests : IDisposable
{
    private const string WakeQuery = "*[System[Provider[@Name='Microsoft-Windows-Power-Troubleshooter'] and EventID=1]]";

    private const string WakeXml =
        "<Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><System><Provider Name='Microsoft-Windows-Power-Troubleshooter' " +
        "Guid='{cdc05e28-c449-49c6-b9d2-88cf761644df}'/><EventID>1</EventID><Level>4</Level></System><EventData>" +
        "<Data Name='SleepTime'>2026-11-28T07:00:00.0000000Z</Data><Data Name='WakeSourceTextLength'>0</Data><Data Name='Empty'></Data>" +
        "<Data Name='WakeSourceText'>Power Button &amp; lid</Data><Data Name='Nothing'/></EventData></Event>";

    private readonly ManualTime _time = new();
    private readonly FakeEventLog _eventLog = new();
    private readonly FakeProvider _provider = new();
    private readonly RunHistory _history = new(null);
    private readonly FlowLauncher _launcher;
    private readonly WindowsEventSource _source;
    private readonly Dictionary<string, Flow> _flows = [];
    private readonly List<string> _log = [];
    private readonly object _gate = new();
    private readonly List<(int Target, TaskCompletionSource Done)> _waiters = [];
    private int _completed;

    public WindowsEventTests()
    {
        _launcher = new FlowLauncher(new FlowRunner([_provider], _time), _history);
        _source = new WindowsEventSource(_eventLog, _log.Add);
        _launcher.RunCompleted += _ =>
        {
            lock (_gate)
            {
                _completed++;
                foreach (var (target, done) in _waiters.Where(w => _completed >= w.Target).ToList())
                    done.TrySetResult();
            }
        };
    }

    public void Dispose()
    {
        _source.Dispose();
        _time.Dispose();
    }

    private sealed class Flows(WindowsEventTests owner) : IFlowStarter
    {
        public CalledFlow Resolve(string flowId) => owner._flows.TryGetValue(flowId, out var flow)
            ? new(flow, Library.Empty, flow.Name, null)
            : new(null, Library.Empty, flowId, "gone", CalledWhy.Missing);

        public bool IsRunning(string flowId) => owner._launcher.IsRunning(flowId);

        public StartAnswer Start(string flowId, string trigger, IReadOnlyList<string> chain, IReadOnlyDictionary<string, string> inputs, string callerName) =>
            throw new NotSupportedException();
    }

    private TriggerService Service(TriggerOptions? options = null) => new([_source], _launcher, new Flows(this), _time, () => false, log: _log.Add, options: options);

    private void Make(string id, params EventTrigger[] triggers) =>
        _flows[id] = Flow(Step("ok")) with { Id = id, Name = id, Triggers = new([.. triggers]) };

    private static EventTrigger Wake() => new(TriggerText.WindowsEvent) { Log = "System", Source = "Microsoft-Windows-Power-Troubleshooter", EventId = 1 };

    private async Task ApplyAsync(TriggerService service)
    {
        service.Apply([.. _flows.Values]);
        await _source.SettledAsync();
    }

    private Task Completed(int count)
    {
        lock (_gate)
        {
            if (_completed >= count)
                return Task.CompletedTask;
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _waiters.Add((count, done));
            return done.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task AWakeEventStartsTheFlowWithItsDataAsTheEventValue()
    {
        Make("on-wake", Wake());
        using var service = Service();
        await ApplyAsync(service);

        Assert.Equal([("System", WakeQuery)], _eventLog.Open);
        _eventLog.Write(WakeQuery, WakeXml);
        await Completed(1);
        await service.IdleAsync();

        var run = Assert.Single(_history.Recent);
        Assert.Equal("on-wake", run.FlowId);
        Assert.Equal("Event · Windows logged an event", run.Trigger);
    }

    [Fact]
    public void TheEventValueIsTheSourceNumberAndNamedData() =>
        Assert.Equal("Microsoft-Windows-Power-Troubleshooter 1: SleepTime=2026-11-28T07:00:00.0000000Z; WakeSourceTextLength=0; WakeSourceText=Power Button & lid",
            WindowsEventSource.Summarize(WakeXml));

    [Fact]
    public void TheEventValueIsCappedAndOnOneLine()
    {
        var xml = "<Event><System><Provider Name='P'/><EventID>7</EventID></System><EventData><Data>line one\r\nline two</Data>" +
            $"<Data Name='Long'>{new string('x', 2000)}</Data></EventData></Event>";

        var text = WindowsEventSource.Summarize(xml);

        Assert.StartsWith("P 7: line one line two; Long=xxx", text, StringComparison.Ordinal);
        Assert.Equal(WindowsEventSource.MaxDetail, text.Length);
    }

    [Fact]
    public async Task NothingIsSubscribedUntilAFlowNamesTheEventAndItClosesWhenTheFlowGoes()
    {
        using var service = Service();
        Make("other", new EventTrigger("session.lock"));
        await ApplyAsync(service);
        Assert.Empty(_eventLog.Open);

        Make("on-wake", Wake());
        Make("same-query", new EventTrigger(TriggerText.WindowsEvent) { Log = "System", Query = WakeQuery });
        await ApplyAsync(service);
        Assert.Single(_eventLog.Open); // one subscription for one log + query, however many flows use it
        Assert.Equal(1, _source.OpenSubscriptions);

        _flows.Remove("on-wake");
        _flows.Remove("same-query");
        await ApplyAsync(service);
        Assert.Empty(_eventLog.Open);
        Assert.Equal(0, service.RunningSources);
    }

    [Fact]
    public async Task AnEventOnAnotherQueryDoesNotStartTheFlow()
    {
        Make("on-wake", Wake());
        Make("on-boot", new EventTrigger(TriggerText.WindowsEvent) { Log = "System", EventId = 6005 });
        using var service = Service();
        await ApplyAsync(service);

        _eventLog.Write("*[System[EventID=6005]]", "<Event><System><Provider Name='EventLog'/><EventID>6005</EventID></System></Event>");
        await Completed(1);
        await service.IdleAsync();

        Assert.Equal(["on-boot"], _history.Recent.Select(r => r.FlowId));
    }

    [Fact]
    public async Task TwoEventsWithDifferentDataInsideTheCooldownStartTheFlowOnce()
    {
        Make("on-wake", Wake());
        using var service = Service();
        await ApplyAsync(service);

        _eventLog.Write(WakeQuery, WakeXml);
        await Completed(1);
        _time.Advance(TimeSpan.FromSeconds(3)); // past the debounce, inside the 10 s cooldown
        _eventLog.Write(WakeQuery, WakeXml.Replace("07:00", "07:05", StringComparison.Ordinal));
        await service.IdleAsync();

        Assert.Single(_history.Recent);
    }

    [Fact]
    public async Task AFlowThatMakesWindowsLogItsOwnEventIsStoppedWithANoteInRuns()
    {
        Make("on-wake", Wake());
        using var service = Service();
        await ApplyAsync(service);

        for (var i = 1; i <= 3; i++)
        {
            _eventLog.Write(WakeQuery, WakeXml);
            await Completed(i);
            await service.IdleAsync();
            _time.Advance(TimeSpan.FromSeconds(11)); // past the cooldown: each one would start it again
        }
        _eventLog.Write(WakeQuery, WakeXml);
        await service.IdleAsync();

        Assert.Equal(4, _history.Recent.Count);
        var note = _history.Recent.Single(r => r.Outcome == FlowOutcome.Cancelled);
        Assert.Contains("the Windows event it waits for started it 3 times within 5 minutes", note.Nodes[0].Error, StringComparison.Ordinal);

        // A quiet while and it runs again.
        _time.Advance(TimeSpan.FromMinutes(6));
        _eventLog.Write(WakeQuery, WakeXml);
        await Completed(4);
        await service.IdleAsync();
        Assert.Equal(4, _history.Recent.Count(r => r.Outcome != FlowOutcome.Cancelled));
    }

    [Fact]
    public async Task ALogWindowsRefusesDisablesOnlyItsOwnSubscriptionAndIsTriedAgainOnTheNextChange()
    {
        _eventLog.Refused.Add("NoSuchLog");
        Make("broken", new EventTrigger(TriggerText.WindowsEvent) { Log = "NoSuchLog", EventId = 1 });
        Make("on-wake", Wake());
        using var service = Service();
        await ApplyAsync(service);

        Assert.Equal([("System", WakeQuery)], _eventLog.Open);
        Assert.Contains(_log, l => l.Contains("NoSuchLog", StringComparison.Ordinal) && l.Contains("ignored", StringComparison.Ordinal));

        _eventLog.Refused.Clear();
        await ApplyAsync(service);
        Assert.Equal(2, _eventLog.Open.Count);
    }

    [Fact]
    public async Task AWrongWindowsEventTriggerIsSkippedWithALogLine()
    {
        Make("broken", new EventTrigger(TriggerText.WindowsEvent) { Log = "Security", EventId = 4624 });
        using var service = Service();
        await ApplyAsync(service);

        Assert.Empty(_eventLog.Open);
        Assert.Contains(_log, l => l.Contains("administrator", StringComparison.Ordinal));
    }
}
