using CommunityToolkit.Mvvm.ComponentModel;
using CtrlAltDaze.Core.Model;

namespace CtrlAltDaze.Editor.ViewModels.Canvas;

// A window of the panel (D-194): its edits show at once like any other, and become one undo step, or none.
public sealed partial class FlowCanvasViewModel
{
    /// <param name="Start">The flow when the window opened.</param>
    /// <param name="Saved">Its saved version then: another one now means the file changed meanwhile.</param>
    private sealed record EditSession(Flow Start, Flow? Saved, bool HadDraft);

    private EditSession? _window;
    private Flow? _windowFlow; // what the window's last edit left: anything else shown since came from outside
    private CanvasNote? _windowNote; // said once the window is gone: it would show behind it

    public bool IsWindowOpen => _window is not null;

    /// <summary>The flow isn't the one the open window started from (the file changed): nothing more is edited, and closing writes no old flow.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit), nameof(CanUntangle))]
    public partial bool IsWindowStale { get; private set; }

    /// <summary>The open window changed something in the flow.</summary>
    public bool WindowHasChanges => _window is { } window && !Equals(Flow, window.Start);

    /// <summary>From here until <see cref="EndWindow"/>, edits push no undo step and move no selection. False when a window is open or nothing can be edited.</summary>
    public bool BeginWindow()
    {
        if (_window is not null || !CanEdit || Flow is not { } flow)
            return false;
        _window = new EditSession(flow, SavedFlow, HasChanges);
        _windowFlow = null;
        UpdateHistory();
        OnPropertyChanged(nameof(IsWindowOpen));
        return true;
    }

    /// <summary>
    /// The window closed. Kept, its edits are one undo step; else the flow, undo, redo and "unsaved" are as they were. A flow
    /// that changed underneath is never overwritten with the older one; one that is locked now keeps its edits, with Undo for later.
    /// </summary>
    public void EndWindow(bool keep)
    {
        if (_window is not { } window)
            return;
        CheckWindow();
        var stale = IsWindowStale;
        var changed = WindowHasChanges;
        _window = null;
        if (stale)
        {
            // What the window made of the older version goes: the new version shows, or the unsaved edits from before the window.
            if (!window.HadDraft && HasChanges)
                _session.DiscardDraft(FlowId);
            else if (window.HadDraft && changed && Equals(Flow, _windowFlow))
                Replace(_ => window.Start);
        }
        else if (changed && (keep || !CanEdit))
        {
            Push(_undo, new UndoEntry(window.Start, null));
            _redo.Clear();
        }
        else if (changed)
        {
            Replace(_ => window.Start);
            _windowNote = null;
        }
        IsWindowStale = false;
        UpdateHistory();
        OnPropertyChanged(nameof(IsWindowOpen));
        if (_windowNote is { } note && !stale)
            Noted?.Invoke(this, note);
        _windowNote = null;
    }

    /// <summary>Whether the flow under the open window was changed by something else.</summary>
    private void CheckWindow()
    {
        if (_window is { } window && !_editing && (!Equals(SavedFlow, window.Saved) || !Equals(Flow, _known)))
            IsWindowStale = true;
    }

    /// <summary>A step added to the flow becomes the selection, unless a window is open: that belongs to its own step.</summary>
    private void SelectAdded(string? id)
    {
        if (_window is null)
            SelectOnly(id is null ? [] : [id]);
    }
}
