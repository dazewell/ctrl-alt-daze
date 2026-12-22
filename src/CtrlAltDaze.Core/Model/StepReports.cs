using CtrlAltDaze.Core.Catalog;
using CtrlAltDaze.Core.Runs;

namespace CtrlAltDaze.Core.Model;

/// <summary>
/// What a step set (D-177): the settings a step type names in <see cref="ProviderDescriptor.Reports"/> are values later steps can
/// use, as the step really got them (values filled in, defaults applied). The runner gives them, so a provider writes no code for
/// it; what was there before is the provider's own <see cref="Previous"/> value.
/// </summary>
public static class StepReports
{
    /// <summary>The value every step uses for what was there before it changed it.</summary>
    public const string Previous = "previous";

    /// <summary>Yes/No and On/Off as values say them; <see cref="SettingReader"/> reads both back into a switch.</summary>
    public static string YesNo(bool on) => on ? "yes" : "no";

    public static string OnOff(bool on) => on ? "on" : "off";

    /// <summary>The declared value of a reported setting: its title and kind follow the setting.</summary>
    public static ValueSpec Spec(ParamSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return new(spec.Name, spec.Kind switch
        {
            ParamKind.LibraryRef => ValueKind.Device,
            ParamKind.WholeNumber => ValueKind.Number,
            _ => ValueKind.Text,
        }, spec.Title)
        { Library = spec.Library, Help = "What this step used" };
    }

    /// <summary>The reported settings of <paramref name="filled"/>, a step whose values are filled in. Empty ones are left out.</summary>
    public static IEnumerable<(string Name, StepValue Value)> Of(ProviderDescriptor descriptor, StepNode filled)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        ArgumentNullException.ThrowIfNull(filled);
        foreach (var name in descriptor.Reports)
        {
            if (descriptor.FindParam(name) is not { } spec)
                continue;
            var text = filled.With.TryGetValue(name, out var set) ? set switch
            {
                ScalarParam scalar => scalar.Text,
                ListParam list => string.Join("\n", list.Items.OfType<ScalarParam>().Select(i => i.Text)),
                _ => "",
            } : spec.Default ?? "";
            text = StepValues.Unguard(text).Trim();
            if (text.Length == 0)
                continue;
            yield return (name, spec.Kind switch
            {
                ParamKind.LibraryRef => new(ValueKind.Device, text, spec.Library),
                ParamKind.WholeNumber => new(ValueKind.Number, text),
                ParamKind.Boolean => new(ValueKind.Text, bool.TryParse(text, out var on) ? YesNo(on) : text),
                ParamKind.Choice => new(ValueKind.Text, spec.CaptionOf(text)),
                _ => new(ValueKind.Text, text),
            });
        }
    }
}
