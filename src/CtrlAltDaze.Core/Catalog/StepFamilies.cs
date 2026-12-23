using CtrlAltDaze.Core.Model;

namespace CtrlAltDaze.Core.Catalog;

/// <summary>One step type inside a <see cref="StepFamily"/>. <paramref name="Label"/> is its row in the family's picker ("My devices").</summary>
public sealed record StepVariant(string Step, string Label)
{
    /// <summary>The setting that tells two variants of one step type apart (an Ask's <c>mode</c>); null = the type is enough.</summary>
    public string? Param { get; init; }

    /// <summary>The value <see cref="Param"/> has in this variant.</summary>
    public string? Value { get; init; }

    /// <summary>Its last choice reads on its own ("On battery"), so a one-line summary leaves the label out.</summary>
    public bool SaysAll { get; init; }
}

/// <summary>
/// Step types that do one job in several ways (D-174): one entry in the steps list, and a picker on top of the step's panel that changes
/// the way. In YAML each stays its own <c>step:</c>, so the engine and hand-written files know nothing of families.
/// </summary>
/// <param name="Title">The entry in the steps list.</param>
/// <param name="Picker">What the panel's picker is called ("What to check").</param>
public sealed record StepFamily(string Title, string Glyph, string Picker, ValueList<StepVariant> Variants)
{
    /// <summary>Extra words the steps list's search finds the entry by.</summary>
    public string Keywords { get; init; } = "";

    /// <summary>What a new step of the family starts as.</summary>
    public string Step => Variants[0].Step;
}

public static class StepFamilies
{
    /// <summary>A question to a person: where its answers come from.</summary>
    public static StepFamily Ask { get; } = new("Ask", "E897", "Answers from",
    [
        new(ProviderCatalog.PromptAskId, "Yes or No") { Param = "mode", Value = Prompts.Confirm },
        new(ProviderCatalog.PromptAskId, "My own list") { Param = "mode", Value = Prompts.Choose },
        new(ProviderCatalog.PromptPickId, "My devices"),
        new(ProviderCatalog.MenuShowId, "My flows"),
    ])
    { Keywords = "menu question choose choice pick answer prompt options buttons" };

    /// <summary>Every read-only check (<see cref="ProviderCatalog.Checks"/>).</summary>
    public static StepFamily Check { get; } = new("Check", "E9D5", "What to check",
    [
        new(ProviderCatalog.ValueCheckId, "A value"),
        new("process.check", "A program is running"),
        new("file.check", "A file or folder"),
        new("file.space", "Free disk space"),
        new("service.check", "A service"),
        new("bluetooth.check", "A Bluetooth connection"),
        new("audio.check", "The default audio device"),
        new("display.check", "The screen layout"),
        new("display.count", "How many screens are on"),
        new("android.check", "An Android connection"),
        new("network.internet", "The internet"),
        new("network.wifi", "Wi-Fi"),
        new("network.cable", "The network cable"),
        new("network.vpn", "A VPN"),
        new("network.metered", "A metered connection") { SaysAll = true },
        new(ProviderCatalog.ReachId, "An address answers"),
        new("power.source", "Plugged in or on battery") { SaysAll = true },
        new("power.battery", "The battery level"),
        new("time.check", "The time and day"),
        new("pc.idle", "How long nobody used the PC"),
        new("pc.locked", "The PC is locked") { SaysAll = true },
        new("pc.lockKey", "A lock key"),
        new("flag.check", "A flag"),
    ])
    { Keywords = "if condition test only when branch" };

    /// <summary>A pause, or until checks hold (D-186).</summary>
    public static StepFamily Wait { get; } = new("Wait", "E823", "Wait",
    [
        new(ProviderCatalog.WaitId, "For a time") { Param = WaitUntil.ModeParam, Value = WaitUntil.Time },
        new(ProviderCatalog.WaitId, "Until something is true") { Param = WaitUntil.ModeParam, Value = WaitUntil.Until },
    ])
    { Keywords = ProviderCatalog.Find(ProviderCatalog.WaitId)!.Keywords };

    public static ValueList<StepFamily> All { get; } =
    [
        Ask, Check, Wait, Twins("audio.setVolume", "android.setVolume"), Twins("audio.mute", "android.mute"), Twins("audio.media", "android.media"),
    ];

    /// <summary>Settings that mean the same under another name, so switching keeps them.</summary>
    private static readonly Dictionary<(string Step, string Param), string> SameAs = new()
    {
        [(ProviderCatalog.MenuShowId, "title")] = "question",
        [(ProviderCatalog.MenuShowId, "closeAfter")] = "timeout",
    };

    public static StepFamily? Of(string step) => All.FirstOrDefault(f => f.Variants.Any(v => v.Step == step));

    /// <summary>Which way of its family <paramref name="step"/> is; null when it has no family.</summary>
    public static StepVariant? VariantOf(StepNode step)
    {
        ArgumentNullException.ThrowIfNull(step);
        var ways = Of(step.Step)?.Variants.Where(v => v.Step == step.Step).ToList();
        return ways is null or [] ? null : ways.FirstOrDefault(v => v.Param is null || Same(ValueOf(step, v.Param), v.Value)) ?? ways[0];
    }

    /// <summary>
    /// The step done another way: its name, links and rules stay, and so does every setting that means the same there. A setting the new
    /// way doesn't have, or whose value it can't hold, goes.
    /// </summary>
    public static StepNode Switch(StepNode step, StepVariant to)
    {
        ArgumentNullException.ThrowIfNull(step);
        ArgumentNullException.ThrowIfNull(to);
        if (VariantOf(step) == to || ProviderCatalog.Find(step.Step) is not { } was || ProviderCatalog.Find(to.Step) is not { } now)
            return step;
        List<KeyValuePair<string, ParamValue>> kept = [];
        foreach (var spec in now.Params)
        {
            if (spec.Name == to.Param)
            {
                if (to.Value is { } value && value != spec.Default)
                    kept.Add(new(spec.Name, new ScalarParam(value)));
            }
            else if (spec.Name != "default" // an answer of the old way
                && was.Params.FirstOrDefault(p => Meaning(was.Id, p.Name) == Meaning(now.Id, spec.Name)) is { } old
                && step.With.TryGetValue(old.Name, out var set) && Holds(old, spec, set))
                kept.Add(new(spec.Name, set));
        }
        var with = new ValueDictionary<ParamValue>(kept);
        return step with
        {
            Step = now.Id,
            With = new(kept.Where(e => now.Shows(now.FindParam(e.Key)!, new ValueDictionary<ParamValue>(with.Where(o => o.Key != e.Key))))),
            Until = to is { Step: ProviderCatalog.WaitId, Value: WaitUntil.Until } ? step.Until : [],
            Only = step.Only is null or StepNode.OnlyAlways || now.Conditions.Any(c => c.Id == step.Only) ? step.Only : null,
        };
    }

    private static string Meaning(string step, string param) => SameAs.GetValueOrDefault((step, param), param);

    /// <summary>Whether <paramref name="value"/>, written for <paramref name="from"/>, says the same in <paramref name="to"/>.</summary>
    private static bool Holds(ParamSpec from, ParamSpec to, ParamValue value)
    {
        if (from.Kind != to.Kind || from.Library != to.Library || from.LibraryFrom != to.LibraryFrom || from.Suggest != to.Suggest || from.RefersTo != to.RefersTo)
            return false;
        if (value is not ScalarParam { Text: var text })
            return true;
        if (StepValues.Parse(text).Count > 0)
            return to.TakesValues;
        return to.Kind != ParamKind.Choice || to.Choices.Contains(text);
    }

    private static string? ValueOf(StepNode step, string param) =>
        step.With.TryGetValue(param, out var value) && value is ScalarParam scalar ? scalar.Text.Trim() : ProviderCatalog.Find(step.Step)?.FindParam(param)?.Default;

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>The same thing done on this PC or on an Android device.</summary>
    private static StepFamily Twins(string pc, string android)
    {
        var step = ProviderCatalog.Find(pc)!;
        return new(step.Title, step.Glyph, "On", [new(pc, "This PC"), new(android, "An Android device")]) { Keywords = step.Keywords };
    }
}
