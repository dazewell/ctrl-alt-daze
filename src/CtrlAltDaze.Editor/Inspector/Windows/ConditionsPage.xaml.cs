using System.ComponentModel;
using CtrlAltDaze.Editor.Canvas;
using CtrlAltDaze.Editor.ViewModels.Inspector;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace CtrlAltDaze.Editor.Inspector; // not ".Windows": that name would hide Windows.* from everything here

/// <summary>"Only if", "Only run if" and "Until" (D-194, D-195): one list of conditions, each a sentence with its settings under it.</summary>
internal sealed partial class ConditionsPage : UserControl, IPanelPage
{
    private readonly DataTemplate _field;

    /// <param name="field">The panel's template for one setting: its handlers live in <see cref="InspectorPane"/>.</param>
    public ConditionsPage(InspectorViewModel viewModel, ConditionsViewModel list, DataTemplate field)
    {
        (ViewModel, List, _field) = (viewModel, list, field);
        InitializeComponent();
        OwnChoice.Visibility = list == viewModel.StepConditions && viewModel.HasOnlyIf ? Visibility.Visible : Visibility.Collapsed;
        ByHand.Visibility = list == viewModel.FlowConditions ? Visibility.Visible : Visibility.Collapsed;
        List.PropertyChanged += OnListChanged;
    }

    public InspectorViewModel ViewModel { get; }

    public ConditionsViewModel List { get; }

    public UIElement? Extra => null;

    public void Commit()
    {
        if (XamlRoot is { } root && FocusManager.GetFocusedElement(root) is TextBox { DataContext: ParamFieldViewModel field } box)
            field.TakeTyped(box.Text);
    }

    public void Stack(bool narrow)
    {
        // One column at every width.
    }

    public void Release()
    {
        List.PropertyChanged -= OnListChanged;
        Bindings.StopTracking();
    }

    private void OnListChanged(object? sender, PropertyChangedEventArgs e)
    {
        // After the binding has put the words in.
        if (e.PropertyName == nameof(ConditionsViewModel.CheckNote) && List.HasCheckNote)
            DispatcherQueue.TryEnqueue(() => FrameworkElementAutomationPeer.FromElement(CheckNote)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged));
    }

    // A click takes the focus from a box, whose text arrives after the click: ask once it has.
    private void OnCheckNow(object sender, RoutedEventArgs e) => DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
    {
        if (List.CheckNowCommand.CanExecute(null))
            List.CheckNowCommand.Execute(null);
    });

    private void OnFieldsLoading(FrameworkElement sender, object args) => ((ItemsControl)sender).ItemTemplate = _field;

    private void OnAddOpening(object? sender, object e) => FillSearch(AddFlyout, List, () => DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
    {
        // The new one is open: into view, with the focus on it.
        if (RowsList.ContainerFromIndex(List.Rows.Count - 1) is not FrameworkElement row)
            return;
        row.UpdateLayout();
        row.StartBringIntoView();
        (FocusManager.FindFirstFocusableElement(row) as Control)?.Focus(FocusState.Programmatic);
    }));

    /// <summary>"Add a condition": the step search with the checks only.</summary>
    internal static void FillSearch(Flyout flyout, ConditionsViewModel list, Action? added = null) =>
        StepSearch.Fill(flyout, "Add a condition", ConditionsViewModel.Search, item =>
        {
            list.Add(item);
            added?.Invoke();
        }, "conditions");

    private void OnRemove(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not ConditionRowViewModel row)
            return;
        row.RemoveCommand.Execute(null);
        AddButton.Focus(FocusState.Programmatic); // the button that had it is gone
    }
}
