using System.ComponentModel;
using CtrlAltDaze.Editor.ViewModels.Inspector;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace CtrlAltDaze.Editor.Inspector; // not ".Windows": that name would hide Windows.* from everything here

/// <summary>What a window of the panel puts into the shell.</summary>
internal interface IPanelPage
{
    /// <summary>Stands left of Done; null = nothing.</summary>
    UIElement? Extra { get; }

    /// <summary>Takes what is typed in the box that has the focus, which it otherwise does on leaving it.</summary>
    void Commit();

    /// <summary>Under 640 wide, columns stack.</summary>
    void Stack(bool narrow);

    /// <summary>The window has closed. Not on Unloaded: a dialog can move its content as it opens, and stopped bindings write nothing.</summary>
    void Release();
}

/// <summary>
/// The one shell of the panel's windows (D-194): a wide <see cref="ContentDialog"/> with its own footer, because Esc asks there
/// ("Discard changes?") and a second dialog would throw. What it does is in <see cref="PanelWindowViewModel"/>.
/// </summary>
internal sealed partial class PanelWindow : UserControl
{
    private const double MaxWide = 760, MaxTall = 756, Around = 48;
    private const double Chrome = 50; // the dialog's padding of 24 and its line, on both sides
    private const double Narrow = 640, Low = 560;

    private readonly IPanelPage _page;
    private readonly ContentDialog _dialog;

    public PanelWindow(PanelWindowViewModel viewModel, IPanelPage page, XamlRoot root)
    {
        ViewModel = viewModel;
        _page = page;
        InitializeComponent();
        Body.Content = page;
        Extra.Content = page.Extra;
        _dialog = new ContentDialog { XamlRoot = root, Content = this };
        _dialog.Resources["ContentDialogMaxWidth"] = MaxWide;
        SetName();
        _dialog.Closing += OnClosing;
        Fit(root);
    }

    public PanelWindowViewModel ViewModel { get; }

    private void SetName() => AutomationProperties.SetName(_dialog, $"{ViewModel.Title}, {ViewModel.Subject}");

    /// <summary>Shows it until it is closed one way or another.</summary>
    public async Task ShowAsync()
    {
        var root = _dialog.XamlRoot;
        root.Changed += OnRootChanged;
        ViewModel.PropertyChanged += OnViewModelChanged;
        ViewModel.Finished += _dialog.Hide;
        try
        {
            await _dialog.ShowThemedAsync();
        }
        finally
        {
            root.Changed -= OnRootChanged;
            ViewModel.PropertyChanged -= OnViewModelChanged;
            ViewModel.Finished -= _dialog.Hide;
            ViewModel.Cancel(); // nothing if it has ended; else it never showed
            _page.Release();
            Bindings.StopTracking();
        }
    }

    /// <summary>Enter in a box: its text counts, and the window stays.</summary>
    public void TakeTyped() => _page.Commit();

    /// <summary>The app is closing or the flow is being left: what is typed and set so far stays in the flow.</summary>
    public void Keep()
    {
        if (ViewModel.IsOpen)
        {
            _page.Commit();
            ViewModel.Keep();
        }
        _dialog.Hide();
    }

    /// <summary>The flow behind it is gone.</summary>
    public void Abandon()
    {
        ViewModel.Cancel();
        _dialog.Hide();
    }

    private void OnRootChanged(XamlRoot sender, XamlRootChangedEventArgs args) => Fit(sender);

    /// <summary>As wide and tall as the app's window lets it be; the settings scroll, the buttons stay in view.</summary>
    private void Fit(XamlRoot root)
    {
        var wide = Math.Min(MaxWide, root.Size.Width - Around);
        Shell.Width = Math.Max(wide - Chrome, 240);
        Shell.MaxHeight = Math.Max(Math.Min(MaxTall, root.Size.Height - Around) - Chrome, 200);
        var narrow = wide < Narrow;
        _page.Stack(narrow);
        Grid.SetRow(Buttons, narrow ? 1 : 0);
        Grid.SetColumnSpan(Extra, narrow ? 2 : 1);
        Footer.RowSpacing = narrow ? 8 : 0;
        var (old, host) = root.Size.Height < Low ? (Pinned, Scrolled) : (Scrolled, Pinned);
        if (old.Children.Contains(Says))
        {
            old.Children.Remove(Says);
            host.Children.Add(Says);
        }
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PanelWindowViewModel.Sentence):
                // After the binding has put the words in.
                DispatcherQueue.TryEnqueue(() => FrameworkElementAutomationPeer.FromElement(Sentence)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged));
                break;
            case nameof(PanelWindowViewModel.Title):
                SetName();
                break;
            case nameof(PanelWindowViewModel.IsAsking):
                var asking = ViewModel.IsAsking;
                DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => (asking ? KeepEditingButton : DoneButton).Focus(FocusState.Programmatic));
                break;
        }
    }

    /// <summary>Esc, or something that hides every dialog: only what the view model has ended closes.</summary>
    private void OnClosing(ContentDialog sender, ContentDialogClosingEventArgs args)
    {
        if (!ViewModel.IsOpen)
            return;
        if (!ViewModel.IsAsking)
            _page.Commit();
        args.Cancel = !ViewModel.Escape();
    }

    // A click takes the focus from a box, whose text arrives after the click: act once it has.
    private void OnDone(object sender, RoutedEventArgs e) => DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
    {
        if (ViewModel.Done())
            _dialog.Hide();
    });

    private void OnCancel(object sender, RoutedEventArgs e) => DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
    {
        ViewModel.Cancel();
        _dialog.Hide();
    });

    private void OnKeepEditing(object sender, RoutedEventArgs e) => ViewModel.KeepEditing();
}
