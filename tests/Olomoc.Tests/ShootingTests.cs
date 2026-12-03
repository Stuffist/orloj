using Olomoc.Online;
using Olomoc.Solo;
using Xunit;

namespace Olomoc.Tests;

/// <summary>The ranged attack (rulebook p.23, p.12, p.18) and the cards changing it.</summary>
public class ShootingTests
{
    private const double R = 15;                       // a 30 mm base
    private const double Inch = TableManifest.MmPerInch;

    private static ShotBase Cog(int id, int seat, double x, double y, bool stunned = false, string? cog = null, params string[] equipment) =>
        new(id, new Point(x, y), R, seat, cog ?? $"C{id}", equipment, stunned);

    private static ShotBase Hostile(int id, double x, double y) => new(id, new Point(x, y), R, null);

    private static IReadOnlyList<Point> Box(double left, double top, double right, double bottom) =>
        [new(left, top), new(right, top), new(right, bottom), new(left, bottom)];

    private static ShotOf Of(ShotBase shooter, IReadOnlyList<ShotBase> others, IReadOnlyList<IReadOnlyList<Point>>? blocking = null,
        IReadOnlyList<IReadOnlyList<Point>>? solid = null, IReadOnlyList<ShotMarker>? markers = null, ShotContext? context = null) =>
        Shooting.Of(shooter, others, blocking ?? [], solid ?? blocking ?? [], markers ?? [], context ?? new ShotContext(5));

    private static ShotTarget T(ShotOf shot, int id) => shot.Targets.Single(t => t.Base.PieceId == id);

    // The shooter (seat 0) at the left of the mat; the others to its right.
    private static readonly ShotBase Me = Cog(1, 0, 50, 200);

    [Fact]
    public void The_Closest_Free_Adverse_In_Sight_Is_The_Valid_Target()
    {
        var shot = Of(Me, [Cog(2, 0, 100, 200), Cog(3, 1, 150, 230), Cog(4, 1, 300, 200)]);
        Assert.Empty(shot.Blocks);
        Assert.False(T(shot, 2).Adverse);
        Assert.Null(T(shot, 2).Rank);                  // an ally: never a target
        Assert.Equal(1, T(shot, 3).Rank);
        Assert.Equal(2, T(shot, 4).Rank);
    }

    [Fact]
    public void A_Nearer_Engaged_Adverse_Is_Skipped_Unless_Its_Neighbour_Is_Stunned()
    {
        // 3 within 1″ of 5, an ally of the shooter: engaged.
        var shot = Of(Me, [Cog(3, 1, 150, 200), Cog(4, 1, 300, 200), Cog(5, 0, 150, 245)]);
        Assert.True(T(shot, 3).Engaged);
        Assert.Null(T(shot, 3).Rank);
        Assert.Equal(1, T(shot, 4).Rank);
        // 5 stunned: no threat zone, 3 is free again.
        shot = Of(Me, [Cog(3, 1, 150, 200), Cog(4, 1, 300, 200), Cog(5, 0, 150, 245, stunned: true)]);
        Assert.False(T(shot, 3).Engaged);
        Assert.Equal(1, T(shot, 3).Rank);
    }

    [Fact]
    public void A_Nearer_Hidden_Adverse_Is_Skipped()
    {
        var wall = Box(95, 100, 105, 300);
        var shot = Of(Me, [Cog(3, 1, 150, 200), Cog(4, 1, 50, 350)], [wall]);
        Assert.False(T(shot, 3).Seen);
        Assert.Null(T(shot, 3).Rank);
        Assert.Equal(1, T(shot, 4).Rank);
    }

    [Fact]
    public void A_Hostile_Is_A_Target_For_Both_Sides_And_Targets_Every_Cog()
    {
        var shot = Of(Me, [Hostile(9, 200, 200)]);
        Assert.Equal(1, T(shot, 9).Rank);

        var rogue = Hostile(9, 200, 200);
        shot = Of(rogue, [Cog(1, 0, 50, 200), Cog(2, 1, 350, 200), Hostile(8, 200, 350)]);
        Assert.Null(shot.Tir);                         // its profile: a card image
        Assert.True(T(shot, 1).Adverse);
        Assert.True(T(shot, 2).Adverse);
        Assert.False(T(shot, 8).Adverse);              // hostiles are not adverse to one another
    }

    [Fact]
    public void The_Same_Distance_The_Same_Rank()
    {
        var shot = Of(Me, [Cog(3, 1, 150, 200), Cog(4, 1, 50, 300)]);
        Assert.Equal(1, T(shot, 3).Rank);
        Assert.Equal(1, T(shot, 4).Rank);
    }

    [Fact]
    public void The_Shooter_Engaged_Cannot_Shoot()
    {
        var shot = Of(Me, [Cog(3, 1, 50, 245), Cog(4, 1, 300, 200)]);
        Assert.Contains(ShotBlock.Engaged, shot.Blocks);
        Assert.Equal(3, Assert.Single(shot.EngagedBy).PieceId);
    }

    [Fact]
    public void Two_Rouages_In_Contact_With_The_Same_Marker_Are_Engaged()
    {
        // 30 mm apart edge to edge (more than 1″), both touching the objective between them.
        var objective = new ShotMarker(new Point(50, 230), 15);
        var shot = Of(Me, [Cog(3, 1, 50, 260)], markers: [objective]);
        Assert.Contains(ShotBlock.Engaged, shot.Blocks);
        Assert.Empty(Of(Me, [Cog(3, 1, 50, 260)]).Blocks);
    }

    [Fact]
    public void Cover_When_Touching_Solid_Terrain()
    {
        var crate = Box(215, 150, 240, 250);           // the target's base touches it
        var shot = Of(Me, [Cog(3, 1, 200, 200)], blocking: [], solid: [crate]);
        Assert.True(T(shot, 3).Cover);
        Assert.Equal(1 + 2, T(shot, 3).Malus);         // and beyond 4″
        Assert.False(T(Of(Me, [Cog(3, 1, 200, 200)], blocking: [], solid: [Box(220, 150, 240, 250)]), 3).Cover);
    }

    [Fact]
    public void Long_Range_Beyond_4_Inches_Not_At_4()
    {
        var at4 = Of(Me, [Cog(3, 1, 50 + 2 * R + 4 * Inch, 200)]);
        Assert.False(T(at4, 3).LongRange);
        Assert.Equal(5, T(at4, 3).Final);
        var beyond = Of(Me, [Cog(3, 1, 50 + 2 * R + 4.2 * Inch, 200)]);
        Assert.True(T(beyond, 3).LongRange);
        Assert.Equal(3, T(beyond, 3).Final);
    }

    [Fact]
    public void Lumen_On_An_Ally_Near_The_Target_Cancels_Long_Range_Not_On_The_Shooter()
    {
        var target = Cog(3, 1, 300, 200);
        var lumen = Cog(5, 0, 300, 260, cog: "L", equipment: Shooting.Lumen);   // within 4″ of the target
        var shot = Of(Me, [target, lumen]);
        Assert.True(T(shot, 3).Lumen);
        Assert.Equal(0, T(shot, 3).Malus);

        var bearer = Cog(1, 0, 50, 200, equipment: Shooting.Lumen);
        Assert.False(T(Of(bearer, [target]), 3).Lumen);
    }

    [Fact]
    public void Camouflage_And_Smoke_On_The_Target()
    {
        var shot = Of(Me, [Cog(3, 1, 150, 200, equipment: Shooting.Camouflage), Cog(4, 1, 150, 300), Cog(6, 1, 300, 300, equipment: Shooting.Smoke)]);
        Assert.True(T(shot, 3).Camouflage);
        Assert.Equal(4, T(shot, 3).Final);
        Assert.False(T(shot, 3).Smoke);
        Assert.True(T(shot, 6).Smoke);                 // the bearer itself
        Assert.False(T(shot, 4).Smoke);                // 4.5″ away
        Assert.True(T(Of(Me, [Cog(4, 1, 150, 300), Cog(6, 1, 150, 350, equipment: Shooting.Smoke)]), 4).Smoke);   // within 2″
    }

    [Fact]
    public void The_Shooter_s_Tir_Rifle_Oskar_And_What_Stops_It()
    {
        Assert.Equal(5, Of(Cog(1, 0, 50, 200, equipment: Shooting.Rifle), [], context: new ShotContext(2)).Tir);
        var oskar = Cog(1, 0, 50, 200, cog: Shooting.Oskar);
        var shot = Of(oskar, [], context: new ShotContext(4, OskarSlot: 3));
        Assert.Equal(7, shot.Tir);
        Assert.Equal(3, shot.Oskar);
        Assert.Equal(4, Of(oskar, [], context: new ShotContext(4)).Tir);

        Assert.Contains(ShotBlock.NoTir, Of(Me, [], context: new ShotContext(0)).Blocks);
        Assert.Contains(ShotBlock.Stunned, Of(Cog(1, 0, 50, 200, stunned: true), []).Blocks);
        Assert.Contains(ShotBlock.TrameNoire, Of(Me, [], context: new ShotContext(5, TrameNoire: true)).Blocks);
        Assert.DoesNotContain(ShotBlock.TrameNoire, Of(Hostile(9, 50, 200), [], context: new ShotContext(null, TrameNoire: true)).Blocks);
    }
}
