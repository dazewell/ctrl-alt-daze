using CtrlAltDaze.Editor.ViewModels.Inspector;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace CtrlAltDaze.Editor.Inspector; // not ".Windows": that name would hide Windows.* from everything here

/// <summary>Left of Done in the window of a way to start: Back, Remove, Test.</summary>
internal sealed partial class StartFooter : UserControl
{
    public StartFooter(StartViewModel start)
    {
        Start = start;
        InitializeComponent();
    }

    public StartViewModel Start { get; }

    public void Release() => Bindings.StopTracking();

    // A click takes the focus from a box, whose text arrives after the click: act once it has.
    private void Later(Action act) => DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => act());

    private void OnBack(object sender, RoutedEventArgs e) => Later(() => Start.BackCommand.Execute(null));

    private void OnRemove(object sender, RoutedEventArgs e) => Later(() => Start.RemoveCommand.Execute(null));

    private void OnTest(object sender, RoutedEventArgs e) => Later(() => Start.TestCommand.Execute(null));
}
