using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CtrlAltDaze.Core.Catalog;
using CtrlAltDaze.Core.Model;

namespace CtrlAltDaze.Editor.ViewModels.Inspector;

// D-174: the picker for a step's way ("What to check", "Answers from", "On"), and only the settings that matter now.
public sealed partial class InspectorViewModel
{
    /// <summary>The settings the panel lists: <see cref="Fields"/> without the ones that don't matter with the others as they are.</summary>
    public ObservableCollection<ParamFieldViewModel> ShownFields { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWays))]
    public partial IReadOnlyList<string> Ways { get; private set; } = [];

    public bool HasWays => Ways.Count > 0;

    /// <summary>"What to check".</summary>
    [ObservableProperty]
    public partial string WaysTitle { get; private set; } = "";

    [ObservableProperty]
    public partial int WayIndex { get; set; } = -1;

    private StepFamily? _family;

    private void LoadFamily(StepNode? step)
    {
        _family = step is null ? null : StepFamilies.Of(step.Step);
        var way = step is null ? null : StepFamilies.VariantOf(step);
        WaysTitle = _family?.Picker ?? "";
        IReadOnlyList<string> ways = _family is null ? [] : [.. _family.Variants.Select(v => v.Label)];
        if (!ways.SequenceEqual(Ways))
            Ways = ways;
        WayIndex = _family is null || way is null ? -1 : _family.Variants.ToList().IndexOf(way);
        OnPropertyChanged(nameof(WayIndex)); // new items clear a ComboBox's selection

        Show(ShownFields, Fields, step);
        HasFields = ShownFields.Count > 0;
    }

    /// <summary>Makes <paramref name="list"/> the settings that matter with <paramref name="step"/>'s values as they are.</summary>
    internal static void Show(ObservableCollection<ParamFieldViewModel> list, IEnumerable<ParamFieldViewModel> fields, StepNode? step)
    {
        var descriptor = step is null ? null : ProviderCatalog.Find(step.Step);
        var chosen = step is null ? null : StepFamilies.VariantOf(step)?.Param;
        List<ParamFieldViewModel> shown = step is null || descriptor is null ? []
            : [.. fields.Where(f => f.Name != chosen && !f.IsAnswers && !f.IsInRunFlowWindow && descriptor.Shows(f.Spec, step.With))];
        Keep(list, shown);
    }

    /// <summary>What stays is not touched, so a box being typed in keeps its focus.</summary>
    private static void Keep(ObservableCollection<ParamFieldViewModel> list, List<ParamFieldViewModel> shown)
    {
        for (var i = list.Count - 1; i >= 0; i--)
        {
            if (!shown.Contains(list[i]))
                list.RemoveAt(i);
        }
        for (var i = 0; i < shown.Count; i++)
        {
            if (i >= list.Count || list[i] != shown[i])
                list.Insert(i, shown[i]);
        }
    }

    partial void OnWayIndexChanged(int value)
    {
        if (!_loading && _family is { } family && value >= 0 && value < family.Variants.Count)
            EditStep(s => StepFamilies.Switch(s, family.Variants[value]));
    }
}
