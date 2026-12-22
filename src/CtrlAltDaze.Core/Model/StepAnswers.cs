using CtrlAltDaze.Core.Catalog;

namespace CtrlAltDaze.Core.Model;

/// <summary>One answer a person can give: what they read, and the value later steps get ("1 hour" gives "1h").</summary>
public sealed record StepAnswer(string Text, string Value);

/// <summary>
/// Steps that end with an answer (<see cref="ProviderDescriptor.Answers"/>, D-172): Ask, Pick device, Show menu. A link can
/// name the answers it is for (<see cref="Edge.Answers"/>), so a menu branches without a check per choice. A plain "when it
/// works" link from such a step is for any answer that has no link of its own.
/// </summary>
public static class StepAnswers
{
    public const string Yes = "Yes", No = "No";

    private const string Separator = " = ";

    /// <summary>
    /// A written answer: "1 hour = 1h" shows "1 hour" and gives "1h"; without " = " both are the text. The last one splits, so
    /// the text may hold one. A line of an earlier step's value reads the same way.
    /// </summary>
    public static StepAnswer Parse(string written)
    {
        ArgumentNullException.ThrowIfNull(written);
        var half = (written.Length - Separator.Length) / 2;
        if (half > 0 && string.Equals(written[..half] + Separator + written[..half], written, StringComparison.Ordinal))
            return new(written[..half].Trim(), written[..half].Trim()); // how Format writes an answer that holds " = " itself
        var at = written.LastIndexOf(Separator, StringComparison.Ordinal);
        var (text, value) = at < 0 ? (written.Trim(), written.Trim()) : (written[..at].Trim(), written[(at + Separator.Length)..].Trim());
        return new(text.Length == 0 ? value : text, value.Length == 0 ? text : value);
    }

    public static string Format(StepAnswer answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        return answer.Text == answer.Value && !answer.Text.Contains(Separator, StringComparison.Ordinal) ? answer.Text : answer.Text + Separator + answer.Value;
    }

    /// <summary>Answers compare as people write them: no case, no spaces at the ends.</summary>
    public static bool Same(string a, string b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    public static bool Gives(Node? node, IReadOnlyList<ProviderDescriptor>? catalog = null) => node is StepNode step
        && (catalog is null ? ProviderCatalog.Find(step.Step) : catalog.FirstOrDefault(d => d.Id == step.Step))?.Answers == true;

    /// <summary>The answers written in an Ask, each read with <see cref="Parse"/>; empty ones are left out.</summary>
    public static IReadOnlyList<StepAnswer> Written(StepNode ask)
    {
        ArgumentNullException.ThrowIfNull(ask);
        return ask.With.TryGetValue("choices", out var value) && value is ListParam list
            ? [.. list.Items.OfType<ScalarParam>().Where(i => i.Text.Trim().Length > 0).Select(i => Parse(i.Text))]
            : [];
    }

    /// <summary>Every answer <paramref name="step"/> can give, in the order shown; null when that is only known once it runs (an answer comes from a value).</summary>
    /// <param name="flowName">A flow's name by its id, for a menu of flows; null = the id.</param>
    public static IReadOnlyList<StepAnswer>? Of(StepNode step, Library library, Func<string, string?>? flowName = null)
    {
        ArgumentNullException.ThrowIfNull(step);
        ArgumentNullException.ThrowIfNull(library);
        switch (step.Step)
        {
            case ProviderCatalog.PromptAskId:
                if (!(step.With.TryGetValue("mode", out var mode) && mode is ScalarParam { Text: var kind } && kind.Trim() == Prompts.Choose))
                    return [new(Yes, Yes), new(No, No)];
                var written = Written(step);
                return written.Any(a => StepValues.Parse(a.Text).Count > 0 || StepValues.Parse(a.Value).Count > 0) ? null : written;
            case ProviderCatalog.PromptPickId:
                return PickResults.KindOf(step) is { } picks ? [.. library.Named(picks).Select(i => new StepAnswer(i.Name, i.Key))] : [];
            case ProviderCatalog.MenuShowId:
                return step.With.TryGetValue("items", out var value) && value is ListParam list
                    ? [.. list.Items.OfType<ScalarParam>().Select(i => i.Text.Trim()).Where(i => i.Length > 0).Distinct(StringComparer.Ordinal).Select(i => new StepAnswer(flowName?.Invoke(i) ?? i, i))]
                    : [];
            default:
                return null;
        }
    }

    /// <summary>Whether some link from <paramref name="stepId"/> names an answer, so its plain links are for the others.</summary>
    public static bool Branches(Flow flow, string stepId)
    {
        ArgumentNullException.ThrowIfNull(flow);
        return flow.Nodes.Any(n => n.After.Any(e => e.From == stepId && e.Answers.Count > 0));
    }

    /// <summary>Whether a link of its own waits for this answer of <paramref name="stepId"/>.</summary>
    public static bool HasOwnLink(Flow flow, string stepId, string? answer)
    {
        ArgumentNullException.ThrowIfNull(flow);
        return answer is not null && flow.Nodes.Any(n => n.After.Any(e => e.From == stepId && e.Answers.Any(a => Same(a, answer))));
    }

    /// <summary>Links from <paramref name="stepId"/> follow an answer whose value changed (an edited answer, a renamed Library item).</summary>
    public static Flow Rename(Flow flow, string stepId, string from, string to)
    {
        ArgumentNullException.ThrowIfNull(flow);
        if (from == to || !HasOwnLink(flow, stepId, from))
            return flow;
        return flow with
        {
            Nodes = [.. flow.Nodes.Select(n => n.After.Any(e => e.From == stepId && e.Answers.Any(a => Same(a, from)))
                ? n with { After = [.. n.After.Select(e => e.From == stepId ? e with { Answers = [.. e.Answers.Select(a => Same(a, from) ? to : a)] } : e)] }
                : n)],
        };
    }
}
