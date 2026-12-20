using System.Globalization;

namespace CtrlAltDaze.Core.Model;

/// <summary>
/// The "After" of <c>power.control</c> (D-168): how long until the action, or "cancel". Written by hand or filled from a value,
/// usually an Ask answer, so it reads what a person would type in a menu: <c>1h</c>, <c>1h30m</c>, <c>90</c> (minutes),
/// <c>2 hours</c>, <c>45 min</c>, <c>1.5h</c>, <c>now</c>, <c>cancel</c>/<c>off</c>. One reader for the validator and the step.
/// </summary>
public static class PowerAfter
{
    public const string Param = "after", ActionParam = "action";

    public const string Sleep = "sleep", Hibernate = "hibernate", ShutDown = "shutDown", Restart = "restart", SignOut = "signOut", Lock = "lock";

    /// <summary>The actions, in the menu's order.</summary>
    public static readonly IReadOnlyList<string> Actions = [Sleep, Hibernate, ShutDown, Restart, SignOut, Lock];

    /// <summary>Shut down, restart and sign out close the apps: "now" still waits a few seconds so it can be cancelled.</summary>
    public static bool ClosesApps(string action) => action is ShutDown or Restart or SignOut;

    /// <summary>The action as a noun, for "Cancel sleep at 01:30".</summary>
    public static string Noun(string action) => action switch
    {
        Hibernate => "hibernate",
        ShutDown => "shut down",
        Restart => "restart",
        SignOut => "sign out",
        Lock => "lock",
        _ => "sleep",
    };

    /// <summary>What each action says in a sentence: "The PC goes to sleep at 01:30".</summary>
    public static string Phrase(string action) => action switch
    {
        Hibernate => "hibernates",
        ShutDown => "shuts down",
        Restart => "restarts",
        SignOut => "signs you out",
        Lock => "locks",
        _ => "goes to sleep",
    };

    public static readonly TimeSpan Max = TimeSpan.FromHours(24);

    private static readonly string[] CancelWords = ["cancel", "off", "stop", "none", "never"];
    private static readonly string[] NowWords = ["now", "0"];

    // Longest first, so "minutes" is replaced before "min" and "m".
    private static readonly (string Word, string Unit)[] Words =
    [
        ("hours", "h"), ("hour", "h"), ("hrs", "h"), ("hr", "h"),
        ("minutes", "m"), ("minute", "m"), ("mins", "m"), ("min", "m"),
        ("seconds", "s"), ("second", "s"), ("secs", "s"), ("sec", "s"),
    ];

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
        if (!TryDuration(t, out var value))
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

    private static bool TryDuration(string t, out TimeSpan value)
    {
        value = TimeSpan.Zero;
        var compact = t.Replace(" ", "", StringComparison.Ordinal);
        // A bare number is minutes ("90").
        if (compact.All(char.IsAsciiDigit))
        {
            if (!int.TryParse(compact, NumberStyles.None, CultureInfo.InvariantCulture, out var minutes))
                return false;
            value = TimeSpan.FromMinutes(minutes);
            return true;
        }
        foreach (var (word, unit) in Words)
            compact = compact.Replace(word, unit, StringComparison.Ordinal);
        // One decimal amount with one unit ("1.5h", "2,5h").
        var last = compact[^1];
        if (last is 'h' or 'm' && compact[..^1].Replace(',', '.') is var number && number.Contains('.', StringComparison.Ordinal)
            && double.TryParse(number, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount))
        {
            if (amount < 0 || amount > Max.TotalHours * 60)
                return false;
            value = last == 'h' ? TimeSpan.FromHours(amount) : TimeSpan.FromMinutes(amount);
            return true;
        }
        return Duration.TryParse(compact, out value);
    }
}
