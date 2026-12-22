using System.Globalization;
using CtrlAltDaze.Core.Catalog;
using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Runtime.Menus;

namespace CtrlAltDaze.Runtime.Providers;

/// <summary>
/// <c>prompt.ask</c> (M20, D-107): asks the person a Yes/No or a choose-one question on the no-activate menu window
/// (the same <see cref="IMenuPresenter"/> seam as <c>menu.show</c>, so it never takes focus and a controller works).
/// Yes goes on and No fails the step like a check step, unless a link is for No (D-173); a chosen answer turns on the flag <c>name:answer</c>. No answer
/// in time follows <c>onTimeout</c>: <c>stop</c> (the default, "No answer" in history), <c>use-default</c> or <c>skip</c>.
/// </summary>
/// <param name="presenter">The window, behind a <see cref="GatedMenuPresenter"/>.</param>
/// <param name="setFlag">Sets a named flag (the engine's flag store); null = the answer isn't remembered.</param>
public sealed class PromptProvider(IMenuPresenter presenter, Action<string, bool>? setFlag = null) : IStepProvider
{
    private const string YesKey = "yes", NoKey = "no";

    public string Id => ProviderCatalog.PromptAskId;

    public async Task ExecuteAsync(StepContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var node = context.Node;
        var choose = Text(node, "mode") == Prompts.Choose;
        var answers = choose ? StepAnswers.Written(node) : [];
        if (choose && (answers.Count < 2 || answers.Count > Prompts.MaxChoices))
            throw new StepFailedException($"Choose needs 2 to {Prompts.MaxChoices} answers. Fix them in the Ask step.");
        var fallback = Text(node, "default");
        List<MenuItem> items = choose
            ? [.. answers.Select((a, i) => new MenuItem(Key(i), a.Text, MenuItemState.Ready))]
            : [new(YesKey, StepAnswers.Yes, MenuItemState.Ready), new(NoKey, StepAnswers.No, MenuItemState.Ready)];
        var request = new MenuRequest(Text(node, "question") ?? "", items, MenuLayout.List, Large: false, TimeoutOf(node),
            DefaultKey(fallback, choose, answers));

        var outcome = await presenter.ShowAsync(request, cancellationToken).ConfigureAwait(false);

        string picked;
        if (outcome.Reason == MenuCloseReason.Picked && outcome.FlowId is { } key)
        {
            picked = key;
        }
        else if (outcome.Reason == MenuCloseReason.TimedOut)
        {
            var what = Prompts.OnTimeoutOf(Text(node, "onTimeout"), context.Trigger, Prompts.Stop);
            if (what == Prompts.Skip)
            {
                context.SetSummary("No answer, carried on");
                return;
            }
            if (what == Prompts.UseDefault && DefaultKey(fallback, choose, answers) is { } use)
                picked = use;
            else
                throw new StepEndsFlowException("No answer");
        }
        else
        {
            throw new StepEndsFlowException("Not answered"); // closed without an answer (Esc, a click away) or stopped
        }

        if (!choose)
        {
            var yes = picked == YesKey;
            if (Text(node, "flag") is { Length: > 0 } yesNo)
                setFlag?.Invoke(yesNo, yes);
            var word = yes ? StepAnswers.Yes : StepAnswers.No;
            Answered(context, new(word, word));
            if (!yes && !context.HasLinkFor(word))
                throw new StepFailedException("You answered No.");
            context.SetSummary("Answered " + word);
            return;
        }
        var chosen = answers[int.Parse(picked, CultureInfo.InvariantCulture)];
        if (Text(node, "flag") is { Length: > 0 } flag)
        {
            foreach (var answer in answers)
                setFlag?.Invoke(flag + ":" + answer.Value, answer == chosen);
        }
        Answered(context, chosen);
        context.SetSummary($"Chose {chosen.Text}");
    }

    private static void Answered(StepContext context, StepAnswer answer)
    {
        context.SetValue(Prompts.AnswerValue, answer.Value);
        context.SetValue(Prompts.AnswerTextValue, answer.Text);
        context.SetAnswer(answer.Value);
    }

    /// <summary>What a dry run says: nothing is shown, and the default (else the first answer, else Yes) is assumed.</summary>
    public static string DryRun(StepContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var node = context.Node;
        var answers = Text(node, "mode") == Prompts.Choose ? StepAnswers.Written(node) : [];
        var fallback = Text(node, "default");
        var assumed = answers.Count == 0
            ? string.Equals(fallback, NoKey, StringComparison.OrdinalIgnoreCase) ? new(StepAnswers.No, StepAnswers.No) : new(StepAnswers.Yes, StepAnswers.Yes)
            : answers.FirstOrDefault(a => Is(a, fallback)) ?? answers[0];
        context.SetAnswer(assumed.Value); // the links it would take run in the dry run too
        return $"Would ask \"{Text(node, "question")}\", assuming {assumed.Text}";
    }

    /// <summary>The menu key of the default answer, or null when none is set (or it isn't one of the answers).</summary>
    private static string? DefaultKey(string? fallback, bool choose, IReadOnlyList<StepAnswer> answers)
    {
        if (string.IsNullOrEmpty(fallback))
            return null;
        if (!choose)
            return fallback.Equals(YesKey, StringComparison.OrdinalIgnoreCase) ? YesKey : fallback.Equals(NoKey, StringComparison.OrdinalIgnoreCase) ? NoKey : null;
        for (var i = 0; i < answers.Count; i++)
        {
            if (Is(answers[i], fallback))
                return Key(i);
        }
        return null;
    }

    /// <summary>A default names an answer by its words or by what it gives.</summary>
    private static bool Is(StepAnswer answer, string? named) => named is not null && (StepAnswers.Same(answer.Text, named) || StepAnswers.Same(answer.Value, named));

    private static string Key(int index) => index.ToString(CultureInfo.InvariantCulture);

    private static string? Text(StepNode node, string name) =>
        node.With.TryGetValue(name, out var value) && value is ScalarParam scalar ? scalar.Text.Trim() : null;

    private static TimeSpan TimeoutOf(StepNode node) =>
        Text(node, "timeout") is not { } text ? Prompts.DefaultTimeout
            : Duration.TryParse(text, out var span) ? span : throw new StepFailedException($"\"{text}\" isn't a duration (like 30s, 2m).");
}
