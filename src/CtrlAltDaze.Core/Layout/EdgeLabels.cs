using CtrlAltDaze.Core.Model;

namespace CtrlAltDaze.Core.Layout;

/// <summary>
/// Room for the words on a line ("If it fails", "Any other answer"; D-184), in DIP. The arrangement widens the gap
/// between two columns to its widest label (<see cref="Gap"/>); where it can't (steps placed by hand, the other shapes)
/// a label is cut to the room there is (<see cref="Fit"/>).
/// </summary>
public static class EdgeLabels
{
    /// <summary>The widest a label is drawn, its padding included; longer ones end in "…".</summary>
    public const double MaxWidth = 180;

    /// <summary>A label is never cut below this, even if it then touches a step.</summary>
    public const double MinWidth = 48;

    /// <summary>Line left visible on each side of a label in a widened gap, the arrowhead included.</summary>
    public const double Stub = 20;

    /// <summary>The least distance between a cut label and a step.</summary>
    public const double Clearance = 6;

    private const double Height = 20;

    /// <summary>The gap a line needs between its two columns; <paramref name="gap"/> when it has no label or a short one.</summary>
    public static double Gap(LayoutOptions options, double gap, string from, string to, EdgeWhen when)
    {
        ArgumentNullException.ThrowIfNull(options);
        var width = options.LabelWidth?.Invoke(from, to, when) ?? 0;
        return width <= 0 ? gap : Math.Max(gap, Math.Ceiling(Math.Min(width, MaxWidth)) + 2 * Stub);
    }

    /// <summary>
    /// Where a line's label goes: its middle, but on a lane that runs down beside <paramref name="steps"/> the gap
    /// between two of them nearest to that middle, since beside a step there is no room for words (D-189).
    /// </summary>
    public static Point Spot(EdgeCurve curve, IEnumerable<Rect> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        var middle = curve.Midpoint;
        if (curve.Lane is not { } x || !curve.LaneIsX)
            return middle;
        double lo = Math.Min(curve.Control1.Y, curve.Control2.Y), hi = Math.Max(curve.Control1.Y, curve.Control2.Y);
        const double reach = MaxWidth / 2 + Clearance;
        var beside = steps.Where(r => r.X < x + reach && r.Right > x - reach).OrderBy(r => r.Y).ToList();
        if (!beside.Any(r => r.Y < middle.Y + Height / 2 && r.Bottom > middle.Y - Height / 2))
            return middle;
        var best = middle;
        var bottom = double.NegativeInfinity;
        foreach (var r in beside)
        {
            var y = Math.Clamp((bottom + r.Y) / 2, lo, hi);
            if (y - Height / 2 >= bottom && y + Height / 2 <= r.Y && (best == middle || Math.Abs(y - middle.Y) < Math.Abs(best.Y - middle.Y)))
                best = new Point(x, y);
            bottom = Math.Max(bottom, r.Bottom);
        }
        return best;
    }

    /// <summary>
    /// How wide a label centred on <paramref name="at"/> may be without running over a step beside it or into the next
    /// label on its height (<paramref name="others"/>: the other labels' centres).
    /// </summary>
    public static double Fit(Point at, IEnumerable<Rect> steps, IEnumerable<Point> others)
    {
        ArgumentNullException.ThrowIfNull(steps);
        ArgumentNullException.ThrowIfNull(others);
        var half = MaxWidth / 2;
        foreach (var r in steps)
        {
            if (r.Y >= at.Y + Height / 2 || r.Bottom <= at.Y - Height / 2)
                continue;
            if (r.X >= at.X)
                half = Math.Min(half, r.X - at.X - Clearance);
            else if (r.Right <= at.X)
                half = Math.Min(half, at.X - r.Right - Clearance);
        }
        foreach (var other in others)
        {
            // Labels nearly above each other can't make room sideways; they are left as they are.
            var apart = Math.Abs(other.X - at.X);
            if (Math.Abs(other.Y - at.Y) < Height && apart >= MinWidth)
                half = Math.Min(half, (apart - 4) / 2);
        }
        return Math.Max(MinWidth, Math.Floor(2 * half));
    }
}
