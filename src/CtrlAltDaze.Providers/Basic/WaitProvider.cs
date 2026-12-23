using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Runtime.Providers;

namespace CtrlAltDaze.Providers.Basic;

/// <summary>
/// <c>wait</c>: a pause between steps, or until the step's checks hold, up to a limit (D-186). The token ends either early on stop or
/// timeout. Nothing is asked while no such step runs (idle = zero).
/// </summary>
public sealed class WaitProvider(TimeProvider time) : IStepProvider
{
    /// <summary>However little of the limit is left, a check gets this long to answer, so the last look is a real one.</summary>
    private static readonly TimeSpan LeastToAnswer = TimeSpan.FromSeconds(5);

    public string Id => "wait";

    public async Task ExecuteAsync(StepContext context, CancellationToken cancellationToken)
    {
        if (WaitUntil.IsOn(context.Node))
        {
            await UntilAsync(context, cancellationToken).ConfigureAwait(false);
            return;
        }
        var length = context.Duration("duration");
        await Task.Delay(length, time, cancellationToken).ConfigureAwait(false);
        context.SetValue(WaitUntil.WaitedValue, Words(length));
    }

    private async Task UntilAsync(StepContext context, CancellationToken cancellationToken)
    {
        var ask = context.AskUntil ?? throw new StepFailedException("There is nothing to wait for.");
        var limit = context.Duration(WaitUntil.LimitParam);
        var started = time.GetTimestamp();
        var waited = TimeSpan.Zero;
        while (true)
        {
            var left = limit - waited;
            var unmet = await ask(left > LeastToAnswer ? left : LeastToAnswer, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested(); // what a cancelled check said is no answer
            waited = time.GetElapsedTime(started);
            context.SetValue(WaitUntil.WaitedValue, Words(waited)); // also when it gives up
            if (unmet is null)
            {
                context.SetSummary(waited < TimeSpan.FromSeconds(1) ? "Already true" : $"True after {Words(waited)}");
                return;
            }
            if (waited >= limit)
                throw new StepFailedException(limit == TimeSpan.Zero ? $"Not true: {unmet}" : $"Still not true after {Duration.Format(limit)}: {unmet}");
            var pause = Pause(waited);
            await Task.Delay(pause < limit - waited ? pause : limit - waited, time, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Until the next look: a tenth of the wait so far, 1 to 30 s, so a short wait reacts at once and a long one asks seldom.</summary>
    internal static TimeSpan Pause(TimeSpan waited) => TimeSpan.FromSeconds(Math.Clamp(waited.TotalSeconds / 10, 1, 30));

    private static string Words(TimeSpan span) => Duration.Format(span < TimeSpan.FromSeconds(1) ? span : TimeSpan.FromSeconds(Math.Floor(span.TotalSeconds)));
}
