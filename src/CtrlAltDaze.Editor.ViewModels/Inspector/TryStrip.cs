using CtrlAltDaze.Core.Model;

namespace CtrlAltDaze.Editor.ViewModels.Inspector;

/// <summary>One piece of the strip: a try, or the pause before the next.</summary>
public readonly record struct TryBlock(bool IsTry, TimeSpan Length);

/// <summary>
/// The tries of a step drawn to scale in the "If it fails" window, as if every try took all its time; worked out the way the runner
/// does it (D-188): the time for all tries starts with the first and cuts the last, and no try starts that the pause leaves no time for.
/// </summary>
/// <param name="Blocks">Tries and pauses in turn, at most <see cref="MaxTries"/> tries.</param>
/// <param name="More">There are more tries than <paramref name="Blocks"/> has.</param>
/// <param name="Tries">All tries.</param>
/// <param name="Total">From the first try to the end of the last.</param>
public sealed record TryStrip(IReadOnlyList<TryBlock> Blocks, bool More, int Tries, TimeSpan Total)
{
    public const int MaxTries = 8;

    private const int MostRetries = 100_000;

    private static readonly TimeSpan LongestTime = TimeSpan.FromDays(7);

    /// <summary>Null when there is nothing to draw: one try, or a try without a limit.</summary>
    public static TryStrip? Of(StepSettings settings, bool hasLimit = true)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!settings.TriesAgain || !hasLimit || settings.Timeout <= TimeSpan.Zero)
            return null;
        var pause = PauseOf(settings);
        // A file can say anything, and the step still has to open so it can be put right.
        if (settings.Timeout > LongestTime || pause < TimeSpan.Zero || pause > LongestTime || settings.RetryFor > LongestTime || settings.RetryCount > MostRetries)
            return null;
        var round = settings.Timeout + pause;
        var tries = settings.RetryCount > 0 ? settings.RetryCount + 1 : int.MaxValue;
        if (settings.RetryFor is { } all)
            tries = (int)Math.Min(tries, (all.Ticks + round.Ticks - 1) / round.Ticks); // the n-th starts at n rounds, before the time is over
        var total = round * (tries - 1) + settings.Timeout;
        if (settings.RetryFor is { } limit && total > limit)
            total = limit;

        List<TryBlock> blocks = [];
        for (var i = 0; i < Math.Min(tries, MaxTries); i++)
        {
            if (i > 0)
                blocks.Add(new(false, pause));
            blocks.Add(new(true, i == tries - 1 ? total - round * i : settings.Timeout));
        }
        return new(blocks, tries > MaxTries, tries, total);
    }

    /// <summary>The pause the runner makes: with a time for all tries, 1 s at least.</summary>
    public static TimeSpan PauseOf(StepSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.RetryFor is not null && settings.RetryDelay < KeepTrying.LeastPause ? KeepTrying.LeastPause : settings.RetryDelay;
    }
}
