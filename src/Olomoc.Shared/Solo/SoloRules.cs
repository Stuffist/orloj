using System.Globalization;
using Olomoc.Models;
using Olomoc.Online;
using Olomoc.Services;
using Olomoc.Tournaments;

namespace Olomoc.Solo;

/// <summary>
/// The solo mode (« Seul — le Bloc vous attend », Occicat, November 2026) on top of the online game's
/// rules, played on the device: the player is P1 (seat 0), the System P2 (seat 1).
/// <list type="bullet">
/// <item>Setup (p.2, p.4): the starter decks (Ministries « Désinformation », Artefact « Rogue »: its 12
/// cards shuffled, then 1 to 3 Rogues on top by the hostility); the System's cabal: the Queen, the Hunter,
/// the Vermin, without gifts, one on each numbered point of the Block (1: left, 2: top, 3: right; the
/// player deploys on the bottom edge), at random; 5 agendas only.</item>
/// <item>Planning (p.3): a random row for the System, a ministry drawn unseen, regardless of its
/// constraint; once a phase is revealed, the player has the System play its card (its brain decides,
/// <see cref="ISoloOpponent"/>; moves are made on the table, the player resolves the attacks with the dice
/// and the sheets); propaganda: its highest rank cog.</item>
/// <item>Adjustments (p.3): Le choix du roi always gives the Darkness token; Influence putride pushes
/// directly toward the Vermin; Faille quantique placed by the System: directly toward its highest rank cog;
/// Désinformation: the player's unrevealed cards shuffled in their slots.</item>
/// <item>Victory (p.4): the System scores X + W when one of the player's cogs is taken out of action (its
/// rank, the attacker's); the player wins with 5 VP more than the System at the end of the 4th cycle
/// without the hunt at 3, or if the System's Bile reaches 3.</item>
/// </list>
/// </summary>
public static class SoloRules
{
    public const string Code = "SOLO";
    public const string Queen = "1R09", Hunter = "2R08", Vermin = "3R07";
    public static readonly IReadOnlyList<string> SystemCogs = [Queen, Hunter, Vermin];
    public const string SystemFaction = "OTHERS";
    /// <summary>The agendas the solo mode can play (p.4).</summary>
    public static readonly IReadOnlyList<string> Agendas = ["PROSPECTION", QuantumAnomaly, OnlineRules.Visits, "LOST_HYPOGEUM", QuantarBatteries];
    public const string QuantumAnomaly = "QUANTUM_ANOMALY", QuantarBatteries = "QUANTAR_BATTERIES";
    /// <summary>The starter decks.</summary>
    public const string MinistryDeck = "DISINFORMATION", ArtifactDeck = CardDecks.Rogue;
    public const int AdvanceCost = 1, MeleeCost = 1, RestCost = 1, ChargeCost = 2;
    /// <summary>Action tokens a propaganda gives to the cog it activates (at most the cycle's 4).</summary>
    public const int PropagandaActions = 2;
    /// <summary>The player wins with this many victory points more than the System.</summary>
    public const int VictoryMargin = 5;
    /// <summary>Rank of a Rogue (the attacker's W).</summary>
    public const int RogueRank = 2;
    /// <summary>Steps of the System in a row at most (a safety: each one spends tokens or ends).</summary>
    private const int MaxSteps = 20;

    private const int P = SoloGame.PlayerSeat, S = SoloGame.SystemSeat;

    // ---- Setup ----

    /// <summary>The numbered point n (1 to 3) of the Block: the middle of its left, top and right edges (mm).</summary>
    public static Point PointOf(int n) => n switch
    {
        1 => new(0, TableManifest.BoardSize / 2),
        2 => new(TableManifest.BoardSize / 2, 0),
        _ => new(TableManifest.BoardSize, TableManifest.BoardSize / 2),
    };

    /// <summary>The System's Quantar battery: 2″ from point 2, on the median line (P1 places none).</summary>
    public static AgendaElement SystemBattery => new("battery", 0, -TableManifest.BoardSize / 2 / TableManifest.MmPerInch + 2, Owner: 1);

    /// <summary>
    /// The ready-made tables a solo game of the agenda can be set up with: those keeping the rules with
    /// its elements, those of the variant (null: of one of them at least, the variant then drawn among those).
    /// </summary>
    public static IReadOnlyList<TableLayout> Layouts(string agenda, string? variant, TableManifest manifest)
    {
        if (agenda == QuantarBatteries) return TableLayouts.Compatible(agenda, [SystemBattery], manifest);
        if (AgendaSetups.Of(agenda) is not { Variants.Count: > 0 } setup) return TableLayouts.Compatible(agenda, [], manifest);
        var variants = setup.Variants.Where(v => variant is null || v.Id == variant).ToList();
        return TableLayouts.All.Where(l => variants.Any(v => TableLayouts.Fits(l, agenda, v.Elements, manifest))).ToList();
    }

    /// <summary>A new solo game, set up and planned (null: the problems that prevent it).</summary>
    public static (OnlineGame? Game, IReadOnlyList<Problem> Problems) Create(SoloOptions o, CatalogService catalog, TableManifest manifest,
        Random random, DateTimeOffset now)
    {
        if (!Agendas.Contains(o.Agenda)) return (null, [Problem.Of("scenario")]);
        if (o.Hostility is < Hostility.Amateur or > Hostility.Reckless) return (null, [Problem.Of("soloHostility")]);
        var problems = OnlineRules.CheckCabal(o.Cabal, catalog);
        if (problems.Count > 0) return (null, problems);
        var system = SystemCogs.Select(catalog.CogById).ToArray();
        if (system.Any(c => c is null)) return (null, [Problem.Of("cabalMissing", string.Join(", ", SystemCogs))]);
        // The agenda's elements: P1 places no Quantar battery, the System's 2″ from point 2 on the median
        // line; otherwise those of the variant (drawn among those the ready-made table keeps the rules with).
        var layout = o.Layout is null ? null : TableLayouts.Of(o.Layout);
        if (o.Layout is not null && layout is null) return (null, [Problem.Of("onlineLayout")]);
        AgendaVariant? variant = null;
        IReadOnlyList<AgendaElement> elements = [];
        if (o.Agenda == QuantarBatteries) elements = [SystemBattery];
        else if (AgendaSetups.Of(o.Agenda) is { Variants.Count: > 0 } setup)
        {
            var variants = setup.Variants.Where(v => v.Id == o.Variant).ToList() is { Count: > 0 } chosen ? chosen : [.. setup.Variants];
            var fitting = layout is null ? variants : variants.Where(v => TableLayouts.Fits(layout, o.Agenda, v.Elements, manifest)).ToList();
            variant = fitting.Count switch { 0 => variants[0], 1 => fitting[0], _ => fitting[random.Next(fitting.Count)] };
            elements = variant.Elements;
        }
        if (layout is not null && TableLayouts.Check(layout, o.Agenda, elements, manifest) is { } bad) return (null, [bad]);
        var resolved = catalog.Resolve(o.Cabal);
        var name = o.PlayerName.Trim() is { Length: > 0 } n ? n[..Math.Min(n.Length, OnlineRules.MaxNameLength)] : "P1";

        var g = new OnlineGame
        {
            Code = Code, CreatedAt = now, UpdatedAt = now, Step = OnlineStep.Cycle, First = P,
            Agenda = new Scenario(o.Agenda, Artifact: ArtifactDeck, Ministry: MinistryDeck),
            Solo = new SoloGame { Opponent = SoloOpponents.Get(o.Opponent).Key, Hostility = o.Hostility },
            Seats =
            {
                new Seat { Name = name, Cabal = o.Cabal, Ready = true, State = GameSession.NewGame(o.Cabal.Name, resolved.Faction, resolved.Cogs, resolved.Equipment) },
                new Seat { Name = o.SystemName, Ready = true, State = GameSession.NewGame(null, SystemFaction, system, new Equipment?[system.Length]) },
            },
        };
        g.Table = TableRules.Create(g);
        OnlineRules.Log(g, null, now, "soloStart", ((int)o.Hostility).ToString(CultureInfo.InvariantCulture));
        OnlineRules.Log(g, P, now, "agenda", o.Agenda);

        if (o.Agenda == QuantarBatteries) AgendaSetups.Put(g, elements);
        else if (variant is not null && AgendaSetups.Place(g, P, variant.Id, manifest, now) is { } p) return (null, [p]);
        if (layout is not null)
        {
            TableLayouts.Put(g, layout, o.Agenda);
            OnlineRules.Log(g, P, now, "layoutPlaced", layout.Id);
        }
        DeckRules.SetUp(g, P, random, now);
        Deploy(g, catalog, manifest, random, now);
        After(g, null, catalog, manifest, random, now);
        return (g, []);
    }

    // The System's cogs, one on each numbered point, at random, facing the centre.
    private static void Deploy(OnlineGame g, CatalogService catalog, TableManifest manifest, Random random, DateTimeOffset now)
    {
        var order = SystemCogs.ToArray();
        random.Shuffle(order);
        g.Solo!.Points = [.. order];
        for (var i = 0; i < order.Length; i++)
        {
            var r = SoloBoard.Radius(order[i], catalog, manifest);
            var edge = PointOf(i + 1);
            var at = edge + (new Point(TableManifest.BoardSize / 2, TableManifest.BoardSize / 2) - edge).Unit * r;
            g.Table!.Pieces.Add(new TablePiece
            {
                Id = g.Table.NextId++, Kind = PieceKind.Cog, Ref = order[i], Seat = S,
                X = Math.Round(at.X, 1), Y = Math.Round(at.Y, 1), Rotation = (90 * (i + 1)) % 360,
            });
        }
        OnlineRules.Log(g, S, now, "soloDeploy", [.. order.Select(Cog)]);
    }

    // ---- The player's commands ----

    /// <summary>Commands of the online game the player may send in solo (the lobby and the setup are done by <see cref="Create"/>).</summary>
    public static bool Allowed(OnlineCommandType type) => type is OnlineCommandType.UpdateState or OnlineCommandType.Undo
        or OnlineCommandType.SetEndCycle or OnlineCommandType.SetBoard or OnlineCommandType.AddPiece or OnlineCommandType.MovePiece
        or OnlineCommandType.RemovePiece or OnlineCommandType.SetAuras or OnlineCommandType.SetMagnet or OnlineCommandType.SetLock
        or OnlineCommandType.SetClaim or OnlineCommandType.RollDice or OnlineCommandType.RerollDice or OnlineCommandType.SetDiceThreshold
        or OnlineCommandType.Mechanism or OnlineCommandType.ReshuffleArtifact or OnlineCommandType.IndraSwap
        or OnlineCommandType.SetPlanning or OnlineCommandType.RevealPhase or OnlineCommandType.PassMechanism;

    /// <summary>
    /// A command of the player (seat 0), then what the System does about it: its end of cycle with the
    /// player's, its planning of the new cycle, Désinformation, a Faille quantique it draws, the player's cogs
    /// out of action. A new phase is only revealed once the System has played its card of the last one.
    /// </summary>
    public static OnlineResult Apply(OnlineGame g, OnlineCommand c, CatalogService catalog, TableManifest manifest, Random random, DateTimeOffset now)
    {
        if (g.Solo is null || !Allowed(c.Type)) return new([Problem.Of("soloCommand")]);
        if (c.Type == OnlineCommandType.RevealPhase && Unplayed(g) is { } phase) return new([Problem.Of("soloSystemTurn", (phase + 1).ToString(CultureInfo.InvariantCulture))]);
        var result = OnlineRules.Apply(g, P, c, catalog, random, now, manifest);
        if (!result.Ok) return result;
        if (c is { Type: OnlineCommandType.SetEndCycle, Flag: true } && g.Step == OnlineStep.Cycle)
            OnlineRules.Apply(g, S, new(OnlineCommandType.SetEndCycle, Flag: true), catalog, random, now, manifest);
        After(g, c.Type, catalog, manifest, random, now);
        g.UpdatedAt = now;
        return result;
    }

    /// <summary>The System's sheet changed by the player (wounds, tokens…), from its last revision.</summary>
    public static OnlineResult UpdateSystem(OnlineGame g, GameState state, string? note, CatalogService catalog, TableManifest manifest,
        Random random, DateTimeOffset now)
    {
        if (g.Solo is null) return new([Problem.Of("soloCommand")]);
        var result = OnlineRules.Apply(g, S, new(OnlineCommandType.UpdateState, State: state, BasedOn: g.Seats[S].StateRevision, Note: note),
            catalog, random, now, manifest);
        if (result.Ok) After(g, OnlineCommandType.UpdateState, catalog, manifest, random, now);
        return result;
    }

    // What follows any change: the cycle's state, a phase revealed, a Mécanisme, the planning, the credits.
    private static void After(OnlineGame g, OnlineCommandType? type, CatalogService catalog, TableManifest manifest, Random random, DateTimeOffset now)
    {
        var solo = g.Solo!;
        if (solo.Cycle != g.Cycle)
        {
            solo.Cycle = g.Cycle;
            solo.Played.Clear();
            solo.Used.Clear();
            solo.Generic.Clear();
            solo.Turn = null;
        }
        if (type == OnlineCommandType.RevealPhase) Revealed(g, random, now);
        if (g.Decks is { } decks && decks.Mechanisms > solo.Mechanisms)
        {
            solo.Mechanisms = decks.Mechanisms;
            if (decks.Drawn is { } drawn && drawn.StartsWith("faille-quantique", StringComparison.Ordinal))
                Rift(g, drawn.EndsWith("plus", StringComparison.Ordinal), catalog, manifest, random, now);
        }
        Plan(g, catalog, manifest, random, now);
        Credits(g, now);
    }

    // The System's planning of the cycle, once its row is empty.
    private static void Plan(OnlineGame g, CatalogService catalog, TableManifest manifest, Random random, DateTimeOffset now)
    {
        if (g.Step != OnlineStep.Cycle || OnlineRules.IsOver(g)) return;
        if (g.Planning?.Slots[S].Any(c => c is not null) == true) return;
        var hand = PlanningRules.Hand(g, S);
        if (hand.Count == 0) return;
        var slots = Brain(g).Plan(Situation(g, catalog, manifest), hand, random);
        if (PlanningRules.Apply(g, S, new(OnlineCommandType.SetPlanning, Decks: slots), now) is null)
            OnlineRules.Log(g, S, now, "soloPlanned");
    }

    // A phase revealed: Désinformation (either side) shuffles the player's unrevealed cards; Surveillance
    // constrains the next cycle's planning.
    private static void Revealed(OnlineGame g, Random random, DateTimeOffset now)
    {
        if (g.Planning is not { Revealed: > 0 } planning) return;
        var phase = planning.Revealed - 1;
        var cards = planning.Slots.Select(s => s.ElementAtOrDefault(phase)).ToList();
        if (cards.Contains(PlanningCard.Ministry("desinformation")))
        {
            var mine = planning.Slots[P];
            var hidden = Enumerable.Range(planning.Revealed, PlanningRules.Slots - planning.Revealed).Where(i => mine[i] is not null).ToList();
            var shuffled = hidden.Select(i => mine[i]).ToArray();
            random.Shuffle(shuffled);
            for (var k = 0; k < hidden.Count; k++) mine[hidden[k]] = shuffled[k];
            OnlineRules.Log(g, P, now, "soloDisinformation");
        }
        if (cards.Contains(PlanningCard.Ministry("surveillance"))) g.Solo!.SurveillanceCycle = g.Cycle + 1;
    }

    /// <summary>The revealed phase whose System card is not played yet (null: none).</summary>
    public static int? Unplayed(OnlineGame g) =>
        g is { Solo: { } solo, Planning.Revealed: > 0 } && !solo.Played.Contains(g.Planning.Revealed - 1) ? g.Planning.Revealed - 1 : null;

    // ---- The System's turn ----

    /// <summary>
    /// The System plays its card of the phase revealed last: a ministry (its effect, applied by the
    /// player), or the activation of a cog (its own, or its highest rank cog for a propaganda), which acts
    /// until it is done or attacks (the player resolves the attack, then <see cref="Continue"/>).
    /// </summary>
    public static Problem? Play(OnlineGame g, CatalogService catalog, TableManifest manifest, Random random, DateTimeOffset now)
    {
        if (g.Solo is not { } solo || g.Step != OnlineStep.Cycle || OnlineRules.IsOver(g)) return Problem.Of("onlineStep");
        if (Unplayed(g) is not { } phase) return Problem.Of("soloNoPhase");
        if (solo.Turn is { Done: false }) return Problem.Of("soloTurn");
        // Equal ranks: the priority first (a Mécanisme drawn or passed), to know who plays first.
        if (PlanningRules.PendingTie(g) == phase) return Problem.Of("soloTie");
        var card = g.Planning!.Slots[S].ElementAtOrDefault(phase) ?? "";
        var turn = new SoloTurn { Phase = phase, Card = card };
        solo.Turn = turn;
        switch (card.Split(':', 2))
        {
            case ["act", var cog]:
                turn.CogId = cog;
                Step(turn, "activation", Cog(cog));
                break;
            case ["prop", _]:
                turn.CogId = Brain(g).Propaganda(Situation(g, catalog, manifest), random);
                if (turn.CogId is { } chosen && g.Seats[S].State!.Cogs.FirstOrDefault(c => c.CogId == chosen) is { } state)
                {
                    state.Actions = Math.Min(GameSession.ActionsPerCycle, state.Actions + PropagandaActions);
                    g.Seats[S].StateRevision++;
                }
                Step(turn, "propaganda", turn.CogId is { } id ? Cog(id) : "");
                break;
            case ["min", var ministry]:
                Step(turn, "ministry", ministry);
                break;
        }
        OnlineRules.Log(g, S, now, "soloPlays", (phase + 1).ToString(CultureInfo.InvariantCulture), card);
        if (turn.CogId is null) End(g, turn);
        else Run(g, turn, catalog, manifest, random, now);
        Touch(g, now);
        return null;
    }

    /// <summary>The attack resolved by the player: the activated System cog goes on.</summary>
    public static Problem? Continue(OnlineGame g, CatalogService catalog, TableManifest manifest, Random random, DateTimeOffset now)
    {
        if (g.Solo?.Turn is not { Done: false } turn) return Problem.Of("soloNoTurn");
        Run(g, turn, catalog, manifest, random, now);
        Touch(g, now);
        return null;
    }

    /// <summary>The System's card of the phase not played (the player judges it cannot be: blocked…), or its activation stopped.</summary>
    public static Problem? Pass(OnlineGame g, DateTimeOffset now)
    {
        if (g.Solo is not { } solo) return Problem.Of("soloCommand");
        if (solo.Turn is { Done: false } turn)
        {
            Step(turn, "passed");
            End(g, turn);
        }
        else if (Unplayed(g) is { } phase)
        {
            solo.Turn = new SoloTurn { Phase = phase, Card = g.Planning!.Slots[S].ElementAtOrDefault(phase) ?? "", Done = true };
            Step(solo.Turn, "passed");
            solo.Played.Add(phase);
        }
        else return Problem.Of("soloNoPhase");
        OnlineRules.Log(g, S, now, "soloPass");
        Touch(g, now);
        return null;
    }

    // The activated cog acts, step by step, until it stops or attacks.
    private static void Run(OnlineGame g, SoloTurn turn, CatalogService catalog, TableManifest manifest, Random random, DateTimeOffset now)
    {
        turn.Waiting = false;
        for (var i = 0; i < MaxSteps && !turn.Done && !turn.Waiting; i++)
        {
            var s = Situation(g, catalog, manifest);
            var action = Brain(g).Next(s, turn.CogId!, random);
            if (action.Kind == SoloActionKind.Stop || !Execute(g, s, turn, action, now))
            {
                Step(turn, $"stop.{action.Detail ?? "none"}", Cog(turn.CogId!));
                End(g, turn);
            }
        }
        if (!turn.Done && !turn.Waiting) End(g, turn);
    }

    private static void End(OnlineGame g, SoloTurn turn)
    {
        turn.Done = true;
        turn.Waiting = false;
        if (!g.Solo!.Played.Contains(turn.Phase)) g.Solo.Played.Add(turn.Phase);
    }

    /// <summary>Applies a System cog's action (false: it cannot, which ends the activation).</summary>
    private static bool Execute(OnlineGame g, SoloSituation s, SoloTurn turn, SoloAction a, DateTimeOffset now)
    {
        var seat = g.Seats[S];
        var me = s.Board.Cog(S, a.CogId);
        var state = s.SystemCog(a.CogId);
        var target = a.Target is { } t ? s.Board.Cog(P, t) : null;
        if (me is null || state is null) return false;
        switch (a.Kind)
        {
            case SoloActionKind.Rest when state.Actions >= RestCost:
                state.Actions -= RestCost;
                if (a.Detail == "stunned") state.Stunned = false;
                else state.Darkness = Math.Max(0, state.Darkness - 1);
                Step(turn, a.Detail == "stunned" ? "rest.stunned" : "rest.darkness", Cog(a.CogId));
                break;

            case SoloActionKind.Ability when target is not null && SoloAbilities.Of(a.CogId).FirstOrDefault(x => x.Index == a.Ability) is { } ability:
                var card = s.Catalog.CogById(a.CogId)?.Abilities.ElementAtOrDefault(a.Ability);
                if (card is not null && card.ActionCost > state.Actions) return false;
                state.Actions -= card?.ActionCost ?? 0;
                g.Solo!.Used.Add(UseKey(s.Phase, a.CogId, a.Ability));
                if (ability.Effect == SoloAbilities.KingsChoice)
                {
                    var player = new GameSession(g.Seats[P].State!);
                    var slot = player.State.Cogs.FindIndex(c => c.CogId == target.CogId);
                    if (slot >= 0) player.AdjustDarkness(slot, 1);
                    g.Seats[P].StateRevision++;
                    Step(turn, "kingsChoice", Cog(a.CogId), Cog(target.CogId));
                }
                else if (ability.Effect == SoloAbilities.PutridInfluence)
                {
                    var moved = MoveTo(g, target.PieceId, target.At, SoloGeometry.PushToward(s.Board, target, me.At, me.Radius));
                    Step(turn, "putridInfluence", Cog(a.CogId), Cog(target.CogId), Inches(moved));
                }
                break;

            case SoloActionKind.Melee when target is not null && state.Actions >= MeleeCost
                                           && SoloLimits.Left(s, a.CogId, GenericAbility.Attack) && SoloGeometry.Engaged(me, target):
                state.Actions -= MeleeCost;
                SoloLimits.Count(s, a.CogId, GenericAbility.Attack);
                g.Solo!.Attackers[target.CogId] = a.CogId;
                Attack(g, turn, "melee", a.CogId, target);
                break;

            case SoloActionKind.Charge when target is not null && state.Actions >= ChargeCost && SoloLimits.Left(s, a.CogId, GenericAbility.Charge)
                                            && SoloGeometry.ChargeEnd(s.Board, me, target, s.Quarter) is { } end:
                state.Actions -= ChargeCost;
                SoloLimits.Count(s, a.CogId, GenericAbility.Charge);
                MoveTo(g, me.PieceId, me.At, end);
                g.Solo!.Attackers[target.CogId] = a.CogId;
                Attack(g, turn, "charge", a.CogId, target);
                break;

            case SoloActionKind.Advance when target is not null && state.Actions >= AdvanceCost && SoloLimits.Left(s, a.CogId, GenericAbility.Advance)
                                             && SoloGeometry.MoveToward(s.Board, me, target.At, target.Radius, s.Quarter) is { } to
                                             && Point.Distance(to, me.At) >= 1:
                state.Actions -= AdvanceCost;
                SoloLimits.Count(s, a.CogId, GenericAbility.Advance);
                var distance = MoveTo(g, me.PieceId, me.At, to);
                Step(turn, "advance", Cog(a.CogId), Cog(target.CogId), Inches(distance));
                break;

            default:
                return false;
        }
        seat.StateRevision++;
        return true;
    }

    // An attack for the player to resolve (the Hunter: +X melee, X the target's Darkness tokens).
    private static void Attack(OnlineGame g, SoloTurn turn, string kind, string cog, BoardCog target)
    {
        if (cog == Hunter && target.State.Darkness > 0)
            Step(turn, $"{kind}.hunter", Cog(cog), Cog(target.CogId), target.State.Darkness.ToString(CultureInfo.InvariantCulture));
        else Step(turn, kind, Cog(cog), Cog(target.CogId));
        turn.Waiting = true;
    }

    // ---- Adjustments ----

    // Faille quantique drawn: the System places the player's cog (lowest or highest rank on the Block) 2″
    // directly toward its highest rank cog.
    private static void Rift(OnlineGame g, bool highest, CatalogService catalog, TableManifest manifest, Random random, DateTimeOffset now)
    {
        var s = Situation(g, catalog, manifest);
        if (Brain(g).RiftTarget(s, highest, random) is not { } id || s.Board.Cog(P, id) is not { } target) return;
        if (s.Board.InPlay(S).OrderByDescending(c => c.Rank).FirstOrDefault() is not { } anchor) return;
        var moved = MoveTo(g, target.PieceId, target.At, SoloGeometry.StraightToward(s.Board, target, anchor.At, anchor.Radius, 2 * SoloGeometry.Inch));
        OnlineRules.Log(g, S, now, "soloRift", Cog(id), Cog(anchor.CogId), Inches(moved));
    }

    /// <summary>
    /// « Anomalie quantique », once the player studied the Anomaly: 1D3 for a numbered point, the Anomaly
    /// moved 4″ directly toward it.
    /// </summary>
    public static Problem? DriftAnomaly(OnlineGame g, Random random, DateTimeOffset now)
    {
        if (g.Solo is null || g.Agenda?.Id != QuantumAnomaly || g.Step != OnlineStep.Cycle) return Problem.Of("soloCommand");
        if (g.Table?.Pieces.FirstOrDefault(p => p is { Kind: PieceKind.Marker, Label: "anomaly", OnBoard: true }) is not { } anomaly)
            return Problem.Of("soloNoAnomaly");
        var n = random.Next(1, 4);
        var from = new Point(anomaly.X!.Value, anomaly.Y!.Value);
        var point = PointOf(n);
        var step = Math.Min(4 * SoloGeometry.Inch, Point.Distance(from, point));
        var to = from + (point - from).Unit * step;
        const double half = TableManifest.DefaultBase / 2.0;
        anomaly.X = Math.Round(Math.Clamp(to.X, half, TableManifest.BoardSize - half), 1);
        anomaly.Y = Math.Round(Math.Clamp(to.Y, half, TableManifest.BoardSize - half), 1);
        OnlineRules.Log(g, P, now, "soloAnomaly", n.ToString(CultureInfo.InvariantCulture));
        Touch(g, now);
        return null;
    }

    // ---- Victory points ----

    // The player's cogs out of action wait for the player to say who did it; one back in play is forgotten.
    private static void Credits(OnlineGame g, DateTimeOffset now)
    {
        var solo = g.Solo!;
        foreach (var cog in g.Seats[P].State?.Cogs ?? [])
        {
            if (!cog.OutOfAction)
            {
                solo.Pending.Remove(cog.CogId);
                solo.Credited.Remove(cog.CogId);
            }
            else if (!solo.Pending.Contains(cog.CogId) && !solo.Credited.Contains(cog.CogId)) solo.Pending.Add(cog.CogId);
        }
    }

    /// <summary>
    /// A player's cog out of action: the System scores its rank plus the attacker's (<paramref name="attackerRank"/>:
    /// the Queen 3, the Hunter 2, the Vermin 1, a Rogue 2; null: no points, not taken out by an attack).
    /// </summary>
    public static Problem? Credit(OnlineGame g, string cogId, int? attackerRank, DateTimeOffset now)
    {
        if (g.Solo is not { } solo || !solo.Pending.Contains(cogId)) return Problem.Of("soloNoCredit");
        if (attackerRank is < 0 or > 3) return Problem.Of("soloNoCredit");
        var cog = g.Seats[P].State!.Cogs.First(c => c.CogId == cogId);
        var points = attackerRank is { } w ? cog.Rank + w : 0;
        var system = g.Seats[S].State!;
        system.VictoryPoints = Math.Min(OnlineRules.MaxVictoryPoints, system.VictoryPoints + points);
        g.Seats[S].StateRevision++;
        solo.Pending.Remove(cogId);
        solo.Credited.Add(cogId);
        OnlineRules.Log(g, S, now, "soloCredit", Cog(cogId), points.ToString(CultureInfo.InvariantCulture));
        Touch(g, now);
        return null;
    }

    /// <summary>The System's cog the player's cog was last attacked by (who to credit, suggested).</summary>
    public static string? AttackerOf(OnlineGame g, string cogId) => g.Solo?.Attackers.GetValueOrDefault(cogId);

    // ---- Outcome ----

    /// <summary>
    /// Won: the System's Bile at 3, or 5 VP more than the System at the end of the 4th cycle without the hunt
    /// at 3. Lost: the player's Bile at 3, the hunt at 3, or not enough VP at the end. Reason: "gall",
    /// "bile", "hunt", "points".
    /// </summary>
    public static (SoloOutcome Outcome, string? Reason) Outcome(OnlineGame g)
    {
        if (g.Seats.Count < 2 || g.Seats.Any(s => s.State is null)) return (SoloOutcome.Playing, null);
        var (player, system) = (g.Seats[P].State!, g.Seats[S].State!);
        if (system.Bile >= GameSession.MaxBile) return (SoloOutcome.Won, "gall");
        if (player.Bile >= GameSession.MaxBile) return (SoloOutcome.Lost, "bile");
        if (OnlineRules.Hunt(g) >= GameSession.MaxHunt) return (SoloOutcome.Lost, "hunt");
        if (g.Step != OnlineStep.Finished) return (SoloOutcome.Playing, null);
        return player.VictoryPoints >= system.VictoryPoints + VictoryMargin ? (SoloOutcome.Won, "points") : (SoloOutcome.Lost, "points");
    }

    // ---- Helpers ----

    public static string UseKey(int phase, string cogId, int ability) => $"{phase}:{cogId}#{ability}";

    public static ISoloOpponent Brain(OnlineGame g) => SoloOpponents.Get(g.Solo?.Opponent);

    public static SoloSituation Situation(OnlineGame g, CatalogService catalog, TableManifest manifest) =>
        new(g, catalog, SoloBoard.Of(g, catalog, manifest));

    /// <summary>A cog id as a step's or log line's argument: shown with its name.</summary>
    public static string Cog(string id) => $"cog:{id}";

    private static string Inches(double mm) => (mm / SoloGeometry.Inch).ToString("0.#", CultureInfo.InvariantCulture);

    private static void Step(SoloTurn turn, string key, params string[] args) => turn.Steps.Add(new SoloStep(key, args));

    // A piece put at a new place (facing the way it went); returns the distance (mm; 0: it did not move).
    private static double MoveTo(OnlineGame g, int pieceId, Point from, Point? to)
    {
        if (to is not { } end || g.Table?.Pieces.FirstOrDefault(p => p.Id == pieceId) is not { } piece) return 0;
        var d = end - from;
        if (d.Length < 0.05) return 0;
        piece.X = Math.Round(end.X, 1);
        piece.Y = Math.Round(end.Y, 1);
        if (piece.Kind == PieceKind.Cog && piece.Seat == S)
            piece.Rotation = ((int)Math.Round(Math.Atan2(d.X, -d.Y) * 180 / Math.PI) % 360 + 360) % 360;
        return d.Length;
    }

    private static void Touch(OnlineGame g, DateTimeOffset now)
    {
        g.Revision++;
        g.UpdatedAt = now;
    }
}
