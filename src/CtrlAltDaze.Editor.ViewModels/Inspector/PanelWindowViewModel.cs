using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CtrlAltDaze.Editor.ViewModels.Canvas;

namespace CtrlAltDaze.Editor.ViewModels.Inspector;

/// <summary>
/// The shell every window of the panel shares (D-194): its title, whose settings they are, the sentence that says what they do,
/// and Done, Cancel or neither. The edits themselves go through the panel's own view models, live; here they become one undo step or none.
/// </summary>
public sealed partial class PanelWindowViewModel : ObservableObject
{
    public const string StaleText = "This flow changed outside this window. Close it and open it again: what you changed here isn't kept.";
    public const string LockedText = "This flow is running. You can change it again when the run ends.";
    public const string ReadOnlyText = "The flow can't be changed right now. What you changed here so far is kept.";

    private readonly FlowCanvasViewModel _canvas;
    private readonly Func<bool> _isValid;
    private readonly Func<bool> _changesMore;
    private readonly Action<bool> _closed;

    /// <param name="isValid">Nothing typed is refused.</param>
    /// <param name="changesMore">Done would do something outside the flow.</param>
    /// <param name="closed">The window ended; true = by Done, with its edits kept.</param>
    internal PanelWindowViewModel(FlowCanvasViewModel canvas, string glyph, string title, string subject, Func<bool> isValid, Func<bool> changesMore, Action<bool> closed)
    {
        (_canvas, Subject, _isValid, _changesMore, _closed) = (canvas, subject, isValid, changesMore, closed);
        Show(glyph, title);
        _canvas.PropertyChanged += OnCanvasChanged;
    }

    [ObservableProperty]
    public partial string Glyph { get; private set; } = "";

    [ObservableProperty]
    public partial string Title { get; private set; } = "";

    /// <summary>The step or flow it belongs to.</summary>
    public string Subject { get; }

    /// <summary>"Waits 10 seconds between tries and keeps trying for up to 2 minutes. If it still fails, the flow stops."</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSentence))]
    public partial string Sentence { get; private set; } = "";

    public bool HasSentence => Sentence.Length > 0;

    /// <summary>"About 6 tries, if each one takes its full 10 seconds."</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSentenceNote))]
    public partial string SentenceNote { get; private set; } = "";

    public bool HasSentenceNote => SentenceNote.Length > 0;

    /// <summary>Until Done, Cancel or the app closing.</summary>
    public bool IsOpen { get; private set; } = true;

    /// <summary>Why nothing can be changed now; "" when it can.</summary>
    public string BlockedText => _canvas.CanEdit ? "" : _canvas.IsWindowStale ? StaleText : _canvas.IsRunLocked ? LockedText : ReadOnlyText;

    public bool IsBlocked => !_canvas.CanEdit;

    public bool CanEdit => _canvas.CanEdit;

    /// <summary>There is something for Done to keep; nothing is wrong when not, so Esc doesn't ask because of it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanFinish))]
    public partial bool IsReady { get; internal set; } = true;

    /// <summary>Done shows; a first page that only leads to the next has none.</summary>
    [ObservableProperty]
    public partial bool HasDone { get; internal set; } = true;

    public bool CanFinish => CanEdit && IsReady && _isValid();

    public bool HasChanges => _canvas.WindowHasChanges || _changesMore() || !_isValid();

    /// <summary>The footer asks "Discard changes?" in place of its buttons.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsButtons), nameof(ShowsClose))]
    public partial bool IsAsking { get; private set; }

    public bool ShowsButtons => !IsAsking && !IsBlocked;

    /// <summary>Only Close is left when nothing can be changed.</summary>
    public bool ShowsClose => !IsAsking && IsBlocked;

    /// <summary>What the window is about now: a page of it may lead to another.</summary>
    internal void Show(string glyph, string title) => (Glyph, Title) = (glyph, title);

    internal void Say(string sentence, string note)
    {
        Sentence = sentence;
        SentenceNote = note;
        OnPropertyChanged(nameof(CanFinish));
    }

    /// <summary>One undo step for everything.</summary>
    public bool Done()
    {
        if (!CanFinish)
            return false;
        End(keep: true, done: true);
        return true;
    }

    /// <summary>A button of the page did what Done does.</summary>
    public event Action? Finished;

    internal void Finish()
    {
        if (Done())
            Finished?.Invoke();
    }

    /// <summary>The Cancel button: it doesn't ask.</summary>
    public void Cancel() => End(keep: false);

    /// <summary>The app is closing: the edits stay in the flow, and the usual question about saving follows. What Done does outside the flow is saved at once, so it waits for Done.</summary>
    public void Keep()
    {
        if (IsOpen)
            Keeping?.Invoke();
        End(keep: true);
    }

    /// <summary>The edits are about to stay without Done: the page takes back what it had only half made.</summary>
    internal Action? Keeping { get; init; }

    /// <summary>Esc: closes when nothing changed, else asks. A second Esc is "Keep editing". True when it closed.</summary>
    public bool Escape()
    {
        if (IsAsking)
            IsAsking = false;
        else if (!IsBlocked && HasChanges)
            IsAsking = true;
        else
            Cancel();
        return !IsOpen;
    }

    public void KeepEditing() => IsAsking = false;

    private void End(bool keep, bool done = false)
    {
        if (!IsOpen)
            return;
        IsOpen = false;
        _canvas.PropertyChanged -= OnCanvasChanged;
        var stale = _canvas.IsWindowStale;
        _canvas.EndWindow(keep);
        _closed(done && !stale);
    }

    private void OnCanvasChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(FlowCanvasViewModel.CanEdit))
            return;
        if (IsBlocked)
            IsAsking = false;
        foreach (var name in (string[])[nameof(BlockedText), nameof(IsBlocked), nameof(CanEdit), nameof(CanFinish), nameof(ShowsButtons), nameof(ShowsClose)])
            OnPropertyChanged(name);
    }
}
