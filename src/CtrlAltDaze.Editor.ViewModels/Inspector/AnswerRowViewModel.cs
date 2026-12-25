using CommunityToolkit.Mvvm.ComponentModel;
using CtrlAltDaze.Core.Model;

namespace CtrlAltDaze.Editor.ViewModels.Inspector;

/// <summary>
/// One row of an <see cref="AnswerTableViewModel"/>: what a person reads, what later steps get, and, for a step that asks (D-173), what
/// runs when it is chosen. A row stays for its place and is filled again, so a box being typed in keeps its focus.
/// </summary>
public sealed partial class AnswerRowViewModel : ObservableObject
{
    private readonly AnswerTableViewModel _table;
    private bool _loading;

    internal AnswerRowViewModel(AnswerTableViewModel table, int index) => (_table, Index) = (table, index);

    public int Index { get; }

    /// <summary>The answer links name; empty while it only gets known when the flow runs.</summary>
    internal string Answer { get; private set; } = "";

    /// <summary>The words shown; a value of an earlier step reads "{List: Text}".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MoveName), nameof(RemoveName), nameof(RunName))]
    public partial string Text { get; set; } = "";

    /// <summary>What later steps get; empty = the same as the words.</summary>
    [ObservableProperty]
    public partial string Gives { get; set; } = "";

    /// <summary>The answer was written here: its words, value and place can change.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGiven))]
    public partial bool CanEdit { get; private set; }

    public bool IsGiven => !CanEdit;

    /// <summary>The table has the column "What it runs".</summary>
    public bool ShowsRuns => _table.ShowsRuns;

    /// <summary>A link can be for it: it is known before the flow runs.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OffersRun), nameof(ExplainsRun))]
    public partial bool CanRun { get; private set; }

    public bool OffersRun => ShowsRuns && CanRun;

    /// <summary>No step can be chosen for it; <see cref="Does"/> says why.</summary>
    public bool ExplainsRun => ShowsRuns && !CanRun;

    /// <summary>"Say no", "Same as the others": what choosing it runs, short.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RunName))]
    public partial string Runs { get; private set; } = "";

    /// <summary>"Runs Timer, like any other answer": the same in a sentence.</summary>
    [ObservableProperty]
    public partial string Does { get; private set; } = "";

    /// <summary>It is being dragged.</summary>
    [ObservableProperty]
    public partial bool IsMoving { get; set; }

    public string TextName => $"Answer {Index + 1}, what you see";

    public string GivesName => $"Answer {Index + 1}, what later steps get";

    public string MoveName => $"Move {Text}";

    public string RemoveName => $"Remove {Text}";

    public string RunName => $"What {Text} runs: {Runs}";

    internal void Load(AnswerRow row, bool canEdit)
    {
        _loading = true;
        Text = row.Text;
        Gives = row.Gives;
        Answer = row.Answer;
        CanEdit = canEdit;
        CanRun = row.Answer.Length > 0;
        Runs = row.Runs;
        Does = row.Does;
        _loading = false;
    }

    partial void OnTextChanged(string value) => Commit();

    partial void OnGivesChanged(string value) => Commit();

    private void Commit()
    {
        if (!_loading && CanEdit)
            _table.Edit(this);
    }
}

/// <summary>What a row shows.</summary>
/// <param name="Gives">Empty = the same as <paramref name="Text"/>.</param>
/// <param name="Answer">What links name; empty = not known before the flow runs, or nothing links to it.</param>
internal readonly record struct AnswerRow(string Text, string Gives, string Answer = "", string Runs = "", string Does = "")
{
    /// <summary>A written answer, "1 hour = 1h", in its two boxes.</summary>
    internal static AnswerRow Of(StepAnswer answer) => new(answer.Text, answer.Value == answer.Text ? "" : answer.Value);

    /// <summary>The two boxes as the file has them.</summary>
    internal static string Written(string text, string gives) => StepAnswers.Format(new(text, gives.Length == 0 ? text : gives));
}
