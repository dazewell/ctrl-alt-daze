namespace CtrlAltDaze.Core.Model;

/// <summary>
/// "After" (D-168, D-179): how long until something happens, or "cancel". Shared by every step that can do its work later
/// (<c>power.control</c>, <c>flow.run</c>). Written by hand or filled from a value, usually an Ask answer, so it reads what a
/// person would type in a menu: <c>1h</c>, <c>1h30m</c>, <c>90</c> (minutes), <c>2 hours</c>, <c>1.5h</c>, <c>now</c>,
/// <c>cancel</c>/<c>off</c>. One reader for the validator and the steps.
/// </summary>
public static class LaterTime
{
    public const string Param = "after", WarnParam = "warn";

    public static readonly TimeSpan Max = TimeSpan.FromHours(24);

    private static readonly string[] CancelWords = ["cancel", "off", "stop", "none", "never"];
    private static readonly string[] NowWords = ["now", "0"];

    /// <summary>
    /// Reads <paramref name="text"/>: true with <paramref name="delay"/> null for cancel, else the delay (0 = now). False with a
    /// sentence that never repeats the text (it may come from a Sensitive value).
    /// </summary>
    public static bool TryRead(string? text, out TimeSpan? delay, out string? problem)
    {
        delay = null;
        problem = null;
        var t = (text ?? "").Trim().ToLowerInvariant();
        if (t.Length == 0)
        {
            problem = "After is empty: write how long to wait, like 1h, or 0 for now.";
            return false;
        }
        if (CancelWords.Contains(t))
            return true;
        if (NowWords.Contains(t))
        {
            delay = TimeSpan.Zero;
            return true;
        }
        if (!Duration.TryReadLoose(t, out var value))
        {
            problem = "After isn't a time like 30m, 1h, 1h30m or 2 hours (or Cancel).";
            return false;
        }
        if (value > Max)
        {
            problem = "After can be at most 24 hours.";
            return false;
        }
        delay = value;
        return true;
    }
}
