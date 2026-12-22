using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CtrlAltDaze.Core.Catalog;
using CtrlAltDaze.Core.Layout;
using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Editor.ViewModels.Canvas;

namespace CtrlAltDaze.Editor.ViewModels.Inspector;

// "Answers" (D-173): one row per answer of a step that asks, with what it shows, what it gives and what it runs.
public sealed partial class InspectorViewModel
{
    public const string AnswersHelp = "What people read, and what later steps get when it differs, like \"1 hour\" and 1h.";

    public const string GivenAnswersHelp = "Each answer can run its own steps.";

    public ObservableCollection<AnswerRowViewModel> Answers { get; } = [];

    /// <summary>The step ends with an answer, so the section shows.</summary>
    [ObservableProperty]
    public partial bool HasAnswers { get; private set; }

    /// <summary>The answers are written in this step.</summary>
    [ObservableProperty]
    public partial bool CanWriteAnswers { get; private set; }

    [ObservableProperty]
    public partial bool CanAddAnswer { get; private set; }

    [ObservableProperty]
    public partial string AnswersNote { get; private set; } = "";

    /// <summary>What is wrong with the list ("Choose needs 2 to 12 answers."), or "".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAnswersError))]
    public partial string AnswersError { get; private set; } = "";

    public bool HasAnswersError => AnswersError.Length > 0;

    /// <summary>The new row's index: the pane focuses its box.</summary>
    public event Action<int>? AnswerAdded;

    /// <summary>The setting behind the rows; it holds the list, its value groups and its problem.</summary>
    public ParamFieldViewModel? AnswersField => Fields.FirstOrDefault(f => f.IsAnswers);

    private void LoadAnswers(StepNode? step)
    {
        HasAnswers = step is not null && StepAnswers.Gives(step);
        if (!HasAnswers || Flow is not { } flow)
        {
            Answers.Clear();
            CanWriteAnswers = CanAddAnswer = false;
            AnswersError = AnswersNote = "";
            return;
        }
        var written = step!.Step == ProviderCatalog.PromptAskId && step.With.TryGetValue("mode", out var mode) && mode is ScalarParam { Text: Prompts.Choose };
        var field = AnswersField;
        CanWriteAnswers = written;
        CanAddAnswer = written && field?.Items.Count < Prompts.MaxChoices;
        AnswersNote = written ? AnswersHelp : GivenAnswersHelp;
        AnswersError = written ? field?.Error ?? "" : "";
        List<(string Text, string Gives, string Answer)> rows = written
            ? [.. (field?.Items ?? []).Select(i => Row(i, field!))]
            : [.. AnswerWords.Choices(_session.Current, flow, step.Id).Select(a => (a.Text, "", a.Value))];
        while (Answers.Count > rows.Count)
            Answers.RemoveAt(Answers.Count - 1);
        while (Answers.Count < rows.Count)
            Answers.Add(new AnswerRowViewModel(this, Answers.Count));
        for (var i = 0; i < rows.Count; i++) // the rows stay, so a box being typed in keeps its focus
            Answers[i].Load(rows[i].Text, rows[i].Gives, rows[i].Answer, written, Does(flow, step, rows[i].Answer));
    }

    private static (string Text, string Gives, string Answer) Row(string item, ParamFieldViewModel field)
    {
        var answer = StepAnswers.Parse(item);
        var known = StepValues.Parse(item).Count == 0;
        return (field.Shown(answer.Text), answer.Value == answer.Text ? "" : field.Shown(answer.Value), known ? answer.Value : "");
    }

    private string Does(Flow flow, StepNode step, string answer)
    {
        if (answer.Length == 0)
            return "One answer for each line of this value";
        var links = flow.Nodes.SelectMany(n => n.After.Where(e => e.From == step.Id && e.When == EdgeWhen.Success).Select(e => (n.Id, Edge: e))).ToList();
        var own = links.Where(l => l.Edge.Answers.Any(a => StepAnswers.Same(a, answer))).Select(l => _canvas.Find(l.Id)?.Title ?? l.Id).ToList();
        if (own.Count > 0)
            return "Runs " + string.Join(" and ", own);
        if (step.Step == ProviderCatalog.PromptAskId && !CanWriteAnswers && answer == StepAnswers.No)
            return flow.Nodes.Any(n => n.After.Any(e => e.From == step.Id && e.When == EdgeWhen.Failure)) ? "Runs what is set for \"If it fails\"" : "Ends the step as failed";
        var others = links.Where(l => l.Edge.Answers.Count == 0).Select(l => _canvas.Find(l.Id)?.Title ?? l.Id).ToList();
        return others.Count > 0 ? "Runs " + string.Join(" and ", others) + ", like any other answer" : "Runs nothing of its own";
    }

    /// <summary>The row's boxes changed: the list is written, and links for the answer follow its new value, in one undo step.</summary>
    internal void EditAnswer(AnswerRowViewModel row)
    {
        if (_loading || !CanEdit || Node is not StepNode step || AnswersField is not { } field || row.Index >= field.Items.Count)
            return;
        var (text, gives) = (field.Stored(row.Text.Trim()), field.Stored(row.Gives.Trim()));
        var written = StepAnswers.Format(new(text, gives.Length == 0 ? text : gives));
        if (written == field.Items[row.Index])
            return;
        ValueList<ParamValue> items = [.. field.Items.Select((item, i) => new ScalarParam(i == row.Index ? written : item))];
        var (was, now) = (row.Answer, StepAnswers.Parse(written).Value);
        // Two answers may give the same value: links stay with the one that keeps it.
        var shared = field.Items.Where((_, i) => i != row.Index).Any(i => StepAnswers.Same(StepAnswers.Parse(i).Value, was));
        EditFlow(f =>
        {
            var next = f with
            {
                Nodes = [.. f.Nodes.Select(n => n is StepNode s && s.Id == step.Id
                    ? s with { With = new([.. s.With.Where(e => e.Key != field.Name), new(field.Name, new ListParam(items))]) } : n)],
            };
            return was.Length == 0 || now.Length == 0 || shared ? next : StepAnswers.Rename(next, step.Id, was, now);
        });
    }

    [RelayCommand]
    private void AddAnswer()
    {
        if (AnswersField is not { } field || !CanAddAnswer || !CanEdit)
            return;
        var number = field.Items.Count + 1;
        while (field.Items.Any(i => StepAnswers.Same(StepAnswers.Parse(i).Text, $"Answer {number}")))
            number++;
        field.SetItems([.. field.Items, $"Answer {number}"]);
        AnswerAdded?.Invoke(field.Items.Count - 1);
    }

    /// <summary>The value button of the answers: each line of the value is an answer when the flow runs.</summary>
    public void AddAnswersFrom(ValueChoice choice)
    {
        if (CanAddAnswer && CanEdit)
            AnswersField?.UseValue(choice);
    }

    /// <summary>A link for a removed answer stays, and says it never runs: dropping it would let its steps run for every answer.</summary>
    public void RemoveAnswer(AnswerRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (CanEdit && row.CanEdit && AnswersField is { } field)
            field.SetItems(field.Items.Where((_, i) => i != row.Index));
    }

    public void MoveAnswer(AnswerRowViewModel row, int by)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!CanEdit || !row.CanEdit || AnswersField is not { } field || row.Index + by is var to && (to < 0 || to >= field.Items.Count))
            return;
        var items = field.Items.ToList();
        (items[row.Index], items[to]) = (items[to], items[row.Index]);
        field.SetItems(items);
    }

    /// <summary>"When the answer is 1 hour, run…" › a new step.</summary>
    public string? AddAnswerStep(AnswerRowViewModel row, string step)
    {
        ArgumentNullException.ThrowIfNull(row);
        return NodeId is { } id && CanEdit && row.CanRun ? _canvas.AddAnswerStep(id, row.Answer, step) : null;
    }

    /// <summary>"When the answer is 1 hour, run…" › a step in the flow.</summary>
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
