using Olomoc.Online;
using Xunit;
using static Olomoc.Online.TableGeometry;

namespace Olomoc.Tests;

/// <summary>Cogs' bases and movement templates kept off the objectives (TableGeometry, js/table.js).</summary>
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

    [Fact]
    public void A_cog_dropped_on_another_touches_it()
    {
        var at = ClearBase(205, 200, 15, [new Disc(200, 200, 15)]);
        Assert.Equal((230, 200), (Math.Round(at.X, 3), Math.Round(at.Y, 3)));
    }
}
