using System.Diagnostics;
using CtrlAltDaze.Engine.Interop;

namespace CtrlAltDaze.Runtime.Tests;

/// <summary>The menu's frame timer and the pad's poll wait (D-201), on real Windows timers. Bounds are loose: CI machines stall.</summary>
public sealed class PreciseTimerTests
{
    [Fact]
    public void TicksUntilDisposed()
    {
        var ticks = 0;
        using var enough = new ManualResetEventSlim();
        using (var timer = new PreciseTimer())
        {
            timer.Start(TimeSpan.FromMilliseconds(16), () =>
            {
                if (Interlocked.Increment(ref ticks) == 10)
                    enough.Set();
            });
            Assert.True(enough.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        }
        Thread.Sleep(100); // the one tick that may be under way
        var after = Volatile.Read(ref ticks);
        Thread.Sleep(200);
        Assert.Equal(after, Volatile.Read(ref ticks));
    }

    [Fact]
    public void AWaitRunsOutAfterItsDelay()
    {
        using var wake = new AutoResetEvent(false);
        using var timer = new PreciseTimer();
        var start = Stopwatch.GetTimestamp();
        for (var i = 0; i < 10; i++)
            Assert.False(timer.Wait(wake, TimeSpan.FromMilliseconds(8)));
        Assert.InRange(Stopwatch.GetElapsedTime(start).TotalMilliseconds, 75, 10_000);
    }

    [Fact]
    public void AWakeEndsTheWaitAndTheNextOneStartsAfresh()
    {
        using var wake = new AutoResetEvent(true);
        using var timer = new PreciseTimer();
        Assert.True(timer.Wait(wake, TimeSpan.FromMilliseconds(20)));
        Thread.Sleep(100); // the abandoned 20 ms run out here and must not end the next wait
        var start = Stopwatch.GetTimestamp();
        Assert.False(timer.Wait(wake, TimeSpan.FromMilliseconds(200)));
        Assert.InRange(Stopwatch.GetElapsedTime(start).TotalMilliseconds, 190, 10_000);
    }
}
