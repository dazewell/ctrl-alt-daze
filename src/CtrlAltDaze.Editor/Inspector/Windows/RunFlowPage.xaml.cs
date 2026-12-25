using CtrlAltDaze.Editor.ViewModels.Inspector;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using VirtualKey = Windows.System.VirtualKey;

namespace CtrlAltDaze.Editor.Inspector; // not ".Windows": that name would hide Windows.* from everything here

/// <summary>"Run flow" (D-194, D-198): which flow, how often, and what its inputs get.</summary>
internal sealed partial class RunFlowPage : UserControl, IPanelPage
{
    private readonly DataTemplate _device;
    private readonly Button _open;

    /// <param name="field">The panel's template for one setting: its handlers live in <see cref="InspectorPane"/>.</param>
    /// <param name="device">Its template for a row of a device picker.</param>
    /// <param name="atNeeds">Opened from the row "What it needs": that part comes into view, with the focus.</param>
    public RunFlowPage(InspectorViewModel viewModel, DataTemplate field, DataTemplate device, bool atNeeds)
    {
        (ViewModel, Field, _device) = (viewModel, viewModel.NeedsField!, device);
        InitializeComponent();
        (FlowHost.ContentTemplate, OftenList.ItemTemplate, OthersList.ItemTemplate) = (field, field, field);
        FlowHost.Content = viewModel.FlowField;
        ChoiceOf(viewModel.Often).IsChecked = true;
        _open = new Button { Content = "Open that flow" };
        ToolTipService.SetToolTip(_open, "Keeps what you changed here, closes this window and opens that flow");
        _open.SetBinding(IsEnabledProperty, new Binding { Source = viewModel, Path = new PropertyPath(nameof(InspectorViewModel.CanOpenCalledFlow)) });
        _open.Click += OnOpenThatFlow;
        Loaded += (_, _) => DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => FocusFirst(atNeeds));
    }

    public InspectorViewModel ViewModel { get; }

    /// <summary>The setting that holds the inputs.</summary>
    public ParamFieldViewModel Field { get; }

    public UIElement? Extra => _open;

    /// <summary>Takes what is typed in the box that has the focus.</summary>
    public void Commit()
    {
        if (XamlRoot is not { } root || FocusManager.GetFocusedElement(root) is not TextBox box)
            return;
        if (box.DataContext is ParamFieldViewModel field)
            field.TakeTyped(box.Text);
        else if (box.DataContext is CallInputViewModel input)
            input.Text = box.Text;
    }

    public void Stack(bool narrow)
    {
        // ColumnsPanel sees to it.
    }

    public void Release() => Bindings.StopTracking();

    private RadioButton ChoiceOf(OftenKind kind) => kind switch
    {
        OftenKind.Each => EachChoice,
        OftenKind.Repeat => RepeatChoice,
        OftenKind.Later => LaterChoice,
        _ => OnceChoice,
    };

    // As in OnOpenThatFlow: the text of the box that lost the focus belongs to the choice before.
    private void OnChosen(object sender, RoutedEventArgs e)
    {
        var kind = ReferenceEquals(sender, EachChoice) ? OftenKind.Each : ReferenceEquals(sender, RepeatChoice) ? OftenKind.Repeat : ReferenceEquals(sender, LaterChoice) ? OftenKind.Later : OftenKind.Once;
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => ViewModel.ChooseOften(kind));
    }

    private void FocusFirst(bool atNeeds)
    {
        if (!atNeeds)
        {
            ChoiceOf(ViewModel.Often).Focus(FocusState.Programmatic);
            return;
        }
        Needs.UpdateLayout();
        Needs.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0, AnimationDesired = false });
        (FocusManager.FindFirstFocusableElement(NeedsList) as Control)?.Focus(FocusState.Programmatic);
    }

    // A click takes the focus from a box, whose text arrives after the click: act once it has.
    private void OnOpenThatFlow(object sender, RoutedEventArgs e) => DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, ViewModel.FinishAndOpenCalledFlow);

    /// <summary>Enter takes what is typed; it never closes the window.</summary>
    private void OnBoxKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter)
            return;
        Commit();
        e.Handled = true;
    }

    private void OnPickerLoading(FrameworkElement sender, object args) => ((ComboBox)sender).ItemTemplate = _device;

    private void OnPickerLoaded(object sender, RoutedEventArgs e) => InspectorPane.ResyncPicker((ComboBox)sender);

    private void OnPickerSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var box = (ComboBox)sender;
        if (box.SelectedItem is null)
            DispatcherQueue.TryEnqueue(() => InspectorPane.ResyncPicker(box));
    }

    /// <summary>What is on this PC now (UX §5.4).</summary>
    private void OnPickerOpened(object? sender, object e)
    {
        if ((sender as FrameworkElement)?.Tag is CallInputViewModel input)
            _ = ViewModel.RefreshDevicesAsync(input.Kind);
    }

    /// <summary>The values this step may use, and the item of its For each (D-180).</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822", Justification = "XAML wires it on the instance")]
    private void OnValuesOpening(object? sender, object e)
    {
        if (sender is not MenuFlyout { Target: Button { Tag: CallInputViewModel input, Parent: Grid { Children: [TextBox box, ..] } } } menu)
            return;
        if (box.Text != input.Text)
            input.Text = box.Text;
        InspectorPane.FillValueMenu(menu, input.ValueGroups, row =>
        {
            var caret = input.InsertValue(row, box.SelectionStart, box.SelectionLength);
            box.Focus(FocusState.Programmatic);
            box.Select(Math.Min(caret, box.Text.Length), 0);
        });
    }
}
