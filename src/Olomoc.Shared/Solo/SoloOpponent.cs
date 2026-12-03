using Olomoc.Models;
using Olomoc.Online;
using Olomoc.Services;

namespace Olomoc.Solo;

/// <summary>
/// The brain of the System: it only decides (its planning, the cog a propaganda activates, what an
/// activated cog does next, the cog a Faille quantique places); <see cref="SoloRules"/> applies and
/// checks. The first one follows the solo booklet (<see cref="InstinctOpponent"/>); a smarter one (a
/// search, a model…) implements the same interface and is added to <see cref="SoloOpponents.All"/>.
/// </summary>
public interface ISoloOpponent
{
    /// <summary>Its identifier, stored with the game (texts "solo.opponent.{Key}").</summary>
    string Key { get; }

    /// <summary>
    /// The System's planning row for the cycle: cards of its hand (<paramref name="hand"/>, as
    /// <see cref="PlanningRules.Hand"/>), 5 slots left to right, complete (all its activations and
    /// propagandas and one ministry).
    /// </summary>
    IReadOnlyList<string?> Plan(SoloSituation s, IReadOnlyList<string> hand, Random random);

    /// <summary>The System cog a propaganda card activates (null: none left).</summary>
    string? Propaganda(SoloSituation s, Random random);

    /// <summary>What the activated System cog does next (Stop: its activation ends).</summary>
    SoloAction Next(SoloSituation s, string cogId, Random random);

    /// <summary>Faille quantique played by the System: the player's cog it places (the lowest or highest rank on the Block).</summary>
    string? RiftTarget(SoloSituation s, bool highest, Random random);
}

/// <summary>The brains that can play the System.</summary>
public static class SoloOpponents
{
    public static readonly IReadOnlyList<ISoloOpponent> All = [new InstinctOpponent()];

    public static ISoloOpponent Get(string? key) => All.FirstOrDefault(o => o.Key == key) ?? All[0];
}

/// <summary>What a brain sees: the game, its solo state, the Block measured, the catalog; the phase being played.</summary>
public sealed class SoloSituation(OnlineGame game, CatalogService catalog, SoloBoard board)
{
    public OnlineGame Game { get; } = game;
    public SoloGame Solo { get; } = game.Solo!;
    public CatalogService Catalog { get; } = catalog;
    public SoloBoard Board { get; } = board;

    /// <summary>The phase revealed last (0 to 4; -1: none yet).</summary>
    public int Phase => (Game.Planning?.Revealed ?? 0) - 1;

    /// <summary>Visites: a System cog ends its moves within one quarter of the Block whenever possible.</summary>
    public bool Quarter => Game.Agenda?.Id == OnlineRules.Visits;

    public GameState System => Game.Seats[SoloGame.SystemSeat].State!;

    public CogState? SystemCog(string cogId) => System.Cogs.FirstOrDefault(c => c.CogId == cogId);

    /// <summary>The ability is still available in this phase (its once per phase not used).</summary>
    public bool Available(string cogId, int ability) => !Solo.Used.Contains(SoloRules.UseKey(Phase, cogId, ability));
}

/// <summary>
/// A System cog's ability its instinct uses ("Does the cog have an enemy cog within range of one of its
/// available specific abilities?"): range (inches, edge to edge), a target with a Darkness token only.
/// </summary>
public sealed record SoloAbility(string CogId, int Index, string Effect, double Range, bool NeedsDarkness);

public static class SoloAbilities
{
    /// <summary>The Queen's « Le choix du roi »: the target always takes the Darkness token (solo).</summary>
    public const string KingsChoice = "kingsChoice";
    /// <summary>The Vermin's « Influence putride »: the target pushed directly toward the Vermin.</summary>
    public const string PutridInfluence = "putridInfluence";

    public static readonly IReadOnlyList<SoloAbility> All =
    [
        new(SoloRules.Queen, 0, KingsChoice, 4, false),
        new(SoloRules.Vermin, 0, PutridInfluence, 4, true),
    ];

    public static IEnumerable<SoloAbility> Of(string cogId) => All.Where(a => a.CogId == cogId);
}

/// <summary>
/// The System of the solo booklet (p.3 and the INSTINCT, p.5): a random planning row (one ministry drawn
/// unseen, ignoring its constraint), propaganda on its highest rank cog, and the instinct of each cog:
/// action token? — Stunned: Rest — Corrupted: Rest — an enemy within range of an available ability: on
/// the highest rank — engaged: melee attack on the highest rank — can charge: charge on the highest rank —
/// an enemy on the Block: advance directly toward the highest rank — otherwise nothing. Equal ranks: the
/// closest.
/// </summary>
public sealed class InstinctOpponent : ISoloOpponent
{
    public const string Key = "instinct";
    string ISoloOpponent.Key => Key;

    public IReadOnlyList<string?> Plan(SoloSituation s, IReadOnlyList<string> hand, Random random)
    {
        var ministries = hand.Where(PlanningCard.IsMinistry).ToList();
        var cards = hand.Where(c => !PlanningCard.IsMinistry(c)).ToList();
        if (ministries.Count > 0) cards.Add(ministries[random.Next(ministries.Count)]);
        var row = cards.ToArray();
        random.Shuffle(row);
        var slots = row.Take(PlanningRules.Slots).Cast<string?>().ToList();
        while (slots.Count < PlanningRules.Slots) slots.Add(null);
        // « Surveillance » played last cycle: its lowest rank activation on the rightmost slot.
        if (s.Solo.SurveillanceCycle == s.Game.Cycle
            && slots.OfType<string>().Where(PlanningCard.IsAct).OrderBy(c => s.SystemCog(PlanningCard.Key(c))?.Rank ?? 0).FirstOrDefault() is { } lowest)
        {
            var last = slots.FindLastIndex(c => c is not null);
            var at = slots.IndexOf(lowest);
            (slots[at], slots[last]) = (slots[last], slots[at]);
        }
        return slots;
    }

    public string? Propaganda(SoloSituation s, Random random)
    {
        var alive = s.System.Cogs.Where(c => !c.OutOfAction).ToList();
        return alive.Where(c => s.Board.Cog(SoloGame.SystemSeat, c.CogId) is not null).Concat(alive)
            .OrderByDescending(c => c.Rank).FirstOrDefault()?.CogId;
    }

    public SoloAction Next(SoloSituation s, string cogId, Random random)
    {
        if (s.SystemCog(cogId) is not { } state || state.OutOfAction) return SoloAction.Stop(cogId, "outOfAction");
        if (s.Board.Cog(SoloGame.SystemSeat, cogId) is not { } me) return SoloAction.Stop(cogId, "notOnBlock");
        if (state.Actions < 1) return SoloAction.Stop(cogId, "noActions");
        if (state.Stunned) return new(SoloActionKind.Rest, cogId, Detail: "stunned");
        if (state.Status == DarknessStatus.Corrupted) return new(SoloActionKind.Rest, cogId, Detail: "darkness");

        var enemies = s.Board.InPlay(SoloGame.PlayerSeat).ToList();
        foreach (var ability in SoloAbilities.Of(cogId))
        {
            var card = s.Catalog.CogById(cogId)?.Abilities.ElementAtOrDefault(ability.Index);
            if (!s.Available(cogId, ability.Index) || card is not null && card.ActionCost > state.Actions) continue;
            var targets = enemies.Where(e => SoloGeometry.Within(me, e, ability.Range) && (!ability.NeedsDarkness || e.State.Darkness > 0));
            if (Highest(targets, me) is { } target) return new(SoloActionKind.Ability, cogId, target.CogId, ability.Index);
        }
        // The generic abilities within their limits per phase (SoloLimits): past them, the instinct goes on to the next question.
        if (SoloLimits.Left(s, cogId, GenericAbility.Attack)
            && Highest(enemies.Where(e => SoloGeometry.Engaged(me, e)), me) is { } engaged)
            return new(SoloActionKind.Melee, cogId, engaged.CogId);
        if (state.Actions >= SoloRules.ChargeCost && SoloLimits.Left(s, cogId, GenericAbility.Charge)
            && Highest(enemies.Where(e => SoloGeometry.ChargeEnd(s.Board, me, e, s.Quarter) is not null), me) is { } charged)
            return new(SoloActionKind.Charge, cogId, charged.CogId);
        if (Highest(enemies, me) is not { } aim) return SoloAction.Stop(cogId, "noEnemy");
        if (!SoloLimits.Left(s, cogId, GenericAbility.Advance)) return SoloAction.Stop(cogId, "limits");
        // An advance that cannot get it any closer (in contact already, hemmed in): it does nothing more.
        var to = SoloGeometry.MoveToward(s.Board, me, aim.At, aim.Radius, SoloGeometry.Advance, s.Quarter);
        return to is { } end && Point.Distance(end, me.At) >= 1
            ? new(SoloActionKind.Advance, cogId, aim.CogId)
            : SoloAction.Stop(cogId, "blocked");
    }

    public string? RiftTarget(SoloSituation s, bool highest, Random random)
    {
        var enemies = s.Board.InPlay(SoloGame.PlayerSeat).ToList();
        if (enemies.Count == 0) return null;
        var rank = highest ? enemies.Max(e => e.Rank) : enemies.Min(e => e.Rank);
        var anchor = s.Board.InPlay(SoloGame.SystemSeat).OrderByDescending(c => c.Rank).FirstOrDefault();
        return enemies.Where(e => e.Rank == rank)
            .OrderBy(e => anchor is null ? 0 : SoloGeometry.EdgeDistance(anchor, e)).ThenBy(e => e.PieceId).First().CogId;
    }

    /// <summary>The highest rank among the targets; equal ranks: the closest to <paramref name="me"/>.</summary>
    public static BoardCog? Highest(IEnumerable<BoardCog> targets, BoardCog me) =>
        targets.OrderByDescending(t => t.Rank).ThenBy(t => SoloGeometry.EdgeDistance(me, t)).ThenBy(t => t.PieceId).FirstOrDefault();
}
