using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CtrlAltDaze.Core.Catalog;
using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Core.Validation;
using CtrlAltDaze.Core.Yaml;
using CtrlAltDaze.Editor.ViewModels.Canvas;

namespace CtrlAltDaze.Editor.ViewModels.Inspector;

/// <summary>Where a list of conditions is written: one step, one event or the flow (D-175).</summary>
/// <param name="Path">Its problems' path, up to and with <c>onlyIf</c>.</param>
/// <param name="Values">The flow and step whose earlier values, inputs and run values a condition's settings may use.</param>
/// <param name="Edit">Changes the list in the draft.</param>
internal sealed record ConditionsPlace(string Path, (Flow Flow, string Step) Values, Action<Func<ValueList<StepNode>, ValueList<StepNode>>> Edit);

/// <summary>
/// "Only if" (D-175): the one list of conditions, the same on a step, an event and a flow, and for what a Wait waits for. A row is a check:
/// what to check (the picker of a Check step) and that check's own settings, which open one row at a time in the list's window (D-195).
/// </summary>
public sealed partial class ConditionsViewModel : ObservableObject
{
    private static readonly PaletteItem[] Items = [.. StepFamilies.Check.Variants.Select(v => (v.Label, Type: ProviderCatalog.Find(v.Step)!))
        .Select(v => new PaletteItem(v.Type.Id, v.Label, FlowItemViewModel.DecodeGlyph(v.Type.Glyph), CanvasNodeViewModel.Group(v.Type.Area), $"{v.Type.Title} {v.Type.Keywords}"))];

    private readonly InspectorViewModel _owner;
    private int _open = -1; // the row whose settings show
    private CancellationTokenSource? _asking;

    internal ConditionsViewModel(InspectorViewModel owner) => _owner = owner;

    /// <summary>What a condition can check, in the picker's order.</summary>
    public static IReadOnlyList<string> Choices { get; } = [.. StepFamilies.Check.Variants.Select(v => v.Label)];

    /// <summary>"Add a condition": the step search (D-184) through the checks only.</summary>
    public static IReadOnlyList<PaletteItem> Search(string? query) => StepPaletteViewModel.Search(query, Items);

    public ObservableCollection<ConditionRowViewModel> Rows { get; } = [];

    [ObservableProperty]
    public partial bool HasRows { get; private set; }

    [ObservableProperty]
    public partial bool CanAdd { get; private set; }

    /// <summary>What is wrong with the list itself (too many conditions), or "".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    public partial string Problem { get; private set; } = "";

    public bool HasProblem => Problem.Length > 0;

    /// <summary>"Check now" is asking.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CheckText), nameof(CanCheckNow))]
    [NotifyCanExecuteChangedFor(nameof(CheckNowCommand))]
    public partial bool IsChecking { get; private set; }

    public string CheckText => IsChecking ? "Checking…" : "Check now";

    /// <summary>What "Check now" found in all, or why it can't ask; else "".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCheckNote))]
    public partial string CheckNote { get; private set; } = "";

    public bool HasCheckNote => CheckNote.Length > 0;

    /// <summary>The conditions that may keep it from ever starting, in one text for the panel's row.</summary>
    internal string Warning => string.Join(" ", Rows.Where(r => r.HasWarning).Select(r => r.Warning).Distinct());

    /// <summary>A time or number typed in a condition can't be read, so its window can't be done. What is only missing may stay so: Save says it.</summary>
    internal bool HasUnread => Rows.Any(r => r.ShownFields.Any(f => f.IsUnread));

    internal ConditionsPlace? Place { get; private set; }

    /// <summary>Shows <paramref name="checks"/>; a row whose check is still of the same kind stays, so a box being typed in keeps its focus.</summary>
    internal void Load(ValueList<StepNode> checks, ConditionsPlace? place)
    {
        var moved = place?.Path != Place?.Path;
        Place = place;
        if (moved)
            Forget();
        if (_open >= checks.Count)
            _open = -1;
        for (var i = 0; i < checks.Count; i++)
        {
            if (!moved && i < Rows.Count && Rows[i].Check.Step == checks[i].Step)
                continue;
            var row = new ConditionRowViewModel(this, _owner, i, checks[i]);
            if (i < Rows.Count)
                Rows[i] = row;
            else
                Rows.Add(row);
        }
        while (Rows.Count > checks.Count)
            Rows.RemoveAt(Rows.Count - 1);
        for (var i = 0; i < checks.Count; i++)
        {
            Rows[i].Load(checks[i]);
            if (place is not null)
                _owner.LoadCheck(Rows[i], place);
            Rows[i].Show(_open == i);
        }
        HasRows = Rows.Count > 0;
        CanAdd = place is not null && _owner.CanEdit && checks.Count < FlowChecks.Max;
        Problem = place is null ? "" : _owner.ProblemAt(place.Path);
        if (!_owner.EngineRunning)
            CheckNote = HasRows ? EngineOffText : "";
        else if (CheckNote == EngineOffText || Rows.Any(r => !r.HasNow))
            CheckNote = ""; // it was about all of them as they were
        CheckNowCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanCheckNow));
    }

    /// <summary>"Add a condition" › what to check. Its settings start as a new step's do, and show.</summary>
    public void Add(int way)
    {
        if (!CanAdd || way < 0 || way >= StepFamilies.Check.Variants.Count)
            return;
        _open = Rows.Count;
        Write(list => [.. list, new StepNode(ConfigMapper.OnlyIfId(list.Count), StepFamilies.Check.Variants[way].Step)]);
    }

    /// <inheritdoc cref="Add(int)"/>
    public void Add(PaletteItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        Add(StepFamilies.Check.Variants.ToList().FindIndex(v => v.Step == item.Step));
    }

    public void Remove(int index)
    {
        if (Place is null || !_owner.CanEdit)
            return;
        // What a row shows goes by place: after this one, each moves up.
        var answers = Rows.Where(r => r.Index != index).Select(r => r.Now).ToList();
        _open = _open == index ? -1 : _open > index ? _open - 1 : _open;
        Write(list => [.. list.Where((_, i) => i != index)]);
        foreach (var row in Rows.Where(r => r.Index < answers.Count))
            row.Now = answers[row.Index];
        CheckNote = _owner.EngineRunning || !HasRows ? "" : CheckNote; // it was about all of them
    }

    // ---- One row open at a time ----

    internal void Opened(ConditionRowViewModel row, bool open)
    {
        if (open)
            _open = row.Index;
        else if (_open == row.Index)
            _open = -1;
        foreach (var other in Rows.Where(r => r != row))
            other.Show(_open == other.Index);
    }

    /// <summary>Another list, or its window opens or closes: nothing asked is asked further, and no old answer stands.</summary>
    internal void Forget()
    {
        _asking?.Cancel();
        _open = -1;
        foreach (var row in Rows)
        {
            row.Show(false);
            row.Now = "";
        }
        if (_owner.EngineRunning)
            CheckNote = "";
    }

    // ---- Check now ----

    private const string EngineOffText = "The engine isn't running, so nothing can be checked now.";

    public bool CanCheckNow => HasRows && _owner.EngineRunning && !IsChecking && Place is not null;

    /// <summary>Asks each condition once, one after the other. Only on a click: a check may reach a phone or a server (D-009).</summary>
    [RelayCommand(CanExecute = nameof(CanCheckNow))]
    private async Task CheckNowAsync()
    {
        if (Place is not { } place)
            return;
        using var cancel = new CancellationTokenSource();
        _asking = cancel;
        IsChecking = true;
        CheckNote = "";
        foreach (var row in Rows)
            row.Now = "";
        List<bool?> answers = [];
        foreach (var row in Rows.ToList())
        {
            var asked = row.Check;
            var (answer, words) = row.HasMistake ? (null, "Now: can't tell. Something is missing in it.") : await _owner.AskAsync(asked, place, cancel.Token);
            if (cancel.IsCancellationRequested)
                break;
            answers.Add(answer);
            // By now the row may show another condition, or be gone.
            if (Rows.FirstOrDefault(r => ReferenceEquals(r.Check, asked)) is { } still)
                still.Now = words;
        }
        IsChecking = false;
        if (ReferenceEquals(_asking, cancel))
            _asking = null;
        // Changed while it asked: there is no answer for all of them.
        if (!cancel.IsCancellationRequested && Rows.Count == answers.Count && Rows.All(r => r.HasNow))
            CheckNote = answers.Contains(false) ? "Not all of them are true now." : answers.Contains(null) ? "Not all of them can be told now." : "All of them are true now.";
    }

    // ---- Clashes ----

    /// <summary>Puts each clash under its condition; what to say about it is the caller's.</summary>
    internal void Warn(IEnumerable<(int Check, string Text, FlowClash Clash)> clashes)
    {
        var byRow = clashes.ToLookup(c => c.Check);
        foreach (var row in Rows)
        {
            var own = byRow[row.Index].ToList();
            row.Warn(string.Join(" ", own.Select(c => c.Text)), own.Select(c => c.Clash).FirstOrDefault(c => c.Fixed is not null));
        }
    }

    /// <summary>A row that is gone (a box losing its focus late) changes nothing.</summary>
    internal void Change(ConditionRowViewModel row, Func<StepNode, StepNode> change)
    {
        if (Rows.Contains(row))
            Write(list => [.. list.Select((c, i) => i == row.Index ? change(c) : c)]);
    }

    private void Write(Func<ValueList<StepNode>, ValueList<StepNode>> change) => Place?.Edit(list => Renumber(change(list)));

    /// <summary>Ids the file gives by place follow it, so they stay out of the file and never clash.</summary>
    private static ValueList<StepNode> Renumber(ValueList<StepNode> list) =>
        [.. list.Select((c, i) => ByPlace().IsMatch(c.Id) ? c with { Id = ConfigMapper.OnlyIfId(i) } : c)];

    [GeneratedRegex(@"^if\d+$")]
    private static partial Regex ByPlace();
}

/// <summary>One condition: what to check, the settings of that check, and what is wrong with it.</summary>
public sealed partial class ConditionRowViewModel : ObservableObject
{
    private readonly ConditionsViewModel _list;
    private bool _loading;

    internal ConditionRowViewModel(ConditionsViewModel list, InspectorViewModel owner, int index, StepNode check)
    {
        _list = list;
        Index = index;
        Check = check;
        Fields = owner.NewFields(check.Step, Write, condition: true);
        Glyph = FlowItemViewModel.DecodeGlyph(ProviderCatalog.Find(check.Step)?.Glyph ?? "E9D5");
    }

    public int Index { get; }

    internal StepNode Check { get; private set; }

    /// <summary>Every setting of the check.</summary>
    internal IReadOnlyList<ParamFieldViewModel> Fields { get; }

    /// <summary>The settings that matter with the others as they are (D-174).</summary>
    public ObservableCollection<ParamFieldViewModel> ShownFields { get; } = [];

    /// <summary>The picker's rows (<see cref="ConditionsViewModel.Choices"/>), read by the row's template.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822", Justification = "A template binds it on the row")]
    public IReadOnlyList<string> Ways => ConditionsViewModel.Choices;

    [ObservableProperty]
    public partial int WayIndex { get; set; } = -1;

    public string Glyph { get; }

    /// <summary>"Wi-Fi: Home, connected": the condition on one line.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AutomationName))]
    public partial string Sentence { get; internal set; } = "";

    /// <summary>Its settings show; one row at a time.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>"Now: no. The battery is at 20%": what "Check now" found; "" = not asked.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNow), nameof(AutomationName))]
    public partial string Now { get; internal set; } = "";

    public bool HasNow => Now.Length > 0;

    /// <summary>Why it may keep the flow from ever starting (<see cref="FlowClashes"/>), or "".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWarning), nameof(AutomationName))]
    public partial string Warning { get; private set; } = "";

    public bool HasWarning => Warning.Length > 0;

    /// <summary>"Use 3 minutes"; "" = there is no such fix.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFix))]
    public partial string FixText { get; private set; } = "";

    public bool HasFix => FixText.Length > 0;

    private StepNode? _fixed;

    /// <summary>A setting is missing or can't be read, so it can't be asked.</summary>
    internal bool HasMistake => HasProblem || ShownFields.Any(f => f.HasError);

    public string AutomationName => $"Condition {Index + 1}: {Sentence}" + (HasNow ? ". " + Now : "") + (HasWarning ? ". Warning: " + Warning : "");

    public string PickerName => $"What to check, condition {Index + 1}";

    public string RemoveName => $"Remove condition {Index + 1}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    public partial string Problem { get; internal set; } = "";

    public bool HasProblem => Problem.Length > 0;

    internal void Load(StepNode check)
    {
        _loading = true;
        if (!check.Equals(Check))
            Now = "";
        Check = check;
        WayIndex = StepFamilies.VariantOf(check) is { } way ? StepFamilies.Check.Variants.ToList().IndexOf(way) : -1;
        InspectorViewModel.Show(ShownFields, Fields, check);
        _loading = false;
    }

    internal void Show(bool open)
    {
        _loading = true;
        IsOpen = open;
        _loading = false;
    }

    internal void Warn(string text, FlowClash? fix)
    {
        Warning = text;
        FixText = fix?.Fix ?? "";
        _fixed = fix?.Fixed;
    }

    partial void OnIsOpenChanged(bool value)
    {
        if (!_loading)
            _list.Opened(this, value);
    }

    [RelayCommand]
    private void Fix()
    {
        if (_fixed is { } next)
            _list.Change(this, _ => next);
    }

    /// <summary>Another check; the settings that mean the same there stay.</summary>
    partial void OnWayIndexChanged(int value)
    {
        if (!_loading && value >= 0 && value < StepFamilies.Check.Variants.Count)
            _list.Change(this, c => StepFamilies.Switch(c, StepFamilies.Check.Variants[value]));
    }

    private void Write(ParamFieldViewModel field, ParamValue? value)
    {
        if (!_loading)
            _list.Change(this, c => InspectorViewModel.WithParam(c, field.Name, value));
    }

    [RelayCommand]
    private void Remove() => _list.Remove(Index);
}
