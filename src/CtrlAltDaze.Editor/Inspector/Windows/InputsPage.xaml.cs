using System.ComponentModel;
using CtrlAltDaze.Editor.ViewModels.Inspector;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace CtrlAltDaze.Editor.Inspector; // not ".Windows": that name would hide Windows.* from everything here

/// <summary>"Inputs" of a flow (D-194): the list, and beside it (under it, when narrow) the settings of the one selected.</summary>
internal sealed partial class InputsPage : UserControl, IPanelPage
{
    private readonly DataTemplate _device;
    private InputSettings? _settings;

    /// <param name="device">The panel's template for a row of a device picker: its handlers live in <see cref="InspectorPane"/>.</param>
    public InputsPage(InspectorViewModel viewModel, DataTemplate device)
    {
        (ViewModel, _device) = (viewModel, device);
        InitializeComponent();
        ViewModel.PropertyChanged += OnViewModelChanged;
        ViewModel.InputAdded += OnInputAdded;
        ShowSettings();
    }

    public InspectorViewModel ViewModel { get; }

    public UIElement? Extra => null;

    public void Commit() => _settings?.Commit();

    public void Stack(bool narrow)
    {
        Grid.SetColumnSpan((FrameworkElement)Parts.Children[0], narrow ? 2 : 1);
        Grid.SetColumn(SettingsHost, narrow ? 0 : 1);
        Grid.SetColumnSpan(SettingsHost, narrow ? 2 : 1);
        Grid.SetRow(SettingsHost, narrow ? 1 : 0);
        Parts.ColumnSpacing = narrow ? 0 : 24;
        Parts.RowSpacing = narrow ? 16 : 0;
    }

    public void Release()
    {
        ViewModel.PropertyChanged -= OnViewModelChanged;
        ViewModel.InputAdded -= OnInputAdded;
        _settings?.Release();
        Bindings.StopTracking();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(InspectorViewModel.SelectedInput))
            ShowSettings();
        else if (e.PropertyName == nameof(InspectorViewModel.InputTip) && ViewModel.HasInputTip)
            DispatcherQueue.TryEnqueue(() => FrameworkElementAutomationPeer.FromElement(InputTip)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged));
    }

    private void ShowSettings()
    {
        var row = ViewModel.SelectedInput;
        if (_settings?.Row != row)
        {
            _settings?.Release();
            _settings = row is null ? null : new InputSettings(ViewModel, row, _device, OnRemoved);
            SettingsHost.Content = _settings;
        }
        // The list hears of a new or removed row from the same change, maybe after this.
        DispatcherQueue.TryEnqueue(() =>
        {
            if (ViewModel.SelectedInput is { } selected && ViewModel.Inputs.Contains(selected))
                InputsList.SelectedItem = selected;
        });
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (InputsList.SelectedItem is FlowInputViewModel row)
            ViewModel.SelectedInput = row;
    }

    /// <summary>"Add an input" (F-009): the name gets the focus, selected, so typing starts at once.</summary>
    private void OnInputAdded(string name) => DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => _settings?.FocusName());

    private void OnRemoved() => DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => AddInputButton.Focus(FocusState.Programmatic));
}
