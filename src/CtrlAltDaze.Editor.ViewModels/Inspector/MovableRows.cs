namespace CtrlAltDaze.Editor.ViewModels.Inspector;

/// <summary>A row of a list whose order counts (a menu's flows, the keys to send): dragged by its handle or moved with Alt+Up/Down.</summary>
public interface IMovableRow
{
    int Index { get; }

    int Count { get; }

    /// <summary>What the row is called when it has moved.</summary>
    string Label { get; }

    /// <summary>Moves it up (less than 0) or down, as one undo step; returns where it is then.</summary>
    int Move(int by);

    void Remove();
}

/// <summary>Where the rows of a list stand while one of them is dragged: the order only changes when it is let go.</summary>
/// <param name="rows">Top and height of each row as the drag begins; heights may differ (a row with a problem is taller).</param>
/// <param name="from">The dragged row.</param>
public sealed class RowSlots(IReadOnlyList<(double Top, double Height)> rows, int from)
{
    private readonly double _step = rows[from].Height + (rows.Count > 1 ? rows[1].Top - rows[0].Top - rows[0].Height : 0);

    /// <summary>How far the row really goes: it stays within the list.</summary>
    public double Clamp(double by) => Math.Clamp(by, rows[0].Top - rows[from].Top, rows[^1].Top + rows[^1].Height - rows[from].Top - rows[from].Height);

    /// <summary>The place it has when let go there: it takes a row's place once its edge is past that row's middle.</summary>
    public int Target(double by)
    {
        var top = rows[from].Top + Clamp(by);
        var bottom = top + rows[from].Height;
        var to = from;
        while (by < 0 && to > 0 && top < Middle(to - 1))
            to--;
        // Only the way it goes: a tall row at the top still reaches below its own old middle.
        while (by > 0 && to < rows.Count - 1 && bottom > Middle(to + 1))
            to++;
        return to;
    }

    /// <summary>How far another row makes room while the dragged one is at <paramref name="to"/>.</summary>
    public double Room(int row, int to) => row > from && row <= to ? -_step : row < from && row >= to ? _step : 0;

    private double Middle(int row) => rows[row].Top + rows[row].Height / 2;
}
