using CtrlAltDaze.Editor.ViewModels.Canvas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace CtrlAltDaze.Editor.Canvas;

/// <summary>
/// The one way to pick a step type outside the library (D-184): a search box with every type listed under it. Used by
/// the canvas's "Add a step", "run…" menus in the step panel, and Settings › Step defaults.
/// </summary>
internal static class StepSearch
{
    /// <summary>Puts a fresh search into <paramref name="flyout"/>, before it opens.</summary>
    /// <param name="search">The matches for what is typed; everything there is for an empty text.</param>
    public static void Fill(Flyout flyout, string name, Func<string, IReadOnlyList<PaletteItem>> search, Action<PaletteItem> choose)
    {
        var box = new AutoSuggestBox
        {
            PlaceholderText = "Search steps",
            QueryIcon = new SymbolIcon(Symbol.Find),
            Width = 280,
            ItemsSource = search(""),
            UpdateTextOnSelect = false,
        };
        AutomationProperties.SetName(box, name);
        box.TextChanged += (s, args) =>
        {
            if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
            {
                s.ItemsSource = search(s.Text);
                s.IsSuggestionListOpen = true;
            }
        };
        var done = false;
        box.QuerySubmitted += (_, args) =>
        {
            var item = args.ChosenSuggestion as PaletteItem ?? (search(args.QueryText) is [var first, ..] ? first : null);
            if (done || item is null)
                return;
            done = true;
            flyout.Hide();
            choose(item);
        };
        void OnOpened(object? sender, object e)
        {
            flyout.Opened -= OnOpened;
            box.Focus(FocusState.Programmatic);
            box.IsSuggestionListOpen = true;
        }
        flyout.Opened += OnOpened;
        flyout.Content = box;
    }
}
