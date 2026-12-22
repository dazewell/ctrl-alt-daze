using CtrlAltDaze.Core.Model;

namespace CtrlAltDaze.Editor.ViewModels.Canvas;

/// <summary>The words for links that are for an answer (D-173), the same on the canvas, in a link's menu and in Connections.</summary>
public static class AnswerWords
{
    public const string Any = "Any answer", Other = "Any other answer";

    /// <summary>The answers a step can give with their words, plus the ones its links name that it no longer gives, so none is hidden.</summary>
    public static IReadOnlyList<StepAnswer> Choices(Configuration config, Flow flow, string from)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(flow);
        if (flow.FindNode(from) is not StepNode step || !StepAnswers.Gives(step))
            return [];
        var known = StepAnswers.Of(step, config.Library, id => config.Flows.FirstOrDefault(f => f.Id == id)?.Name) ?? [];
        var named = flow.Nodes.SelectMany(n => n.After).Where(e => e.From == from).SelectMany(e => e.Answers)
            .Where(a => !known.Any(k => StepAnswers.Same(k.Value, a))).Distinct(StringComparer.OrdinalIgnoreCase);
        return [.. known, .. named.Select(a => new StepAnswer(a, a))];
    }

    /// <summary>"1 hour", "1 hour or 2 hours", "1 hour, 2 hours +2".</summary>
    public static string Join(IEnumerable<string> answers, IReadOnlyList<StepAnswer> choices)
    {
        var words = answers.Select(a => choices.FirstOrDefault(c => StepAnswers.Same(c.Value, a))?.Text ?? a).ToList();
        return words.Count <= 2 ? string.Join(" or ", words) : $"{words[0]}, {words[1]} +{words.Count - 2}";
    }

    /// <summary>What a link's chip says; null when it has nothing to say about answers.</summary>
    public static string? Label(Configuration config, Flow flow, string from, string to)
    {
        ArgumentNullException.ThrowIfNull(flow);
        if (flow.FindNode(to)?.After.FirstOrDefault(e => e.From == from) is not { When: EdgeWhen.Success } edge || !StepAnswers.Branches(flow, from))
            return null;
        var choices = Choices(config, flow, from);
        if (edge.Answers.Count > 0)
            return Join(edge.Answers, choices);
        var left = choices.Where(c => !StepAnswers.HasOwnLink(flow, from, c.Value)).ToList();
        return left.Count == 1 ? left[0].Text : Other;
    }
}
