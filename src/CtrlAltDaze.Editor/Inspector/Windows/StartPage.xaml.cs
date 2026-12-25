using System.ComponentModel;
using CtrlAltDaze.Core.Input;
using CtrlAltDaze.Editor.ViewModels.Inspector;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

using VirtualKey = Windows.System.VirtualKey;

namespace CtrlAltDaze.Editor.Inspector; // not ".Windows": that name would hide Windows.* from everything here

/// <summary>"A way to start" (D-194): the tiles and the search, then the settings of what was picked.</summary>
internal sealed partial class StartPage : UserControl, IPanelPage
{
    private readonly InspectorViewModel _viewModel;
    private readonly DataTemplate _field;
    private readonly StartFooter _footer;
    private StartSettings? _settings;

    /// <param name="field">The panel's template for one setting, for the conditions.</param>
    public StartPage(InspectorViewModel viewModel, StartViewModel start, DataTemplate field)
    {
        (_viewModel, Start, _field) = (viewModel, start, field);
        InitializeComponent();
        _footer = new StartFooter(start);
        Start.PropertyChanged += OnStartChanged;
        ShowSettings();
    }

    public StartViewModel Start { get; }

    public UIElement? Extra => _footer;

    public void Commit() => _settings?.Commit();

    public void Stack(bool narrow)
    {
        // ColumnsPanel sees to it.
    }

    public void Release()
    {
        Start.PropertyChanged -= OnStartChanged;
        _settings?.Release();
        _footer.Release();
        Bindings.StopTracking();
    }

    private void OnStartChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(StartViewModel.Part))
            return;
        ShowSettings();
        // What had the focus is gone: the first setting, or the search again.
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (Start.IsPicking)
            {
                SearchBox.Focus(FocusState.Programmatic);
                return;
            }
            UIElement shown = Start.IsShortcut ? ShortcutSettings : SettingsHost;
            shown.UpdateLayout();
            (FocusManager.FindFirstFocusableElement(shown) as Control)?.Focus(FocusState.Programmatic);
        });
    }

    private void ShowSettings()
    {
        _settings?.Release();
        _settings = Start.Part == StartPart.Trigger && Start.Row is { } row ? new StartSettings(_viewModel, Start, row, _field) : null;
        SettingsHost.Content = _settings;
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e) => Start.Query = SearchBox.Text;

    private void OnSearchKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
            Start.PickFirst();
        else if (e.Key == VirtualKey.Down)
            (FocusManager.FindFirstFocusableElement(Tiles) as Control)?.Focus(FocusState.Keyboard);
        else
            return;
        e.Handled = true;
    }

    private void OnPick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is StartChoice choice)
            Start.Pick(choice);
    }

    private void OnRecorded(object? sender, string hotkey) => Start.SetShortcut(hotkey);

    // Why the key was refused shows under the box and is read out, since the focus stays in the box.
    private void OnRejected(object? sender, HotkeyRejection reason)
    {
        Start.RejectShortcut(reason);
        if (Start.Shortcut?.Rejection is { } text)
            Recorder.Announce(text);
    }

    private void OnTypedRefused(object? sender, string text) => Start.RejectShortcutText(text);

    private void OnRecording(object? sender, bool recording) => Start.SetRecording(recording);
}
