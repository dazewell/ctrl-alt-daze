using CtrlAltDaze.Editor.ViewModels.Inspector;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using VirtualKey = Windows.System.VirtualKey;

namespace CtrlAltDaze.Editor.Inspector; // not ".Windows": that name would hide Windows.* from everything here

/// <summary>"Values it gives back" of a flow (D-194): a name and what it holds, a row each.</summary>
internal sealed partial class OutputsPage : UserControl, IPanelPage
{
    public OutputsPage(InspectorViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        ViewModel.OutputAdded += OnOutputAdded;
    }

    public InspectorViewModel ViewModel { get; }

    public UIElement? Extra => null;

    public void Commit()
    {
        if (XamlRoot is { } root && FocusManager.GetFocusedElement(root) is TextBox box)
            Take(box);
    }

    public void Stack(bool narrow)
    {
        // The columns share what there is.
    }

    public void Release()
    {
        ViewModel.OutputAdded -= OnOutputAdded;
        Bindings.StopTracking();
    }

    private static void Take(TextBox box)
    {
        if (box.Tag is not FlowOutputViewModel row)
            return;
        if (box.Name == "OutputNameBox")
            row.EditName = box.Text;
        else
            row.Text = box.Text;
    }

    private void OnBoxKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter)
            return;
        Take((TextBox)sender);
        e.Handled = true;
    }

    /// <summary>The new row's name gets the focus, selected (T23.7).</summary>
    private void OnOutputAdded(string name) => DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
    {
        if (OutputsList.ContainerFromIndex(ViewModel.Outputs.Count - 1) is not FrameworkElement row)
            return;
        row.UpdateLayout();
        row.StartBringIntoView();
        if (FocusManager.FindFirstFocusableElement(row) is TextBox box && box.Focus(FocusState.Programmatic))
            box.SelectAll();
    });

    /// <summary>Every step's values, since all have run when it is filled.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822", Justification = "XAML wires it on the instance")]
    private void OnValuesOpening(object? sender, object e)
    {
        if (sender is not MenuFlyout { Target: Button { Tag: FlowOutputViewModel row, Parent: RowPanel cells } } menu || cells.Children.OfType<TextBox>().LastOrDefault() is not { } box)
            return;
        Take(box);
        InspectorPane.FillValueMenu(menu, row.ValueGroups, choice =>
        {
            var caret = row.InsertValue(choice, box.SelectionStart, box.SelectionLength);
            box.Focus(FocusState.Programmatic);
            box.Select(Math.Min(caret, box.Text.Length), 0);
        });
    }

    private void OnRemove(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not FlowOutputViewModel row)
            return;
        row.Remove();
        AddOutputButton.Focus(FocusState.Programmatic); // the button that had it is gone
    }
}
