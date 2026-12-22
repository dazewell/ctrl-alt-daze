using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Providers.Basic;
using CtrlAltDaze.Providers.Pc;
using CtrlAltDaze.Runtime.Providers;

namespace CtrlAltDaze.Providers.Tests;

/// <summary>D-168: the Power step and its one timer, with fakes (the live calls would sleep or shut down this PC).</summary>
public sealed class PowerActionTests : IDisposable
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private readonly ManualTime _manual = new();
    private readonly Clock _time;
    private readonly FakePower _power = new();
    private readonly FakeNotifier _notifier = new();
    private readonly PowerTimer _timer;
    private readonly PowerActionProvider _step;

    public PowerActionTests()
    {
        _time = new Clock(_manual);
        _timer = new PowerTimer(_power, new CtrlAltDaze.Runtime.Control.LaterTimers(_time, (title, text) => _notifier.Show(title, text, sound: true)));
        _step = new PowerActionProvider(_timer, _power);
    }

    public void Dispose() => _manual.Dispose();

    /// <summary>The manual clock with a wall clock on top (UTC, starting 22:00) that can jump ahead, as when the PC sleeps.</summary>
    private sealed class Clock(ManualTime inner) : TimeProvider
    {
        private static readonly DateTimeOffset Start = new(2026, 12, 20, 22, 0, 0, TimeSpan.Zero);

        public TimeSpan Slept { get; set; }

        public override long TimestampFrequency => inner.TimestampFrequency;

        public override long GetTimestamp() => inner.GetTimestamp();

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

        public override DateTimeOffset GetUtcNow() => Start + TimeSpan.FromTicks(inner.GetTimestamp()) + Slept;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            inner.CreateTimer(callback, state, dueTime, period);
    }

    private sealed class FakePower : IPowerActions
    {
        public List<string> Done { get; } = [];

        public bool Refuses { get; set; }

        public void Perform(string action)
        {
            if (Refuses)
                throw new StepFailedException("Windows refused to sleep (error 5).");
            Done.Add(action);
        }
    }

    private sealed class FakeNotifier : INotifier
    {
        public List<string> Shown { get; } = [];

        public void Show(string flowName, string text, bool sound) => Shown.Add(text);
    }

    private async Task<StepContext> Run(params (string Name, string Value)[] with)
    {
        var context = Steps.Context(Core.Catalog.ProviderCatalog.PowerControlId, with);
        await _step.ExecuteAsync(context, Token);
        return context;
    }

    private async Task RunNow(params (string Name, string Value)[] with)
    {
        var step = _step.ExecuteAsync(Steps.Context(Core.Catalog.ProviderCatalog.PowerControlId, with), Token);
        await _manual.WaitForTimerAsync();
        Assert.Empty(_power.Done.Skip(_done)); // the guard first: the key release that started the flow can't undo it
        _manual.Advance(PowerTimer.InputGuard);
        await step.WaitAsync(TimeSpan.FromSeconds(5), Token);
        _done = _power.Done.Count;
    }

    private int _done;

    [Fact]
    public async Task ZeroDoesItNowAfterTheInputGuard()
    {
        await RunNow();
        Assert.Equal([PowerAfter.Sleep], _power.Done);
        await RunNow(("action", PowerAfter.Lock), ("after", "now"));
        Assert.Equal([PowerAfter.Sleep, PowerAfter.Lock], _power.Done);
        Assert.Null(_timer.Current);
    }

    [Fact]
    public async Task StoppedDuringTheInputGuardDoesNothing()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var step = _step.ExecuteAsync(Steps.Context(Core.Catalog.ProviderCatalog.PowerControlId), cancel.Token);
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => step);
        Assert.Empty(_power.Done);
    }

    [Fact]
    public async Task ADelayArmsTheTimerAndTheStepEndsAtOnce()
    {
        var context = await Run(("after", "1h"));

        Assert.Empty(_power.Done);
        Assert.Equal("The PC goes to sleep at 23:00.", context.Summary);
        Assert.Equal("23:00", context.Values["at"].Text);
        Assert.Equal(PowerAfter.Sleep, _timer.Current!.Value.Action);

        _manual.Advance(TimeSpan.FromHours(1) - TimeSpan.FromMinutes(1));
        Assert.Equal(["The PC goes to sleep in a minute. Cancel is in the tray menu."], _notifier.Shown);
        Assert.Empty(_power.Done);
        _manual.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal([PowerAfter.Sleep], _power.Done);
        Assert.Null(_timer.Current);
    }

    [Theory]
    [InlineData(PowerAfter.ShutDown, "The PC shuts down in 10 seconds. Cancel is in the tray menu.")]
    [InlineData(PowerAfter.Restart, "The PC restarts in 10 seconds. Cancel is in the tray menu.")]
    [InlineData(PowerAfter.SignOut, "The PC signs you out in 10 seconds. Cancel is in the tray menu.")]
    public async Task ClosingAppsNowStillLeavesSecondsToCancel(string action, string message)
    {
        var context = await Run(("action", action));

        Assert.Empty(_power.Done);
        Assert.Equal([message], _notifier.Shown);
        Assert.Equal("22:00", context.Values["at"].Text);
        _manual.Advance(PowerTimer.Grace);
        Assert.Equal([action], _power.Done);
    }

    [Fact]
    public async Task TheTrayCancelTextFollowsTheTimer()
    {
        Assert.Null((_timer.Later.Items.Count == 0 ? null : _timer.Later.CancelText(_timer.Later.Items[0])));
        await Run(("action", PowerAfter.ShutDown), ("after", "30m"));
        Assert.Equal("Cancel shut down at 22:30", (_timer.Later.Items.Count == 0 ? null : _timer.Later.CancelText(_timer.Later.Items[0])));
        _timer.Cancel();
        Assert.Null((_timer.Later.Items.Count == 0 ? null : _timer.Later.CancelText(_timer.Later.Items[0])));
    }

    [Fact]
    public async Task ANewDelayReplacesTheOldOne()
    {
        await Run(("after", "1h"));
        await Run(("action", PowerAfter.ShutDown), ("after", "4h"));

        _manual.Advance(TimeSpan.FromHours(2));
        Assert.Empty(_power.Done);
        _manual.Advance(TimeSpan.FromHours(2));
        Assert.Equal([PowerAfter.ShutDown], _power.Done);
    }

    [Fact]
    public async Task CancelClearsTheTimer()
    {
        await Run(("after", "1h"));
        var context = await Run(("after", "Cancel"));

        Assert.Equal("Cancelled the sleep at 23:00.", context.Summary);
        _manual.Advance(TimeSpan.FromHours(2));
        Assert.Empty(_power.Done);
        Assert.Empty(_notifier.Shown);
        Assert.Equal("No timer was set.", (await Run(("after", "off"))).Summary);
    }

    [Fact]
    public async Task NoWarningWhenOffOrTheDelayIsShort()
    {
        await Run(("after", "30s"));
        _manual.Advance(TimeSpan.FromSeconds(30));
        await Run(("after", "10m"), ("warn", "false"));
        _manual.Advance(TimeSpan.FromMinutes(10));

        Assert.Empty(_notifier.Shown);
        Assert.Equal([PowerAfter.Sleep, PowerAfter.Sleep], _power.Done);
    }

    [Fact]
    public async Task ATimerThatFiresLateBecauseThePCSleptDoesNothing()
    {
        await Run(("after", "1h"));
        _time.Slept = TimeSpan.FromHours(3); // the wall clock moved on while timers didn't count

        _manual.Advance(TimeSpan.FromHours(1));

        Assert.Empty(_power.Done);
        Assert.Empty(_notifier.Shown);
        Assert.Null(_timer.Current);
    }

    [Fact]
    public async Task ARefusalLaterIsShownAsAMessage()
    {
        _power.Refuses = true;
        await Run(("after", "1m"), ("warn", "false"));

        _manual.Advance(TimeSpan.FromMinutes(1));

        Assert.Equal(["Windows refused to sleep (error 5)."], _notifier.Shown);
    }

    [Theory]
    [InlineData("after", "soon")]
    [InlineData("action", "explode")]
    public async Task ABadSettingFailsTheStep(string name, string value) =>
        await Assert.ThrowsAsync<StepFailedException>(() => Run((name, value)));

    [Fact]
    public async Task WordsAndTomorrowRead()
    {
        Assert.Equal("23:30", (await Run(("after", "90 min"))).Values["at"].Text);
        Assert.EndsWith(" 00:00", (await Run(("after", "2 hours"))).Values["at"].Text, StringComparison.Ordinal); // "Mon 00:00"
    }
}
