using CommunityToolkit.Mvvm.ComponentModel;
using CtrlAltDaze.Core.Model;

namespace CtrlAltDaze.Editor.ViewModels.Inspector;

/// <summary>
/// One answer of the selected step (D-173): what a person reads, what later steps get, and what runs when it is chosen. An Ask's
/// own answers are edited here; Yes and No, devices and flows only get a way of their own.
/// </summary>
public sealed partial class AnswerRowViewModel : ObservableObject
{
    private readonly InspectorViewModel _owner;
    private bool _loading;

    internal AnswerRowViewModel(InspectorViewModel owner, int index) => (_owner, Index) = (owner, index);

    public int Index { get; }

    /// <summary>The answer links name; empty while it only gets known when the flow runs.</summary>
    internal string Answer { get; private set; } = "";

    /// <summary>The words shown; a value of an earlier step reads "{List: Text}".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TextName), nameof(GivesName), nameof(RemoveName), nameof(RunName))]
    public partial string Text { get; set; } = "";

    /// <summary>What later steps get; empty = the same as the words.</summary>
    [ObservableProperty]
    public partial string Gives { get; set; } = "";

    /// <summary>The answer was written in this step: its words, value and place can change.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGiven))]
    public partial bool CanEdit { get; private set; }

    public bool IsGiven => !CanEdit;

    /// <summary>A link can be for it: it is known before the flow runs.</summary>
    [ObservableProperty]
    public partial bool CanRun { get; private set; }

    /// <summary>"Runs Wait, then what follows", "Runs what any other answer runs"; what choosing it does.</summary>
    [ObservableProperty]
    public partial string Does { get; private set; } = "";

    public string TextName => $"Answer {Index + 1}";

    public string GivesName => $"What answer {Index + 1} gives";

    public string RemoveName => $"Remove {Text}";

    public string RunName => $"When the answer is {Text}, run…";

    internal void Load(string text, string gives, string answer, bool canEdit, string does)
    {
        _loading = true;
        Text = text;
        Gives = gives;
        Answer = answer;
        CanEdit = canEdit;
        CanRun = answer.Length > 0;
        Does = does;
        _loading = false;
    }

    partial void OnTextChanged(string value) => Commit();

    partial void OnGivesChanged(string value) => Commit();

    private void Commit()
    {
        if (!_loading && CanEdit)
            _owner.EditAnswer(this);
    }
}
