using Olomoc.Solo;
using Xunit;

namespace Olomoc.Tests;

/// <summary>The line of sight (rulebook p.9): from any point of a base to any point of the other, cut only by obstructing terrain.</summary>
public class LineOfSightTests
{
    private const double R = 15;   // a 30 mm base

    // A rectangle of terrain: its corners, from (left, top) to (right, bottom).
    private static IReadOnlyList<Point> Box(double left, double top, double right, double bottom) =>
        [new(left, top), new(right, top), new(right, bottom), new(left, bottom)];

    private static (Point From, Point To)? Witness(Point a, Point b, params IReadOnlyList<Point>[] terrain) =>
        LineOfSight.Witness(a, R, b, R, terrain);

    // The line found: its ends on both bases, and it crosses none of the terrain.
    private static void AssertClear((Point From, Point To)? line, Point a, Point b, params IReadOnlyList<Point>[] terrain)
    {
        Assert.NotNull(line);
        var (from, to) = line.Value;
        Assert.True(Point.Distance(from, a) <= R + 1e-6);
        Assert.True(Point.Distance(to, b) <= R + 1e-6);
        Assert.All(terrain, t => Assert.True(LineOfSight.Clear(from, to, t)));
    }

    [Fact]
    public void NoTerrain_Sees_CentreToCentre()
    {
        var (a, b) = (new Point(50, 200), new Point(350, 200));
        Assert.Equal((a, b), Witness(a, b));
    }

    [Fact]
    public void AWallAcrossTheWhole_Hides()
    {
        var (a, b) = (new Point(50, 200), new Point(350, 200));
        Assert.Null(Witness(a, b, Box(190, 100, 210, 300)));
    }

    [Fact]
    public void AWallOverTheCentreLine_ButNotTheEdgesOfTheBases_Sees()
    {
        var (a, b) = (new Point(50, 200), new Point(350, 200));
        var wall = Box(190, 190, 210, 210);
        Assert.NotEqual((a, b), Witness(a, b, wall));
        AssertClear(Witness(a, b, wall), a, b, wall);
    }

    [Fact]
    public void Past_A_Corner_Only_Along_The_Edges_Of_The_Bases()
    {
        // The wall covers everything but the last 2 mm at the bottom of both bases: the line passes there.
        var (a, b) = (new Point(50, 200), new Point(350, 200));
        var wall = Box(190, 100, 210, 213);
        AssertClear(Witness(a, b, wall), a, b, wall);
        // Down to the bottom of the bases (and beyond): hidden.
        Assert.Null(Witness(a, b, Box(190, 100, 210, 216)));
    }

    [Fact]
    public void Through_A_Gap_Between_Two_Walls_Off_The_Centre_Line()
    {
        // Two walls leave a 4 mm gap, 10 mm above the centre line; the line slips through it.
        var (a, b) = (new Point(50, 200), new Point(350, 200));
        var (upper, lower) = (Box(190, 100, 210, 188), Box(190, 192, 210, 300));
        AssertClear(Witness(a, b, upper, lower), a, b, upper, lower);
    }

    [Fact]
    public void Slanted_Around_The_Corner_Of_A_Block()
    {
        // A block covers the straight way; the target, set aside, is seen past its corner, not straight on.
        var (a, b) = (new Point(50, 200), new Point(300, 120));
        var block = Box(120, 170, 220, 320);
        Assert.NotEqual((a, b), Witness(a, b, block));
        AssertClear(Witness(a, b, block), a, b, block);
        // Right behind it: hidden.
        Assert.Null(Witness(a, new Point(300, 250), Box(150, 150, 250, 350)));
    }

    [Fact]
    public void Grazing_An_Edge_Does_Not_Cut()
    {
        // The wall's bottom edge runs exactly along the line tangent to both bases' bottoms.
        var (a, b) = (new Point(50, 200), new Point(350, 200));
        Assert.NotNull(Witness(a, b, Box(190, 100, 210, 215)));
    }

    [Fact]
    public void FirstHit_Is_Where_The_Line_Meets_The_Nearest_Decor()
    {
        var (a, b) = (new Point(50, 200), new Point(350, 200));
        // Two walls on the way: the nearer one stops the line, at its near side.
        var hit = LineOfSight.FirstHit(a, b, [Box(250, 100, 270, 300), Box(190, 100, 210, 300)]);
        Assert.Equal(new Point(190, 200), hit);
        Assert.Null(LineOfSight.FirstHit(a, b, [Box(190, 100, 210, 150)]));
        // Starting inside a décor: right there.
        Assert.Equal(a, LineOfSight.FirstHit(a, b, [Box(40, 190, 60, 210)]));
    }

    [Fact]
    public void A_Line_Through_Two_Corners_Of_A_Box_Is_Cut()
    {
        // The diagonal of a square: it touches no side through, but goes inside.
        Assert.False(LineOfSight.Clear(new Point(0, 0), new Point(100, 100), Box(40, 40, 60, 60)));
        Assert.True(LineOfSight.Clear(new Point(0, 100), new Point(100, 100), Box(40, 40, 60, 60)));
    }

    [Fact]
    public void A_Concave_Piece_Hides_What_Is_In_Its_Recess_From_Behind()
    {
        // A U open downward; the target inside it, the viewer above: hidden.
        IReadOnlyList<Point> u = [new(150, 100), new(250, 100), new(250, 250), new(230, 250), new(230, 120), new(170, 120), new(170, 250), new(150, 250)];
        Assert.Null(LineOfSight.Witness(new Point(200, 40), R, new Point(200, 200), R, [u]));
        // From below, through its opening: seen.
        Assert.NotNull(LineOfSight.Witness(new Point(200, 380), R, new Point(200, 200), R, [u]));
    }
}
