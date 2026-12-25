using System.Collections.ObjectModel;
using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Core.Validation;

namespace CtrlAltDaze.Editor.ViewModels.Inspector;

// "Starts when" (D-194): a row per shortcut, schedule and event; the window of each, and "Add a way to start".
public sealed partial class InspectorViewModel
{
    public const string AddStartText = "Add a way to start";

    /// <summary>The flow's shortcuts, then its schedules and events. A row stays for its place, so the focus can come back to it.</summary>
    public ObservableCollection<PanelRowViewModel> StartRows { get; } = [];

    /// <summary>What the open window shows; null = none, or it is another window.</summary>
    public StartViewModel? Start { get; private set; }

    /// <summary>Opens the settings of one of <see cref="StartRows"/>, or with null the gallery; null when nothing can be edited now.</summary>
    public PanelWindowViewModel? OpenStart(PanelRowViewModel? row = null)
    {
        var at = row is null ? -1 : StartRows.IndexOf(row);
        if (Window is not null || Mode != InspectorMode.Flow || Flow is not { } flow || row is not null && at < 0 || !_canvas.BeginWindow())
            return null;
        _libraryNote = "";
        foreach (var list in _eventConditions)
            list.Forget();
        var keys = flow.Hotkeys.Count;
        Start = new(this, row is null ? StartPart.Gallery : at < keys ? StartPart.Shortcut : StartPart.Trigger, at < keys ? Math.Max(at, 0) : at - keys);
        Window = new(_canvas, "", AddStartText, flow.Name, () => Start is not { Part: StartPart.Trigger, Row.Conditions.HasUnread: true }, () => false, _ =>
        {
            Window = null;
            Start = null;
            DropPendingShortcut();
            foreach (var list in _eventConditions)
                list.Forget();
        });
        Start.Refresh();
        return Window;
    }

    private void LoadStartRows(Flow flow)
    {
        var keys = Shortcuts.Where(s => s.Hotkey.Length > 0).ToList();
        while (StartRows.Count > keys.Count + Triggers.Count)
            StartRows.RemoveAt(StartRows.Count - 1);
        while (StartRows.Count < keys.Count + Triggers.Count)
            StartRows.Add(new("", ""));
        for (var i = 0; i < keys.Count; i++)
            StartRows[i].Show("Shortcut", isDefault: false, keys[i].Problem ?? "", keys[i].Hotkey, glyph: StartGallery.ShortcutGlyph);
        foreach (var trigger in Triggers)
        {
            var only = trigger.Trigger.OnlyIf.Count > 0 ? $"Only if {ConditionsText(trigger.Trigger.OnlyIf)}" : null;
            var at = $"flows.{flow.Id}.triggers[{trigger.Index}].onlyIf";
            StartRows[keys.Count + trigger.Index].Show(trigger.Next is null && only is null ? "Event" : Captions.Join(trigger.Next, only), isDefault: false,
                string.Join(" ", _session.Problems.Where(p => p.Path.StartsWith(at, StringComparison.Ordinal)).Select(p => p.Message).Distinct()),
                trigger.Title, trigger.Warning, trigger.Glyph);
        }
    }

    /// <summary>
    /// What is wrong with one schedule or event. Checked anew: after a reload the file's own problems count the ones it couldn't
    /// read too (<see cref="LoadTriggers"/>), the flow's don't.
    /// </summary>
    internal string ProblemOfTrigger(int index) => !HasTriggerNotes ? "" : string.Join(" ", ConfigValidator.Validate(_session.Current)
        .Where(p => p.Path == $"flows.{FlowId}.triggers[{index}]" || p.Path == $"flows.{FlowId}.triggers[{index}].path").Select(p => p.Message));

    internal bool HasUnsavedChanges => _canvas.HasChanges;

    internal string WithLibraryNote(string note) => _libraryNote.Length == 0 ? note : note.Length == 0 ? _libraryNote : $"{note}. {_libraryNote}";

    /// <summary>An empty recorder after the flow's shortcuts; nothing is written until keys are recorded in it.</summary>
    internal int AddPendingShortcut()
    {
        AddShortcut();
        return Shortcuts.Count - 1;
    }

    internal void DropPendingShortcut()
    {
        if (Shortcuts.LastOrDefault() is { Hotkey.Length: 0 } pending)
            Shortcuts.Remove(pending);
    }
}
