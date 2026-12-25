using CtrlAltDaze.Core.Catalog;
using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Editor.ViewModels.Canvas;

namespace CtrlAltDaze.Editor.ViewModels.Inspector;

/// <summary>The words of an "Only if" condition on one line (D-175), the same on a step, an event and a flow.</summary>
public static class ConditionText
{
    /// <summary>"on battery", "the battery level: 20%, below this", "Wi-Fi: Home, connected".</summary>
    public static string Of(StepNode check, Configuration config, Flow? flow = null)
    {
        ArgumentNullException.ThrowIfNull(check);
        ArgumentNullException.ThrowIfNull(config);
        var descriptor = ProviderCatalog.Find(check.Step);
        var way = StepFamilies.VariantOf(check);
        var values = descriptor is null ? [] : CanvasNodeViewModel.Values(check, descriptor, config, flow, condition: true);
        return way is { SaysAll: true } && values.Count > 0 ? values[^1]
            : Lower(way?.Label ?? descriptor?.Title ?? check.Step) + (values.Count == 0 ? "" : ": " + string.Join(", ", values));
    }

    /// <summary>"on battery and Wi-Fi: Home, connected"; "" for no conditions.</summary>
    public static string All(IReadOnlyList<StepNode> checks, Configuration config, Flow? flow = null) =>
        string.Join(" and ", checks.Select(c => Of(c, config, flow)));

    /// <summary>Starts small, unless the first word has capitals of its own ("Wi-Fi").</summary>
    internal static string Lower(string text) =>
        text.Length == 0 || text.Split(' ')[0].Skip(1).Any(char.IsUpper) ? text : char.ToLowerInvariant(text[0]) + text[1..];
}
