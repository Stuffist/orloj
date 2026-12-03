using Olomoc.Online;
using Xunit;
using static Olomoc.Online.TableGeometry;

namespace Olomoc.Tests;

/// <summary>Cogs' bases and movement templates kept off the objectives, and with the objectives on the mat (TableGeometry, js/table.js).</summary>
public class TableGeometryTests
{
    private static readonly Disc Objective = new(200, 200, 15);       // a 30 mm objective

    private static double Distance((double X, double Y) a, (double X, double Y) b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));

    [Fact]
    public void A_base_over_an_objective_is_pushed_out_to_touch_it()
    {
        var at = ClearBase(210, 200, 15, [Objective]);
        Assert.Equal(30, Distance(at, (200, 200)), 3);
        Assert.Equal(200, at.Y, 3);                                       // along the line from the objective's centre
        Assert.Equal((200, 170), ClearBase(200, 200, 15, [Objective]));   // right on its centre: pushed up
        Assert.Equal((240, 200), ClearBase(240, 200, 15, [Objective]));   // clear of it: where it is
        Assert.Equal((229.95, 200), ClearBase(229.95, 200, 15, [Objective]));   // touching (rounded): where it is
    }

    [Fact]
    public void A_base_between_two_objectives_ends_clear_of_both()
    {
        Disc[] two = [Objective, new(250, 200, 15)];
        var at = ClearBase(225, 205, 15, two);
        Assert.All(two, o => Assert.True(Distance(at, (o.X, o.Y)) >= o.R + 15 - Tolerance));
    }

    [Fact]
    public void A_template_over_an_objective_slides_off_without_turning()
    {
        // The move template upright (rotation 0) across the objective, its axis 5 mm to the left.
        const double length = 152.4, width = 25.4;
        var at = ClearCapsule(195, 200, 0, length, width, [Objective]);
        Assert.Equal(200 - 15 - width / 2, at.X, 3);                      // pushed left, touching
        Assert.Equal(200, at.Y, 3);
        // Turned a quarter, its end on the objective: pushed along its axis.
        var end = ClearCapsule(200 - length / 2, 200, 90, length, width, [Objective]);
        Assert.Equal(200 - 15 - length / 2, end.X, 3);
        // Clear of it: where it is.
        Assert.Equal((150, 200), ClearCapsule(150, 200, 0, length, width, [Objective]));
    }

    [Fact]
    public void Objectives_stop_miniatures_and_templates_miniatures_stop_each_other()
    {
        TablePiece Piece(PieceKind kind, string @ref) => new() { Kind = kind, Ref = @ref };
        var (objective, colored, cog, rogue, gargoyle, template, gear, polisec) = (Piece(PieceKind.Marker, "objective"),
            Piece(PieceKind.Marker, "objective-p2"), Piece(PieceKind.Cog, "1R01"), Piece(PieceKind.Marker, "rogue"),
            Piece(PieceKind.Marker, "gargoyle"), Piece(PieceKind.Template, "move"), Piece(PieceKind.Equipment, "E01"), Piece(PieceKind.Marker, "polisec"));
        bool Stops(TablePiece moved, TablePiece other) => Blocks(moved.Kind, moved.Ref, other);

        // Objectives: for the miniatures (cogs, hostiles) and the templates.
        Assert.All([cog, rogue, gargoyle, template], p => Assert.True(Stops(p, objective) && Stops(p, colored)));
        // Miniatures: for one another (hostiles included); templates stop miniatures, not the other way
        // round (a template is laid against them: its magnet).
        Assert.True(Stops(cog, Piece(PieceKind.Cog, "2R08")));
        Assert.True(Stops(cog, rogue) && Stops(rogue, cog) && Stops(gargoyle, rogue));
        Assert.True(Stops(cog, template) && Stops(rogue, template));
        Assert.False(Stops(template, cog) || Stops(template, Piece(PieceKind.Template, "push")));
        // Free: equipment tokens, other markers, objectives themselves; over them, nothing is stopped.
        Assert.All([gear, polisec, objective], p => Assert.False(Stops(p, objective) || Stops(p, cog) || Stops(p, template)));
        Assert.False(Stops(cog, gear) || Stops(cog, polisec));
    }

    [Fact]
    public void A_cog_never_ends_over_a_template_even_pushed_by_another_cog()
    {
        // The move template upright, its axis on x = 200, from y = 136.2 to 263.8 (ends of the segment).
        var template = new Capsule(200, 200, 0, 152.4, 25.4);
        double Gap((double X, double Y) p) => Math.Abs(p.X - 200) - 12.7 - 15;          // along the template's side
        // Dropped over it: out by its closest side.
        var over = ClearBase(205, 200, 15, [], [template]);
        Assert.Equal((227.7, 200), (Math.Round(over.X, 3), Math.Round(over.Y, 3)));
        // Against its side (its magnet), where another cog already is: slides along the side, touching both.
        var cog = new Disc(227.7, 200, 15);
        var wedged = ClearBase(226, 205, 15, [cog], [template]);
        Assert.InRange(Gap(wedged), -Tolerance, Tolerance);
        Assert.InRange(Distance(wedged, (cog.X, cog.Y)), 30 - Tolerance, 30 + Tolerance);
        Assert.True(wedged.Y > 200);                                                      // on the side it came from
    }

    // ---- The mat's edges ----

    private const double Mat = TableManifest.BoardSize;

    [Fact]
    public void Miniatures_templates_and_objectives_stay_whole_on_the_mat()
    {
        TablePiece Piece(PieceKind kind, string @ref) => new() { Kind = kind, Ref = @ref };
        Assert.All([Piece(PieceKind.Cog, "1R01"), Piece(PieceKind.Marker, "rogue"), Piece(PieceKind.Template, "move"), Piece(PieceKind.Marker, "objective-p1")],
            p => Assert.True(IsKeptOn(p.Kind, p.Ref)));
        Assert.All([Piece(PieceKind.Marker, "polisec"), Piece(PieceKind.Equipment, "E01"), Piece(PieceKind.Terrain, "caisse-1")],
            p => Assert.False(IsKeptOn(p.Kind, p.Ref)));

        // A base sticking out: brought back against the edge; in a corner, against both.
        Assert.Equal((15, 200), ClearBase(5, 200, 15, [], mat: Mat));
        Assert.Equal((15, Mat - 15), ClearBase(-30, Mat + 30, 15, [], mat: Mat));
        Assert.Equal((100, 200), ClearBase(100, 200, 15, [], mat: Mat));                 // on it: where it is
        // Between the edge and an objective: touching, clear of both.
        var wedged = ClearBase(10, 205, 15, [new Disc(40, 200, 15)], mat: Mat);
        Assert.True(wedged.X >= 15 - Tolerance);
        Assert.True(Distance(wedged, (40, 200)) >= 30 - Tolerance);
        // A template: its ends within the edges, unturned.
        Assert.Equal((76.2, 200), ClearCapsule(10, 200, 90, 152.4, 25.4, [], Mat));
        Assert.Equal((12.7, 76.2), ClearCapsule(0, 0, 0, 152.4, 25.4, [], Mat));
        // An objective: onto the mat.
        Assert.Equal((Mat - 15, 15), OnMat(Mat + 3, 5, 15, Mat));
    }

    // ---- Terrain ----

    // A 100 × 100 mm block from (100, 100) to (200, 200), and an L: that block without its top-right quarter.
    private static readonly IReadOnlyList<(double X, double Y)> Block = [(100, 100), (200, 100), (200, 200), (100, 200)];
    private static readonly IReadOnlyList<(double X, double Y)> Ell = [(100, 100), (150, 100), (150, 150), (200, 150), (200, 200), (100, 200)];

    private static (double X, double Y) Round((double X, double Y) p) => (Math.Round(p.X, 3), Math.Round(p.Y, 3));

    [Fact]
    public void A_cog_never_ends_on_terrain_pushed_out_by_its_closest_side()
    {
        // Deep inside, nearer the right side: out on the right, touching it.
        Assert.Equal((215, 160), Round(ClearBase(190, 160, 15, [], null, [Block])));
        // Overlapping its top side from outside: up against it.
        Assert.Equal((150, 85), Round(ClearBase(150, 95, 15, [], null, [Block])));
        // Clear of it, or touching it: where it is.
        Assert.Equal((150, 80), ClearBase(150, 80, 15, [], null, [Block]));
        Assert.Equal((150, 85), ClearBase(150, 85, 15, [], null, [Block]));
    }

    [Fact]
    public void A_cog_fits_in_a_recess_of_terrain_touching_both_sides()
    {
        // In the L's empty corner, too close to its inner corner: against both inner sides.
        Assert.Equal((165, 135), Round(ClearBase(160, 140, 15, [], null, [Ell])));
        // Against the terrain and a cog: touching both, overlapping neither.
        var cog = new Disc(240, 160, 15);
        var at = ClearBase(212, 165, 15, [cog], null, [Block]);
        Assert.InRange(at.X, 215 - Tolerance, 215 + Tolerance);
        Assert.InRange(Distance(at, (cog.X, cog.Y)), 30 - Tolerance, 30 + Tolerance);
    }

    [Fact]
    public void Terrain_turns_with_its_piece_and_zones_are_not_solid()
    {
        // A 20 × 10 outline turned a quarter clockwise (y down): lengthwise along y.
        var turned = Place([[-10, -5], [10, -5], [10, 5], [-10, 5]], 100, 100, 90);
        Assert.Equal([(105, 90), (105, 110), (95, 110), (95, 90)], turned.Select(Round));
        TablePiece Terrain(string id) => new() { Kind = PieceKind.Terrain, Ref = id };
        Assert.True(Blocks(PieceKind.Cog, "1R01", Terrain("cuve-1")) && Blocks(PieceKind.Marker, "rogue", Terrain("bunker")));
        Assert.False(Blocks(PieceKind.Cog, "1R01", Terrain("zone-de-fiel-1")) || Blocks(PieceKind.Cog, "1R01", Terrain("zone-hostile")));
        Assert.False(Blocks(PieceKind.Template, "move", Terrain("cuve-1")) || Blocks(PieceKind.Equipment, "E01", Terrain("cuve-1")));
    }

    [Fact]
    public void Every_solid_terrain_has_an_outline_drawn_within_its_image()
    {
        foreach (var t in OnlineTestGame.Manifest.Value.Terrain.Where(t => IsSolid(PieceKind.Terrain, t.Id)))
        {
            Assert.True(t.Outline is { Count: >= 3 }, t.Id);
            Assert.All(t.Outline!, p => Assert.True(Math.Abs(p[0]) <= t.Width / 2 + 0.1 && Math.Abs(p[1]) <= t.Height / 2 + 0.1, $"{t.Id}: {p[0]}, {p[1]}"));
        }
    }
}
