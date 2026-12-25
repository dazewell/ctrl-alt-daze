using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CtrlAltDaze.Core.Input;
using CtrlAltDaze.Core.Model;

namespace CtrlAltDaze.Editor.ViewModels.Inspector;

public enum StartPart
{
    /// <summary>The tiles and the search.</summary>
    Gallery,

    /// <summary>A shortcut's keys.</summary>
    Shortcut,

    /// <summary>A schedule's or an event's settings.</summary>
    Trigger,
}

/// <summary>
/// "A way to start" (D-194): for a new one the gallery, then its settings; for one the flow has, the settings straight away.
/// Its edits are the flow's own, live, so what is picked is in the flow until Back or Cancel takes it out.
/// </summary>
public sealed partial class StartViewModel : ObservableObject
{
    private readonly InspectorViewModel _owner;
    private int _index; // of the shortcut or trigger among the flow's

    internal StartViewModel(InspectorViewModel owner, StartPart part, int index)
    {
        _owner = owner;
        IsNew = part == StartPart.Gallery;
        Part = part;
        _index = index;
    }

    /// <summary>It is being added: Back goes to the gallery.</summary>
    public bool IsNew { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPicking), nameof(IsShortcut), nameof(CanGoBack), nameof(CanTest))]
    public partial StartPart Part { get; private set; }

    public bool IsPicking => Part == StartPart.Gallery;

    public bool IsShortcut => Part == StartPart.Shortcut;

    public bool CanGoBack => IsNew && !IsPicking;

    public bool CanRemove => !IsNew;

    public bool CanTest => Part == StartPart.Trigger;

    // ---- The gallery ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Groups), nameof(FoundNothing))]
    public partial string Query { get; set; } = "";

    public IReadOnlyList<StartGroup> Groups => StartGallery.Search(Query);

    public bool FoundNothing => Groups.Count == 0;

    /// <summary>Enter in the search: the first match, once something is typed.</summary>
    public void PickFirst()
    {
        if (Query.Trim().Length > 0 && Groups is [{ Choices: [var first, ..] }, ..])
            Pick(first);
    }

    public void Pick(StartChoice choice)
    {
        ArgumentNullException.ThrowIfNull(choice);
        if (!IsPicking || !_owner.CanEdit)
            return;
        if (choice.Make is null)
        {
            _index = _owner.AddPendingShortcut();
            Show(StartPart.Shortcut);
            return;
        }
        _index = _owner.Triggers.Count;
        _owner.AddTrigger(choice.Make(_owner.Clock.GetLocalNow()));
        Show(StartPart.Trigger);
    }

    /// <summary>To the gallery again: what was picked, and set so far, is out of the flow.</summary>
    [RelayCommand]
    private void Back()
    {
        if (!CanGoBack || !_owner.CanEdit)
            return;
        var was = Part;
        Show(StartPart.Gallery);
        if (was == StartPart.Trigger)
            _owner.RemoveTrigger(_index);
        else if (Shortcut is { Hotkey.Length: > 0 })
            _owner.SetShortcut(_index, "");
        else
            _owner.DropPendingShortcut();
        (Row, Shortcut) = (null, null);
    }

    private void Show(StartPart part)
    {
        if (part != StartPart.Gallery)
            Take(part);
        Part = part;
        Say();
    }

    // ---- Settings ----

    /// <summary>The schedule or event; the same object for as long as the window shows it.</summary>
    [ObservableProperty]
    public partial TriggerRowViewModel? Row { get; private set; }

    [ObservableProperty]
    public partial ShortcutViewModel? Shortcut { get; private set; }

    /// <summary>Why it doesn't work as it is (no folder yet, the same one twice), or "".</summary>
    [ObservableProperty]
    public partial string Problem { get; private set; } = "";

    /// <summary>What "Test" doesn't know of.</summary>
    [ObservableProperty]
    public partial string TestNote { get; private set; } = "";

    /// <summary>The flow was read again.</summary>
    internal void Refresh()
    {
        Take(Part);
        Say();
    }

    private void Take(StartPart part)
    {
        // Out of range: the flow changed outside, and the window only closes now.
        if (part == StartPart.Trigger && _index < _owner.Triggers.Count)
            Row = _owner.Triggers[_index];
        else if (part == StartPart.Shortcut && _index < _owner.Shortcuts.Count)
            Shortcut = _owner.Shortcuts[_index];
    }

    private void Say()
    {
        if (_owner.Window is not { } window)
            return;
        Problem = Part == StartPart.Trigger ? _owner.ProblemOfTrigger(_index) : "";
        TestNote = CanTest && _owner.HasUnsavedChanges ? "Test runs the saved flow, without your unsaved changes." : "";
        switch (Part)
        {
            case StartPart.Trigger when Row is { } row:
                window.Show(row.Glyph, row.Title);
                window.HasDone = window.IsReady = true;
                window.Say($"Starts {Lower(row.Sentence)}.", _owner.WithLibraryNote(row.Next ?? ""));
                break;
            case StartPart.Shortcut when Shortcut is { } shortcut:
                var keys = shortcut.Hotkey;
                window.Show(StartGallery.ShortcutGlyph, "A shortcut");
                window.HasDone = true;
                window.IsReady = keys.Length > 0 || !IsNew; // one the flow had and that was cleared goes with Done
                window.Say(keys.Length > 0 ? $"Starts when you press {keys}, in any app." : "No keys yet.",
                    keys.Length > 0 ? "" : IsNew ? "Click the box and press the keys." : "Done removes this shortcut. To keep it, click the box and press the keys.");
                break;
            case StartPart.Gallery:
                window.Show("\uE710", InspectorViewModel.AddStartText);
                window.HasDone = window.IsReady = false;
                window.Say("", "");
                break;
        }
    }

    /// <summary>"Weekdays at 22:30" inside a sentence; the names of days stay as they are.</summary>
    private static string Lower(string text) =>
        text.Split(' ', 2)[0] is "When" or "Every" or "Weekdays" or "Weekends" or "Once," ? char.ToLowerInvariant(text[0]) + text[1..] : text;

    /// <summary>Takes it out of the flow and closes: one Undo, like Done.</summary>
    [RelayCommand]
    private void Remove()
    {
        if (!CanRemove || !_owner.CanEdit || _owner.Window is not { } window)
            return;
        if (Part == StartPart.Trigger)
            _owner.RemoveTrigger(_index);
        else if (Shortcut is { Hotkey.Length: > 0 })
            _owner.SetShortcut(_index, "");
        window.IsReady = true;
        window.Finish();
    }

    [RelayCommand]
    private Task TestAsync() => CanTest ? _owner.TestTriggerAsync(_index) : Task.CompletedTask;

    // ---- The shortcut's box ----

    /// <summary>The box recorded a shortcut, or was cleared (""): it waits for other keys then.</summary>
    public void SetShortcut(string hotkey)
    {
        ArgumentNullException.ThrowIfNull(hotkey);
        if (!IsShortcut || !_owner.CanEdit)
            return;
        if (hotkey.Length > 0)
        {
            _owner.SetShortcut(_index, hotkey);
        }
        else if (Shortcut is { Hotkey.Length: > 0 })
        {
            _owner.SetShortcut(_index, "");
            _index = _owner.AddPendingShortcut();
        }
        Refresh();
    }

    public void RejectShortcut(HotkeyRejection reason) => _owner.RejectShortcut(_index, reason);

    public void RejectShortcutText(string text) => _owner.RejectShortcutText(_index, text);

    public void SetRecording(bool recording) => _owner.SetRecordingShortcut(recording);
}
