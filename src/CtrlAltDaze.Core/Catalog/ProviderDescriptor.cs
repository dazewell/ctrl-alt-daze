using CtrlAltDaze.Core.Model;

namespace CtrlAltDaze.Core.Catalog;

/// <summary>
/// A step type (FEATURES F3). <see cref="Id"/> is "area.operation" (or just "area"), the <c>step:</c> value in YAML.
/// <see cref="Glyph"/> is a Segoe Fluent Icons code point (UX 5.3). <see cref="Resources"/> are lock names the
/// runner holds while the step runs (T2.3); "{param}" is replaced by that param's value, so two different
/// Bluetooth devices can connect at once while two steps on the same one can't.
/// </summary>
public sealed record ProviderDescriptor(string Id, string Title, string Glyph, TimeSpan DefaultTimeout, ValueList<ParamSpec> Params)
{
    public ValueList<string> Resources { get; init; } = [];

    /// <summary>Extra words palette search matches, e.g. words of the title before D-102 renamed it ("folder", "running").</summary>
    public string Keywords { get; init; } = "";

    /// <summary>What "Only if" can say on this step type (D-081); empty = the step has no such row.</summary>
    public ValueList<ConditionSpec> Conditions { get; init; } = [];

    /// <summary>
    /// What the step gives later steps (D-129). Every step also gives <c>error</c>; <see cref="StepValues.Of"/> lists both.
    /// </summary>
    public ValueList<ValueSpec> Values { get; init; } = [];

    /// <summary>
    /// The settings the step gives back as values of the same name (D-177): what it set, filled in and with defaults. The catalog
    /// lists them in <see cref="Values"/> and the runner gives them (<see cref="StepReports"/>); a provider only gives what it alone knows.
    /// </summary>
    public ValueList<string> Reports { get; init; } = [];

    /// <summary>The step ends with an answer a person gave, so links from it can say which answer they are for (D-173).</summary>
    public bool Answers { get; init; }

    /// <summary>"bluetooth" for "bluetooth.connect", "wait" for "wait"; groups the palette.</summary>
    public string Area => Id.Split('.')[0];

    public ParamSpec? FindParam(string name) => Params.FirstOrDefault(p => p.Name == name);

    /// <summary>
    /// Whether <paramref name="spec"/> matters with these settings (<see cref="ParamSpec.When"/>). A setting that is set always shows, so
    /// nothing written is hidden; one that depends on a setting that doesn't matter doesn't either.
    /// </summary>
    public bool Shows(ParamSpec spec, ValueDictionary<ParamValue> with)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return spec.When is not { } when || with.ContainsKey(spec.Name) || Matters(when, with);
    }

    private bool Matters(ShownWhen when, ValueDictionary<ParamValue> with)
    {
        if (when.Or is { } or && Matters(or, with))
            return true;
        if (FindParam(when.Param) is not { } decides)
            return true;
        if (!Shows(decides, with))
            return false;
        if (with.TryGetValue(decides.Name, out var list) && list is ListParam { Items.Count: > 0 }) // a list counts as set, never as one of the words
            return when.Not;
        var now = with.TryGetValue(decides.Name, out var value) && value is ScalarParam scalar ? scalar.Text.Trim() : decides.Default ?? "";
        return StepValues.Parse(now).Count > 0 || when.Values.Contains(now, StringComparer.OrdinalIgnoreCase) != when.Not;
    }
}

/// <summary>
/// One choice of a step's "Only if" (D-081): <c>only: {Id}</c> runs the step when the probe's <paramref name="Fact"/>
/// equals <paramref name="Expected"/>, else skips it. <paramref name="Label"/> is the inspector's words ("It isn't connected").
/// </summary>
public sealed record ConditionSpec(string Id, string Label, string Fact, bool Expected);
