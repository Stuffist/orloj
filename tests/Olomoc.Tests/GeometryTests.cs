using Olomoc.Online;
using Olomoc.Solo;
using Xunit;
using static Olomoc.Online.TableGeometry;

namespace Olomoc.Tests;

/// <summary>
/// The table's geometry: line of sight (rulebook p.9), the ranged attack (p.23, p.12, p.18), pieces kept
/// off the objectives, templates, terrain and the mat's edges (TableGeometry, js/table.js).
/// </summary>
public class GeometryTests
{
    private const double R = 15;                       // a 30 mm base
    private const double Inch = TableManifest.MmPerInch;

    // A rectangle of terrain: its corners, from (left, top) to (right, bottom).
    private static IReadOnlyList<Point> Box(double left, double top, double right, double bottom) =>
        [new(left, top), new(right, top), new(right, bottom), new(left, bottom)];

    private static double Distance((double X, double Y) a, (double X, double Y) b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));

    // ---- Line of sight ----

    private static readonly (Point A, Point B) Facing = (new(50, 200), new(350, 200));

    private static (Point From, Point To)? Witness(Point a, Point b, params IReadOnlyList<Point>[] terrain) => LineOfSight.Witness(a, R, b, R, terrain);

    // A line found: its ends on both bases, crossing none of the terrain.
    private static void AssertSeen(Point a, Point b, params IReadOnlyList<Point>[] terrain)
    {
        var line = Witness(a, b, terrain);
        Assert.NotNull(line);
        var (from, to) = line.Value;
        Assert.True(Point.Distance(from, a) <= R + 1e-6 && Point.Distance(to, b) <= R + 1e-6);
        Assert.All(terrain, t => Assert.True(LineOfSight.Clear(from, to, t)));
    }

    [Fact]
    public void Sight_from_any_point_of_a_base_to_any_point_of_the_other()
    {
        var (a, b) = Facing;
        Assert.Equal((a, b), Witness(a, b));                                    // nothing between: centre to centre
        Assert.Null(Witness(a, b, Box(190, 100, 210, 300)));                    // a wall across the whole
        AssertSeen(a, b, Box(190, 190, 210, 210));                              // over the centre line only
        AssertSeen(a, b, Box(190, 100, 210, 213));                              // all but the last 2 mm of the bases
        Assert.Null(Witness(a, b, Box(190, 100, 210, 216)));
        Assert.NotNull(Witness(a, b, Box(190, 100, 210, 215)));                 // grazing an edge does not cut
        AssertSeen(a, b, Box(190, 100, 210, 188), Box(190, 192, 210, 300));     // through a gap off the centre line
        Assert.False(LineOfSight.Clear(new Point(0, 0), new Point(100, 100), Box(40, 40, 60, 60)));      // through two corners: inside

        // Slanted, past the corner of a block; right behind it, hidden.
        AssertSeen(a, new Point(300, 120), Box(120, 170, 220, 320));
        Assert.Null(Witness(a, new Point(300, 250), Box(150, 150, 250, 350)));
        // A concave piece hides what is in its recess from behind, not through its opening.
        IReadOnlyList<Point> u = [new(150, 100), new(250, 100), new(250, 250), new(230, 250), new(230, 120), new(170, 120), new(170, 250), new(150, 250)];
        Assert.Null(Witness(new Point(200, 40), new Point(200, 200), u));
        Assert.NotNull(Witness(new Point(200, 380), new Point(200, 200), u));
    }

    // ---- Shooting ----

    private static ShotBase Cog(int id, int seat, double x, double y, bool stunned = false, string? cog = null, params string[] equipment) =>
        new(id, new Point(x, y), R, seat, cog ?? $"C{id}", equipment, stunned);

    private static ShotBase Hostile(int id, double x, double y) => new(id, new Point(x, y), R, null);

    private static ShotOf Of(ShotBase shooter, IReadOnlyList<ShotBase> others, IReadOnlyList<IReadOnlyList<Point>>? blocking = null,
        IReadOnlyList<IReadOnlyList<Point>>? solid = null, IReadOnlyList<ShotMarker>? markers = null, ShotContext? context = null) =>
        Shooting.Of(shooter, others, blocking ?? [], solid ?? blocking ?? [], markers ?? [], context ?? new ShotContext(5));

    private static ShotTarget T(ShotOf shot, int id) => shot.Targets.Single(t => t.Base.PieceId == id);

    // The shooter (seat 0) at the left of the mat; the others to its right.
    private static readonly ShotBase Me = Cog(1, 0, 50, 200);

    [Fact]
    public void The_target_the_closest_free_adverse_in_sight()
    {
        var shot = Of(Me, [Cog(2, 0, 100, 200), Cog(3, 1, 150, 230), Cog(4, 1, 300, 200)]);
        Assert.Empty(shot.Blocks);
        Assert.Equal((false, null), (T(shot, 2).Adverse, T(shot, 2).Rank));       // an ally: never a target
        Assert.Equal((1, 2), (T(shot, 3).Rank, T(shot, 4).Rank));
        shot = Of(Me, [Cog(3, 1, 150, 200), Cog(4, 1, 50, 300)]);
        Assert.Equal((1, 1), (T(shot, 3).Rank, T(shot, 4).Rank));                 // the same distance, the same rank

        // A nearer one engaged (within 1″ of an ally of the shooter) is skipped, unless that ally is stunned.
        shot = Of(Me, [Cog(3, 1, 150, 200), Cog(4, 1, 300, 200), Cog(5, 0, 150, 245)]);
        Assert.Equal((true, null, 1), (T(shot, 3).Engaged, T(shot, 3).Rank, T(shot, 4).Rank));
        Assert.Equal(1, T(Of(Me, [Cog(3, 1, 150, 200), Cog(5, 0, 150, 245, stunned: true)]), 3).Rank);
        // A nearer one hidden is skipped.
        shot = Of(Me, [Cog(3, 1, 150, 200), Cog(4, 1, 50, 350)], [Box(95, 100, 105, 300)]);
        Assert.Equal((false, null, 1), (T(shot, 3).Seen, T(shot, 3).Rank, T(shot, 4).Rank));

        // A hostile: a target for both sides, targeting every cog, not the other hostiles.
        Assert.Equal(1, T(Of(Me, [Hostile(9, 200, 200)]), 9).Rank);
        shot = Of(Hostile(9, 200, 200), [Cog(1, 0, 50, 200), Cog(2, 1, 350, 200), Hostile(8, 200, 350)]);
        Assert.Equal((true, true, false), (T(shot, 1).Adverse, T(shot, 2).Adverse, T(shot, 8).Adverse));
    }

    [Fact]
    public void Cover_long_range_and_the_cards_changing_the_shot()
    {
        // Cover: touching solid terrain.
        var covered = T(Of(Me, [Cog(3, 1, 200, 200)], blocking: [], solid: [Box(215, 150, 240, 250)]), 3);
        Assert.Equal((true, 1 + 2), (covered.Cover, covered.Malus));                 // and beyond 4″
        Assert.False(T(Of(Me, [Cog(3, 1, 200, 200)], blocking: [], solid: [Box(220, 150, 240, 250)]), 3).Cover);
        // Long range: beyond 4″, not at 4″.
        var at4 = T(Of(Me, [Cog(3, 1, 50 + 2 * R + 4 * Inch, 200)]), 3);
        var beyond = T(Of(Me, [Cog(3, 1, 50 + 2 * R + 4.2 * Inch, 200)]), 3);
        Assert.Equal((false, 5, true, 3), (at4.LongRange, at4.Final, beyond.LongRange, beyond.Final));

        // Lumen on an ally near the target cancels long range; not on the shooter.
        var target = Cog(3, 1, 300, 200);
        var lit = T(Of(Me, [target, Cog(5, 0, 300, 260, cog: "L", equipment: Shooting.Lumen)]), 3);
        Assert.Equal((true, 0), (lit.Lumen, lit.Malus));
        Assert.False(T(Of(Cog(1, 0, 50, 200, equipment: Shooting.Lumen), [target]), 3).Lumen);
        // Camouflage on the target; smoke on the bearer and within 2″ of it.
        var shot = Of(Me, [Cog(3, 1, 150, 200, equipment: Shooting.Camouflage), Cog(4, 1, 150, 300), Cog(6, 1, 300, 300, equipment: Shooting.Smoke)]);
        Assert.Equal((true, 4, false), (T(shot, 3).Camouflage, T(shot, 3).Final, T(shot, 3).Smoke));
        Assert.Equal((true, false), (T(shot, 6).Smoke, T(shot, 4).Smoke));
        Assert.True(T(Of(Me, [Cog(4, 1, 150, 300), Cog(6, 1, 150, 350, equipment: Shooting.Smoke)]), 4).Smoke);
    }

    [Fact]
    public void Engagements_of_the_whole_Block()
    {
        // Engaged both ways within 1″, without sight; a stunned rouage engaged but engaging no one; an ally
        // never; hostiles not one another; two rouages touching the same objective, however far apart.
        List<ShotBase> all = [Cog(1, 0, 50, 200), Cog(2, 1, 50, 245), Cog(3, 0, 300, 200, stunned: true), Cog(4, 1, 300, 245),
            Cog(5, 0, 50, 320), Hostile(8, 200, 50), Hostile(9, 200, 95), Cog(6, 0, 300, 350), Cog(7, 1, 300, 410)];
        var engaged = Shooting.Engagements(all, [new ShotMarker(new Point(300, 380), 15)]).ToDictionary(e => e.Base.PieceId, e => e.By.Select(b => b.PieceId));
        Assert.Equal([1, 2, 3, 6, 7], engaged.Keys.Order());
        Assert.Equal([2], engaged[1]);
        Assert.Equal([1], engaged[2]);
        Assert.Equal([4], engaged[3]);
        Assert.Equal([7], engaged[6]);
    }

    [Fact]
    public void The_shooters_Tir_and_what_stops_it()
    {
        Assert.Equal(5, Of(Cog(1, 0, 50, 200, equipment: Shooting.Rifle), [], context: new ShotContext(2)).Tir);
        var oskar = Cog(1, 0, 50, 200, cog: Shooting.Oskar);
        var shot = Of(oskar, [], context: new ShotContext(4, OskarSlot: 3));
        Assert.Equal((7, 3), (shot.Tir, shot.Oskar));
        Assert.Equal(4, Of(oskar, [], context: new ShotContext(4)).Tir);
        Assert.Null(Of(Hostile(9, 200, 200), []).Tir);                                // its profile: a card image

        // Engaged: by a cog within 1″, or both touching the same objective.
        var engaged = Of(Me, [Cog(3, 1, 50, 245), Cog(4, 1, 300, 200)]);
        Assert.Contains(ShotBlock.Engaged, engaged.Blocks);
        Assert.Equal(3, Assert.Single(engaged.EngagedBy).PieceId);
        Assert.Contains(ShotBlock.Engaged, Of(Me, [Cog(3, 1, 50, 260)], markers: [new ShotMarker(new Point(50, 230), 15)]).Blocks);
        Assert.Empty(Of(Me, [Cog(3, 1, 50, 260)]).Blocks);

        Assert.Contains(ShotBlock.NoTir, Of(Me, [], context: new ShotContext(0)).Blocks);
        Assert.Contains(ShotBlock.Stunned, Of(Cog(1, 0, 50, 200, stunned: true), []).Blocks);
        Assert.Contains(ShotBlock.TrameNoire, Of(Me, [], context: new ShotContext(5, TrameNoire: true)).Blocks);
        Assert.DoesNotContain(ShotBlock.TrameNoire, Of(Hostile(9, 50, 200), [], context: new ShotContext(null, TrameNoire: true)).Blocks);
    }

    // ---- Pieces kept apart ----

    private static readonly Disc Objective = new(200, 200, 15);       // a 30 mm objective
    private const double Mat = TableManifest.BoardSize;
    private const double Length = 152.4, Width = 25.4;               // the move template
    private static readonly IReadOnlyList<(double X, double Y)> Block = [(100, 100), (200, 100), (200, 200), (100, 200)];
    private static readonly IReadOnlyList<(double X, double Y)> Ell = [(100, 100), (150, 100), (150, 150), (200, 150), (200, 200), (100, 200)];

    private static (double X, double Y) Round((double X, double Y) p) => (Math.Round(p.X, 3), Math.Round(p.Y, 3));

    [Fact]
    public void Bases_and_templates_pushed_off_what_they_overlap_to_touch_it()
    {
        // A base over an objective: out along the line from its centre, touching; clear or touching: where it is.
        var at = ClearBase(210, 200, 15, [Objective]);
        Assert.Equal(30, Distance(at, (200, 200)), 3);
        Assert.Equal(200, at.Y, 3);
        Assert.Equal((200, 170), ClearBase(200, 200, 15, [Objective]));
        Assert.Equal((229.95, 200), ClearBase(229.95, 200, 15, [Objective]));
        Disc[] two = [Objective, new(250, 200, 15)];
        Assert.All(two, o => Assert.True(Distance(ClearBase(225, 205, 15, two), (o.X, o.Y)) >= o.R + 15 - Tolerance));

        // A template slides off an objective without turning.
        var slid = ClearCapsule(195, 200, 0, Length, Width, [Objective]);
        Assert.Equal(200 - 15 - Width / 2, slid.X, 3);
        Assert.Equal(200, slid.Y, 3);
        Assert.Equal(200 - 15 - Length / 2, ClearCapsule(200 - Length / 2, 200, 90, Length, Width, [Objective]).X, 3);

        // A cog over a template: out by its closest side; wedged against another cog, along the side touching both.
        var template = new Capsule(200, 200, 0, Length, Width);
        Assert.Equal((227.7, 200), Round(ClearBase(205, 200, 15, [], [template])));
        var wedged = ClearBase(226, 205, 15, [new Disc(227.7, 200, 15)], [template]);
        Assert.InRange(Math.Abs(wedged.X - 200) - 12.7 - 15, -Tolerance, Tolerance);
        Assert.InRange(Distance(wedged, (227.7, 200)), 30 - Tolerance, 30 + Tolerance);

        // Terrain: out by its closest side, into a recess touching both sides.
        Assert.Equal((215, 160), Round(ClearBase(190, 160, 15, [], null, [Block])));
        Assert.Equal((150, 85), Round(ClearBase(150, 95, 15, [], null, [Block])));
        Assert.Equal((165, 135), Round(ClearBase(160, 140, 15, [], null, [Ell])));

        // The mat's edges: against the edge, in a corner against both; templates and objectives onto it.
        Assert.Equal((15, 200), ClearBase(5, 200, 15, [], mat: Mat));
        Assert.Equal((15, Mat - 15), ClearBase(-30, Mat + 30, 15, [], mat: Mat));
        Assert.Equal((76.2, 200), ClearCapsule(10, 200, 90, Length, Width, [], Mat));
        Assert.Equal((Mat - 15, 15), OnMat(Mat + 3, 5, 15, Mat));
    }

    [Fact]
    public void What_stops_what_and_what_stays_on_the_mat()
    {
        TablePiece Piece(PieceKind kind, string @ref) => new() { Kind = kind, Ref = @ref };
        var (objective, cog, rogue, template, gear, polisec) = (Piece(PieceKind.Marker, "objective"), Piece(PieceKind.Cog, "1R01"),
            Piece(PieceKind.Marker, "rogue"), Piece(PieceKind.Template, "move"), Piece(PieceKind.Equipment, "E01"), Piece(PieceKind.Marker, "polisec"));
        bool Stops(TablePiece moved, TablePiece other) => Blocks(moved.Kind, moved.Ref, other);

        // Objectives stop the miniatures and templates; miniatures each other; templates the miniatures, not the other way round.
        Assert.All([cog, rogue, template], p => Assert.True(Stops(p, objective) && Stops(p, Piece(PieceKind.Marker, "objective-p2"))));
        Assert.True(Stops(cog, Piece(PieceKind.Cog, "2R08")) && Stops(cog, rogue) && Stops(rogue, cog));
        Assert.True(Stops(cog, template) && Stops(rogue, template));
        Assert.False(Stops(template, cog) || Stops(template, Piece(PieceKind.Template, "push")));
        // Free: equipment tokens, other markers.
        Assert.All([gear, polisec, objective], p => Assert.False(Stops(p, objective) || Stops(p, cog) || Stops(p, template)));
        Assert.False(Stops(cog, gear) || Stops(cog, polisec));
        // Terrain stops the miniatures, not a zone; it turns with its piece.
        Assert.True(Blocks(PieceKind.Cog, "1R01", Piece(PieceKind.Terrain, "cuve-1")) && Blocks(PieceKind.Marker, "rogue", Piece(PieceKind.Terrain, "bunker")));
        Assert.False(Blocks(PieceKind.Cog, "1R01", Piece(PieceKind.Terrain, "zone-de-fiel-1")) || Blocks(PieceKind.Template, "move", Piece(PieceKind.Terrain, "cuve-1")));
        Assert.Equal([(105, 90), (105, 110), (95, 110), (95, 90)], Place([[-10, -5], [10, -5], [10, 5], [-10, 5]], 100, 100, 90).Select(Round));

        Assert.All([cog, rogue, template, Piece(PieceKind.Marker, "objective-p1")], p => Assert.True(IsKeptOn(p.Kind, p.Ref)));
        Assert.All([polisec, gear, Piece(PieceKind.Terrain, "caisse-1")], p => Assert.False(IsKeptOn(p.Kind, p.Ref)));
    }
}
