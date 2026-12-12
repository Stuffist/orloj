using Olomoc.Models;
using Olomoc.Online;
using Olomoc.Services;
using Olomoc.Tournaments;
using Olomoc.Zones;
using Xunit;
using static Olomoc.Tests.OnlineTestGame;

namespace Olomoc.Tests;

/// <summary>
/// The rules of an online game (real card catalog): seats and secrets, the sides' sheets, the scenario
/// and its decks, the planning, the dice, the shared table, the result.
/// </summary>
public class OnlineGameTests
{
    // ---- Lobby and sides ----

    [Fact]
    public async Task Cabals_secret_until_both_are_ready_and_never_the_tokens()
    {
        var (d, a, b) = await Cabals();
        var g = NewGame();
        Ok(Do(g, 0, new(OnlineCommandType.SetName, "Ana"), d));
        Ok(Do(g, 1, new(OnlineCommandType.SetName, "Bo"), d));
        Ok(Do(g, 0, new(OnlineCommandType.SetCabal, Cabal: a), d));
        Ok(Do(g, 0, new(OnlineCommandType.SetReady, Flag: true), d));
        Assert.Equal((null, null), (View(g, 1).Seats[0].Cabal, View(g, 1).Seats[0].Faction));
        Assert.NotNull(View(g, 0).Seats[0].Cabal);

        Ok(Do(g, 1, new(OnlineCommandType.SetCabal, Cabal: b), d));
        Ok(Do(g, 1, new(OnlineCommandType.SetReady, Flag: true), d));
        Assert.Equal(OnlineStep.Initiative, g.Step);
        Assert.NotNull(View(g, 1).Seats[0].Cabal);

        // The other's token and allowed cabals: never sent.
        g.Seats[0].TokenHash = "secret";
        g.Seats[0].AllowedCabals.Add(a);
        var view = OnlineRules.View(g, 1, new HashSet<int> { 0 });
        Assert.DoesNotContain("secret", System.Text.Json.JsonSerializer.Serialize(view, TournamentJson.Options));
        Assert.Empty(view.Seats[0].AllowedCabals);
    }

    [Fact]
    public async Task Illegal_or_unregistered_cabal_refused()
    {
        var (d, a, b) = await Cabals();
        var g = NewGame();
        Assert.All(Do(g, 0, new(OnlineCommandType.SetCabal, Cabal: a with { Cogs = a.Cogs.Take(1).ToList() }), d).Problems, p => Assert.Equal("cabalIllegal", p.Key));
        Assert.Contains(Do(g, 0, new(OnlineCommandType.SetCabal, Cabal: a with { Cogs = a.Cogs.Take(2).ToList() }), d).Problems, p => p.Key == "cabalCogs");

        // Tournament table: only the registered cabals (same cards).
        g.Seats[1].AllowedCabals.Add(a);
        Assert.Equal("onlineCabalNotRegistered", Key(Do(g, 1, new(OnlineCommandType.SetCabal, Cabal: b), d)));
        Ok(Do(g, 1, new(OnlineCommandType.SetCabal, Cabal: a with { Name = "Renommée" }), d));
    }

    [Fact]
    public async Task Each_side_sent_from_its_last_revision_checked_undone_and_its_cycle_ended_by_both()
    {
        var (d, g) = await InCycle(first: 0);
        var s = g.Seats[0];
        OnlineResult Send(Action<GameState> change, int? basedOn = null)
        {
            var next = Copy(s.State!);
            change(next);
            return Do(g, 0, new(OnlineCommandType.UpdateState, State: next, BasedOn: basedOn ?? s.StateRevision), d);
        }
        var revision = s.StateRevision;
        Ok(Send(n => n.VictoryPoints = 3));
        Assert.Equal(3, s.State!.VictoryPoints);
        Assert.Equal("onlineStale", Key(Send(n => n.VictoryPoints = 4, revision)));
        Ok(Do(g, 0, new(OnlineCommandType.Undo), d));
        Assert.Equal(0, s.State!.VictoryPoints);
        Assert.Equal("onlineNothingToUndo", Key(Do(g, 0, new(OnlineCommandType.Undo), d)));

        // Inconsistent: refused; the cycle and the name stay the server's.
        Assert.Equal("onlineState", Key(Send(n => n.Cogs[0].CogId = "3R07")));
        Assert.Equal("onlineState", Key(Send(n => n.Cogs[1].Darkness = 4)));
        Assert.Equal("onlineState", Key(Send(n => n.Bile = 4)));
        Ok(Send(n => { n.Cycle = 3; n.Name = "Pirate"; n.Cogs[0].Actions = 0; n.Cogs[0].Darkness = 3; }));
        Assert.Equal((1, "A"), (s.State!.Cycle, s.State.Name));

        // End of the cycle once both confirm: +1 Bile for the corrupted cog, the action tokens back.
        Ok(Do(g, 0, new(OnlineCommandType.SetEndCycle, Flag: true), d));
        Assert.Equal(1, g.Cycle);
        Ok(Do(g, 1, new(OnlineCommandType.SetEndCycle, Flag: true), d));
        Assert.Equal((2, GameSession.ActionsPerCycle, 1), (g.Cycle, s.State!.Cogs[0].Actions, s.State.Bile));
    }

    [Fact]
    public async Task Restart_back_to_the_lobby_names_and_cabals_kept_unless_a_result_counts()
    {
        var (d, g) = await SetUp("LOST_HYPOGEUM", "rise");
        var revision = g.Seats[0].StateRevision;
        Ok(Do(g, 0, new(OnlineCommandType.Restart), d));
        Assert.Equal((OnlineStep.Lobby, 1, (int?)null, (Scenario?)null), (g.Step, g.Cycle, g.First, g.Agenda));
        Assert.Equal((null, null, null, null), (g.Table, g.Decks, g.Planning, g.Dice));
        Assert.All(g.Seats, s => Assert.Equal((false, null, null), (s.Ready, s.Initiative, s.State)));
        Assert.Equal(["Ana", "Bo"], g.Seats.Select(s => s.Name));
        Assert.All(g.Seats, s => Assert.NotNull(s.Cabal));
        Assert.True(g.Seats[0].StateRevision > revision);

        Ok(Do(g, 0, new(OnlineCommandType.SetReady, Flag: true), d));
        Ok(Do(g, 1, new(OnlineCommandType.SetReady, Flag: true), d));
        Assert.Equal(OnlineStep.Initiative, g.Step);
        g.Result = new([1, 2], GameEnd.FourthCycle, 0, Now);
        Assert.Equal("onlineRestartResult", Key(Do(g, 0, new(OnlineCommandType.Restart), d)));
    }

    // ---- Scenario and decks ----

    [Fact]
    public async Task Decks_chosen_by_P1_then_set_up_and_dealt_once()
    {
        var (d, g) = await InCycle("LOST_HYPOGEUM");
        Assert.Equal("onlineDecksNone", Key(Do(g, 1, new(OnlineCommandType.SetUp, "rise"), d)));
        Assert.Equal("onlineNotFirst", Key(Do(g, 0, new(OnlineCommandType.SetDecks, Decks: ["PARASITE", "INDOCTRINATION"]), d)));
        Assert.Equal("onlineDecks", Key(Do(g, 1, new(OnlineCommandType.SetDecks, Decks: ["DISINFORMATION", null]), d)));
        Ok(Do(g, 1, new(OnlineCommandType.SetDecks, Flag: true), d));                          // drawn
        Assert.Contains(g.Agenda!.Artifact, Decks.Artifacts);
        Ok(Do(g, 1, new(OnlineCommandType.SetDecks, Decks: ["ROGUE", "DISINFORMATION"]), d));
        Assert.Equal("onlineNotFirst", Key(Do(g, 0, new(OnlineCommandType.SetUp, "rise"), d)));
        Assert.Equal("onlineAgendaVariant", Key(Do(g, 1, new(OnlineCommandType.SetUp, "moon"), d)));
        Assert.Null(g.Decks);                                                  // refused: nothing changed

        // « Placer + distribuer »: the doors numbered and locked, the decks dealt, then locked.
        Ok(Do(g, 1, new(OnlineCommandType.SetUp, "rise"), d));
        var doors = g.Table!.Pieces.Where(p => p.Label == "door").ToList();
        Assert.Equal(["2", "3", "4"], doors.Select(p => p.Number));
        Assert.Equal((TableManifest.BoardSize / 2, TableManifest.BoardSize / 2), (doors[0].X, doors[0].Y));
        Assert.All(doors, p => Assert.Equal((PieceKind.Marker, "objective", true), (p.Kind, p.Ref, p.Locked)));
        Assert.Equal(("ROGUE", 12), (g.Decks!.ArtifactDeck, g.Decks.Pile.Count));
        Assert.Equal("onlineDealt", Key(Do(g, 1, new(OnlineCommandType.SetUp, "rise"), d)));
        Assert.Equal("onlineDecksLocked", Key(Do(g, 1, new(OnlineCommandType.SetDecks, Decks: ["PARASITE", "DISINFORMATION"]), d)));

        // Visites: always the Rogue deck.
        var (d2, visits) = await InCycle("VISITS");
        Ok(Do(visits, 1, new(OnlineCommandType.SetDecks, Decks: ["PARASITE", "DISINFORMATION"]), d2));
        Assert.Equal("ROGUE", visits.Agenda!.Artifact);
    }

    [Fact]
    public async Task Ministries_dealt_an_Axe_card_and_3_each_hands_known_to_both()
    {
        var (_, g) = await SetUp();
        var decks = g.Decks!;
        Assert.All(decks.Hands, hand => Assert.Equal((4, 1), (hand.Count, hand.Count(id => CardDecks.Ministry(id)!.Axe))));
        Assert.Equal(CardDecks.MinistryDeck("DISINFORMATION").Order(), decks.Hands.SelectMany(h => h).Append(decks.Fallen!).Order());
        Assert.False(CardDecks.Ministry(decks.Fallen)!.Axe);

        var ana = View(g, 0).Decks!;
        Assert.Equal(decks.Hands[0], ana.MyHand);
        Assert.Equal(decks.Hands[1], ana.Hands[1]);
        Assert.Equal(decks.Fallen, ana.Fallen);
        var spectator = View(g, null).Decks!;
        Assert.Empty(spectator.MyHand);
        Assert.Equal(decks.Hands[0], spectator.Hands[0]);
    }

    [Fact]
    public async Task Mechanism_draws_the_pile_shuffled_again_when_empty_its_order_never_sent()
    {
        var (d, g) = await InCycle("PROSPECTION");
        Ok(Do(g, 1, new(OnlineCommandType.SetDecks, Decks: ["ROGUE", "DISINFORMATION"]), d));
        Ok(Do(g, 0, new(OnlineCommandType.Mechanism), d));
        var first = g.Decks!.Drawn!;
        Assert.Equal((11, 0, 1), (g.Decks.Pile.Count, g.Decks.Discard.Count, g.Decks.Mechanisms));
        Assert.Equal(("mechanism", CardDecks.Artifact(first)!.Name), (g.Log[^1].Key, g.Log[^1].Args![0]));
        Ok(Do(g, 1, new(OnlineCommandType.Mechanism), d));
        Assert.Equal([first], g.Decks.Discard);
        for (var i = 0; i < 10; i++) Ok(Do(g, 0, new(OnlineCommandType.Mechanism), d));
        Assert.Empty(g.Decks.Pile);
        Ok(Do(g, 0, new(OnlineCommandType.Mechanism), d));                       // the 12 cards shuffled again, then drawn
        Assert.Equal((11, 0), (g.Decks.Pile.Count, g.Decks.Discard.Count));
        Assert.Equal(11, View(g, 0).Decks!.PileSize);
        Ok(Do(g, 1, new(OnlineCommandType.ReshuffleArtifact), d));
        Assert.Equal((12, 0, (string?)null), (g.Decks.Pile.Count, g.Decks.Discard.Count, g.Decks.Drawn));
    }

    // ---- Planning ----

    // A full planning: the 3 activations, the propaganda, a ministry of the hand on its slot (the Axe: slot 5).
    private static List<string?> Full(OnlineGame g, int seat, string? ministry = null)
    {
        var hand = PlanningRules.Hand(g, seat);
        var min = ministry ?? hand.First(c => c.StartsWith("min:") && CardDecks.Ministry(c[4..])!.Axe);
        var slot = CardDecks.Ministry(min[4..])!.Slot ?? 5;
        var others = new Queue<string>([.. hand.Where(c => c.StartsWith("act:")), "prop:1"]);
        return Enumerable.Range(1, 5).Select(string? (i) => i == slot ? min : others.Dequeue()).ToList();
    }

    [Fact]
    public async Task Planning_the_cards_of_the_hand_once_a_single_ministry()
    {
        var (d, g) = await SetUp();
        var hand = PlanningRules.Hand(g, 0);
        Assert.Equal((3, 1, 4), (hand.Count(c => c.StartsWith("act:")), hand.Count(c => c.StartsWith("prop:")), hand.Count(c => c.StartsWith("min:"))));
        var ministry = g.Decks!.Hands[0].Select(id => $"min:{id}").First(c => !CardDecks.Ministry(c[4..])!.Axe);
        var full = Full(g, 0, ministry);
        Ok(Do(g, 0, new(OnlineCommandType.SetPlanning, Decks: full), d));
        Assert.True(PlanningRules.Complete(g, 0));

        // In any order (the players apply the constraints); one ministry; cards of the hand, once each, on 5 slots.
        var slot = CardDecks.Ministry(ministry[4..])!.Slot!.Value;
        var moved = full.ToList();
        (moved[slot - 1], moved[slot % 5]) = (moved[slot % 5], moved[slot - 1]);
        Ok(Do(g, 0, new(OnlineCommandType.SetPlanning, Decks: moved), d));
        var axe = $"min:{g.Decks.Hands[0].First(id => CardDecks.Ministry(id)!.Axe)}";
        Assert.Equal("onlinePlanningMinistries", Key(Do(g, 0, new(OnlineCommandType.SetPlanning, Decks: full.Select(c => c == "prop:1" ? axe : c).ToList()), d)));
        Assert.Equal("onlinePlanning", Key(Do(g, 0, new(OnlineCommandType.SetPlanning, Decks: full.Select(c => c == "prop:1" ? "prop:2" : c).ToList()), d)));
        Assert.Equal("onlinePlanning", Key(Do(g, 0, new(OnlineCommandType.SetPlanning, Decks: full.Select(c => c == "prop:1" ? full[0] : c).ToList()), d)));
        Assert.Equal("onlinePlanning", Key(Do(g, 0, new(OnlineCommandType.SetPlanning, Decks: full.Take(4).ToList()), d)));
        Ok(Do(g, 0, new(OnlineCommandType.SetPlanning, Decks: [full[0], null, null, null, null]), d));
        Assert.False(PlanningRules.Complete(g, 0));
    }

    [Fact]
    public async Task Phases_secret_until_revealed_once_both_are_complete_ministry_discarded_at_the_end()
    {
        var (d, g) = await SetUp();
        Assert.Equal("onlinePlanningIncomplete", Key(Do(g, 0, new(OnlineCommandType.RevealPhase), d)));
        var ana = Full(g, 0);
        Ok(Do(g, 0, new(OnlineCommandType.SetPlanning, Decks: ana), d));
        Ok(Do(g, 1, new(OnlineCommandType.SetPlanning, Decks: Full(g, 1)), d));

        var bo = View(g, 1).Planning!;
        Assert.Equal((0, true), (bo.Phase, bo.Complete.All(c => c)));
        Assert.All(bo.Revealed, r => Assert.Empty(r));
        Assert.Equal(ana, View(g, 0).Planning!.MySlots);

        Ok(Do(g, 1, new(OnlineCommandType.RevealPhase), d));
        bo = View(g, 1).Planning!;
        Assert.Equal((1, ana[0]), (bo.Phase, bo.Revealed[0].Single()));
        Assert.Equal(PlanningRules.Rank(g, 0, ana[0]!), bo.Ranks[0][0]);
        for (var i = 1; i < 5; i++) Ok(Do(g, 0, new(OnlineCommandType.RevealPhase), d));
        Assert.Equal("onlinePlanningDone", Key(Do(g, 0, new(OnlineCommandType.RevealPhase), d)));

        var played = ana.Single(c => c!.StartsWith("min:"))![4..];
        Ok(Do(g, 0, new(OnlineCommandType.SetEndCycle, Flag: true), d));
        Ok(Do(g, 1, new(OnlineCommandType.SetEndCycle, Flag: true), d));
        Assert.Equal(0, g.Planning!.Revealed);
        Assert.All(g.Planning.Slots, s => Assert.All(s, c => Assert.Null(c)));
        Assert.DoesNotContain(played, g.Decks!.Hands[0]);
        Assert.Contains(played, g.Decks.Played[0]);
    }

    // ---- Dice ----

    [Fact]
    public async Task Dice_rolled_read_and_rerolled_by_either_player_and_checked()
    {
        var (d, g) = await Started();
        List<int> Expected(int seed, int count) { var r = new Random(seed); return Enumerable.Range(0, count).Select(_ => r.Next(1, 7)).ToList(); }

        Ok(Do(g, 0, new(OnlineCommandType.RollDice, DiceRules.Action, Count: 4), d, seed: 3));
        var action = g.Dice![DiceRules.Action];
        Assert.Equal(Expected(3, 4), action.Faces);
        Assert.Equal((DiceRules.DefaultThreshold, 0, 0), (action.Threshold, action.Seat, action.Rerolls));
        // Read at 3+ by the other player; the failures rerolled, the successes kept.
        Ok(Do(g, 1, new(OnlineCommandType.SetDiceThreshold, DiceRules.Action, Threshold: 3), d));
        var before = action.Faces.ToList();
        Ok(Do(g, 1, new(OnlineCommandType.RerollDice, DiceRules.Action), d, seed: 11));
        var fresh = new Random(11);
        Assert.Equal(before.Select(f => f >= 3 ? f : fresh.Next(1, 7)), action.Faces);
        Assert.Equal((1, 1, 3), (action.Rerolls, action.Seat, action.Threshold));
        // The reaction, seen by the spectator too.
        Ok(Do(g, 1, new(OnlineCommandType.RollDice, DiceRules.Reaction, Count: 2, Threshold: 4), d));
        var view = View(g, null).Dice!;
        Assert.Equal((4, 2, 4), (view[DiceRules.Action].Faces.Count, view[DiceRules.Reaction].Faces.Count, view[DiceRules.Reaction].Threshold));

        Assert.Equal("onlineDiceCount", Key(Do(g, 0, new(OnlineCommandType.RollDice, DiceRules.Action, Count: 0), d)));
        Assert.Equal("onlineDiceCount", Key(Do(g, 0, new(OnlineCommandType.RollDice, DiceRules.Action, Count: DiceRules.MaxDice + 1), d)));
        Assert.Equal("onlineDiceThreshold", Key(Do(g, 0, new(OnlineCommandType.RollDice, DiceRules.Action, Count: 3, Threshold: 6), d)));
        Assert.Equal("onlineDice", Key(Do(g, 0, new(OnlineCommandType.RollDice, "bonus", Count: 3), d)));
        g.Step = OnlineStep.Finished;
        Assert.Equal("onlineStep", Key(Do(g, 0, new(OnlineCommandType.RollDice, DiceRules.Action, Count: 3), d)));
    }

    // ---- Table ----

    // A token of a cog of the side's cabal, put down by a player (either one).
    private static TablePiece Cog(OnlineGame g, AppData d, int side, string id, int by = 0, double x = 50, double y = 50)
    {
        Ok(Do(g, by, new(OnlineCommandType.AddPiece, id, Piece: PieceKind.Cog, Side: side, X: x, Y: y), d));
        return g.Table!.Pieces.Last();
    }

    [Fact]
    public async Task Pieces_put_down_moved_and_removed_by_either_player_within_the_mat_and_its_limit()
    {
        var (d, g) = await InCycle();
        var mine = Cog(g, d, 0, "2R08");
        Assert.Equal((PieceKind.Cog, 0, "2R08"), (mine.Kind, mine.Seat, mine.Ref));
        var rev = g.Revision;
        Ok(Do(g, 0, new(OnlineCommandType.MovePiece, PieceId: mine.Id, X: 50, Y: 120.5), d));
        Assert.True(g.Revision > rev);
        Ok(Do(g, 0, new(OnlineCommandType.MovePiece, PieceId: mine.Id, Rotation: -30), d));      // rotation alone keeps the place
        Ok(Do(g, 1, new(OnlineCommandType.MovePiece, PieceId: mine.Id, X: 10, Y: 10), d));       // the opponent too, as on Vassal
        Assert.Equal((10.0, 10.0, 330), (mine.X, mine.Y, mine.Rotation));
        Ok(Do(g, 1, new(OnlineCommandType.RemovePiece, PieceId: mine.Id), d));
        Assert.Empty(g.Table!.Pieces);

        // A cog of a cabal only, on its side (3R06: in both, the player's unless asked); a known board.
        Assert.Equal("onlineTablePiece", Key(Do(g, 0, new(OnlineCommandType.AddPiece, "1R03", Piece: PieceKind.Cog, X: 10, Y: 10), d)));
        Assert.Equal("onlineTablePiece", Key(Do(g, 0, new(OnlineCommandType.AddPiece, "2R11", Piece: PieceKind.Cog, Side: 0, X: 10, Y: 10), d)));
        Assert.Equal(1, Cog(g, d, 1, "3R06").Seat);
        Assert.Equal(0, Cog(g, d, 0, "3R06").Seat);
        Assert.Equal("onlineTablePiece", Key(Do(g, 1, new(OnlineCommandType.SetBoard, "moon"), d)));

        // Around the board only, both coordinates; an existing piece.
        var piece = g.Table.Pieces[0];
        Assert.Equal("onlineTablePosition", Key(Do(g, 0, new(OnlineCommandType.MovePiece, PieceId: piece.Id, X: 500, Y: 10), d)));
        Assert.Equal("onlineTablePosition", Key(Do(g, 0, new(OnlineCommandType.MovePiece, PieceId: piece.Id, X: double.NaN, Y: 10), d)));
        Assert.Equal("onlineTablePosition", Key(Do(g, 0, new(OnlineCommandType.MovePiece, PieceId: piece.Id, X: 10), d)));
        Assert.Equal("onlineTablePiece", Key(Do(g, 0, new(OnlineCommandType.MovePiece, PieceId: 999, X: 10, Y: 10), d)));

        var marker = new OnlineCommand(OnlineCommandType.AddPiece, "polisec", Piece: PieceKind.Marker, X: 5, Y: 5);
        while (g.Table.Pieces.Count < TableRules.MaxPieces) Ok(Do(g, 0, marker, d));
        Assert.Equal("onlineTableFull", Key(Do(g, 0, marker, d)));
        g.Step = OnlineStep.Finished;
        Assert.Equal("onlineStep", Key(Do(g, 0, new(OnlineCommandType.MovePiece, PieceId: piece.Id, X: 5, Y: 5), d)));
    }

    [Fact]
    public async Task Terrain_locked_in_place_objectives_taken_by_a_side()
    {
        var (d, g) = await InCycle();
        Ok(Do(g, 0, new(OnlineCommandType.AddPiece, Manifest.Value.Terrain[0].Id, Piece: PieceKind.Terrain, X: 100, Y: 100), d));
        var terrain = g.Table!.Pieces.Last();
        Ok(Do(g, 1, new(OnlineCommandType.SetLock, PieceId: terrain.Id, Flag: true), d));
        Assert.Equal("onlineTableLocked", Key(Do(g, 0, new(OnlineCommandType.MovePiece, PieceId: terrain.Id, X: 10, Y: 10), d)));
        Assert.Equal("onlineTableLocked", Key(Do(g, 0, new(OnlineCommandType.RemovePiece, PieceId: terrain.Id), d)));
        Ok(Do(g, 0, new(OnlineCommandType.SetLock, PieceId: terrain.Id, Flag: false), d));
        Ok(Do(g, 0, new(OnlineCommandType.MovePiece, PieceId: terrain.Id, X: 10, Y: 10), d));

        Ok(Do(g, 0, new(OnlineCommandType.AddPiece, "objective", Piece: PieceKind.Marker, X: 200, Y: 200), d));
        var objective = g.Table.Pieces.Last();
        Ok(Do(g, 0, new(OnlineCommandType.SetClaim, PieceId: objective.Id, Side: 1, Flag: true), d));
        Ok(Do(g, 1, new(OnlineCommandType.SetClaim, PieceId: objective.Id, Side: 0, Flag: true), d));
        Assert.Equal([0, 1], objective.Claims);
        Ok(Do(g, 0, new(OnlineCommandType.SetClaim, PieceId: objective.Id, Side: 1, Flag: false), d));
        Assert.Equal([0], View(g, null).Table!.Pieces.Last().Claims);
        Assert.Equal("onlineTablePiece", Key(Do(g, 0, new(OnlineCommandType.SetClaim, PieceId: objective.Id, Side: 2, Flag: true), d)));
        Assert.Equal("onlineTablePiece", Key(Do(g, 0, new(OnlineCommandType.SetClaim, PieceId: terrain.Id, Side: 0, Flag: true), d)));
    }

    [Fact]
    public async Task Undo_takes_back_the_players_own_latest_action_on_the_table_or_their_side()
    {
        var (d, g) = await InCycle();
        var piece = Cog(g, d, 0, "2R08", x: 50, y: 50);
        Ok(Do(g, 0, new(OnlineCommandType.MovePiece, PieceId: piece.Id, X: 100, Y: 100, Rotation: 90), d));
        Ok(Do(g, 1, new(OnlineCommandType.AddPiece, "objective", Piece: PieceKind.Marker, X: 200, Y: 200), d));
        Ok(Do(g, 0, new(OnlineCommandType.SetBoard, "mez"), d));

        // The latest first: the mat, then the move, then the cog put down; the other player's objective stays.
        Ok(Do(g, 0, new(OnlineCommandType.Undo), d));
        Assert.Equal(TableRules.DefaultBoard, g.Table!.Board);
        Ok(Do(g, 0, new(OnlineCommandType.Undo), d));
        var back = g.Table.Pieces.Single(p => p.Id == piece.Id);
        Assert.Equal((50.0, 50.0, 0), (back.X, back.Y, back.Rotation));
        Ok(Do(g, 0, new(OnlineCommandType.Undo), d));
        Assert.Equal(["objective"], g.Table.Pieces.Select(p => p.Ref));
        Assert.Equal("onlineNothingToUndo", Key(Do(g, 0, new(OnlineCommandType.Undo), d)));

        // A piece removed comes back as it was; the side and the table in one history.
        var objective = g.Table.Pieces.Single();
        var revision = g.Seats[1].StateRevision;
        var sheet = Copy(g.Seats[1].State!);
        sheet.VictoryPoints = 2;
        Ok(Do(g, 1, new(OnlineCommandType.UpdateState, State: sheet, BasedOn: revision), d));
        Ok(Do(g, 1, new(OnlineCommandType.RemovePiece, PieceId: objective.Id), d));
        Ok(Do(g, 1, new(OnlineCommandType.Undo), d));
        Assert.Equal(objective.Id, g.Table.Pieces.Single().Id);
        Ok(Do(g, 1, new(OnlineCommandType.Undo), d));
        Assert.Equal(0, g.Seats[1].State!.VictoryPoints);

        // Emptied at the end of the cycle.
        Ok(Do(g, 0, new(OnlineCommandType.SetEndCycle, Flag: true), d));
        Ok(Do(g, 1, new(OnlineCommandType.SetEndCycle, Flag: true), d));
        Assert.All(g.Seats, s => Assert.Empty(s.History));
    }

    [Fact]
    public async Task A_ready_made_table_replaces_the_terrain_keeps_clear_of_the_agenda_and_is_undone()
    {
        var (d, g) = await SetUp("PROSPECTION", "h-rise");
        Ok(Do(g, 0, new(OnlineCommandType.AddPiece, "antenne", Piece: PieceKind.Terrain, X: 100, Y: 100), d));
        var before = g.Table!.Pieces.Select(p => (p.Id, p.Ref)).ToList();
        Assert.Equal(["esplanade", "passage", "refinery", "tanks"], TableLayouts.Offered("PROSPECTION", DeckRules.Started(g), g.Table, Manifest.Value).Select(l => l.Id));
        Assert.Equal("onlineLayout", Key(Do(g, 0, new(OnlineCommandType.SetLayout, "nowhere"), d)));

        Ok(Do(g, 0, new(OnlineCommandType.SetLayout, "refinery"), d));        // either player: the table is shared
        var terrain = g.Table.Pieces.Where(p => p.Kind == PieceKind.Terrain).Select(p => p.Ref).Order();
        Assert.Equal(TableLayouts.Of("refinery")!.Pieces.Select(p => p.Ref).Order(), terrain);
        Assert.Equal(5, g.Table.Pieces.Count(p => p.Label == "secret"));
        Ok(Do(g, 0, new(OnlineCommandType.Undo), d));
        Assert.Equal(before, g.Table.Pieces.Select(p => (p.Id, p.Ref)));

        // Once a phase is revealed: too late.
        g.Planning = new OnlinePlanning { Revealed = 1 };
        Assert.Equal("onlineLayoutLate", Key(Do(g, 1, new(OnlineCommandType.SetLayout, "esplanade"), d)));
    }

    // ---- Result ----

    [Fact]
    public async Task Result_confirmed_once_over_by_either_player_unless_recorded_by_a_tournament()
    {
        var (d, g) = await InCycle();
        Assert.Equal("onlineNotOver", Key(Do(g, 0, new(OnlineCommandType.ConfirmResult, Vp: [5, 3]), d)));

        // Bile at 3 for Bo: over, the end is the Bile.
        var s = g.Seats[1];
        var next = Copy(s.State!);
        next.Bile = GameSession.MaxBile;
        Ok(Do(g, 1, new(OnlineCommandType.UpdateState, State: next, BasedOn: s.StateRevision), d));
        Assert.Equal("victoryPoints", Key(Do(g, 0, new(OnlineCommandType.ConfirmResult, Vp: [5]), d)));
        Assert.Equal("victoryPoints", Key(Do(g, 0, new(OnlineCommandType.ConfirmResult, Vp: [5, -1]), d)));
        Ok(Do(g, 0, new(OnlineCommandType.ConfirmResult, Vp: [5, 3]), d));
        Assert.Equal((OnlineStep.Finished, GameEnd.Bile, (int?)0, false), (g.Step, g.Result!.End, g.Result.ConfirmedBy, g.Result.Recorded));

        // Corrected by the other player: replaced; seen by everyone.
        Ok(Do(g, 1, new(OnlineCommandType.ConfirmResult, Vp: [6, 3]), d));
        Assert.Equal((6, (int?)1), (g.Result!.Vp[0], g.Result.ConfirmedBy));
        Assert.Equal(g.Result, View(g, null).Result);

        g.Tournament = new("T1", 1, 1);
        g.Result = g.Result with { Recorded = true };
        Assert.Equal("onlineResultRecorded", Key(Do(g, 1, new(OnlineCommandType.ConfirmResult, Vp: [7, 3]), d)));
    }

    [Fact]
    public async Task The_end_read_from_the_sheets_and_the_duel_for_the_Block_without_names()
    {
        var (_, g) = await InCycle();
        Assert.Equal(GameEnd.FourthCycle, OnlineRules.EndOf(g));
        g.Seats[0].State!.Hunt = 2;
        g.Seats[1].State!.Hunt = 1;
        Assert.Equal(GameEnd.PoliSec, OnlineRules.EndOf(g));
        Assert.True(OnlineRules.Ended(g));

        g.Seats[0].State!.VictoryPoints = 4;
        var result = OnlineRules.ResultFromSheets(g, Now);
        Assert.Equal([4, 0], result.Vp);
        Assert.Null(result.ConfirmedBy);
        var duel = OnlineRules.ZoneGameOf(g, result)!;
        Assert.Equal((GameFormat.Duel, DateOnly.FromDateTime(Now.UtcDateTime), TableSide.B, GameEnd.PoliSec, "VISITS"),
            (duel.Format, duel.PlayedOn, duel.First, duel.End, duel.Scenario?.Id));
        Assert.Equal(("MAISEL", 4, 0, 3), (duel.A.Players[0].Faction, duel.A.Vp, duel.B.Vp, duel.B.Players[0].Cabal!.Cogs.Count));
        Assert.All(duel.Players, p => Assert.Null(p.Name));
        Assert.All(duel.Players, p => Assert.Null(p.Cabal!.Name));             // the cabal's name may be a person's
    }
}
