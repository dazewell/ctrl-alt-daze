namespace CtrlAltDaze.Editor.ViewModels;

/// <summary>
/// Where the top of a flow's page puts its three parts: the name, Save and Cancel, and the commands. On one row the name and
/// the two buttons take what they need first, so a long name or large text would push the commands out of the window.
/// </summary>
public static class FlowHeaderLayout
{
    /// <summary>The "More options" button, which does not grow with the text size.</summary>
    public const double MoreWidth = 48;

    /// <summary>Run, with its icon and word, at 100% text.</summary>
    public const double RunWidth = 80;

    /// <summary>The least the commands need: Run and "More options", which holds what doesn't fit.</summary>
    public static double CommandsNeed(double textScale) => MoreWidth + RunWidth * Math.Max(1, textScale);

    /// <summary>True when the name gets a row of its own, above Save, Cancel and the commands.</summary>
    public static bool Wraps(double width, double name, double buttons, double spacing, double textScale) =>
        name + spacing + buttons + spacing + CommandsNeed(textScale) > width;
}
