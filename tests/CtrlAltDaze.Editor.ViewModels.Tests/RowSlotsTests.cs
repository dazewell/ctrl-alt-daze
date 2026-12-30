using CtrlAltDaze.Editor.ViewModels.Inspector;

namespace CtrlAltDaze.Editor.ViewModels.Tests;

/// <summary>Dragging a row of the side panel (D-200).</summary>
public class RowSlotsTests
{
    // Four rows with 4 between them; the third is taller, as with a problem under it.
    private static readonly (double, double)[] Rows = [(0, 36), (40, 36), (80, 56), (140, 36)];

    [Theory]
    [InlineData(0, 10, 0)]
    [InlineData(0, 23, 1)] // its lower edge is past the middle of the next
    [InlineData(0, 73, 2)]
    [InlineData(0, 999, 3)]
    [InlineData(3, -20, 3)]
    [InlineData(3, -33, 2)]
    [InlineData(3, -999, 0)]
    [InlineData(1, -23, 0)]
    [InlineData(1, 0, 1)]
    public void ARowTakesAPlaceOnceItsEdgeIsPastTheMiddle(int from, double by, int to) => Assert.Equal(to, new RowSlots(Rows, from).Target(by));

    [Fact]
    public void ATallRowReachesBothEnds()
    {
        Assert.Equal(0, new RowSlots([(0, 36), (40, 100)], 1).Target(-40));
        Assert.Equal(1, new RowSlots([(0, 100), (104, 36)], 0).Target(40));
    }

    [Fact]
    public void ItStaysWithinTheList()
    {
        var slots = new RowSlots(Rows, 1);
        Assert.Equal(-40, slots.Clamp(-500));
        Assert.Equal(100, slots.Clamp(500));
        Assert.Equal(12, slots.Clamp(12));
    }

    [Fact]
    public void TheRowsItPassedMakeRoomForItsHeight()
    {
        Assert.Equal([0, -40, -40, 0], Enumerable.Range(0, 4).Select(i => new RowSlots(Rows, 0).Room(i, 2)));
        Assert.Equal([0, 60, 0, 0], Enumerable.Range(0, 4).Select(i => new RowSlots(Rows, 2).Room(i, 1)));
        Assert.All(Enumerable.Range(0, 4), i => Assert.Equal(0, new RowSlots(Rows, 2).Room(i, 2)));
    }
}
