using Olomoc.Tournaments;

namespace Olomoc.Online;

/// <summary>
/// The planning of an online game, semi-automatic (rulebook p.33): each player programs 5 cards in
/// secret, left to right: the activation cards of their cogs, their propaganda cards (1, plus 1 per
/// cog out of action at the end of an earlier cycle, its activation card replaced: a cog out of
/// action during the cycle keeps it until then) and one of their ministries: complete, all of them and
/// one ministry (a cabal's hand has 4 cards besides its ministries). In any order, rearranged at any
/// time during the cycle: the players apply the slot constraints and what changes them (Manuel du
/// Diktat, Désinformation…). Once both plannings are complete, "Révéler la phase" makes the card on the
/// next slot of each visible (whatever card is there, then and later); the players work out the rest
/// (the priority: the higher rank; equal ranks: a Mécanisme, drawn or passed, then the priority of the
/// Artefact card, kept by phase: Priorities). At the end of the cycle, the planning
/// starts again and the ministry played is discarded. Cards: "act:{cog}", "prop:{n}" ("prop:E37": the
/// « Sur nos vies » one), "min:{ministry}".
/// </summary>
public static class PlanningRules
{
    public const int Slots = 5;

    public static Problem? Apply(OnlineGame g, int seat, OnlineCommand c, DateTimeOffset now)
    {
        if (g.Step != OnlineStep.Cycle || g.Seats.Any(s => s.State is null)) return Problem.Of("onlineStep");
        var planning = g.Planning ??= new OnlinePlanning();
        return c.Type switch
        {
            OnlineCommandType.SetPlanning => Set(g, planning, seat, c.Decks),
            OnlineCommandType.RevealPhase => Reveal(g, planning, seat, now),
            OnlineCommandType.PassMechanism => Pass(g, planning, seat, now),
            _ => Problem.Of("onlineCommand"),
        };
    }

    /// <summary>
    /// The cards a seat can plan this cycle: a cog out of action during the cycle keeps its activation
    /// card until the end of the cycle, when it becomes a propaganda.
    /// </summary>
    public static IReadOnlyList<string> Hand(OnlineGame g, int seat)
    {
        var cogs = g.Seats[seat].State?.Cogs ?? [];
        var lost = g.Planning?.Lost.ElementAtOrDefault(seat) ?? [];
        // The escort of « Le Cartographe »: Robert Kadlec's activation card instead of the first propaganda.
        var propaganda = Math.Max(0, 1 + lost.Count - (g.Escort == seat ? 1 : 0));
        // « Sur nos vies » (Réseau Rubin) in the cabal: its propaganda card (the first) is that one,
        // for the whole game (its cog out of action too); replaced like it by the escorted Kadlec.
        var surNosVies = g.Escort != seat && cogs.Any(c => c.EquipmentId == CardDecks.SurNosVies || c.ExtraEquipmentId == CardDecks.SurNosVies);
        var ministries = g.Decks?.Hands.ElementAtOrDefault(seat) ?? [];
        return
        [
            .. cogs.Where(c => !lost.Contains(c.CogId)).OrderByDescending(c => c.Rank).Select(c => PlanningCard.Act(c.CogId)),
            .. Enumerable.Range(1, propaganda).Select(n => PlanningCard.Propaganda(n == 1 && surNosVies ? CardDecks.SurNosVies : n.ToString())),
            .. ministries.Distinct().Select(PlanningCard.Ministry),
        ];
    }

    /// <summary>Rank of a planned card: its cog's, 1 for a propaganda, the ministry card's.</summary>
    public static int Rank(OnlineGame g, int seat, string card) => card.Split(':', 2) switch
    {
        ["act", var cog] => g.Seats[seat].State?.Cogs.FirstOrDefault(c => c.CogId == cog)?.Rank ?? 0,
        ["min", var id] => CardDecks.Ministry(id)?.Rank ?? 0,
        _ => 1,
    };

    /// <summary>Complete: as many cards as the hand allows (5 at most).</summary>
    public static bool Complete(OnlineGame g, int seat) =>
        g.Planning?.Slots.ElementAtOrDefault(seat) is { } slots && slots.Count(s => s is not null) == Math.Min(Slots, Hand(g, seat).Count);

    private static Problem? Set(OnlineGame g, OnlinePlanning planning, int seat, IReadOnlyList<string?>? slots)
    {
        if (slots is null || slots.Count != Slots) return Problem.Of("onlinePlanning");
        var hand = Hand(g, seat);
        var cards = slots.OfType<string>().ToList();
        if (cards.Any(c => !hand.Contains(c)) || cards.Distinct().Count() != cards.Count) return Problem.Of("onlinePlanning");
        if (cards.Count(PlanningCard.IsMinistry) > 1) return Problem.Of("onlinePlanningMinistries");
        planning.Slots[seat] = slots.ToList();
        return null;
    }

    private static Problem? Reveal(OnlineGame g, OnlinePlanning planning, int seat, DateTimeOffset now)
    {
        if (planning.Revealed >= Slots) return Problem.Of("onlinePlanningDone");
        if (!Complete(g, 0) || !Complete(g, 1)) return Problem.Of("onlinePlanningIncomplete");
        planning.Revealed++;
        var phase = planning.Revealed - 1;
        OnlineRules.Log(g, seat, now, "phaseRevealed", planning.Revealed.ToString(),
            planning.Slots[0].ElementAtOrDefault(phase) ?? "", planning.Slots[1].ElementAtOrDefault(phase) ?? "");
        return null;
    }

    // ---- A tie (equal ranks on the phase revealed): a Mécanisme, then the priority of its Artefact card ----

    /// <summary>The last phase revealed when its ranks are equal and its Mécanisme not drawn nor passed yet.</summary>
    public static int? PendingTie(OnlineGame g)
    {
        if (g.Planning is not { Revealed: > 0 } planning) return null;
        var phase = planning.Revealed - 1;
        if (planning.Priorities.ElementAtOrDefault(phase) is not null) return null;
        var (a, b) = (planning.Slots[0].ElementAtOrDefault(phase), planning.Slots[1].ElementAtOrDefault(phase));
        return a is not null && b is not null && Rank(g, 0, a) == Rank(g, 1, b) ? phase : null;
    }

    /// <summary>A Mécanisme drawn (DeckRules): the pending tie's priority given by its card.</summary>
    internal static void MechanismDrawn(OnlineGame g, string card)
    {
        if (PendingTie(g) is { } phase) g.Planning!.Priorities[phase] = card;
    }

    /// <summary>Indra swaps the card drawn (DeckRules): the last phase's priority, if it came from it, follows.</summary>
    internal static void DrawnSwapped(OnlineGame g, string drawn, string card)
    {
        if (g.Planning is { Revealed: > 0 } planning && planning.Priorities[planning.Revealed - 1] == drawn)
            planning.Priorities[planning.Revealed - 1] = card;
    }

    // « Passer »: no Mécanisme, the priority of the Artefact card drawn before ("": none yet).
    private static Problem? Pass(OnlineGame g, OnlinePlanning planning, int seat, DateTimeOffset now)
    {
        if (PendingTie(g) is not { } phase) return Problem.Of("onlineNoTie");
        var drawn = g.Decks?.Drawn;
        planning.Priorities[phase] = drawn ?? "";
        OnlineRules.Log(g, seat, now, "mechanismPassed", (phase + 1).ToString(), CardDecks.Artifact(drawn)?.Priority?.ToString() ?? "?");
        return null;
    }

    /// <summary>
    /// End of the cycle: the ministry played goes from its player's hand to their discard; the activation
    /// card of a cog out of action becomes a propaganda; a new planning.
    /// </summary>
    public static void EndCycle(OnlineGame g)
    {
        var planning = g.Planning ?? new OnlinePlanning();
        for (var seat = 0; seat < planning.Slots.Count; seat++)
            foreach (var card in planning.Slots[seat].OfType<string>().Where(PlanningCard.IsMinistry))
                if (g.Decks is { } decks && decks.Hands.ElementAtOrDefault(seat) is { } hand && hand.Remove(PlanningCard.Key(card)))
                    decks.Played[seat].Add(PlanningCard.Key(card));
        var lost = planning.Lost.Select((cogs, seat) => cogs
            .Union(g.Seats[seat].State?.Cogs.Where(c => c.OutOfAction).Select(c => c.CogId) ?? []).ToList()).ToList();
        g.Planning = new OnlinePlanning { Lost = lost };
    }

    /// <summary>The planning as a connection sees it: its own in full and its hand; of each seat, the revealed cards.</summary>
    public static OnlinePlanningView? View(OnlineGame g, int? me)
    {
        if (g.Step is OnlineStep.Lobby || g.Seats.Any(s => s.State is null)) return null;
        var planning = g.Planning ?? new OnlinePlanning();
        return new(
            me is { } i ? Hand(g, i) : [],
            me is { } j ? planning.Slots[j] : [],
            planning.Slots.Select(s => (IReadOnlyList<string?>)s.Take(planning.Revealed).ToList()).ToList(),
            planning.Revealed,
            [Complete(g, 0), Complete(g, 1)],
            planning.Slots.Select((s, seat) => s.Take(planning.Revealed).Select(c => c is null ? 0 : Rank(g, seat, c)).ToList()).Cast<IReadOnlyList<int>>().ToList(),
            planning.Priorities.Take(planning.Revealed).ToList());
    }
}

/// <summary>Ids of the planning cards: "act:{cog}", "prop:{n}", "min:{ministry}".</summary>
public static class PlanningCard
{
    public static string Act(string cog) => "act:" + cog;
    public static string Propaganda(string key) => "prop:" + key;
    public static string Ministry(string id) => "min:" + id;

    public static bool IsAct(string card) => card.StartsWith("act:", StringComparison.Ordinal);
    public static bool IsMinistry(string card) => card.StartsWith("min:", StringComparison.Ordinal);

    /// <summary>What the card stands for: the cog, the ministry, the propaganda key.</summary>
    public static string Key(string card) => card[(card.IndexOf(':') + 1)..];
}
