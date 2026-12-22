using CommunityToolkit.Mvvm.ComponentModel;
using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Editor.ViewModels.Inspector;

namespace CtrlAltDaze.Editor.ViewModels.Recipes;

/// <summary>One device to choose: the Library's of that kind, or later in the editor (which also lists what is on this PC now).</summary>
public sealed partial class RecipeNeedViewModel : ObservableObject
{
    public const string Later = "Choose later, in the flow";

    private readonly List<string?> _keys;

    internal RecipeNeedViewModel(RecipeNeed need, Library library)
    {
        Need = need;
        var items = library.Named(need.Kind).DistinctBy(i => i.Key).ToList();
        _keys = [.. items.Select(i => i.Key), null];
        Options = [.. items.Select(i => LibraryDevices.NameOf(library, need.Kind, i.Key)), Later];
    }

    internal RecipeNeed Need { get; }

    public string Label => Need.Label;

    public IReadOnlyList<string> Options { get; }

    [ObservableProperty]
    public partial int Index { get; set; }

    public string? Key => Index >= 0 && Index < _keys.Count ? _keys[Index] : null;

    /// <summary>Whether the box offers anything but "later".</summary>
    internal int Count => _keys.Count - 1;
}

/// <summary>"New flow › From a recipe" (D-182): search, pick one, choose its devices.</summary>
public sealed partial class RecipePickerViewModel : ObservableObject
{
    private readonly Library _library;

    public RecipePickerViewModel(Library library)
    {
        _library = library;
        Recipes = RecipeBook.All;
        Selected = Recipes[0];
    }

    [ObservableProperty]
    public partial string Query { get; set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<Recipe> Recipes { get; private set; }

    /// <summary>The recipe chosen; null when the search finds none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAdd))]
    public partial Recipe? Selected { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<RecipeNeedViewModel> Needs { get; private set; } = [];

    public bool CanAdd => Selected is not null;

    public IReadOnlyDictionary<string, string> Picks =>
        Needs.Where(n => n.Key is not null).ToDictionary(n => n.Need.Key, n => n.Key!, StringComparer.Ordinal);

    partial void OnQueryChanged(string value)
    {
        Recipes = RecipeBook.Search(value);
        if (Selected is null || !Recipes.Contains(Selected))
            Selected = Recipes.Count > 0 ? Recipes[0] : null;
    }

    partial void OnSelectedChanged(Recipe? value)
    {
        List<RecipeNeedViewModel> needs = [.. (value?.Needs ?? []).Select(n => new RecipeNeedViewModel(n, _library))];
        // Two devices of one kind start as two different ones where the Library has them.
        foreach (var same in needs.GroupBy(n => n.Need.Kind))
        {
            var i = 0;
            foreach (var need in same)
                need.Index = need.Count == 0 ? 0 : Math.Min(i++, need.Count - 1);
        }
        Needs = needs;
    }
}
