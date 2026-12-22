using System.Globalization;
using CtrlAltDaze.Core.Catalog;

namespace CtrlAltDaze.Core.Model;

/// <summary>
/// "For each" on a <c>flow.run</c> that waits (T31.4, D-180): runs the flow once per item of a list, one after the other. The item is the
/// run value <c>{@item}</c>, which only this step's inputs can use: anywhere in a text input, or as the whole of a device input (a Library
/// name or key). One reader for the validator and the runner, so both say the same.
/// </summary>
public static class FlowEach
{
    public const string Param = "forEach";
    public const string StopAtParam = "stopAt";

    /// <summary>Do every item; the step fails at the end when some didn't work.</summary>
    public const string Never = "never";
    public const string AtFailure = "fails";
    public const string AtSuccess = "works";

    /// <summary>As many as Repeat's rounds (D-151): each item has its own time limit, so the total is bounded.</summary>
    public const int MaxItems = FlowRepeat.MaxRounds;

    /// <summary>The items that worked and the ones that didn't, one per line: a list another step can use.</summary>
    public const string WorkedValue = "itemsWorked", FailedValue = "itemsFailed";

    /// <summary>What to pass for the item.</summary>
    public const string ItemRef = "{@" + StepValues.RunItem + "}";

    public static readonly IReadOnlyList<ValueSpec> Values =
    [
        new(WorkedValue, ValueKind.Text, "Items that worked") { OnFailure = true, Help = "One per line, so another For each can use them" },
        new(FailedValue, ValueKind.Text, "Items that didn't work") { OnFailure = true, Help = "One per line; empty when all worked" },
    ];

    /// <summary>The step has a list, as written. An empty list is no list: the flow runs once, as without the setting.</summary>
    public static bool IsOn(StepNode step) => Written(step).Count > 0;

    /// <summary>The list's texts as they are in <paramref name="step"/>.</summary>
    public static IReadOnlyList<string> Written(StepNode step)
    {
        ArgumentNullException.ThrowIfNull(step);
        return step.Step == ProviderCatalog.RunFlowId && step.With.TryGetValue(Param, out var value) && value is ListParam list
            ? [.. list.Items.OfType<ScalarParam>().Select(i => i.Text)] : [];
    }

    /// <summary>The items to run once values are filled in: trimmed, empty ones left out. A value that was empty gives none.</summary>
    public static IReadOnlyList<string> Items(StepNode filled) => [.. Written(filled).Select(t => t.Trim()).Where(t => t.Length > 0)];

    public static string StopAt(StepNode step)
    {
        ArgumentNullException.ThrowIfNull(step);
        return step.With.TryGetValue(StopAtParam, out var value) && value is ScalarParam { Text: var text } && text.Trim() is { Length: > 0 } set ? set : Never;
    }

    public static bool IsItem(ValueRef reference) => reference.Source == ValueSource.Run && reference.Name == StepValues.RunItem;

    /// <summary>Whether an input passed as <paramref name="text"/> gets the item.</summary>
    public static bool Uses(string text) => StepValues.Parse(text).Any(IsItem);

    /// <summary><paramref name="text"/> is the item and nothing else: what a device input takes.</summary>
    public static bool IsWholeItem(string? text) => StepValues.WholeRef(text) is { } only && IsItem(only);

    /// <summary>Why a list that was longer than a run keeps isn't used: half a list would look like the whole one.</summary>
    public const string TooLong = "The For each list is too long to read whole, so nothing was run. Make it shorter.";

    public static string? TooMany(int count) => count <= MaxItems ? null
        : string.Create(CultureInfo.InvariantCulture, $"For each takes at most {MaxItems} items; this list has {count}.");

    /// <summary>
    /// What the called flow gets for one item: <c>{@item}</c> in a text becomes the item as plain text (never read as a value again), and a
    /// device input that is the item gets the key of the Library item with that key or name. <paramref name="problem"/> says why it can't be;
    /// it never repeats the item, which may be private.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Pass(IReadOnlyDictionary<string, string> inputs, Flow called, Library library, string item, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(called);
        ArgumentNullException.ThrowIfNull(library);
        problem = null;
        var passed = new Dictionary<string, string>(inputs, StringComparer.Ordinal);
        foreach (var (name, text) in inputs)
        {
            if (called.Inputs.TryGetValue(name, out var input) && input.Kind is { } kind)
            {
                if (!IsWholeItem(text))
                    continue;
                if (KeyOf(library, kind, item) is not { } key)
                {
                    problem = $"there's no {Library.KindName(kind)} called that in your Library.";
                    return inputs;
                }
                passed[name] = key;
            }
            else
            {
                passed[name] = StepValues.Rewrite(text, r => IsItem(r) ? StepValues.Escape(item) : null);
            }
        }
        return passed;
    }

    /// <summary>The Library item with this key, else the only one with this name (upper and lower case don't matter); null = none, or several.</summary>
    public static string? KeyOf(Library library, LibraryKind kind, string item)
    {
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(item);
        var wanted = item.Trim();
        if (library.Contains(kind, wanted))
            return wanted;
        var named = library.Named(kind).Where(d => d.Key.Equals(wanted, StringComparison.OrdinalIgnoreCase) || d.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase))
            .Select(d => d.Key).Distinct(StringComparer.Ordinal).ToList();
        return named.Count == 1 ? named[0] : null;
    }
}
