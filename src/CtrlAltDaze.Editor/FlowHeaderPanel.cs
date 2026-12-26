using CtrlAltDaze.Editor.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace CtrlAltDaze.Editor;

/// <summary>
/// The top of a flow's page: name, Save and Cancel, commands, in that order. One row while the commands keep room for Run;
/// else the name goes above the rest (<see cref="FlowHeaderLayout"/>).
/// </summary>
internal sealed partial class FlowHeaderPanel : Panel
{
    private const double Spacing = 16, RowSpacing = 4;

    private readonly Windows.UI.ViewManagement.UISettings _settings = new();
    private bool _wraps;

    protected override Size MeasureOverride(Size availableSize)
    {
        var (name, buttons, commands) = (Children[0], Children[1], Children[2]);
        var unbounded = new Size(double.PositiveInfinity, double.PositiveInfinity);
        name.Measure(unbounded);
        buttons.Measure(unbounded);
        var width = availableSize.Width;
        _wraps = FlowHeaderLayout.Wraps(width, name.DesiredSize.Width, buttons.DesiredSize.Width, Spacing, _settings.TextScaleFactor);
        if (_wraps)
            name.Measure(new Size(width, double.PositiveInfinity)); // a name longer than the row is cut there, not pushed on
        var taken = buttons.DesiredSize.Width + Spacing + (_wraps ? 0 : name.DesiredSize.Width + Spacing);
        commands.Measure(new Size(Math.Max(0, width - taken), double.PositiveInfinity));
        var row = Math.Max(buttons.DesiredSize.Height, commands.DesiredSize.Height);
        var height = _wraps ? name.DesiredSize.Height + RowSpacing + row : Math.Max(name.DesiredSize.Height, row);
        return new Size(double.IsInfinity(width) ? taken + commands.DesiredSize.Width : width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (name, buttons, commands) = (Children[0], Children[1], Children[2]);
        var top = _wraps ? name.DesiredSize.Height + RowSpacing : 0;
        var left = _wraps ? 0 : name.DesiredSize.Width + Spacing;
        name.Arrange(new Rect(0, 0, _wraps ? finalSize.Width : name.DesiredSize.Width, _wraps ? name.DesiredSize.Height : finalSize.Height));
        var row = Math.Max(0, finalSize.Height - top);
        buttons.Arrange(new Rect(left, top, buttons.DesiredSize.Width, row));
        left += buttons.DesiredSize.Width + Spacing;
        commands.Arrange(new Rect(left, top, Math.Max(0, finalSize.Width - left), row));
        return finalSize;
    }
}
