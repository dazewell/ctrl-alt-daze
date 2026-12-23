using CtrlAltDaze.Core.Layout;
using CtrlAltDaze.Core.Model;

namespace CtrlAltDaze.Core.Tests;

/// <summary>D-184: the arrangement leaves room for the words on a line.</summary>
public class EdgeLabelsTests
{
    private static readonly Size Pill = new(232, 56);

    private static StepNode Step(string id, params string[] after) => new(id, "wait") { After = [.. after.Select(a => new Edge(a))] };

    private static Flow FlowOf(params Node[] nodes) => new("f", "F", [.. nodes]);

    private static LayoutOptions Labels(params (string From, string To, double Width)[] labels) => LayoutOptions.Default with
    {
        Shape = LayoutShape.LeftToRight,
        LabelWidth = (from, to, _) => labels.FirstOrDefault(l => l.From == from && l.To == to).Width,
    };

    private static double GapBetween(FlowArrangement a, string from, string to) => a.Find(to)!.Bounds.X - a.Find(from)!.Bounds.Right;

    [Theory]
    [InlineData(20, 64)]
    [InlineData(120, 160)]
    [InlineData(900, EdgeLabels.MaxWidth + 2 * EdgeLabels.Stub)]
    public void AGapGrowsToItsLongestLabelUpToTheLimit(double label, double gap)
    {
        var flow = FlowOf(Step("ask"), Step("a", "ask"), Step("b", "ask"), Step("c", "a"));

        var arrangement = FlowPlacement.Arrange(flow, _ => Pill, Labels(("ask", "a", 10), ("ask", "b", label)));

        Assert.Equal(gap, GapBetween(arrangement, "ask", "b"));
        Assert.Equal(64, GapBetween(arrangement, "a", "c")); // only the gap the label is in
    }

    [Fact]
    public void WrappedRowsStayAlignedWhenOneOfTheirGapsGrows()
    {
        var flow = FlowOf([Step("s0"), .. Enumerable.Range(1, 5).Select(i => Step($"s{i}", $"s{i - 1}"))]);

        var arrangement = FlowPlacement.Arrange(flow, _ => Pill, Labels(("s3", "s4", 120), ("s2", "s3", 170)) with { WrapAfter = 3 });

        Assert.Equal(160, GapBetween(arrangement, "s3", "s4"));
        Assert.Equal(64, GapBetween(arrangement, "s1", "s2"));
        for (var i = 0; i < 3; i++)
            Assert.Equal(arrangement.Find($"s{i}")!.Bounds.X, arrangement.Find($"s{i + 3}")!.Bounds.X);
    }

    [Fact]
    public void ANewStepBesideAPlacedOneLeavesRoomForItsLabel()
    {
        var placed = new Dictionary<string, Point> { ["ask"] = new(48, 48) };

        var arrangement = FlowPlacement.Arrange(FlowOf(Step("ask"), Step("a", "ask")), _ => Pill, Labels(("ask", "a", 120)) with { Placed = placed });

        Assert.Equal(160, GapBetween(arrangement, "ask", "a"));
    }

    /// <summary>Seen on ZenBoo (D-189): top to bottom, the line round a step had its words cut to "Wh…" beside that step.</summary>
    [Theory]
    [InlineData(LayoutLines.Curved)]
    [InlineData(LayoutLines.RightAngles)]
    public void TheLabelOfALineRoundAStepSitsInTheGapBetweenTheRows(LayoutLines lines)
    {
        var flow = FlowOf(Step("check"), Step("connect", "check"), Step("tell", "connect", "check"));
        var arrangement = FlowPlacement.Arrange(flow, _ => Pill, LayoutOptions.Default with { Lines = lines });
        var steps = arrangement.Boxes.Select(b => b.Bounds).ToList();
        var round = EdgeCurve.For(arrangement.Edges.Single(e => e is { From: "check", To: "tell" }), lines);
        Assert.NotNull(round.Lane);

        var spot = EdgeLabels.Spot(round, steps);

        Assert.Equal(round.Lane, spot.X);
        Assert.All(steps, r => Assert.True(spot.Y + 10 <= r.Y || spot.Y - 10 >= r.Bottom));
        Assert.Equal(EdgeLabels.MaxWidth, EdgeLabels.Fit(spot, steps, []));
        var direct = EdgeCurve.For(arrangement.Edges.Single(e => e is { From: "check", To: "connect" }), lines);
        Assert.Equal(direct.Midpoint, EdgeLabels.Spot(direct, steps)); // other lines keep theirs in the middle
    }

    [Fact]
    public void ALabelIsCutToTheRoomBetweenTheStepsAtItsHeight()
    {
        Rect left = new(0, 0, 100, 56), right = new(200, 40, 100, 56), below = new(110, 300, 100, 56);

        Assert.Equal(100 - 2 * EdgeLabels.Clearance, EdgeLabels.Fit(new(150, 48), [left, right, below], []));
        Assert.Equal(EdgeLabels.MaxWidth, EdgeLabels.Fit(new(150, 200), [left, right, below], []));
        Assert.Equal(EdgeLabels.MinWidth, EdgeLabels.Fit(new(105, 48), [left, right], []));
    }

    [Fact]
    public void LabelsSideBySideShareTheRoom()
    {
        Assert.Equal(128, EdgeLabels.Fit(new(0, 0), [], [new(132, 5), new(60, 40)]));
        Assert.Equal(EdgeLabels.MaxWidth, EdgeLabels.Fit(new(0, 0), [], [new(3, 15)])); // nearly above each other: nothing to share
    }
}
