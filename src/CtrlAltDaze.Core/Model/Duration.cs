using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace CtrlAltDaze.Core.Model;

/// <summary>Durations as written in config.yaml: "500ms", "20s", "2m", "1h", or combined largest first: "1m30s".</summary>
public static class Duration
{
    private static readonly (string Unit, TimeSpan Size)[] Units =
    [
        ("h", TimeSpan.FromHours(1)),
        ("m", TimeSpan.FromMinutes(1)),
        ("s", TimeSpan.FromSeconds(1)),
        ("ms", TimeSpan.FromMilliseconds(1)),
    ];

    public static bool TryParse(string? text, out TimeSpan duration)
    {
        duration = TimeSpan.Zero;
        var span = (text ?? "").AsSpan().Trim();
        if (span.IsEmpty)
            return false;
        var lastUnit = -1;
        while (!span.IsEmpty)
        {
            var digits = 0;
            while (digits < span.Length && char.IsAsciiDigit(span[digits]))
                digits++;
            var letters = digits;
            while (letters < span.Length && char.IsAsciiLetter(span[letters]))
                letters++;
            if (digits == 0 || letters == digits
                || !long.TryParse(span[..digits], NumberStyles.None, CultureInfo.InvariantCulture, out var amount))
                return false;
            var unit = IndexOf(span[digits..letters]);
            if (unit <= lastUnit) // unknown unit, or units out of order / repeated
                return false;
            lastUnit = unit;
            try
            {
                duration += Units[unit].Size * amount;
            }
            catch (OverflowException)
            {
                return false;
            }
            span = span[letters..];
        }
        return true;
    }

    // Longest first, so "minutes" is replaced before "min" and "m".
    private static readonly (string Word, string Unit)[] Words =
    [
        ("hours", "h"), ("hour", "h"), ("hrs", "h"), ("hr", "h"),
        ("minutes", "m"), ("minute", "m"), ("mins", "m"), ("min", "m"),
        ("seconds", "s"), ("second", "s"), ("secs", "s"), ("sec", "s"),
    ];

    /// <summary>The longest time <see cref="TryReadLoose"/> takes: far past any setting's own limit, and safe to add to a date.</summary>
    private const double MaxLooseHours = 24 * 365;

    /// <summary>
    /// Reads a time as a person writes it in a menu or a message (D-168, D-171): what <see cref="TryParse"/> takes, plus <c>2 hours</c>,
    /// <c>45 min</c>, <c>1.5h</c>, <c>now</c>, and a bare number as minutes. For values; config.yaml keeps the strict form.
    /// </summary>
    public static bool TryReadLoose(string? text, out TimeSpan duration)
    {
        duration = TimeSpan.Zero;
        var compact = string.Concat((text ?? "").Where(c => !char.IsWhiteSpace(c))).ToLowerInvariant();
        if (compact.Length == 0)
            return false;
        if (compact == "now")
            return true;
        if (compact.All(char.IsAsciiDigit))
        {
            if (!int.TryParse(compact, NumberStyles.None, CultureInfo.InvariantCulture, out var minutes) || minutes > MaxLooseHours * 60)
                return false;
            duration = TimeSpan.FromMinutes(minutes);
            return true;
        }
        foreach (var (word, unit) in Words)
            compact = compact.Replace(word, unit, StringComparison.Ordinal);
        // One decimal amount with one unit ("1.5h", "2,5h").
        var last = compact[^1];
        if (last is 'h' or 'm' or 's' && compact[..^1].Replace(',', '.') is var number && number.Contains('.', StringComparison.Ordinal)
            && double.TryParse(number, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount))
        {
            if (amount > MaxLooseHours)
                return false;
            duration = last switch { 'h' => TimeSpan.FromHours(amount), 'm' => TimeSpan.FromMinutes(amount), _ => TimeSpan.FromSeconds(amount) };
            return true;
        }
        return TryParse(compact, out duration) && duration.TotalHours <= MaxLooseHours;
    }

    [return: NotNullIfNotNull(nameof(duration))]
    public static string? Format(TimeSpan? duration)
    {
        if (duration is not { } value)
            return null;
        var text = "";
        foreach (var (unit, size) in Units)
        {
            var amount = value.Ticks / size.Ticks;
            if (amount > 0)
                text += amount.ToString(CultureInfo.InvariantCulture) + unit;
            value -= size * amount;
        }
        return text.Length > 0 ? text : "0s"; // sub-millisecond remainders are dropped
    }

    private static int IndexOf(ReadOnlySpan<char> unit)
    {
        for (var i = 0; i < Units.Length; i++)
        {
            if (unit.Equals(Units[i].Unit, StringComparison.OrdinalIgnoreCase))
                return i;
        }
        return -1;
    }
}
