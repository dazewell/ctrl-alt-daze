using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CtrlAltDaze.Core.Model;

namespace CtrlAltDaze.Editor.ViewModels.Inspector;

/// <summary>
/// The one table of answers (D-197): a step that asks, and a flow's text input. It knows rows, not where they are kept: its owner
/// writes, then loads it again. Rows that weren't touched are written back as they were read.
/// </summary>
public sealed partial class AnswerTableViewModel : ObservableObject
{
    private readonly Action<AnswerRowViewModel> _edit;
    private readonly Action<IReadOnlyList<int>> _arrange;
    private readonly Action<string> _add;

    /// <param name="showsRuns">With the column "What it runs".</param>
    /// <param name="edit">Writes a row's two boxes.</param>
    /// <param name="arrange">Keeps the answers at these places, in this order.</param>
    /// <param name="add">Writes one more at the end.</param>
    internal AnswerTableViewModel(bool showsRuns, Action<AnswerRowViewModel> edit, Action<IReadOnlyList<int>> arrange, Action<string> add) =>
        (ShowsRuns, _edit, _arrange, _add) = (showsRuns, edit, arrange, add);

    public ObservableCollection<AnswerRowViewModel> Rows { get; } = [];

    public bool ShowsRuns { get; }

    /// <summary>The answers are written here, not given by the kind of question.</summary>
    [ObservableProperty]
    public partial bool CanWrite { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddCommand))]
    public partial bool CanAdd { get; private set; }

    /// <summary>What is wrong with the list ("Choose needs 2 to 12 answers."), or "".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    public partial string Problem { get; private set; } = "";

    public bool HasProblem => Problem.Length > 0;

    /// <summary>The new row's place: its box gets the focus.</summary>
    public event Action<int>? Added;

    internal void Load(IReadOnlyList<AnswerRow> rows, bool canWrite, string problem = "")
    {
        CanWrite = canWrite;
        CanAdd = canWrite && rows.Count < Prompts.MaxChoices;
        Problem = problem;
        while (Rows.Count > rows.Count)
            Rows.RemoveAt(Rows.Count - 1);
        while (Rows.Count < rows.Count)
            Rows.Add(new AnswerRowViewModel(this, Rows.Count));
        for (var i = 0; i < rows.Count; i++)
            Rows[i].Load(rows[i], canWrite);
    }

    internal void Edit(AnswerRowViewModel row) => _edit(row);

    [RelayCommand(CanExecute = nameof(CanAdd))]
    private void Add()
    {
        var (number, count) = (Rows.Count + 1, Rows.Count);
        while (Rows.Any(r => StepAnswers.Same(r.Text, $"Answer {number}")))
            number++;
        _add($"Answer {number}");
        if (Rows.Count > count)
            Added?.Invoke(Rows.Count - 1);
    }

    public void Remove(AnswerRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.CanEdit)
            _arrange([.. Rows.Select(r => r.Index).Where(i => i != row.Index)]);
    }

    /// <summary>Moves a row up (less than 0) or down; returns where it is then.</summary>
    public int Move(AnswerRowViewModel row, int by)
    {
        ArgumentNullException.ThrowIfNull(row);
        var to = Math.Clamp(row.Index + by, 0, Rows.Count - 1);
        if (!row.CanEdit || to == row.Index)
            return row.Index;
        var order = Rows.Select(r => r.Index).ToList();
        order.RemoveAt(row.Index);
        order.Insert(to, row.Index);
        _arrange(order);
        return to;
    }
}
