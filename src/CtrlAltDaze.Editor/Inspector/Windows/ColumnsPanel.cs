using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace CtrlAltDaze.Editor.Inspector; // not ".Windows": that name would hide Windows.* from everything here

/// <summary>Equal columns, as many as fit; what is hidden takes no place, and a row is as tall as its tallest.</summary>
internal sealed partial class ColumnsPanel : Panel
{
    /// <summary>Columns at most.</summary>
    public int Most { get; set; } = 2;

    /// <summary>A column narrower than this makes it one fewer.</summary>
    public double Least { get; set; } = 300; // a DatePicker needs 296

    public double Spacing { get; set; } = 16;

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? Most * (Least + Spacing) - Spacing : availableSize.Width;
        var each = Each(width, out var columns);
        foreach (var child in Children)
            child.Measure(new Size(each, double.PositiveInfinity));
        var heights = Rows(columns).Select(row => row.Max(c => c.DesiredSize.Height)).ToList();
        return new Size(width, heights.Sum() + Spacing * Math.Max(0, heights.Count - 1));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var each = Each(finalSize.Width, out var columns);
        double top = 0;
        foreach (var row in Rows(columns))
        {
            var height = row.Max(c => c.DesiredSize.Height);
            for (var i = 0; i < row.Length; i++)
                row[i].Arrange(new Rect(i * (each + Spacing), top, each, height));
            top += height + Spacing;
        }
        return finalSize;
    }

    private double Each(double width, out int columns)
    {
        columns = Math.Clamp((int)((width + Spacing) / (Least + Spacing)), 1, Most);
        return Math.Max(0, (width - Spacing * (columns - 1)) / columns);
    }

    private IEnumerable<UIElement[]> Rows(int columns) => Children.Where(c => c.Visibility == Visibility.Visible).Chunk(columns);
}
