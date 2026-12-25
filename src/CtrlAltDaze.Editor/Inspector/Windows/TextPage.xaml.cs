using System.ComponentModel;
using CtrlAltDaze.Editor.ViewModels.Inspector;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace CtrlAltDaze.Editor.Inspector; // not ".Windows": that name would hide Windows.* from everything here

/// <summary>A setting of several lines with room to write (D-194, D-198): the text, and beside it (under it, when narrow) the values it can use.</summary>
internal sealed partial class TextPage : UserControl, IPanelPage
{
    private const double Least = 160, Most = 420, Around = 380; // what the window has besides the text

    private readonly XamlRoot _root;
    private readonly DropDownButton? _examples;
    private readonly bool _hasValues;
    private (int Start, int Length) _caret; // where it was in the text when the focus left
    private string _taken; // the box's text as the setting has it: a look must change nothing
    private bool _taking;

    /// <param name="pill">The panel's template for a value: its handlers live in <see cref="InspectorPane"/>.</param>
    public TextPage(ParamFieldViewModel field, DataTemplate pill, XamlRoot root)
    {
        (Field, _root) = (field, root);
        InitializeComponent();
        Pills.ItemTemplate = pill;
        Box.Text = field.Text;
        _taken = Box.Text;
        _caret = (Box.Text.Length, 0);
        var groups = field.ValueGroups;
        _hasValues = groups.Count > 0;
        ValuesList.ItemsSource = groups;
        ValuesPart.Visibility = _hasValues ? Visibility.Visible : Visibility.Collapsed;
        if (field.HasExamples)
        {
            var menu = new MenuFlyout();
            foreach (var example in field.Examples)
            {
                var item = new MenuFlyoutItem { Text = example.Title };
                ToolTipService.SetToolTip(item, example.Value);
                item.Click += (_, _) => field.ApplyExample(example);
                menu.Items.Add(item);
            }
            _examples = new DropDownButton { Content = "Examples", Flyout = menu };
            AutomationProperties.SetName(_examples, InspectorPane.ExamplesName(field.Title));
        }
        Field.PropertyChanged += OnFieldChanged;
        Loaded += (_, _) => DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => ShowCaret(_caret.Start, _caret.Length));
    }

    public ParamFieldViewModel Field { get; }

    public UIElement? Extra => _examples;

    public void Commit() => Take();

    public void Stack(bool narrow)
    {
        Box.Height = Math.Clamp(_root.Size.Height - Around, Least, Most);
        ValuesScroller.MaxHeight = Box.Height;
        ValuesColumn.Width = new GridLength(narrow || !_hasValues ? 0 : 220);
        Grid.SetColumn(ValuesPart, narrow ? 0 : 1);
        Grid.SetRow(ValuesPart, narrow ? 1 : 0);
        Parts.ColumnSpacing = narrow || !_hasValues ? 0 : 16;
        Parts.RowSpacing = narrow && _hasValues ? 16 : 0;
    }

    public void Release()
    {
        Field.PropertyChanged -= OnFieldChanged;
        Bindings.StopTracking();
    }

    /// <summary>The setting gets what is in the box, which stays as typed.</summary>
    private void Take()
    {
        if (Box.Text == _taken)
            return;
        _taken = Box.Text;
        _taking = true;
        try
        {
            Field.Text = Box.Text;
        }
        finally
        {
            _taking = false;
        }
    }

    // An example, or a value changed in the row under the text.
    private void OnFieldChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ParamFieldViewModel.Text) || _taking)
            return;
        Box.Text = Field.Text;
        _taken = Box.Text;
        _caret = (Box.Text.Length, 0);
    }

    private void OnBoxLostFocus(object sender, RoutedEventArgs e) => Take();

    private void OnBoxSelectionChanged(object sender, RoutedEventArgs e)
    {
        if (Box.FocusState != FocusState.Unfocused)
            _caret = (Box.SelectionStart, Box.SelectionLength);
    }

    /// <summary>Puts the value in place of the selection, in the box's own count of characters (it keeps one for a line end).</summary>
    private void OnValue(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not ValueChoice choice)
            return;
        var (start, length) = _caret;
        Box.Text = ValueText.Insert(Box.Text, start, length, choice.Display, out var caret);
        Take();
        ShowCaret(caret, 0);
    }

    private void ShowCaret(int start, int length)
    {
        Box.Focus(FocusState.Programmatic);
        Box.Select(Math.Min(start, Box.Text.Length), length);
        _caret = (Box.SelectionStart, Box.SelectionLength);
    }
}
