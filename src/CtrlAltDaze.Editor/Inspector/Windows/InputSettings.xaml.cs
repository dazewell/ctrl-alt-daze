using CtrlAltDaze.Editor.ViewModels.Inspector;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace CtrlAltDaze.Editor.Inspector; // not ".Windows": that name would hide Windows.* from everything here

/// <summary>The settings of one input of a flow, of whichever kind it is turned into.</summary>
internal sealed partial class InputSettings : UserControl
{
    private readonly InspectorViewModel _viewModel;
    private readonly AnswerTable _answers;
    private readonly Action _removed;

    public InputSettings(InspectorViewModel viewModel, FlowInputViewModel row, DataTemplate device, Action removed)
    {
        (_viewModel, Row, _removed) = (viewModel, row, removed);
        InitializeComponent();
        DeviceBox.ItemTemplate = device;
        AnswersHost.Content = _answers = new AnswerTable(row.Answers);
    }

    public FlowInputViewModel Row { get; }

    /// <summary>Takes what is typed in the box that has the focus.</summary>
    public void Commit()
    {
        if (XamlRoot is not { } root || FocusManager.GetFocusedElement(root) is not TextBox box)
            return;
        switch (box.Name)
        {
            case nameof(NameBox): Row.Label = box.Text; break;
            case nameof(DefaultBox): Row.TextDefault = box.Text; break;
            default:
                AnswerTable.Commit(box);
                // The box inside a NumberBox.
                DependencyObject? at = box;
                while (at is not null and not NumberBox and not InputSettings)
                    at = VisualTreeHelper.GetParent(at);
                if (at is NumberBox number && double.TryParse(box.Text, out var value))
                    number.Value = value;
                break;
        }
    }

    public void FocusName()
    {
        UpdateLayout();
        if (NameBox.Focus(FocusState.Programmatic))
            NameBox.SelectAll();
    }

    public void Release()
    {
        _answers.Release();
        Bindings.StopTracking();
    }

    /// <summary>Enter takes what is typed; it never closes the window.</summary>
    private void OnBoxKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter)
            return;
        Commit();
        e.Handled = true;
    }

    /// <summary>What is on this PC now (UX §5.4).</summary>
    private void OnDevicesOpened(object? sender, object e) => _ = _viewModel.RefreshDevicesAsync(Row.Kind);

    private void OnDeviceBoxLoaded(object sender, RoutedEventArgs e) => ShowDevice();

    private void OnDeviceSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DeviceBox.SelectedItem is null)
            DispatcherQueue.TryEnqueue(ShowDevice);
    }

    // A ComboBox whose rows were rebuilt while its selection was being taken ends up empty (as in InspectorPane.ResyncPicker).
    private void ShowDevice()
    {
        if (Row.Device is { } device && !Equals(DeviceBox.SelectedItem, device) && DeviceBox.Items.Contains(device))
            DeviceBox.SelectedItem = device;
    }

    private void OnBindDevices(object sender, RoutedEventArgs e) => Row.OpenBoundDevices();

    private void OnRemove(object sender, RoutedEventArgs e)
    {
        Row.Remove();
        _removed();
    }
}
