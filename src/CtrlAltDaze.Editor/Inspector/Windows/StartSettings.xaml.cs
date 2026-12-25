using CtrlAltDaze.Editor.ViewModels.Inspector;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace CtrlAltDaze.Editor.Inspector; // not ".Windows": that name would hide Windows.* from everything here

/// <summary>The settings of one schedule or event, whichever it is turned into, with its own "Only if".</summary>
internal sealed partial class StartSettings : UserControl
{
    private readonly ConditionsPage _conditions;

    public StartSettings(InspectorViewModel viewModel, StartViewModel start, TriggerRowViewModel row, DataTemplate field)
    {
        (Start, Row) = (start, row);
        InitializeComponent();
        DayLayout.MinItemWidth *= Math.Max(1, 0.7 * new Windows.UI.ViewManagement.UISettings().TextScaleFactor); // "Wed" whole at 225%
        ConditionsHost.Content = _conditions = new ConditionsPage(viewModel, row.Conditions, field);
    }

    public StartViewModel Start { get; }

    public TriggerRowViewModel Row { get; }

    /// <summary>Takes what is typed in the box that has the focus.</summary>
    public void Commit()
    {
        _conditions.Commit();
        if (XamlRoot is not { } root || FocusManager.GetFocusedElement(root) is not TextBox box)
            return;
        switch (box.Name)
        {
            case nameof(NetworkBox): Row.NetworkName = box.Text; break;
            case nameof(DeviceBox): Row.DeviceText = box.Text; break;
            case nameof(FolderBox): Row.FolderText = box.Text; break;
            case nameof(FilterBox): Row.FilterText = box.Text; break;
            case nameof(LogBox): Row.LogText = box.Text; break;
            case nameof(SourceBox): Row.SourceText = box.Text; break;
            case nameof(EventIdBox): Row.EventIdText = box.Text; break;
            case nameof(QueryBox): Row.QueryText = box.Text; break;
            default:
                // The box inside a NumberBox.
                DependencyObject? at = box;
                while (at is not null and not NumberBox and not StartSettings)
                    at = VisualTreeHelper.GetParent(at);
                if (at is NumberBox number && double.TryParse(box.Text, out var value))
                    number.Value = value;
                break;
        }
    }

    public void Release()
    {
        _conditions.Release();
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
}
