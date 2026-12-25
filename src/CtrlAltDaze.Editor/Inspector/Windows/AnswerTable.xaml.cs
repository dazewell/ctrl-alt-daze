using CtrlAltDaze.Editor.ViewModels.Inspector;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using VirtualKey = Windows.System.VirtualKey;

namespace CtrlAltDaze.Editor.Inspector; // not ".Windows": that name would hide Windows.* from everything here

/// <summary>The one table of answers (D-197): words, what later steps get, what it runs; rows move by dragging or with Alt+Up/Down.</summary>
internal sealed partial class AnswerTable : UserControl
{
    private readonly Action<MenuFlyout, AnswerRowViewModel>? _fillRuns;
    private int _dragged = -1; // the row under the pointer that holds a handle; the handle itself stays where the drag began
    private bool _hasMoved;

    /// <param name="fillRuns">Fills the menu of "What it runs"; null where the table has no such column.</param>
    /// <param name="more">Stands beside "Add an answer".</param>
    public AnswerTable(AnswerTableViewModel table, Action<MenuFlyout, AnswerRowViewModel>? fillRuns = null, UIElement? more = null)
    {
        (Table, _fillRuns) = (table, fillRuns);
        InitializeComponent();
        MoreHost.Content = more;
        Table.Added += OnAdded;
    }

    public AnswerTableViewModel Table { get; }

    /// <summary>Takes what is typed in <paramref name="box"/>, if it is one of the table's.</summary>
    public static void Commit(TextBox box)
    {
        if (box.Tag is not AnswerRowViewModel row)
            return;
        if (box.Name == "GivesBox")
            row.Gives = box.Text;
        else
            row.Text = box.Text;
    }

    public void Release()
    {
        Table.Added -= OnAdded;
        Bindings.StopTracking();
    }

    private void OnBoxKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter)
            return;
        Commit((TextBox)sender);
        e.Handled = true;
    }

    // ---- Moving ----

    private void OnRowKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var alt = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Menu).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        if (!alt || e.Key is not (VirtualKey.Up or VirtualKey.Down) || sender is not FrameworkElement { Tag: AnswerRowViewModel { CanEdit: true } row })
            return;
        e.Handled = true;
        var focused = FocusManager.GetFocusedElement(XamlRoot) as Control;
        if (focused is TextBox box)
            Commit(box);
        Move(row, e.Key == VirtualKey.Up ? -1 : 1, focused?.Name);
    }

    /// <summary>Moves the row and takes the focus along, to the same box or button of its new place.</summary>
    private void Move(AnswerRowViewModel row, int by, string? control)
    {
        var to = Table.Move(row, by);
        if (to == row.Index)
            return;
        Focus(to, string.IsNullOrEmpty(control) ? MoveButtonName : control);
        // The focus lands on the same name, which says nothing about the place.
        var peer = FrameworkElementAutomationPeer.FromElement(RowsList) ?? FrameworkElementAutomationPeer.CreatePeerForElement(RowsList);
        peer?.RaiseNotificationEvent(AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.MostRecent,
            $"{Table.Rows[to].Text}, now {to + 1} of {Table.Rows.Count}", "AnswerMoved");
    }

    private const string MoveButtonName = "MoveButton";

    // A Button handles the pointer itself, so its events are only seen this way.
    private void OnHandleLoaded(object sender, RoutedEventArgs e)
    {
        var handle = (Button)sender;
        if (handle.GetValue(IsWiredProperty) is true)
            return;
        handle.SetValue(IsWiredProperty, true);
        handle.AddHandler(PointerPressedEvent, new PointerEventHandler(OnHandlePressed), true);
        handle.AddHandler(PointerMovedEvent, new PointerEventHandler(OnHandleMoved), true);
        handle.AddHandler(PointerReleasedEvent, new PointerEventHandler(OnHandleReleased), true);
        handle.AddHandler(PointerCaptureLostEvent, new PointerEventHandler(OnHandleReleased), true);
    }

    private static readonly DependencyProperty IsWiredProperty =
        DependencyProperty.RegisterAttached("IsWired", typeof(bool), typeof(AnswerTable), new PropertyMetadata(false));

    private void OnHandlePressed(object sender, PointerRoutedEventArgs e)
    {
        var handle = (Button)sender;
        if (handle.Tag is not AnswerRowViewModel row || !handle.CapturePointer(e.Pointer))
            return;
        _dragged = row.Index;
        _hasMoved = false;
    }

    /// <summary>The rows change places as the pointer passes them: what you see is the order you get.</summary>
    private void OnHandleMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_dragged < 0 || _dragged >= Table.Rows.Count)
            return;
        var to = RowAt(e.GetCurrentPoint(RowsList).Position.Y);
        if (to < 0 || to == _dragged)
            return;
        Table.Rows[_dragged].IsMoving = false;
        _dragged = Table.Move(Table.Rows[_dragged], to - _dragged);
        Table.Rows[_dragged].IsMoving = true;
        _hasMoved = true;
    }

    private void OnHandleReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_dragged < 0)
            return;
        if (_dragged < Table.Rows.Count)
            Table.Rows[_dragged].IsMoving = false;
        if (_hasMoved)
            Focus(_dragged, MoveButtonName);
        _dragged = -1;
        DispatcherQueue.TryEnqueue(() => _hasMoved = false); // the button's Click may come after this
    }

    /// <summary>The row at a height of the list; above and below it, the first and the last.</summary>
    private int RowAt(double y)
    {
        for (var i = 0; i < Table.Rows.Count; i++)
        {
            if (RowsList.ContainerFromIndex(i) is FrameworkElement row && y < row.TransformToVisual(RowsList).TransformPoint(default).Y + row.ActualHeight)
                return i;
        }
        return Table.Rows.Count - 1;
    }

    /// <summary>A click without a drag: the same two moves, for whoever can't drag and has no Alt key at hand.</summary>
    private void OnHandleClick(object sender, RoutedEventArgs e)
    {
        // A drag that ends on the handle clicks it too.
        if (_hasMoved || sender is not Button { Tag: AnswerRowViewModel row } handle)
            return;
        var menu = new MenuFlyout();
        foreach (var (text, key, by, can) in new[] { ("Move up", "Alt+Up", -1, row.Index > 0), ("Move down", "Alt+Down", 1, row.Index < Table.Rows.Count - 1) })
        {
            var item = new MenuFlyoutItem { Text = text, KeyboardAcceleratorTextOverride = key, IsEnabled = can };
            item.Click += (_, _) => Move(row, by, MoveButtonName);
            menu.Items.Add(item);
        }
        menu.ShowAt(handle);
    }

    // ---- The rest of a row ----

    private void OnRemove(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: AnswerRowViewModel row })
            return;
        Table.Remove(row);
        AddAnswerButton.Focus(FocusState.Programmatic); // the button that had it may be gone
    }

    private void OnRunsOpening(object? sender, object e)
    {
        if (sender is MenuFlyout { Target: FrameworkElement { Tag: AnswerRowViewModel row } } menu)
            _fillRuns?.Invoke(menu, row);
    }

    /// <summary>"Add an answer": its box gets the focus with the text selected, so typing replaces it.</summary>
    private void OnAdded(int index) => Focus(index, "WordsBox");

    private void Focus(int index, string name) => DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
    {
        if (RowsList.ContainerFromIndex(index) is not FrameworkElement row)
            return;
        row.UpdateLayout();
        row.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = true });
        if (Named(row, name) is not { } control || !control.Focus(FocusState.Keyboard))
            return;
        if (control is TextBox box)
            box.SelectAll();
    });

    private static Control? Named(DependencyObject parent, string name)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if ((child is Control control && control.Name == name ? control : Named(child, name)) is { } found)
                return found;
        }
        return null;
    }
}
