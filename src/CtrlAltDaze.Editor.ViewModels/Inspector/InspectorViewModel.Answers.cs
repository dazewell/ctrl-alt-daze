using CommunityToolkit.Mvvm.ComponentModel;
using CtrlAltDaze.Core.Catalog;
using CtrlAltDaze.Core.Layout;
using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Editor.ViewModels.Canvas;
using CtrlAltDaze.Editor.ViewModels.Runs;

namespace CtrlAltDaze.Editor.ViewModels.Inspector;

/// <summary>A choice as the question will show it.</summary>
/// <param name="IsFirst">The one that is marked when it opens.</param>
public sealed record AnswerLook(string Text, bool IsFirst)
{
    public bool IsOther => !IsFirst;
}

// "Answers" (D-173) of a step that asks: a row of the panel and its window (D-194), with what each answer shows, gives and runs.
public sealed partial class InspectorViewModel
{
    private bool _answersShown; // the open window is this one

    public PanelRowViewModel AnswersRow { get; } = new("\uE8E4", "Answers");

    public AnswerTableViewModel Answers => field ??= new(showsRuns: true, EditAnswer, ArrangeAnswers, AddAnswer);

    /// <summary>The step ends with an answer, so the row shows.</summary>
    [ObservableProperty]
    public partial bool HasAnswers { get; private set; }

    /// <summary>The question as asked; "" while it has none.</summary>
    [ObservableProperty]
    public partial string AnswersQuestion { get; private set; } = "";

    /// <summary>"How it will look": an Ask's choices, in order. Empty where Windows' or the Library's names fill the list.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<AnswerLook> AnswersLook { get; private set; } = [];

    /// <summary>The setting behind the rows; it holds the list, its value groups and its problem.</summary>
    public ParamFieldViewModel? AnswersField => Fields.FirstOrDefault(f => f.IsAnswers);

    /// <summary>Opens the window of the answers; null when the step doesn't ask or nothing can be edited now.</summary>
    public PanelWindowViewModel? OpenAnswers()
    {
        if (Window is not null || !HasAnswers || NodeId is not { } id || !_canvas.BeginWindow())
            return null;
        _answersShown = true;
        Window = new(_canvas, AnswersRow.Glyph, AnswersRow.Title, NameOf(id), () => true, () => false, _ =>
        {
            Window = null;
            _answersShown = false;
        });
        SayAnswers();
        return Window;
    }

    private void LoadAnswers(StepNode? step)
    {
        HasAnswers = step is not null && StepAnswers.Gives(step);
        if (!HasAnswers || Flow is not { } flow)
        {
            Answers.Load([], canWrite: false);
            return;
        }
        var written = step!.Step == ProviderCatalog.PromptAskId && step.With.TryGetValue("mode", out var mode) && mode is ScalarParam { Text: Prompts.Choose };
        var field = AnswersField;
        var rows = written ? (field?.Items ?? []).Select(i => Row(i, field!)) : AnswerWords.Choices(_session.Current, flow, step.Id).Select(a => new AnswerRow(a.Text, "", a.Value));
        Answers.Load([.. rows.Select(r => Runs(flow, step, r, written))], written, written ? field?.Error ?? "" : "");
        AnswersRow.Show(Answers.Rows.Count == 0 ? "None yet" : string.Join(", ", Answers.Rows.Select(r => r.Text)), Answers.Rows.Count == 0, Answers.Problem);
        AnswersQuestion = AnswerSetting("question");
        var usual = AnswerSetting("default");
        var first = Math.Max(0, Answers.Rows.ToList().FindIndex(r => IsNamed(r, usual)));
        AnswersLook = step.Step == ProviderCatalog.PromptAskId ? [.. Answers.Rows.Select((r, i) => new AnswerLook(r.Text, i == first))] : [];
        SayAnswers();
    }

    private static AnswerRow Row(string item, ParamFieldViewModel field)
    {
        var answer = StepAnswers.Parse(item);
        var row = AnswerRow.Of(answer);
        return new(field.Shown(row.Text), field.Shown(row.Gives), StepValues.Parse(item).Count == 0 ? answer.Value : "");
    }

    private string AnswerSetting(string name) => Fields.FirstOrDefault(f => f.Name == name) is not { } field ? "" : (field.IsChoice ? field.Choice : field.Text)?.Trim() ?? "";

    /// <summary>A default names an answer by its words or by what it gives, as in the run.</summary>
    private static bool IsNamed(AnswerRowViewModel row, string name) => StepAnswers.Same(row.Text, name) || row.Answer.Length > 0 && StepAnswers.Same(row.Answer, name);

    private void SayAnswers()
    {
        if (!_answersShown || Window is not { } window || Node is not StepNode step)
            return;
        var count = Answers.Rows.Count;
        var asks = AnswersQuestion.Length > 0 ? $"Asks “{AnswersQuestion}” with" : "Asks with";
        var sentence = count == 0 ? "Has nothing to choose from yet."
            : step.Step == ProviderCatalog.MenuShowId ? $"Shows a menu of {Count(count, "flow")}."
            : step.Step == ProviderCatalog.PromptAskId && !Answers.CanWrite ? $"{asks} Yes or No."
            : $"{asks} {Count(count, "answer")}.";
        window.Say(sentence, step.Step == ProviderCatalog.MenuShowId ? "" : NoAnswer());

        // "After 1 minute without an answer it uses 1 hour."
        string NoAnswer()
        {
            var time = AnswerSetting("timeout");
            var after = time.Length == 0 ? $"After {RunWords.InFull(Prompts.DefaultTimeout)} without an answer"
                : Duration.TryParse(time, out var wait) ? $"After {RunWords.InFull(wait)} without an answer" : "Without an answer in time";
            var usual = AnswerSetting("default");
            return AnswerSetting("onTimeout") switch
            {
                Prompts.UseDefault when usual.Length > 0 => $"{after} it uses {Answers.Rows.FirstOrDefault(r => IsNamed(r, usual))?.Text ?? usual}.",
                Prompts.UseDefault => $"{after} it uses the default, which isn't set yet.",
                Prompts.Skip => $"{after} the flow carries on.",
                _ => $"{after} the flow stops.",
            };
        }
    }

    private static string Count(int count, string what) => count == 1 ? $"1 {what}" : $"{count} {what}s";

    /// <summary>The row with what choosing it runs, short and in a sentence.</summary>
    private AnswerRow Runs(Flow flow, StepNode step, AnswerRow row, bool written)
    {
        var answer = row.Answer;
        if (answer.Length == 0)
            return row with { Does = "One answer for each line of this value" };
        var links = flow.Nodes.SelectMany(n => n.After.Where(e => e.From == step.Id && e.When == EdgeWhen.Success).Select(e => (n.Id, Edge: e))).ToList();
        var own = links.Where(l => l.Edge.Answers.Any(a => StepAnswers.Same(a, answer))).Select(l => _canvas.Find(l.Id)?.Title ?? l.Id).ToList();
        if (own.Count > 0)
            return row with { Runs = string.Join(" and ", own), Does = "Runs " + string.Join(" and ", own) };
        if (step.Step == ProviderCatalog.PromptAskId && !written && answer == StepAnswers.No)
        {
            return flow.Nodes.Any(n => n.After.Any(e => e.From == step.Id && e.When == EdgeWhen.Failure))
                ? row with { Runs = "What is set for \"If it fails\"", Does = "Runs what is set for \"If it fails\"" }
                : row with { Runs = "Nothing: the step fails", Does = "Ends the step as failed" };
        }
        var others = links.Where(l => l.Edge.Answers.Count == 0).Select(l => _canvas.Find(l.Id)?.Title ?? l.Id).ToList();
        return others.Count == 0 ? row with { Runs = "Nothing of its own", Does = "Runs nothing of its own" }
            : row with { Runs = StepAnswers.Branches(flow, step.Id) ? "Same as the others" : string.Join(" and ", others), Does = "Runs " + string.Join(" and ", others) + ", like any other answer" };
    }

    /// <summary>The row's boxes changed: the list is written, and links and the default for the answer follow its new value, in one undo step.</summary>
    private void EditAnswer(AnswerRowViewModel row)
    {
        if (_loading || !CanEdit || Node is not StepNode step || AnswersField is not { } field || row.Index >= field.Items.Count)
            return;
        var written = AnswerRow.Written(field.Stored(row.Text.Trim()), field.Stored(row.Gives.Trim()));
        if (written == field.Items[row.Index])
            return;
        ValueList<ParamValue> items = [.. field.Items.Select((item, i) => new ScalarParam(i == row.Index ? written : item))];
        var (was, now) = (StepAnswers.Parse(field.Items[row.Index]), StepAnswers.Parse(written));
        // Two answers may give the same value: links stay with the one that keeps it.
        var shared = field.Items.Where((_, i) => i != row.Index).Any(i => StepAnswers.Same(StepAnswers.Parse(i).Value, was.Value));
        EditFlow(f =>
        {
            var next = f with
            {
                Nodes = [.. f.Nodes.Select(n => n is StepNode s && s.Id == step.Id
                    ? s with
                    {
                        With = new([.. s.With.Where(e => e.Key != field.Name).Select(e => e is { Key: "default", Value: ScalarParam { Text: var usual } }
                            ? KeyValuePair.Create(e.Key, (ParamValue)new ScalarParam(Follow(usual, was, now, shared))) : e), new(field.Name, new ListParam(items))]),
                    } : n)],
            };
            return row.Answer.Length == 0 || now.Value.Length == 0 || shared ? next : StepAnswers.Rename(next, step.Id, was.Value, now.Value);
        });
    }

    /// <summary>A default that named the answer names it still, by its words or by its value.</summary>
    /// <param name="shared">Another answer gives the same value, so the value says nothing about which one was meant.</param>
    internal static string Follow(string usual, StepAnswer was, StepAnswer now, bool shared) =>
        now.Text.Length == 0 ? usual : !shared && StepAnswers.Same(usual, was.Value) ? now.Value : StepAnswers.Same(usual, was.Text) && !StepAnswers.Same(was.Text, was.Value) ? now.Text : usual;

    private void AddAnswer(string text)
    {
        if (CanEdit && AnswersField is { } field)
            field.SetItems([.. field.Items, text]);
    }

    /// <summary>A link for a removed answer stays, and says it never runs: dropping it would let its steps run for every answer.</summary>
    private void ArrangeAnswers(IReadOnlyList<int> places)
    {
        if (CanEdit && AnswersField is { } field)
            field.SetItems([.. places.Select(i => field.Items[i])]);
    }

    /// <summary>"Use a list from an earlier step": each line of the value is an answer when the flow runs.</summary>
    public void AddAnswersFrom(ValueChoice choice)
    {
        if (Answers.CanAdd && CanEdit)
            AnswersField?.UseValue(choice);
    }

    /// <summary>"What it runs" › a new step.</summary>
    public string? AddAnswerStep(AnswerRowViewModel row, string step)
    {
        ArgumentNullException.ThrowIfNull(row);
        return NodeId is { } id && CanEdit && row.CanRun ? _canvas.AddAnswerStep(id, row.Answer, step) : null;
    }

    /// <summary>"What it runs" › a step in the flow.</summary>
    public ConnectRefusal LinkAnswer(AnswerRowViewModel row, string to)
    {
        ArgumentNullException.ThrowIfNull(row);
        return NodeId is { } id && CanEdit && row.CanRun ? _canvas.LinkAnswer(id, row.Answer, to) : ConnectRefusal.Unknown;
    }

    /// <summary>The steps already in the flow that <paramref name="row"/> could run.</summary>
    public IReadOnlyList<FallbackTarget> AnswerTargets(AnswerRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return NodeId is { } id && row.CanRun ? [.. _canvas.AnswerCandidates(id, row.Answer).Select(n => new FallbackTarget(n.Id, n.Title))] : [];
    }
}
