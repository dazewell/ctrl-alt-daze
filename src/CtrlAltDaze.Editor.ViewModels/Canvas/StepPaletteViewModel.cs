using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CtrlAltDaze.Core.Catalog;

namespace CtrlAltDaze.Editor.ViewModels.Canvas;

/// <summary>One step type in the palette or the quick-add search (UX §5.1, §5.2).</summary>
public sealed record PaletteItem(string Step, string Title, string Glyph, string Area, string Keywords = "")
{
    /// <summary>"Connect, Bluetooth": titles repeat across areas ("Connect", "Disconnect").</summary>
    public string Name => $"{Title}, {Area}";

    /// <summary>A check step (D-081): the palette and search call it "Check", never "Test" (that runs a step).</summary>
    public bool IsCheck => Core.Runs.Outcomes.IsCheck(Step);

    public override string ToString() => Name;
}

public sealed record PaletteGroup(string Area, IReadOnlyList<PaletteItem> Items)
{
    /// <summary>The group header's UIA name when nothing sets one: the area, not the record dump (F-004).</summary>
    public override string ToString() => Area;
}

/// <summary>
/// The left palette: the steps by area, filtered by <see cref="Query"/>. Step types that do one job in several ways are one entry
/// (<see cref="StepFamilies"/>, D-174); a search also finds each way. The quick-add flyout uses <see cref="Search"/> for the same matching.
/// </summary>
public sealed partial class StepPaletteViewModel : ObservableObject
{
    /// <summary>Every step type (D-102): the groups in their fixed order, catalog order inside, Check steps last in each.</summary>
    public static IReadOnlyList<PaletteItem> All { get; } =
    [
        .. ProviderCatalog.All
            .Select(d => new PaletteItem(d.Id, d.Title, FlowItemViewModel.DecodeGlyph(d.Glyph), CanvasNodeViewModel.Group(d.Area), d.Keywords))
            .OrderBy(i => CanvasNodeViewModel.Groups.ToList().IndexOf(i.Area))
            .ThenBy(i => i.IsCheck),
    ];

    /// <summary>What the list shows: <see cref="All"/> with each family as one entry, where its first way was.</summary>
    public static IReadOnlyList<PaletteItem> Entries { get; } =
    [
        .. All.Where(i => StepFamilies.Of(i.Step) is not { } family || family.Step == i.Step)
            .Select(i => StepFamilies.Of(i.Step) is { } family ? i with { Title = family.Title, Glyph = FlowItemViewModel.DecodeGlyph(family.Glyph), Keywords = family.Keywords } : i),
    ];

    public StepPaletteViewModel() => Filter();

    public ObservableCollection<PaletteGroup> Groups { get; } = [];

    [ObservableProperty]
    public partial string Query { get; set; } = "";

    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    /// <summary>
    /// The entries, or for a <paramref name="query"/> everything whose title, area, step id or keywords contain each of its words: titles
    /// that start with it first, then titles that contain it. "battery" finds Check battery, though the list only has Check.
    /// </summary>
    public static IReadOnlyList<PaletteItem> Search(string? query)
    {
        var words = Words(query);
        return words.Length == 0 ? Entries : Ranked(Found(words), words);
    }

    /// <summary>The same search through some of the step types only, each by its own name (Settings › Step defaults).</summary>
    public static IReadOnlyList<PaletteItem> Search(string? query, IEnumerable<PaletteItem> among)
    {
        ArgumentNullException.ThrowIfNull(among);
        var words = Words(query);
        return words.Length == 0 ? [.. among] : Ranked(among.Where(i => words.All(w => Matches(i, w))), words);
    }

    private static IReadOnlyList<PaletteItem> Ranked(IEnumerable<PaletteItem> found, string[] words) =>
        [.. found.OrderBy(item => item.Title.StartsWith(words[0], StringComparison.OrdinalIgnoreCase) ? 0
                : words.All(w => item.Title.Contains(w, StringComparison.OrdinalIgnoreCase)) ? 1 : 2)
            .ThenBy(item => item.Title.Equals(words[0], StringComparison.OrdinalIgnoreCase) ? 0 : 1)];

    private static string[] Words(string? query) => (query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>In list order. A way named like its family ("Set volume" on Android) is left out when the family's entry is there.</summary>
    private static IEnumerable<PaletteItem> Found(string[] words)
    {
        var entries = Entries.Where(e => words.All(w => Matches(e, w))).ToDictionary(e => e.Step);
        var titles = entries.Keys.Select(StepFamilies.Of).OfType<StepFamily>().SelectMany(f => f.Variants.Where(v => v.Step != f.Step).Select(v => (v.Step, f.Title))).ToHashSet();
        foreach (var item in All)
        {
            if (entries.TryGetValue(item.Step, out var entry))
                yield return entry;
            if ((entry is null || entry.Title != item.Title) && !titles.Contains((item.Step, item.Title)) && words.All(w => Matches(item, w)))
                yield return item;
        }
    }

    private static bool Matches(PaletteItem item, string word) =>
        item.Title.Contains(word, StringComparison.OrdinalIgnoreCase)
        || item.Area.Contains(word, StringComparison.OrdinalIgnoreCase)
        || item.Step.Contains(word, StringComparison.OrdinalIgnoreCase)
        || item.Keywords.Contains(word, StringComparison.OrdinalIgnoreCase)
        || item.IsCheck && "check".StartsWith(word, StringComparison.OrdinalIgnoreCase);

    partial void OnQueryChanged(string value) => Filter();

    private void Filter()
    {
        var words = Words(Query);
        Groups.Clear();
        foreach (var group in (words.Length == 0 ? Entries : Found(words)).GroupBy(item => item.Area))
            Groups.Add(new PaletteGroup(group.Key, [.. group]));
        IsEmpty = Groups.Count == 0;
    }
}
