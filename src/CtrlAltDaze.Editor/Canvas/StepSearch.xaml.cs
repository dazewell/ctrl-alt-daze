using CtrlAltDaze.Editor.ViewModels.Canvas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace CtrlAltDaze.Editor.Canvas;

/// <summary>
/// The one way to pick a step type outside the library (D-184): a search box with every type listed under it. Used by
/// the canvas's "Add a step", "run…" menus in the step panel, and Settings › Step defaults. The list is part of the
/// flyout, not an AutoSuggestBox's own pop-up: that one ran off the bottom of the screen and kept Esc for itself.
/// </summary>
internal sealed partial class StepSearch : UserControl
{
    private readonly Flyout _flyout;
    private readonly Func<string, IReadOnlyList<PaletteItem>> _search;
    private readonly Action<PaletteItem> _choose;
    private bool _done;

    private StepSearch(Flyout flyout, string name, Func<string, IReadOnlyList<PaletteItem>> search, Action<PaletteItem> choose, string what)
    {
        (_flyout, _search, _choose) = (flyout, search, choose);
        InitializeComponent();
        AutomationProperties.SetName(Query, name);
        AutomationProperties.SetName(Results, char.ToUpperInvariant(what[0]) + what[1..]);
        Query.PlaceholderText = "Search " + what;
        Empty.Text = $"No {what} match.";
        Show();
        flyout.Opened += OnOpened;
    }

    /// <summary>Puts a fresh search into <paramref name="flyout"/>, before it opens.</summary>
    /// <param name="search">The matches for what is typed; everything there is for an empty text.</param>
    /// <param name="what">What it searches, in the plural.</param>
    public static void Fill(Flyout flyout, string name, Func<string, IReadOnlyList<PaletteItem>> search, Action<PaletteItem> choose, string what = "steps") =>
        flyout.Content = new StepSearch(flyout, name, search, choose, what);

    private void OnOpened(object? sender, object e)
    {
        _flyout.Opened -= OnOpened;
        Query.Focus(FocusState.Programmatic);
    }

    private void OnQueryChanged(object sender, TextChangedEventArgs e) => Show();

    /// <summary>What matches; the first one is marked once something is typed, as Enter picks it.</summary>
    private void Show()
    {
        var found = _search(Query.Text);
        Results.ItemsSource = found;
        Results.SelectedIndex = found.Count > 0 && Query.Text.Trim().Length > 0 ? 0 : -1;
        Empty.Visibility = found.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnItemClick(object sender, ItemClickEventArgs e) => Choose(e.ClickedItem as PaletteItem);

    private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var typing = Query.FocusState != FocusState.Unfocused;
        switch (e.Key)
        {
            case VirtualKey.Escape:
                _flyout.Hide();
                break;
            case VirtualKey.Enter when typing:
                Choose(Results.SelectedItem as PaletteItem);
                break;
            case VirtualKey.Down when typing && Results.Items.Count > 0: // into the list, where the arrows and Enter are its own
                Results.SelectedIndex = Math.Max(0, Results.SelectedIndex);
                Results.ScrollIntoView(Results.SelectedItem);
                Results.UpdateLayout();
                (Results.ContainerFromIndex(Results.SelectedIndex) as Control)?.Focus(FocusState.Keyboard);
                break;
            case VirtualKey.Up when !typing && Results.SelectedIndex <= 0:
                Query.Focus(FocusState.Keyboard);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void Choose(PaletteItem? item)
    {
        if (_done || item is null)
            return;
        _done = true;
        _flyout.Hide();
        _choose(item);
    }
}
