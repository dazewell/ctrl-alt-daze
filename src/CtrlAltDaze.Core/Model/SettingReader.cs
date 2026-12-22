using System.Globalization;
using CtrlAltDaze.Core.Catalog;

namespace CtrlAltDaze.Core.Model;

/// <summary>
/// Reads a value filled into a time, choice, on/off or number setting (D-171) the way a person writes it in a menu
/// ("Shut down", "yes", "2 hours") and gives it as config.yaml would hold it (<c>shutDown</c>, <c>true</c>, <c>2h</c>), so every
/// provider keeps its one strict reader. The validator uses it for written fallbacks and known answers, the runner for the real value.
/// </summary>
public static class SettingReader
{
    /// <summary>Settings that hold one thing: a written one, or exactly one value of an earlier step (no text around it).</summary>
    public static bool HoldsOneThing(ParamSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return spec.Kind is ParamKind.WholeNumber or ParamKind.Boolean or ParamKind.Duration or ParamKind.Choice;
    }

    /// <summary>
    /// <paramref name="text"/> as the setting stores it, or null with a sentence in <paramref name="problem"/>. The sentence never
    /// repeats the text: it may come from a Sensitive value (D-014).
    /// </summary>
    public static string? Read(ParamSpec spec, string text, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(text);
        problem = null;
        var t = text.Trim();
        if (t.Length == 0)
        {
            problem = spec.Kind == ParamKind.WholeNumber
                ? $"{spec.Title} has no number: the value it uses was empty."
                : $"{spec.Title} has nothing to use: the value it uses was empty.";
            return null;
        }
        switch (spec.Kind)
        {
            case ParamKind.Boolean:
                if (OnWords.Contains(t))
                    return "true";
                if (OffWords.Contains(t))
                    return "false";
                problem = $"The value for {spec.Title} isn't on or off (yes, no, true and false work too).";
                return null;
            case ParamKind.Duration:
                if (Duration.TryReadLoose(t, out var span))
                    return Duration.Format(span);
                problem = $"The value for {spec.Title} isn't a time like 30s, 5m, 1h30m or 2 hours.";
                return null;
            case ParamKind.Choice:
                if (ChoiceOf(spec, t) is { } choice)
                    return choice;
                problem = $"The value for {spec.Title} isn't one of: {string.Join(", ", spec.Choices.Select(spec.CaptionOf))}.";
                return null;
            case ParamKind.WholeNumber:
                if (!StepValues.TryNumber(t, out var number) || number != Math.Floor(number))
                    problem = $"{spec.Title} isn't a whole number.";
                else if (number < (spec.Min ?? int.MinValue) || number > (spec.Max ?? int.MaxValue))
                    problem = spec is { Min: { } lo, Max: { } hi }
                        ? string.Create(CultureInfo.InvariantCulture, $"{spec.Title} must be {lo} to {hi}; the value it uses is outside that.")
                        : $"{spec.Title} is outside the range this step takes.";
                return problem is null ? ((int)number).ToString(CultureInfo.InvariantCulture) : null;
            default:
                return text;
        }
    }

    /// <summary>What the setting needs, for "isn't …" sentences: "a time", "one of its choices".</summary>
    public static string Needs(ParamSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return spec.Kind switch
        {
            ParamKind.Boolean => "on or off",
            ParamKind.Duration => "a time like 30s, 5m or 1h30m",
            ParamKind.Choice => "one of: " + string.Join(", ", spec.Choices.Select(spec.CaptionOf)),
            _ => spec is { Min: { } lo, Max: { } hi } ? string.Create(CultureInfo.InvariantCulture, $"a whole number from {lo} to {hi}") : "a whole number",
        };
    }

    // The stored word first, then the words the editor shows; letters' case and spaces don't count ("shut down", "HDMI1").
    private static string? ChoiceOf(ParamSpec spec, string text) =>
        spec.Choices.FirstOrDefault(c => c == text)
        ?? spec.Choices.FirstOrDefault(c => Same(c, text))
        ?? spec.Choices.FirstOrDefault(c => Same(spec.CaptionOf(c), text));

    private static bool Same(string a, string b) => Compact(a).Equals(Compact(b), StringComparison.OrdinalIgnoreCase);

    private static string Compact(string s) => string.Concat(s.Where(c => !char.IsWhiteSpace(c) && c is not ('-' or '_')));

    private static readonly HashSet<string> OnWords = new(StringComparer.OrdinalIgnoreCase) { "true", "on", "yes", "1" };
    private static readonly HashSet<string> OffWords = new(StringComparer.OrdinalIgnoreCase) { "false", "off", "no", "0" };
}
