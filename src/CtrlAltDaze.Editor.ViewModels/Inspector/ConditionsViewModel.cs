using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CtrlAltDaze.Core.Catalog;
using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Core.Validation;
using CtrlAltDaze.Core.Yaml;

namespace CtrlAltDaze.Editor.ViewModels.Inspector;

/// <summary>Where a list of conditions is written: one step, one event or the flow (D-175).</summary>
/// <param name="Path">Its problems' path, up to and with <c>onlyIf</c>.</param>
/// <param name="Values">The flow and step whose earlier values, inputs and run values a condition's settings may use.</param>
/// <param name="Edit">Changes the list in the draft.</param>
internal sealed record ConditionsPlace(string Path, (Flow Flow, string Step) Values, Action<Func<ValueList<StepNode>, ValueList<StepNode>>> Edit);

/// <summary>
/// "Only if" (D-175): the one list of conditions, the same on a step, an event and a flow. A row is a check: what to check (the picker of a
/// Check step) and that check's own settings.
/// </summary>
public sealed partial class ConditionsViewModel : ObservableObject
{
    private readonly InspectorViewModel _owner;

    internal ConditionsViewModel(InspectorViewModel owner) => _owner = owner;

    /// <summary>What a condition can check, in the order of the "Add a condition" menu.</summary>
    public static IReadOnlyList<string> Choices { get; } = [.. StepFamilies.Check.Variants.Select(v => v.Label)];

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

    internal ConditionsPlace? Place { get; private set; }

    /// <summary>Shows <paramref name="checks"/>; a row whose check is still of the same kind stays, so a box being typed in keeps its focus.</summary>
    internal void Load(ValueList<StepNode> checks, ConditionsPlace? place)
    {
        var moved = place?.Path != Place?.Path;
        Place = place;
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
        }
        HasRows = Rows.Count > 0;
        CanAdd = place is not null && _owner.CanEdit && checks.Count < FlowChecks.Max;
        Problem = place is null ? "" : _owner.ProblemAt(place.Path);
    }

    /// <summary>"Add a condition" › what to check. Its settings start as a new step's do.</summary>
    public void Add(int way)
    {
        if (CanAdd && way >= 0 && way < StepFamilies.Check.Variants.Count)
            Write(list => [.. list, new StepNode(ConfigMapper.OnlyIfId(list.Count), StepFamilies.Check.Variants[way].Step)]);
    }

    public void Remove(int index) => Write(list => [.. list.Where((_, i) => i != index)]);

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

    public string PickerName => $"What to check, condition {Index + 1}";

    public string RemoveName => $"Remove condition {Index + 1}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    public partial string Problem { get; internal set; } = "";

    public bool HasProblem => Problem.Length > 0;

    internal void Load(StepNode check)
    {
        _loading = true;
        Check = check;
        WayIndex = StepFamilies.VariantOf(check) is { } way ? StepFamilies.Check.Variants.ToList().IndexOf(way) : -1;
        InspectorViewModel.Show(ShownFields, Fields, check);
        _loading = false;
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
