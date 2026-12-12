using Olomoc.Models;
using Olomoc.Online;
using Olomoc.Solo;
using Xunit;
using static Olomoc.Tests.OnlineTestGame;

namespace Olomoc.Tests;

/// <summary>The solo mode (« Seul — le Bloc vous attend »): setup, the System's planning, instinct and turn, its limits, the moves, victory.</summary>
public class SoloTests
{
    private const double Inch = SoloGeometry.Inch;

    // Bo's cabal (Maisel): 3R06, 2R11, 1R01 — the player.
    private static async Task<(AppData D, OnlineGame G)> Solo(string agenda = "PROSPECTION", Hostility hostility = Hostility.Veteran, string? variant = null)
    {
        var (d, _, cabal) = await Cabals();
        var (g, problems) = SoloRules.Create(new SoloOptions("Ana", "Système", cabal, agenda, hostility, variant), d.Catalog, Manifest.Value, new Random(3), Now);
        Assert.Empty(problems);
        return (d, g!);
    }

    private static OnlineResult Send(OnlineGame g, OnlineCommand c, AppData d) =>
        SoloRules.Apply(g, c, d.Catalog, Manifest.Value, new Random(1), Now);

    // Only the given cogs on the Block, at (x, y) mm (the others and the agenda's elements put aside).
    private static void Only(OnlineGame g, params (int Seat, string Cog, double X, double Y)[] cogs)
    {
        g.Table!.Pieces.RemoveAll(p => p.Kind is PieceKind.Cog or PieceKind.Marker or PieceKind.Terrain);
        foreach (var c in cogs)
            g.Table.Pieces.Add(new TablePiece { Id = g.Table.NextId++, Kind = PieceKind.Cog, Ref = c.Cog, Seat = c.Seat, X = c.X, Y = c.Y });
    }

    private static void Terrain(OnlineGame g, string id, double x, double y) =>
        g.Table!.Pieces.Add(new TablePiece { Id = g.Table.NextId++, Kind = PieceKind.Terrain, Ref = id, X = x, Y = y });

    private static CogState System(OnlineGame g, string cog) => g.Seats[1].State!.Cogs.Single(c => c.CogId == cog);
    private static TablePiece Piece(OnlineGame g, int seat, string cog) => g.Table!.Pieces.First(p => p.Kind == PieceKind.Cog && p.Seat == seat && p.Ref == cog);
    private static IEnumerable<(int Id, double? X, double? Y)> CogsAt(OnlineGame g) => g.Table!.Pieces.Where(p => p.Kind == PieceKind.Cog).Select(p => (p.Id, p.X, p.Y)).ToList();

    // The System's card on the first slot, against a card of the player's of another rank (no tie), revealed.
    private static void RevealWith(OnlineGame g, AppData d, string systemCard)
    {
        var mine = PlanningRules.Hand(g, 0).Take(5).ToList();
        var other = mine.FindIndex(c => PlanningRules.Rank(g, 0, c) != PlanningRules.Rank(g, 1, systemCard));
        (mine[0], mine[other]) = (mine[other], mine[0]);
        Ok(Send(g, new(OnlineCommandType.SetPlanning, Decks: [.. mine]), d));
        var row = g.Planning!.Slots[1];
        var at = row.IndexOf(systemCard);
        (row[0], row[at]) = (row[at], row[0]);
        Ok(Send(g, new(OnlineCommandType.RevealPhase), d));
    }

    // The Hunter activated with this many tokens, played to the end (each attack resolved).
    private static SoloTurn PlayHunter(OnlineGame g, AppData d, int actions)
    {
        System(g, SoloRules.Hunter).Actions = actions;
        RevealWith(g, d, $"act:{SoloRules.Hunter}");
        Assert.Null(SoloRules.Play(g, d.Catalog, Manifest.Value, new Random(1), Now));
        var turn = g.Solo!.Turn!;
        while (turn is { Done: false, Waiting: true }) Assert.Null(SoloRules.Continue(g, d.Catalog, Manifest.Value, new Random(1), Now));
        return turn;
    }

    [Fact]
    public async Task Create_the_player_is_P1_the_System_deployed_and_planned_in_secret()
    {
        var (_, g) = await Solo();
        Assert.Equal((OnlineStep.Cycle, 0, "ROGUE", "DISINFORMATION"), (g.Step, g.First, g.Agenda!.Artifact, g.Agenda.Ministry));
        Assert.Equal(SoloRules.SystemCogs.Order(), g.Seats[1].State!.Cogs.Select(c => c.CogId).Order());
        // One System cog on each numbered point, touching the edge.
        for (var i = 0; i < 3; i++)
        {
            var p = Piece(g, 1, g.Solo!.Points[i]);
            Assert.Equal(15, Point.Distance(new(p.X!.Value, p.Y!.Value), SoloRules.PointOf(i + 1)), 1);
        }
        // Veteran: 2 Rogues on top of the 12 cards.
        Assert.Equal(12, g.Decks!.Pile.Count);
        Assert.All(g.Decks.Pile.Take(2), id => Assert.Equal("ROGUE", CardDecks.Artifact(id)!.Hostile));
        Assert.True(PlanningRules.Complete(g, 1));
        Assert.Single(g.Planning!.Slots[1], c => c?.StartsWith("min:") == true);
        Assert.Empty(View(g, 0).Planning!.Revealed[1]);

        var (d, _, cabal) = await Cabals();
        var (none, problems) = SoloRules.Create(new SoloOptions("Ana", "S", cabal, "SABOTAGE", Hostility.Amateur), d.Catalog, Manifest.Value, new Random(1), Now);
        Assert.Null(none);
        Assert.Equal("scenario", Assert.Single(problems).Key);
    }

    [Fact]
    public async Task The_player_and_the_System_take_turns_the_System_plans_each_cycle()
    {
        var (d, g) = await Solo();
        Assert.Equal("soloCommand", Key(Send(g, new(OnlineCommandType.Restart), d)));
        Ok(Send(g, new(OnlineCommandType.SetPlanning, Decks: [.. PlanningRules.Hand(g, 0).Take(5)]), d));
        Ok(Send(g, new(OnlineCommandType.RevealPhase), d));
        Assert.Equal("soloSystemTurn", Key(Send(g, new(OnlineCommandType.RevealPhase), d)));
        Assert.Null(SoloRules.Pass(g, Now));
        Ok(Send(g, new(OnlineCommandType.RevealPhase), d));
        Assert.Equal(2, g.Planning!.Revealed);

        Ok(Send(g, new(OnlineCommandType.SetEndCycle, Flag: true), d));
        Assert.Equal((2, 2), (g.Cycle, g.Solo!.Cycle));
        Assert.True(PlanningRules.Complete(g, 1));
    }

    [Fact]
    public async Task Instinct_rests_stunned_charges_when_it_can_else_advances_toward_the_highest_rank()
    {
        var (d, g) = await Solo();
        SoloAction Next() => SoloRules.Brain(g).Next(SoloRules.Situation(g, d.Catalog, Manifest.Value), SoloRules.Hunter, new Random(1));
        // 3R06 (rank 1) 3″ away: within a charge; 1R01 (rank 3) far away.
        Only(g, (1, SoloRules.Hunter, 100, 200), (0, "3R06", 100 + 30 + 3 * Inch, 200), (0, "1R01", 350, 50));
        Assert.Equal(new SoloAction(SoloActionKind.Charge, SoloRules.Hunter, "3R06"), Next());
        System(g, SoloRules.Hunter).Actions = 1;       // a charge costs 2
        Assert.Equal(new SoloAction(SoloActionKind.Advance, SoloRules.Hunter, "1R01"), Next());
        System(g, SoloRules.Hunter).Actions = 0;
        Assert.Equal(SoloActionKind.Stop, Next().Kind);
        System(g, SoloRules.Hunter).Actions = 3;
        System(g, SoloRules.Hunter).Stunned = true;
        Assert.Equal(new SoloAction(SoloActionKind.Rest, SoloRules.Hunter, Detail: "stunned"), Next());
        System(g, SoloRules.Hunter).Stunned = false;

        // No line of sight (a tank between them): no charge.
        Only(g, (1, SoloRules.Hunter, 100, 200), (0, "3R06", 100 + 30 + 3 * Inch, 200));
        Terrain(g, Manifest.Value.Terrain.First(t => t.Type == "cuve").Id, 100 + 15 + 1.5 * Inch, 200);
        Assert.NotEqual(SoloActionKind.Charge, Next().Kind);
    }

    [Fact]
    public async Task An_activation_advances_then_charges_and_the_player_resolves_the_attack()
    {
        var (d, g) = await Solo();
        // 1R01 5.5″ away: out of a charge (a move: the template and the base, 4.15″); an advance, then a charge.
        Only(g, (1, SoloRules.Hunter, 100, 200), (0, "1R01", 100 + 30 + 5.5 * Inch, 200));
        System(g, SoloRules.Hunter).Actions = 3;
        RevealWith(g, d, $"act:{SoloRules.Hunter}");
        Assert.Null(SoloRules.Play(g, d.Catalog, Manifest.Value, new Random(1), Now));
        var turn = g.Solo!.Turn!;
        Assert.Equal(["activation", "advance", "charge"], turn.Steps.Select(s => s.Key));
        Assert.True(turn.Waiting);
        Assert.Equal(100 + 5.5 * Inch, Piece(g, 1, SoloRules.Hunter).X!.Value, 0);           // in base contact
        Assert.Equal((0, SoloRules.Hunter), (System(g, SoloRules.Hunter).Actions, g.Solo.Attackers["1R01"]));

        Assert.Null(SoloRules.Continue(g, d.Catalog, Manifest.Value, new Random(1), Now));
        Assert.Equal((true, "stop.noActions"), (turn.Done, turn.Steps[^1].Key));
        Assert.Contains(0, g.Solo.Played);
    }

    [Fact]
    public async Task Limits_two_advances_and_two_attacks_per_phase_a_charge_counts_as_both()
    {
        var (d, g) = await Solo();
        // 11″ away: two advances leave it within a charge, but a charge is an advance too.
        Only(g, (1, SoloRules.Hunter, 50, 200), (0, "1R01", 50 + 30 + 11 * Inch, 200));
        Assert.Equal(["activation", "advance", "advance", "stop.limits"], PlayHunter(g, d, 4).Steps.Select(s => s.Key));

        (d, g) = await Solo();
        Only(g, (1, SoloRules.Hunter, 100, 200), (0, "1R01", 130, 200));
        Assert.Equal(["activation", "melee", "melee", "stop.blocked"], PlayHunter(g, d, 4).Steps.Select(s => s.Key));

        (d, g) = await Solo();
        Only(g, (1, SoloRules.Hunter, 100, 200), (0, "1R01", 100 + 30 + 2 * Inch, 200));
        Assert.Equal(["activation", "charge", "melee", "stop.blocked"], PlayHunter(g, d, 4).Steps.Select(s => s.Key));
        Assert.Equal(1, System(g, SoloRules.Hunter).Actions);
    }

    [Fact]
    public async Task A_move_goes_the_templates_length_around_terrain_never_ending_on_it()
    {
        var (d, g) = await Solo();
        (Point End, double Radius) Move()
        {
            var s = SoloRules.Situation(g, d.Catalog, Manifest.Value);
            var (me, aim) = (s.Board.Cog(1, SoloRules.Hunter)!, s.Board.Cog(0, "1R01")!);
            var end = SoloGeometry.MoveToward(s.Board, me, aim.At, aim.Radius, false)!.Value;
            Assert.True(SoloGeometry.FreeAt(s.Board, end, me.Radius, me.PieceId));
            Assert.True(Point.Distance(me.At, end) <= SoloGeometry.MoveTemplate.Length + 2 * me.Radius + SoloGeometry.Slack);
            return (end, me.Radius);
        }
        // In the open: the template laid against the base, the base put against its far end.
        Only(g, (1, SoloRules.Hunter, 60, 200), (0, "1R01", 350, 200));
        var (open, radius) = Move();
        Assert.Equal(60 + SoloGeometry.MoveTemplate.Length + 2 * radius, open.X, 0);
        // Its target close: stops in base contact.
        Only(g, (1, SoloRules.Hunter, 100, 200), (0, "1R01", 100 + 30 + Inch, 200));
        Assert.Equal(100 + Inch, Move().End.X, 0);
        // A crate right in front: beside it, well closer.
        Only(g, (1, SoloRules.Hunter, 60, 200), (0, "1R01", 350, 200));
        Terrain(g, "caisse-1", 100, 200);
        Assert.True(290 - Point.Distance(Move().End, new Point(350, 200)) > 40);
    }

    [Fact]
    public async Task Victory_the_System_scores_the_cogs_put_out_of_action_its_Bile_and_the_points()
    {
        var (d, g) = await Solo();
        var session = new Olomoc.Services.GameSession(g.Seats[0].State!);
        var slot = session.State.Cogs.FindIndex(c => c.CogId == "2R11");
        foreach (var i in session.State.Cogs[slot].Unchecked().ToList()) session.State.Cogs[slot].SetChecked(i, true);
        Ok(Send(g, new(OnlineCommandType.UpdateState, State: session.State, BasedOn: g.Seats[0].StateRevision), d));
        Assert.Equal(["2R11"], g.Solo!.Pending);
        Assert.Null(SoloRules.Credit(g, "2R11", 3, Now));      // by the Queen: its rank 2 + 3
        Assert.Equal(5, g.Seats[1].State!.VictoryPoints);
        Assert.Equal("soloNoCredit", SoloRules.Credit(g, "2R11", 3, Now)!.Key);

        (_, g) = await Solo();
        Assert.Equal(SoloOutcome.Playing, SoloRules.Outcome(g).Outcome);
        g.Seats[1].State!.Bile = 3;
        Assert.Equal((SoloOutcome.Won, "gall"), SoloRules.Outcome(g));
        g.Seats[1].State!.Bile = 0;
        g.Step = OnlineStep.Finished;
        (g.Seats[0].State!.VictoryPoints, g.Seats[1].State!.VictoryPoints) = (9, 5);
        Assert.Equal((SoloOutcome.Lost, "points"), SoloRules.Outcome(g));           // five more points to win
        g.Seats[0].State!.VictoryPoints = 10;
        Assert.Equal((SoloOutcome.Won, "points"), SoloRules.Outcome(g));
        g.Seats[0].State!.Hunt = 3;
        Assert.Equal((SoloOutcome.Lost, "hunt"), SoloRules.Outcome(g));
    }

    [Fact]
    public async Task Ready_made_tables_clear_of_the_Systems_cogs_put_down_moving_them_off_and_undone()
    {
        var (d, g) = await Solo("PROSPECTION", Hostility.Amateur, "h-fall");
        var on = TableLayouts.OnTable(g.Table!);
        Assert.DoesNotContain(on, e => SoloRules.SystemCogs.Contains(e.Ref));        // the terrain comes before them
        Assert.All(TableLayouts.Offered("PROSPECTION", true, g.Table!, Manifest.Value), l => Assert.Empty(TableLayouts.Problems(l, "PROSPECTION", on, Manifest.Value)));

        // Visites, « Relais »: a tank over the System's cog on the left point, moved off it.
        (d, g) = await Solo("VISITS", Hostility.Amateur);
        var cogs = CogsAt(g);
        Ok(Send(g, new(OnlineCommandType.SetLayout, "relay"), d));
        var terrain = g.Table!.Pieces.Where(p => p.Kind == PieceKind.Terrain)
            .Select(p => TableGeometry.Place(Manifest.Value.TerrainOf(p.Ref)!.Outline!, p.X!.Value, p.Y!.Value, p.Rotation)).ToList();
        foreach (var cog in g.Table.Pieces.Where(p => p.Kind == PieceKind.Cog))
        {
            var r = (Manifest.Value.Token(cog.Ref)?.Base ?? TableManifest.DefaultBase) / 2.0;
            Assert.All(terrain, o => Assert.True(TableLayouts.Distance(o, cog.X!.Value, cog.Y!.Value) >= r - 0.5, cog.Ref));
        }
        Assert.NotEqual(cogs, CogsAt(g));
        Ok(Send(g, new(OnlineCommandType.Undo), d));
        Assert.Equal(cogs, CogsAt(g));
        Assert.DoesNotContain(g.Table.Pieces, p => p.Kind == PieceKind.Terrain);
    }
}
