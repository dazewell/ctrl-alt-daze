using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace CtrlAltDaze.Editor.Inspector; // not ".Windows": that name would hide Windows.* from everything here

/// <summary>
/// One row of a table. A child with a <c>Share</c> gets that part of what the others leave; a hidden one takes no place, so
/// rows and their header line up whichever columns show.
/// Public because XAML finds no setter for an attached property of an internal class, and the page then fails to load (X-026).
/// </summary>
public sealed partial class RowPanel : Panel
{
    public static readonly DependencyProperty ShareProperty =
        DependencyProperty.RegisterAttached("Share", typeof(double), typeof(RowPanel), new PropertyMetadata(0d));

    public double Spacing { get; set; } = 8;

    public static double GetShare(DependencyObject child) => (double)child.GetValue(ShareProperty);

    public static void SetShare(DependencyObject child, double value) => child.SetValue(ShareProperty, value);

    protected override Size MeasureOverride(Size availableSize)
    {
        var shown = Shown();
        foreach (var child in shown.Where(c => GetShare(c) <= 0))
            child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
        var width = double.IsInfinity(availableSize.Width) ? 480 : availableSize.Width;
        var part = Part(shown, width);
        foreach (var child in shown.Where(c => GetShare(c) > 0))
            child.Measure(new Size(part * GetShare(child), availableSize.Height));
        return new Size(width, shown.Count == 0 ? 0 : shown.Max(c => c.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var shown = Shown();
        var part = Part(shown, finalSize.Width);
        double left = 0;
        foreach (var child in shown)
        {
            var width = GetShare(child) is > 0 and var share ? part * share : child.DesiredSize.Width;
            child.Arrange(new Rect(left, 0, width, finalSize.Height));
            left += width + Spacing;
        }
        return finalSize;
    }

    private List<UIElement> Shown() => [.. Children.Where(c => c.Visibility == Visibility.Visible)];

    private double Part(List<UIElement> shown, double width)
    {
        var shares = shown.Sum(GetShare);
        var rest = width - Spacing * Math.Max(0, shown.Count - 1) - shown.Where(c => GetShare(c) <= 0).Sum(c => c.DesiredSize.Width);
        return shares <= 0 ? 0 : Math.Max(0, rest) / shares;
    }
}
