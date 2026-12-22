using CtrlAltDaze.Core.Model;
using CtrlAltDaze.Editor.ViewModels.Recipes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace CtrlAltDaze.Editor;

/// <summary>"New flow › From a recipe" (D-182): a search box, the recipes, and a box per device the chosen one needs.</summary>
internal sealed class RecipeDialog
{
    private readonly RecipePickerViewModel _viewModel;
    private readonly TextBox _search = new() { PlaceholderText = "Search recipes" };
    private readonly ListView _list = new() { SelectionMode = ListViewSelectionMode.Single, Height = 320 };
    private readonly TextBlock _none = new() { Text = "No recipe matches. Try another word, or start with an empty flow.", TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _needs = new() { Spacing = 8 };
    private readonly ContentDialog _dialog;
    private bool _filling;

    private RecipeDialog(Library library, XamlRoot root)
    {
        _viewModel = new RecipePickerViewModel(library);
        AutomationProperties.SetName(_search, "Search recipes");
        AutomationProperties.SetName(_list, "Recipes");
        var content = new StackPanel { Spacing = 12 };
        content.Children.Add(_search);
        content.Children.Add(_none);
        content.Children.Add(_list);
        content.Children.Add(_needs);
        _dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = "New flow from a recipe",
            Content = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            PrimaryButtonText = "Add",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
        };
        _search.TextChanged += (_, _) =>
        {
            _viewModel.Query = _search.Text;
            ShowRecipes();
        };
        _list.SelectionChanged += (_, _) =>
        {
            if (_filling)
                return;
            _viewModel.Selected = (_list.SelectedItem as ListViewItem)?.Tag as Recipe;
            ShowNeeds();
        };
        ShowRecipes();
    }

    /// <summary>The recipe and its devices, or null when cancelled.</summary>
    public static async Task<(Recipe Recipe, IReadOnlyDictionary<string, string> Picks)?> ShowAsync(Library library, XamlRoot root)
    {
        var picker = new RecipeDialog(library, root);
        return await picker._dialog.ShowAsync() == ContentDialogResult.Primary && picker._viewModel.Selected is { } recipe
            ? (recipe, picker._viewModel.Picks)
            : null;
    }

    private void ShowRecipes()
    {
        _filling = true;
        try
        {
            _list.Items.Clear();
            foreach (var recipe in _viewModel.Recipes)
            {
                var words = new StackPanel { Margin = new Thickness(0, 8, 0, 8) };
                words.Children.Add(new TextBlock { Text = recipe.Title, TextWrapping = TextWrapping.Wrap, Style = StyleOf("BodyStrongTextBlockStyle") });
                words.Children.Add(new TextBlock { Text = recipe.Help, TextWrapping = TextWrapping.Wrap, Style = StyleOf("CaptionTextBlockStyle") });
                var row = new ListViewItem { Content = words, Tag = recipe, HorizontalContentAlignment = HorizontalAlignment.Stretch };
                AutomationProperties.SetName(row, recipe.ToString());
                _list.Items.Add(row);
                if (recipe == _viewModel.Selected)
                    _list.SelectedItem = row;
            }
        }
        finally
        {
            _filling = false;
        }
        _none.Visibility = _viewModel.Recipes.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _list.Visibility = _viewModel.Recipes.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        ShowNeeds();
    }

    private void ShowNeeds()
    {
        _needs.Children.Clear();
        foreach (var need in _viewModel.Needs)
        {
            var box = new ComboBox { Header = need.Label, ItemsSource = need.Options, SelectedIndex = need.Index, HorizontalAlignment = HorizontalAlignment.Stretch };
            box.SelectionChanged += (_, _) => need.Index = box.SelectedIndex;
            _needs.Children.Add(box);
        }
        _dialog.IsPrimaryButtonEnabled = _viewModel.CanAdd;
    }

    private static Style StyleOf(string key) => (Style)Application.Current.Resources[key];
}
