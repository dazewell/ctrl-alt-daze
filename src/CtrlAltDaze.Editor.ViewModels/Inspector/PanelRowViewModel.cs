using CommunityToolkit.Mvvm.ComponentModel;

namespace CtrlAltDaze.Editor.ViewModels.Inspector;

/// <summary>
/// A named row of the panel (D-194): what the settings behind it say now. Rows are always there, in one order; one that is as it
/// comes reads in secondary text, and a problem of what is behind it shows on it.
/// </summary>
public sealed partial class PanelRowViewModel(string glyph, string title) : ObservableObject
{
    [ObservableProperty]
    public partial string Glyph { get; private set; } = glyph;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AutomationName))]
    public partial string Title { get; private set; } = title;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AutomationName))]
    public partial string Value { get; private set; } = "";

    /// <summary>Nothing was set here: the row steps back.</summary>
    [ObservableProperty]
    public partial bool IsDefault { get; private set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem), nameof(AutomationName))]
    public partial string Problem { get; private set; } = "";

    public bool HasProblem => Problem.Length > 0;

    /// <summary>It works, but probably not as meant (<see cref="Core.Model.FlowClashes"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWarning), nameof(AutomationName))]
    public partial string Warning { get; private set; } = "";

    public bool HasWarning => Warning.Length > 0;

    /// <summary>Opened in place; stays as the user left it from step to step, so comparing steps takes no extra clicks.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>"If it fails: Stop the flow".</summary>
    public string AutomationName => $"{Title}: {Value}" + (HasProblem ? $". Problem: {Problem}" : "") + (HasWarning ? $". Warning: {Warning}" : "");

    internal void Show(string value, bool isDefault, string problem = "", string? title = null, string warning = "", string? glyph = null)
    {
        Glyph = glyph ?? Glyph;
        Title = title ?? Title;
        Value = value;
        IsDefault = isDefault;
        Problem = problem;
        Warning = warning;
    }
}
