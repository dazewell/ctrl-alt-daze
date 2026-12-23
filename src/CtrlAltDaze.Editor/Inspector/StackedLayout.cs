using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace CtrlAltDaze.Editor.Inspector;

/// <summary>
/// A repeater's items one under another at their own heights, all of them always made (X-023). StackLayout keeps only
/// what is near the visible area, and RadioButtons loses its choice with a button that is let go.
/// </summary>
internal sealed partial class StackedLayout : NonVirtualizingLayout
{
    protected override Size MeasureOverride(NonVirtualizingLayoutContext context, Size availableSize)
    {
        double width = 0, height = 0;
        foreach (var child in context.Children)
        {
            child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
            width = Math.Max(width, child.DesiredSize.Width);
            height += child.DesiredSize.Height;
        }
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(NonVirtualizingLayoutContext context, Size finalSize)
    {
        double y = 0;
        foreach (var child in context.Children)
        {
            child.Arrange(new Rect(0, y, finalSize.Width, child.DesiredSize.Height));
            y += child.DesiredSize.Height;
        }
        return finalSize;
    }
}
