namespace CtrlAltDaze.Editor.ViewModels.Inspector;

// "Open larger" (D-194, D-198): a setting of several lines in a window of its own, with the values it can use beside it.
public sealed partial class InspectorViewModel
{
    /// <summary>Opens the window of one of the panel's settings; null when it isn't on the panel or nothing can be edited now.</summary>
    public PanelWindowViewModel? OpenText(ParamFieldViewModel field)
    {
        ArgumentNullException.ThrowIfNull(field);
        if (Window is not null || !field.OpensLarger || !Fields.Contains(field) || NodeId is not { } id || !_canvas.BeginWindow())
            return null;
        return Window = new(_canvas, Glyph, field.Title, NameOf(id), () => true, () => false, _ => Window = null);
    }
}
