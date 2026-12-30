using CtrlAltDaze.Editor.ViewModels.Inspector;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Panels = Microsoft.UI.Xaml.Controls.Canvas; // "Canvas" is a namespace here
using VirtualKey = Windows.System.VirtualKey;

namespace CtrlAltDaze.Editor.Inspector;

/// <summary>
/// Drags a row of the side panel by its handle (D-200). The rows only look moved until it is let go: here a change is an Undo step
/// at once and makes the rows anew, which would take the handle away from under the pointer. Escape puts the row back.
/// </summary>
internal sealed class RowDrag
{
    private const double Threshold = 4; // less is a click

    private static readonly DependencyProperty DragProperty =
        DependencyProperty.RegisterAttached("Drag", typeof(object), typeof(RowDrag), new PropertyMetadata(null));

    private readonly Button _handle;
    private readonly Action<ItemsControl, IMovableRow, int> _move;
    private ItemsControl? _list; // null = no drag
    private IMovableRow? _row;
    private FrameworkElement[] _rows = [];
    private RowSlots? _slots;
    private double _start;
    private int _to;
    private bool _hasMoved;

    private RowDrag(Button handle, Action<ItemsControl, IMovableRow, int> move) => (_handle, _move) = (handle, move);

    /// <summary>Makes <paramref name="handle"/> (its Tag is the row) drag, and offer the same moves on a click; again does nothing.</summary>
    public static void Wire(Button handle, Action<ItemsControl, IMovableRow, int> move)
    {
        if (Of(handle) is not null)
            return;
        var drag = new RowDrag(handle, move);
        handle.SetValue(DragProperty, drag);
        // A Button handles the pointer itself, so its events are only seen this way.
        handle.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(drag.OnPressed), true);
        handle.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(drag.OnMoved), true);
        handle.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, _) => drag.LetGo(keep: true)), true);
        handle.AddHandler(UIElement.PointerCanceledEvent, new PointerEventHandler((_, _) => drag.LetGo(keep: false)), true);
        handle.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler((_, _) => drag.LetGo(keep: true)), true);
        handle.PreviewKeyDown += drag.OnKeyDown;
        handle.Click += drag.OnClick;
    }

    public static RowDrag? Of(Button handle) => handle.GetValue(DragProperty) as RowDrag;

    /// <summary>A click without a drag: the same two moves, for whoever can't drag and has no Alt key at hand.</summary>
    public static void ShowMenu(FrameworkElement handle, int index, int count, Action<int> move)
    {
        var menu = new MenuFlyout();
        foreach (var (text, key, by, can) in new[] { ("Move up", "Alt+Up", -1, index > 0), ("Move down", "Alt+Down", 1, index < count - 1) })
        {
            var item = new MenuFlyoutItem { Text = text, KeyboardAcceleratorTextOverride = key, IsEnabled = can };
            item.Click += (_, _) => move(by);
            menu.Items.Add(item);
        }
        menu.ShowAt(handle);
    }

    /// <summary>Says the new place: the focus lands on a control of the same name, which doesn't.</summary>
    public static void Announce(ItemsControl list, string label, int index, int count)
    {
        var peer = FrameworkElementAutomationPeer.FromElement(list) ?? FrameworkElementAutomationPeer.CreatePeerForElement(list);
        peer?.RaiseNotificationEvent(AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.MostRecent, $"{label}, now {index + 1} of {count}", "RowMoved");
    }

    private void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!e.GetCurrentPoint(_handle).Properties.IsLeftButtonPressed || !_handle.CapturePointer(e.Pointer) || !Begin())
            return;
        _start = e.GetCurrentPoint(_list).Position.Y;
    }

    private void OnMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_list is not null)
            To(e.GetCurrentPoint(_list).Position.Y - _start);
    }

    /// <summary>Takes the rows' places; false when there is nothing to drag.</summary>
    internal bool Begin()
    {
        if (_list is not null || _handle.Tag is not IMovableRow row || InspectorPane.Ancestor<ItemsControl>(_handle) is not { } list)
            return false;
        var rows = Enumerable.Range(0, list.Items.Count).Select(i => list.ContainerFromIndex(i) as FrameworkElement).OfType<FrameworkElement>().ToArray();
        if (rows.Length < 2 || rows.Length != list.Items.Count || row.Index >= rows.Length)
            return false;
        (_list, _row, _rows, _to, _hasMoved) = (list, row, rows, row.Index, false);
        _slots = new RowSlots([.. rows.Select(r => ((double)r.ActualOffset.Y, r.ActualHeight))], row.Index);
        return true;
    }

    /// <summary>The row follows the pointer and the others make room: what you see is the order you get.</summary>
    internal void To(double by)
    {
        if (_list is null || _row is null || _slots is null || !_hasMoved && Math.Abs(by) < Threshold)
            return;
        _hasMoved = true;
        var to = _slots.Target(by);
        Panels.SetZIndex(_rows[_row.Index], 1);
        Shift(_rows[_row.Index], _slots.Clamp(by));
        if (to == _to)
            return;
        _to = to;
        for (var i = 0; i < _rows.Length; i++)
        {
            if (i != _row.Index)
                Shift(_rows[i], _slots.Room(i, to));
        }
        // The place it goes to comes into view, so a long menu can be crossed in one drag.
        var place = _rows[to];
        _list.StartBringIntoView(new BringIntoViewOptions { TargetRect = new(0, place.ActualOffset.Y, place.ActualWidth, place.ActualHeight) });
    }

    private void LetGo(bool keep)
    {
        End(keep);
        _handle.DispatcherQueue.TryEnqueue(() => _hasMoved = false); // the button's Click may come after this, also when Escape ended the drag
    }

    /// <summary>Puts the row at its new place, or back where it was.</summary>
    internal void End(bool keep)
    {
        if (_list is not { } list || _row is not { } row)
            return;
        var (rows, by) = (_rows, keep ? _to - row.Index : 0);
        (_list, _row, _rows, _slots) = (null, null, [], null);
        if (by == 0)
        {
            Reset(rows);
            return;
        }
        // Later: the rows are made anew, and the button is still busy with this very event.
        _handle.DispatcherQueue.TryEnqueue(() =>
        {
            // The rows are already where they go: nothing should slide or fade again.
            var panel = list.ItemsPanelRoot;
            var (own, around) = (list.ItemContainerTransitions, panel?.ChildrenTransitions);
            list.ItemContainerTransitions = null;
            if (panel is not null)
                panel.ChildrenTransitions = null;
            Reset(rows);
            // Something else may have changed the list, or closed it, in the meantime.
            if (_handle.IsLoaded && row.Index < list.Items.Count && Equals(list.Items[row.Index], row))
                _move(list, row, by);
            list.UpdateLayout();
            list.ItemContainerTransitions = own;
            if (panel is not null)
                panel.ChildrenTransitions = around;
        });
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (_list is null || e.Key != VirtualKey.Escape)
            return;
        End(keep: false);
        e.Handled = true;
    }

    private void OnClick(object sender, RoutedEventArgs e)
    {
        // A drag that ends on the handle clicks it too.
        if (!_hasMoved && _handle.Tag is IMovableRow row && InspectorPane.Ancestor<ItemsControl>(_handle) is { } list)
            ShowMenu(_handle, row.Index, row.Count, by => _move(list, row, by));
    }

    private static void Shift(FrameworkElement row, double by) => row.RenderTransform = new TranslateTransform { Y = by };

    private static void Reset(FrameworkElement[] rows)
    {
        foreach (var row in rows)
        {
            row.RenderTransform = null;
            Panels.SetZIndex(row, 0);
        }
    }
}
