using Olomoc.Models;
using Olomoc.Online;
using Olomoc.Solo;
using Xunit;
using static Olomoc.Tests.OnlineTestGame;

namespace Olomoc.Tests;

/// <summary>The solo mode (« Seul — le Bloc vous attend »): setup, the System's planning and instinct, adjustments, victory.</summary>
public class SoloTests
{
    private const double Inch = SoloGeometry.Inch;
    private const double Mid = TableManifest.BoardSize / 2;

    // Bo's cabal (Maisel): 3R06, 2R11, 1R01 — the player.
    private static async Task<(AppData D, OnlineGame G)> Solo(string agenda = "PROSPECTION", Hostility hostility = Hostility.Veteran, int seed = 3)
    {
        var (d, _, cabal) = await Cabals();
        var (g, problems) = SoloRules.Create(new SoloOptions("Ana", "Système", cabal, agenda, hostility), d.Catalog, Manifest.Value, new Random(seed), Now);
        Assert.Empty(problems);
        return (d, g!);
    }

    private static OnlineResult Send(OnlineGame g, OnlineCommand c, AppData d, int seed = 1) =>
        SoloRules.Apply(g, c, d.Catalog, Manifest.Value, new Random(seed), Now);

    // A cog of a side put at (x, y) mm (its first token; added if it has none).
    private static TablePiece Put(OnlineGame g, int seat, string cog, double x, double y)
    {
        var piece = g.Table!.Pieces.FirstOrDefault(p => p.Kind == PieceKind.Cog && p.Seat == seat && p.Ref == cog);
        if (piece is null) g.Table.Pieces.Add(piece = new TablePiece { Id = g.Table.NextId++, Kind = PieceKind.Cog, Ref = cog, Seat = seat });
        (piece.X, piece.Y) = (x, y);
        return piece;
    }

    // Only the given cogs on the Block (the others and the agenda's elements put aside).
    private static void Only(OnlineGame g, params (int Seat, string Cog, double X, double Y)[] cogs)
    {
        g.Table!.Pieces.RemoveAll(p => p.Kind is PieceKind.Cog or PieceKind.Marker or PieceKind.Terrain);
        foreach (var c in cogs) Put(g, c.Seat, c.Cog, c.X, c.Y);
    }

    private static CogState System(OnlineGame g, string cog) => g.Seats[1].State!.Cogs.Single(c => c.CogId == cog);
    private static CogState Player(OnlineGame g, string cog) => g.Seats[0].State!.Cogs.Single(c => c.CogId == cog);
    private static TablePiece Piece(OnlineGame g, int seat, string cog) => g.Table!.Pieces.First(p => p.Kind == PieceKind.Cog && p.Seat == seat && p.Ref == cog);

    private static SoloAction Next(OnlineGame g, AppData d, string cog) =>
        SoloRules.Brain(g).Next(SoloRules.Situation(g, d.Catalog, Manifest.Value), cog, new Random(1));

    // ---- Setup ----

    [Fact]
    public async Task Create_SetsUpTheGame_PlayerIsP1_TheSystemDeployedAndPlanned()
    {
        var (_, g) = await Solo();
        Assert.Equal(OnlineStep.Cycle, g.Step);
        Assert.Equal(0, g.First);
        Assert.Equal(("ROGUE", "DISINFORMATION"), (g.Agenda!.Artifact, g.Agenda.Ministry));
        Assert.Equal(SoloRules.SystemCogs.Order(), g.Seats[1].State!.Cogs.Select(c => c.CogId).Order());
        Assert.All(g.Seats[1].State!.Cogs, c => Assert.Null(c.EquipmentId));

        // One System cog on each numbered point (left, top, right), touching the edge.
        Assert.Equal(SoloRules.SystemCogs.Order(), g.Solo!.Points.Order());
        for (var i = 0; i < 3; i++)
        {
            var p = Piece(g, 1, g.Solo.Points[i]);
            var point = SoloRules.PointOf(i + 1);
            Assert.Equal(15, Point.Distance(new(p.X!.Value, p.Y!.Value), point), 1);
        }

        // Veteran: 2 Rogues on top of the 12 cards.
        Assert.Equal(12, g.Decks!.Pile.Count);
        Assert.All(g.Decks.Pile.Take(2), id => Assert.Equal("ROGUE", CardDecks.Artifact(id)!.Hostile));
        // The System's planning: complete, a single ministry, secret to the player.
        Assert.True(PlanningRules.Complete(g, 1));
        Assert.Single(g.Planning!.Slots[1], c => c?.StartsWith("min:") == true);
        Assert.Empty(OnlineRules.View(g, 0, new HashSet<int> { 0, 1 }).Planning!.Revealed[1]);
    }

    [Fact]
    public async Task Create_RefusesAnAgendaTheSoloModeCannotPlay()
    {
        var (d, _, cabal) = await Cabals();
        var (g, problems) = SoloRules.Create(new SoloOptions("Ana", "S", cabal, "SABOTAGE", Hostility.Amateur), d.Catalog, Manifest.Value, new Random(1), Now);
        Assert.Null(g);
        Assert.Equal("scenario", Assert.Single(problems).Key);
    }

    [Fact]
    public async Task QuantarBatteries_OnlyTheSystemsBattery_2InchesFromPoint2()
    {
        var (_, g) = await Solo("QUANTAR_BATTERIES");
        var battery = Assert.Single(g.Table!.Pieces, p => p.Label == "battery");
        Assert.Equal([1], battery.Claims);
        Assert.Equal(Mid, battery.X!.Value, 1);
        Assert.Equal(2 * Inch, battery.Y!.Value, 1);
    }

    [Fact]
    public async Task Hostility_PutsThatManyRoguesOnTop()
    {
        var (_, g) = await Solo(hostility: Hostility.Amateur);
        Assert.Equal("ROGUE", CardDecks.Artifact(g.Decks!.Pile[0])!.Hostile);
        Assert.Equal(3, g.Decks.Pile.Count(id => CardDecks.Artifact(id)!.Hostile == "ROGUE"));
    }

    // ---- The player's commands ----

    [Fact]
    public async Task Apply_RefusesTheLobbyAndSetupCommands()
    {
        var (d, g) = await Solo();
        Assert.Equal("soloCommand", Key(Send(g, new(OnlineCommandType.Restart), d)));
        Assert.Equal("soloCommand", Key(Send(g, new(OnlineCommandType.SetDecks, Flag: true), d)));
    }

    [Fact]
    public async Task RevealPhase_WaitsForTheSystemToPlayItsCard()
    {
        var (d, g) = await Solo();
        Ok(Send(g, new(OnlineCommandType.SetPlanning, Decks: [.. PlanningRules.Hand(g, 0).Take(5)]), d));
        Ok(Send(g, new(OnlineCommandType.RevealPhase), d));
        Assert.Equal("soloSystemTurn", Key(Send(g, new(OnlineCommandType.RevealPhase), d)));

        Assert.Null(SoloRules.Pass(g, Now));
        Ok(Send(g, new(OnlineCommandType.RevealPhase), d));
        Assert.Equal(2, g.Planning!.Revealed);
    }

    [Fact]
    public async Task EndOfCycle_TheSystemFollows_AndPlansTheNextCycle()
    {
        var (d, g) = await Solo();
        Ok(Send(g, new(OnlineCommandType.SetEndCycle, Flag: true), d));
        Assert.Equal(2, g.Cycle);
        Assert.True(PlanningRules.Complete(g, 1));
        Assert.Equal(2, g.Solo!.Cycle);
    }

    [Fact]
    public async Task Disinformation_ShufflesThePlayersUnrevealedCards()
    {
        var (d, g) = await Solo();
        var hand = PlanningRules.Hand(g, 0);
        // The player's planning; the System's first card: Désinformation.
        List<string?> mine = [.. hand.Where(c => !c.StartsWith("min:")).Take(4), hand.First(c => c.StartsWith("min:"))];
        Ok(Send(g, new(OnlineCommandType.SetPlanning, Decks: mine), d));
        g.Decks!.Hands[1] = ["desinformation", .. g.Decks.Hands[1].Where(c => c != "desinformation")];
        var row = g.Planning!.Slots[1];
        var at = row.FindIndex(c => c!.StartsWith("min:"));
        (row[0], row[at]) = ("min:desinformation", row[0]);

        Ok(Send(g, new(OnlineCommandType.RevealPhase), d, seed: 7));
        Assert.Equal(mine[0], g.Planning.Slots[0][0]);                           // revealed: stays
        Assert.Equal(mine.Skip(1).Order(), g.Planning.Slots[0].Skip(1).Order());  // the others: shuffled among themselves
        Assert.Contains(g.Log, e => e.Key == "soloDisinformation");
    }

    // ---- Instinct ----

    [Fact]
    public async Task Instinct_Stunned_Rests()
    {
        var (d, g) = await Solo();
        Only(g, (1, SoloRules.Hunter, 100, 100), (0, "1R01", 300, 300));
        System(g, SoloRules.Hunter).Stunned = true;
        System(g, SoloRules.Hunter).Darkness = 3;
        Assert.Equal(new SoloAction(SoloActionKind.Rest, SoloRules.Hunter, Detail: "stunned"), Next(g, d, SoloRules.Hunter));
        System(g, SoloRules.Hunter).Stunned = false;
        Assert.Equal(new SoloAction(SoloActionKind.Rest, SoloRules.Hunter, Detail: "darkness"), Next(g, d, SoloRules.Hunter));
    }

    [Fact]
    public async Task Instinct_NoActionToken_DoesNothing()
    {
        var (d, g) = await Solo();
        Only(g, (1, SoloRules.Hunter, 100, 100), (0, "1R01", 120, 100));
        System(g, SoloRules.Hunter).Actions = 0;
        Assert.Equal(SoloActionKind.Stop, Next(g, d, SoloRules.Hunter).Kind);
    }

    [Fact]
    public async Task Instinct_Queen_UsesTheKingsChoiceOnTheHighestRankWithin4Inches_OncePerPhase()
    {
        var (d, g) = await Solo();
        // 1R01 (rank 3) 3″ away, 3R06 (rank 1) in contact.
        Only(g, (1, SoloRules.Queen, 200, 200), (0, "1R01", 200, 200 + 30 + 3 * Inch), (0, "3R06", 230, 200));
        Assert.Equal(new SoloAction(SoloActionKind.Ability, SoloRules.Queen, "1R01"), Next(g, d, SoloRules.Queen));

        g.Solo!.Used.Add(SoloRules.UseKey(-1, SoloRules.Queen, 0));
        // Used: the engaged cog is attacked.
        Assert.Equal(new SoloAction(SoloActionKind.Melee, SoloRules.Queen, "3R06"), Next(g, d, SoloRules.Queen));
    }

    [Fact]
    public async Task Instinct_Vermin_OnlyTargetsACogWithDarkness()
    {
        var (d, g) = await Solo();
        Only(g, (1, SoloRules.Vermin, 200, 200), (0, "1R01", 200, 200 + 30 + 2 * Inch));
        Assert.NotEqual(SoloActionKind.Ability, Next(g, d, SoloRules.Vermin).Kind);
        Player(g, "1R01").Darkness = 1;
        Assert.Equal(new SoloAction(SoloActionKind.Ability, SoloRules.Vermin, "1R01"), Next(g, d, SoloRules.Vermin));
    }

    [Fact]
    public async Task Instinct_Charges_WhenItCan_ElseAdvancesTowardTheHighestRank()
    {
        var (d, g) = await Solo();
        // 3R06 (rank 1) 3″ away: within a charge; 1R01 (rank 3) far away.
        Only(g, (1, SoloRules.Hunter, 100, 200), (0, "3R06", 100 + 30 + 3 * Inch, 200), (0, "1R01", 350, 50));
        Assert.Equal(new SoloAction(SoloActionKind.Charge, SoloRules.Hunter, "3R06"), Next(g, d, SoloRules.Hunter));

        System(g, SoloRules.Hunter).Actions = 1;       // a charge costs 2
        Assert.Equal(new SoloAction(SoloActionKind.Advance, SoloRules.Hunter, "1R01"), Next(g, d, SoloRules.Hunter));
    }

    [Fact]
    public async Task Instinct_NoChargeWithoutLineOfSight()
    {
        var (d, g) = await Solo();
        Only(g, (1, SoloRules.Hunter, 100, 200), (0, "3R06", 100 + 30 + 3 * Inch, 200));
        // A tank (obstructing) between them, off their way? The sight blocked: no charge.
        var tank = Manifest.Value.Terrain.First(t => t.Type == "cuve");
        g.Table!.Pieces.Add(new TablePiece { Id = g.Table.NextId++, Kind = PieceKind.Terrain, Ref = tank.Id, X = 100 + 15 + 1.5 * Inch, Y = 200 });
        Assert.NotEqual(SoloActionKind.Charge, Next(g, d, SoloRules.Hunter).Kind);
    }

    // ---- The System's turn ----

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

    [Fact]
    public async Task Play_AnActivation_AdvancesThenCharges_ThePlayerResolves()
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
        var hunter = Piece(g, 1, SoloRules.Hunter);
        Assert.Equal(100 + 5.5 * Inch, hunter.X!.Value, 0);           // in base contact
        Assert.Equal(0, System(g, SoloRules.Hunter).Actions);
        Assert.Equal(SoloRules.Hunter, g.Solo.Attackers["1R01"]);

        Assert.Null(SoloRules.Continue(g, d.Catalog, Manifest.Value, new Random(1), Now));
        Assert.True(turn.Done);
        Assert.Equal("stop.noActions", turn.Steps[^1].Key);
        Assert.Contains(0, g.Solo.Played);
    }

    [Fact]
    public async Task Play_AChargeIsAnAdvanceEndingEngaged_AndCosts2Tokens()
    {
        var (d, g) = await Solo();
        // 3″ away: within a move (the template and the base), in base contact.
        Only(g, (1, SoloRules.Hunter, 100, 200), (0, "1R01", 100 + 30 + 3 * Inch, 200));
        RevealWith(g, d, $"act:{SoloRules.Hunter}");
        Assert.Null(SoloRules.Play(g, d.Catalog, Manifest.Value, new Random(1), Now));
        Assert.Equal("charge", g.Solo!.Turn!.Steps[^1].Key);
        Assert.Equal(100 + 3 * Inch, Piece(g, 1, SoloRules.Hunter).X!.Value, 0);
        Assert.Equal(2, System(g, SoloRules.Hunter).Actions);
    }

    [Fact]
    public async Task Play_TheKingsChoice_GivesTheTargetADarknessToken()
    {
        var (d, g) = await Solo();
        Only(g, (1, SoloRules.Queen, 200, 200), (0, "1R01", 200, 200 + 30 + 3 * Inch));
        var before = g.Seats[0].StateRevision;
        RevealWith(g, d, $"act:{SoloRules.Queen}");
        Assert.Null(SoloRules.Play(g, d.Catalog, Manifest.Value, new Random(1), Now));
        Assert.Equal(1, Player(g, "1R01").Darkness);
        Assert.True(g.Seats[0].StateRevision > before);
        Assert.Equal(["activation", "kingsChoice"], g.Solo!.Turn!.Steps.Take(2).Select(s => s.Key));
    }

    [Fact]
    public async Task Play_APropaganda_ActivatesTheHighestRankCog()
    {
        var (d, g) = await Solo();
        Only(g, (1, SoloRules.Queen, 50, 50), (1, SoloRules.Hunter, 350, 50), (0, "1R01", 200, 380));
        RevealWith(g, d, "prop:1");
        Assert.Null(SoloRules.Play(g, d.Catalog, Manifest.Value, new Random(1), Now));
        Assert.Equal(SoloRules.Queen, g.Solo!.Turn!.CogId);
    }

    [Fact]
    public async Task Play_AMinistry_IsForThePlayerToApply()
    {
        var (d, g) = await Solo();
        var ministry = g.Planning!.Slots[1].First(c => c!.StartsWith("min:"))!;
        RevealWith(g, d, ministry);
        Assert.Null(SoloRules.Play(g, d.Catalog, Manifest.Value, new Random(1), Now));
        Assert.True(g.Solo!.Turn!.Done);
        Assert.Equal("ministry", Assert.Single(g.Solo.Turn.Steps).Key);
    }

    // ---- Geometry ----

    // A piece of terrain of the manifest put with its centre at (x, y) mm.
    private static void Terrain(OnlineGame g, string id, double x, double y) =>
        g.Table!.Pieces.Add(new TablePiece { Id = g.Table.NextId++, Kind = PieceKind.Terrain, Ref = id, X = x, Y = y });

    // The longest move: the template laid against the base, the base put against its far end.
    private static double LongestMove(BoardCog cog) => SoloGeometry.MoveTemplate.Length + 2 * cog.Radius;

    // The Hunter at (60, 200) moving toward 1R01 at (350, 200), out of reach.
    private static Point Advance(OnlineGame g, AppData d, out BoardCog me, out SoloBoard board)
    {
        var s = SoloRules.Situation(g, d.Catalog, Manifest.Value);
        (me, board) = (s.Board.Cog(1, SoloRules.Hunter)!, s.Board);
        var aim = s.Board.Cog(0, "1R01")!;
        return SoloGeometry.MoveToward(s.Board, me, aim.At, aim.Radius, false)!.Value;
    }

    [Fact]
    public async Task Advance_InTheOpen_GoesTheTemplatesLengthAndTheBasesSize()
    {
        var (d, g) = await Solo();
        Only(g, (1, SoloRules.Hunter, 60, 200), (0, "1R01", 350, 200));
        var end = Advance(g, d, out var me, out _);
        Assert.Equal(60 + LongestMove(me), end.X, 0);
        Assert.Equal(200, end.Y, 0);
    }

    [Fact]
    public async Task Advance_TheTemplateLiesOverAZone_NotOverAnObjective()
    {
        var (d, g) = await Solo();
        // A zone (flat on the mat) right in front: neither the template nor the base mind it.
        Only(g, (1, SoloRules.Hunter, 60, 200), (0, "1R01", 350, 200));
        Terrain(g, "zone-de-fiel-1", 130, 200);
        var end = Advance(g, d, out var me, out _);
        Assert.Equal(60 + LongestMove(me), end.X, 0);

        // An objective there instead: the template is laid off it, the base does not end on it.
        Only(g, (1, SoloRules.Hunter, 60, 200), (0, "1R01", 350, 200));
        g.Table!.Pieces.Add(new TablePiece { Id = g.Table.NextId++, Kind = PieceKind.Marker, Ref = "objective-p1", X = 130, Y = 200 });
        end = Advance(g, d, out me, out var board);
        var objective = Assert.Single(board.Bases, b => b.PieceId != me.PieceId && board.Cogs.All(c => c.PieceId != b.PieceId));
        Assert.True(Point.Distance(end, objective.At) >= me.Radius + objective.Radius - SoloGeometry.Slack);
        Assert.All(SoloGeometry.Lay(board, me, SoloGeometry.MoveTemplate), l =>
            Assert.True(Point.Distance(l.A, objective.At) >= l.Half + objective.Radius - SoloGeometry.Slack
                        && Point.Distance(l.B, objective.At) >= l.Half + objective.Radius - SoloGeometry.Slack));
        Assert.True(end.X - 60 > 60);                                                // beside it, still far
    }

    [Fact]
    public async Task Advance_StopsInBaseContact_AndNeverEndsOnTerrain()
    {
        var (d, g) = await Solo();
        Only(g, (1, SoloRules.Hunter, 100, 200), (0, "1R01", 100 + 30 + Inch, 200));
        var s = SoloRules.Situation(g, d.Catalog, Manifest.Value);
        var me = s.Board.Cog(1, SoloRules.Hunter)!;
        var end = SoloGeometry.MoveToward(s.Board, me, s.Board.Cog(0, "1R01")!.At, 15, false)!.Value;
        Assert.Equal(100 + Inch, end.X, 0);

        // A generator right in the way: the base does not end on it.
        Only(g, (1, SoloRules.Hunter, 60, 200), (0, "1R01", 350, 200));
        var generator = Manifest.Value.Terrain.First(t => t.Type == "generateur");
        Terrain(g, generator.Id, 140, 200);
        s = SoloRules.Situation(g, d.Catalog, Manifest.Value);
        me = s.Board.Cog(1, SoloRules.Hunter)!;
        var moved = SoloGeometry.MoveToward(s.Board, me, s.Board.Cog(0, "1R01")!.At, 15, false);
        if (moved is { } m) Assert.True(SoloGeometry.FreeAt(s.Board, m, me.Radius, me.PieceId));
    }

    [Fact]
    public async Task Visits_EndsTheMoveWithinAQuarter_WhenItCan()
    {
        var (d, g) = await Solo("VISITS");
        // Straight down the vertical median line: the full advance would end astride it.
        Only(g, (1, SoloRules.Hunter, Mid - 20, 40), (0, "1R01", Mid - 20, 380));
        var s = SoloRules.Situation(g, d.Catalog, Manifest.Value);
        var me = s.Board.Cog(1, SoloRules.Hunter)!;
        var end = SoloGeometry.MoveToward(s.Board, me, s.Board.Cog(0, "1R01")!.At, 15, s.Quarter)!.Value;
        Assert.True(SoloGeometry.InQuarter(s.Board, end, me.Radius));
        Assert.True(end.Y - 40 > SoloGeometry.MoveTemplate.Length);
    }

    [Fact]
    public async Task Advance_GoesBesideACrate_ToEndAsCloseAsItCan()
    {
        var (d, g) = await Solo();
        // A crate right in front of the Hunter, its target far behind: the template cannot lie over it.
        Only(g, (1, SoloRules.Hunter, 60, 200), (0, "1R01", 350, 200));
        Terrain(g, "caisse-1", 100, 200);
        var s = SoloRules.Situation(g, d.Catalog, Manifest.Value);
        var (me, aim) = (s.Board.Cog(1, SoloRules.Hunter)!, s.Board.Cog(0, "1R01")!);
        var end = SoloGeometry.MoveToward(s.Board, me, aim.At, aim.Radius, false)!.Value;

        Assert.True(Point.Distance(me.At, aim.At) - Point.Distance(end, aim.At) > 40);   // beside the crate, well closer
        Assert.True(Point.Distance(me.At, end) <= LongestMove(me) + SoloGeometry.Slack);
        Assert.True(SoloGeometry.FreeAt(s.Board, end, me.Radius, me.PieceId));
        // Every template laid keeps off the crate.
        Assert.All(SoloGeometry.Lay(s.Board, me, SoloGeometry.MoveTemplate), l =>
            Assert.All(s.Board.Terrain, t => Assert.True(SoloGeometry.SegmentPolygon(l.A, l.B, t.Outline) >= l.Half - SoloGeometry.Slack)));
    }

    [Fact]
    public async Task Charge_GoesBesideTerrainThatDoesNotBlockTheSight()
    {
        var (d, g) = await Solo();
        Only(g, (1, SoloRules.Hunter, 60, 200), (0, "1R01", 150, 200));
        Terrain(g, "caisse-1", 100, 200);
        var s = SoloRules.Situation(g, d.Catalog, Manifest.Value);
        var (me, target) = (s.Board.Cog(1, SoloRules.Hunter)!, s.Board.Cog(0, "1R01")!);
        Assert.True(SoloGeometry.InSight(s.Board, me, target));
        // Straight on, the crate is in the way: no straight move ends engaged.
        Assert.DoesNotContain(SoloGeometry.Line(s.Board, me.At, me.Radius, me.PieceId, target.At, LongestMove(me), target.Radius),
            p => Point.Distance(p, target.At) - me.Radius - target.Radius <= SoloGeometry.ThreatZone);
        var end = SoloGeometry.ChargeEnd(s.Board, me, target, false)!.Value;
        Assert.True(Point.Distance(end, target.At) - me.Radius - target.Radius <= SoloGeometry.ThreatZone + SoloGeometry.Slack);
        Assert.True(SoloGeometry.FreeAt(s.Board, end, me.Radius, me.PieceId));
    }

    [Fact]
    public async Task PutridInfluence_PushesWithThePushTemplate_AsCloseAsItCan()
    {
        var (d, g) = await Solo();
        Only(g, (1, SoloRules.Vermin, 100, 100), (0, "1R01", 100 + 30 + 3 * Inch, 100));
        var s = SoloRules.Situation(g, d.Catalog, Manifest.Value);
        var (vermin, pushed) = (s.Board.Cog(1, SoloRules.Vermin)!, s.Board.Cog(0, "1R01")!);
        var end = SoloGeometry.PushToward(s.Board, pushed, vermin.At, vermin.Radius)!.Value;
        // The push template (25 mm) against the base, the base against its other side.
        Assert.Equal(Point.Distance(pushed.At, vermin.At) - SoloGeometry.PushTemplate.Length - 2 * pushed.Radius, Point.Distance(end, vermin.At), 0);
    }

    [Fact]
    public async Task Moves_AreQuickEnoughForTheBrowser()
    {
        var (d, g) = await Solo();
        Only(g, (1, SoloRules.Hunter, 60, 200), (0, "1R01", 350, 200));
        Terrain(g, "caisse-1", 100, 200);
        Point? Measure()
        {
            var s = SoloRules.Situation(g, d.Catalog, Manifest.Value);
            var (me, aim) = (s.Board.Cog(1, SoloRules.Hunter)!, s.Board.Cog(0, "1R01")!);
            return SoloGeometry.MoveToward(s.Board, me, aim.At, aim.Radius, false);
        }
        for (var k = 0; k < 10; k++) Measure();
        // Each time on a new board (nothing kept): a few ms in Release here, the browser interprets it
        // (some tens of ms); a generous bound against a slip.
        var watch = global::System.Diagnostics.Stopwatch.StartNew();
        for (var k = 0; k < 10; k++) Assert.NotNull(Measure());
        Assert.True(watch.Elapsed.TotalMilliseconds / 10 < 100, $"{watch.Elapsed.TotalMilliseconds / 10:F1} ms");
    }

    // ---- Victory ----

    [Fact]
    public async Task PlayersCogOutOfAction_TheSystemScoresItsRankPlusTheAttackers()
    {
        var (d, g) = await Solo();
        var session = new Olomoc.Services.GameSession(g.Seats[0].State!);
        var slot = session.State.Cogs.FindIndex(c => c.CogId == "2R11");
        foreach (var i in session.State.Cogs[slot].Unchecked().ToList()) session.State.Cogs[slot].SetChecked(i, true);
        Ok(Send(g, new(OnlineCommandType.UpdateState, State: session.State, BasedOn: g.Seats[0].StateRevision), d));
        Assert.Equal(["2R11"], g.Solo!.Pending);

        Assert.Null(SoloRules.Credit(g, "2R11", 3, Now));      // by the Queen: 2 + 3
        Assert.Equal(5, g.Seats[1].State!.VictoryPoints);
        Assert.Empty(g.Solo.Pending);
        Assert.Equal("soloNoCredit", SoloRules.Credit(g, "2R11", 3, Now)!.Key);
    }

    [Fact]
    public async Task Outcome_SystemsBileWins_FiveMorePointsAtTheEndWins()
    {
        var (_, g) = await Solo();
        Assert.Equal(SoloOutcome.Playing, SoloRules.Outcome(g).Outcome);
        g.Seats[1].State!.Bile = 3;
        Assert.Equal((SoloOutcome.Won, "gall"), SoloRules.Outcome(g));
        g.Seats[1].State!.Bile = 0;

        g.Step = OnlineStep.Finished;
        g.Seats[0].State!.VictoryPoints = 9;
        g.Seats[1].State!.VictoryPoints = 5;
        Assert.Equal((SoloOutcome.Lost, "points"), SoloRules.Outcome(g));
        g.Seats[0].State!.VictoryPoints = 10;
        Assert.Equal((SoloOutcome.Won, "points"), SoloRules.Outcome(g));
        g.Seats[0].State!.Hunt = 3;
        Assert.Equal((SoloOutcome.Lost, "hunt"), SoloRules.Outcome(g));
    }

    [Fact]
    public async Task QuantumAnomaly_DriftsTheAnomaly4InchesTowardAPoint()
    {
        var (_, g) = await Solo("QUANTUM_ANOMALY");
        var anomaly = g.Table!.Pieces.Single(p => p.Label == "anomaly");
        Assert.Null(SoloRules.DriftAnomaly(g, new Random(1), Now));
        Assert.Equal(4 * Inch, Point.Distance(new(Mid, Mid), new(anomaly.X!.Value, anomaly.Y!.Value)), 0);
    }

    // ---- Limits of the generic abilities (rulebook p.21) ----

    // The Hunter activated with this many tokens, each attack resolved; a ministry revealed with it on the player's side.
    private static SoloTurn PlayHunter(OnlineGame g, AppData d, int actions, string? ministry = null)
    {
        System(g, SoloRules.Hunter).Actions = actions;
        RevealWith(g, d, $"act:{SoloRules.Hunter}");
        if (ministry is not null) g.Planning!.Slots[0][0] = $"min:{ministry}";
        Assert.Null(SoloRules.Play(g, d.Catalog, Manifest.Value, new Random(1), Now));
        var turn = g.Solo!.Turn!;
        while (turn is { Done: false, Waiting: true }) Assert.Null(SoloRules.Continue(g, d.Catalog, Manifest.Value, new Random(1), Now));
        return turn;
    }

    [Fact]
    public async Task Limits_TwoAdvancesPerPhase_ThenNoCharge()
    {
        var (d, g) = await Solo();
        // 11″ away: two advances (4.15″ each) leave it within a charge, but a charge is an advance too.
        Only(g, (1, SoloRules.Hunter, 50, 200), (0, "1R01", 50 + 30 + 11 * Inch, 200));
        var turn = PlayHunter(g, d, 4);
        Assert.Equal(["activation", "advance", "advance", "stop.limits"], turn.Steps.Select(s => s.Key));
        Assert.Equal(2, System(g, SoloRules.Hunter).Actions);
    }

    [Fact]
    public async Task Limits_TwoAttacksPerPhase_ThenNothingMore()
    {
        var (d, g) = await Solo();
        Only(g, (1, SoloRules.Hunter, 100, 200), (0, "1R01", 130, 200));
        var turn = PlayHunter(g, d, 4);
        Assert.Equal(["activation", "melee", "melee", "stop.blocked"], turn.Steps.Select(s => s.Key));
        Assert.Equal(2, System(g, SoloRules.Hunter).Actions);
    }

    [Fact]
    public async Task Limits_AChargeCountsAsAnAttack()
    {
        var (d, g) = await Solo();
        Only(g, (1, SoloRules.Hunter, 100, 200), (0, "1R01", 100 + 30 + 2 * Inch, 200));
        var turn = PlayHunter(g, d, 4);
        Assert.Equal(["activation", "charge", "melee", "stop.blocked"], turn.Steps.Select(s => s.Key));
        Assert.Equal(1, System(g, SoloRules.Hunter).Actions);
    }

    [Fact]
    public async Task Limits_CouvreFeuAndTrameNoire_ChangeThemUntilTheEndOfTheCycle()
    {
        var (d, g) = await Solo();
        Only(g, (1, SoloRules.Hunter, 100, 200), (0, "1R01", 100 + 30 + 2 * Inch, 200));
        var turn = PlayHunter(g, d, 4, "trame-noire");
        Assert.Equal("advance", turn.Steps[1].Key);                  // no charge: an advance into contact

        var (d2, g2) = await Solo();
        Only(g2, (1, SoloRules.Hunter, 100, 200), (0, "1R01", 130, 200));
        turn = PlayHunter(g2, d2, 4, "couvre-feu");
        Assert.Equal(["activation", "melee", "stop.blocked"], turn.Steps.Select(s => s.Key));
    }

    [Fact]
    public async Task Execute_RefusesAnActionPastItsLimit()
    {
        var (d, g) = await Solo();
        Only(g, (1, SoloRules.Hunter, 100, 200), (0, "1R01", 130, 200));
        RevealWith(g, d, $"act:{SoloRules.Hunter}");
        var s = SoloRules.Situation(g, d.Catalog, Manifest.Value);
        SoloLimits.Count(s, SoloRules.Hunter, GenericAbility.Attack);
        SoloLimits.Count(s, SoloRules.Hunter, GenericAbility.Attack);
        Assert.False(SoloLimits.Left(s, SoloRules.Hunter, GenericAbility.Attack));
        Assert.False(SoloLimits.Left(s, SoloRules.Hunter, GenericAbility.Charge));
        Assert.True(SoloLimits.Left(s, SoloRules.Hunter, GenericAbility.Advance));
    }

    // ---- Ties ----

    [Fact]
    public async Task Tie_TheSystemWaitsForThePriority()
    {
        var (d, g) = await Solo();
        // The Queen (rank 3) against 1R01 (rank 3): a Mécanisme, or passed.
        var mine = PlanningRules.Hand(g, 0).Take(5).ToList();
        Ok(Send(g, new(OnlineCommandType.SetPlanning, Decks: [.. mine]), d));
        var row = g.Planning!.Slots[1];
        var at = row.IndexOf($"act:{SoloRules.Queen}");
        (row[0], row[at]) = (row[at], row[0]);
        Assert.Equal("act:1R01", g.Planning.Slots[0][0]);
        Ok(Send(g, new(OnlineCommandType.RevealPhase), d));

        Assert.Equal("soloTie", SoloRules.Play(g, d.Catalog, Manifest.Value, new Random(1), Now)!.Key);
        Ok(Send(g, new(OnlineCommandType.PassMechanism), d));
        Assert.Null(SoloRules.Play(g, d.Catalog, Manifest.Value, new Random(1), Now));
    }
}
