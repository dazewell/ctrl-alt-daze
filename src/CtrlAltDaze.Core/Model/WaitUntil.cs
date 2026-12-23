using CtrlAltDaze.Core.Catalog;

namespace CtrlAltDaze.Core.Model;

/// <summary>
/// A Wait that lasts until its <see cref="StepNode.Until"/> checks all hold (D-186), up to <see cref="LimitParam"/>; without
/// <c>mode: until</c> it is a pause of a set length. The one place that knows the setting names, for the catalog, validator, runner and editor.
/// </summary>
public static class WaitUntil
{
    public const string ModeParam = "mode", Time = "time", Until = "until", LimitParam = "limit", DefaultLimit = "1m";

    /// <summary>What the step gives: how long it really waited.</summary>
    public const string WaitedValue = "waited";

    /// <summary>The step waits for something to be true, not for a set time.</summary>
    public static bool IsOn(StepNode step)
    {
        ArgumentNullException.ThrowIfNull(step);
        return step.Step == ProviderCatalog.WaitId && step.With.TryGetValue(ModeParam, out var mode) && mode is ScalarParam { Text: var text }
            && text.Trim() == Until;
    }

    /// <summary>The setting that says how long this Wait can take.</summary>
    public static string LengthParam(StepNode step) => IsOn(step) ? LimitParam : "duration";

    /// <summary>The longest this Wait can take, as written; null = not set, or a value only the run knows.</summary>
    public static TimeSpan? Length(StepNode step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var text = step.With.TryGetValue(LengthParam(step), out var set) ? (set as ScalarParam)?.Text : IsOn(step) ? DefaultLimit : null;
        return text is not null && Duration.TryParse(text, out var length) ? length : null;
    }

    /// <summary>However little of the limit is left, a check gets this long to answer, so the last look is a real one.</summary>
    private static readonly TimeSpan LeastToAnswer = TimeSpan.FromSeconds(5);

    /// <summary>How long a check may take when <paramref name="left"/> of the limit is left.</summary>
    public static TimeSpan ToAnswer(TimeSpan left) => left > LeastToAnswer ? left : LeastToAnswer;
}
