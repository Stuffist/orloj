using Olomoc.Models;
using Olomoc.Online;
using Olomoc.Services;
using Olomoc.Tournaments;
using Xunit;
using static Olomoc.Tests.OnlineTestGame;

namespace Olomoc.Tests;

/// <summary>"Hors Bloc" panel, planning (semi-automatic): programmed in secret, revealed phase by phase.</summary>
public class OnlinePlanningTests
{
    // In the cycles, ministries dealt (Disinformation deck), Bo (seat 1) is P1.
    private static async Task<(AppData D, OnlineGame G)> InCycle()
    {
        var (d, g) = await OnlineTestGame.InCycle("PROSPECTION");
        Ok(Do(g, 1, new(OnlineCommandType.SetDecks, Decks: ["ROGUE", "DISINFORMATION"]), d));
        Ok(Do(g, 1, new(OnlineCommandType.SetUp, "h-rise"), d));
        return (d, g);
    }

    // A full planning: the 3 activations, the propaganda, a ministry of the hand on its slot (the Axe: slot 5).
    private static List<string?> Full(OnlineGame g, int seat, string? ministry = null)
    {
        var hand = PlanningRules.Hand(g, seat);
        var acts = hand.Where(c => c.StartsWith("act:")).ToList();
        var min = ministry ?? hand.First(c => c.StartsWith("min:") && CardDecks.Ministry(c[4..])!.Axe);
        var slot = CardDecks.Ministry(min[4..])!.Slot ?? 5;
        var others = new Queue<string>([.. acts, "prop:1"]);
        return Enumerable.Range(1, 5).Select(string? (i) => i == slot ? min : others.Dequeue()).ToList();
    }

    [Fact]
    public async Task Hand_activations_of_cogs_in_play_propaganda_and_ministries()
    {
        var (d, g) = await InCycle();
        var hand = PlanningRules.Hand(g, 0);
        Assert.Equal(3, hand.Count(c => c.StartsWith("act:")));
        Assert.Equal(["prop:1"], hand.Where(c => c.StartsWith("prop:")));
        Assert.Equal(4, hand.Count(c => c.StartsWith("min:")));
        Assert.Equal(g.Seats[0].State!.Cogs.Single(c => c.CogId == "3R06").Rank, PlanningRules.Rank(g, 0, "act:3R06"));
        Assert.Equal((1, 4), (PlanningRules.Rank(g, 0, "prop:1"), PlanningRules.Rank(g, 0, $"min:{g.Decks!.Hands[0][1]}")));

        // A cog out of action: its activation card until the end of the cycle, then a propaganda instead.
        var cog = g.Seats[0].State!.Cogs[0];
        for (var i = 0; i < cog.LifeLine.Count; i++) cog.SetChecked(i, true);
        hand = PlanningRules.Hand(g, 0);
        Assert.Equal((3, 1), (hand.Count(c => c.StartsWith("act:")), hand.Count(c => c.StartsWith("prop:"))));
        Ok(Do(g, 0, new(OnlineCommandType.SetEndCycle, Flag: true), d));
        Ok(Do(g, 1, new(OnlineCommandType.SetEndCycle, Flag: true), d));
        hand = PlanningRules.Hand(g, 0);
        Assert.Equal((2, 2), (hand.Count(c => c.StartsWith("act:")), hand.Count(c => c.StartsWith("prop:"))));
        Assert.DoesNotContain($"act:{cog.CogId}", hand);
    }

    [Fact]
    public async Task Sur_nos_vies_the_cabal_propaganda_card_replaced_the_extra_ones_as_usual()
    {
        var (d, g) = await InCycle();
        var cogs = g.Seats[0].State!.Cogs;
        cogs[1].EquipmentId = CardDecks.SurNosVies;
        Assert.Equal([$"prop:{CardDecks.SurNosVies}"], PlanningRules.Hand(g, 0).Where(c => c.StartsWith("prop:")));
        Assert.Equal(["prop:1"], PlanningRules.Hand(g, 1).Where(c => c.StartsWith("prop:")));     // the other cabal's
        Assert.Equal(1, PlanningRules.Rank(g, 0, $"prop:{CardDecks.SurNosVies}"));
        Assert.EndsWith("propaganda-sur-nos-vies.webp", CardDecks.PropagandaImage(CardDecks.SurNosVies));

        // Its cog out of action: still its card, and a usual propaganda for the lost activation.
        for (var i = 0; i < cogs[1].LifeLine.Count; i++) cogs[1].SetChecked(i, true);
        Ok(Do(g, 0, new(OnlineCommandType.SetEndCycle, Flag: true), d));
        Ok(Do(g, 1, new(OnlineCommandType.SetEndCycle, Flag: true), d));
        Assert.Equal([$"prop:{CardDecks.SurNosVies}", "prop:2"], PlanningRules.Hand(g, 0).Where(c => c.StartsWith("prop:")));
    }

    [Fact]
    public async Task A_tie_its_Mechanism_drawn_or_passed_then_the_priority_of_the_Artefact_card()
    {
        // Both propagandas on the first slot (rank 1 each): a tie.
        static List<string?> PropagandaFirst(OnlineGame g, int seat)
        {
            var full = Full(g, seat);
            var i = full.IndexOf("prop:1");
            (full[0], full[i]) = (full[i], full[0]);
            return full;
        }
        async Task<(AppData, OnlineGame)> Tied()
        {
            var (d, g) = await InCycle();
            Ok(Do(g, 0, new(OnlineCommandType.SetPlanning, Decks: PropagandaFirst(g, 0)), d));
            Ok(Do(g, 1, new(OnlineCommandType.SetPlanning, Decks: PropagandaFirst(g, 1)), d));
            Assert.Equal("onlineNoTie", Key(Do(g, 0, new(OnlineCommandType.PassMechanism), d)));     // nothing revealed yet
            Ok(Do(g, 0, new(OnlineCommandType.RevealPhase), d));
            Assert.Equal(0, PlanningRules.PendingTie(g));
            Assert.Equal([null], PlanningRules.View(g, 1)!.Priorities);
            return (d, g);
        }

        // The Mécanisme drawn: its card gives the priority; nothing left to pass.
        var (d, g) = await Tied();
        Ok(Do(g, 1, new(OnlineCommandType.Mechanism), d));
        Assert.NotNull(g.Decks!.Drawn);
        Assert.Equal([g.Decks.Drawn], PlanningRules.View(g, 0)!.Priorities);
        Assert.Null(PlanningRules.PendingTie(g));
        Assert.Equal("onlineNoTie", Key(Do(g, 0, new(OnlineCommandType.PassMechanism), d)));

        // Passed: the card drawn before (none yet: unknown), logged; the next Mécanisme changes nothing.
        (d, g) = await Tied();
        var before = g.Decks?.Drawn;
        Ok(Do(g, 0, new(OnlineCommandType.PassMechanism), d));
        Assert.Equal([before ?? ""], PlanningRules.View(g, 1)!.Priorities);
        Assert.Equal("mechanismPassed", g.Log[^1].Key);
        Ok(Do(g, 1, new(OnlineCommandType.Mechanism), d));
        Assert.Equal(before ?? "", g.Planning!.Priorities[0]);
    }

    [Fact]
    public async Task Planning_in_any_order_one_ministry_the_cards_of_the_hand_once()
    {
        var (d, g) = await InCycle();
        var ministry = g.Decks!.Hands[0].Select(id => $"min:{id}").First(c => !CardDecks.Ministry(c[4..])!.Axe);
        var full = Full(g, 0, ministry);
        Ok(Do(g, 0, new(OnlineCommandType.SetPlanning, Decks: full), d));
        Assert.True(PlanningRules.Complete(g, 0));

        // In any order: a ministry elsewhere than its slot (Manuel du Diktat: the players apply the constraints).
        var slot = CardDecks.Ministry(ministry[4..])!.Slot!.Value;
        var moved = full.ToList();
        (moved[slot - 1], moved[slot % 5]) = (moved[slot % 5], moved[slot - 1]);
        Ok(Do(g, 0, new(OnlineCommandType.SetPlanning, Decks: moved), d));
        var axe = $"min:{g.Decks.Hands[0].First(id => CardDecks.Ministry(id)!.Axe)}";
        Assert.Equal("onlinePlanningMinistries", Key(Do(g, 0, new(OnlineCommandType.SetPlanning, Decks: full.Select(c => c == "prop:1" ? axe : c).ToList()), d)));

        // A card not in the hand; twice the same; not 5 slots.
        Assert.Equal("onlinePlanning", Key(Do(g, 0, new(OnlineCommandType.SetPlanning, Decks: full.Select(c => c == "prop:1" ? "prop:2" : c).ToList()), d)));
        Assert.Equal("onlinePlanning", Key(Do(g, 0, new(OnlineCommandType.SetPlanning, Decks: full.Select(c => c == "prop:1" ? full[0] : c).ToList()), d)));
        Assert.Equal("onlinePlanning", Key(Do(g, 0, new(OnlineCommandType.SetPlanning, Decks: full.Take(4).ToList()), d)));

        // Incomplete: allowed, but not ready.
        Ok(Do(g, 0, new(OnlineCommandType.SetPlanning, Decks: [full[0], null, null, null, null]), d));
        Assert.False(PlanningRules.Complete(g, 0));
    }

    [Fact]
    public async Task Phases_revealed_once_both_are_complete_secret_before_then_ministry_discarded_at_the_end()
    {
        var (d, g) = await InCycle();
        Assert.Equal("onlinePlanningIncomplete", Key(Do(g, 0, new(OnlineCommandType.RevealPhase), d)));
        var ana = Full(g, 0);
        Ok(Do(g, 0, new(OnlineCommandType.SetPlanning, Decks: ana), d));
        Ok(Do(g, 1, new(OnlineCommandType.SetPlanning, Decks: Full(g, 1)), d));

        // Bo does not see Ana's cards before they are revealed.
        var bo = OnlineRules.View(g, 1, new HashSet<int>()).Planning!;
        Assert.Equal((0, true), (bo.Phase, bo.Complete.All(c => c)));
        Assert.All(bo.Revealed, r => Assert.Empty(r));
        Assert.Equal(ana, OnlineRules.View(g, 0, new HashSet<int>()).Planning!.MySlots);

        Ok(Do(g, 1, new(OnlineCommandType.RevealPhase), d));
        bo = OnlineRules.View(g, 1, new HashSet<int>()).Planning!;
        Assert.Equal((1, ana[0]), (bo.Phase, bo.Revealed[0].Single()));
        Assert.Equal(PlanningRules.Rank(g, 0, ana[0]!), bo.Ranks[0][0]);
        Assert.Equal("phaseRevealed", g.Log[^1].Key);

        // Rearranged after a reveal (Désinformation…): the revealed slot shows the card now on it.
        var swapped = ana.ToList();
        (swapped[0], swapped[1]) = (swapped[1], swapped[0]);
        Ok(Do(g, 0, new(OnlineCommandType.SetPlanning, Decks: swapped), d));
        Assert.Equal(swapped[0], OnlineRules.View(g, 1, new HashSet<int>()).Planning!.Revealed[0].Single());
        for (var i = 1; i < 5; i++) Ok(Do(g, 0, new(OnlineCommandType.RevealPhase), d));
        Assert.Equal("onlinePlanningDone", Key(Do(g, 0, new(OnlineCommandType.RevealPhase), d)));

        // End of the cycle: a new planning; the ministry played leaves the hand.
        var played = ana.Single(c => c!.StartsWith("min:"))![4..];
        Ok(Do(g, 0, new(OnlineCommandType.SetEndCycle, Flag: true), d));
        Ok(Do(g, 1, new(OnlineCommandType.SetEndCycle, Flag: true), d));
        Assert.Equal(0, g.Planning!.Revealed);
        Assert.All(g.Planning.Slots, s => Assert.All(s, c => Assert.Null(c)));
        Assert.DoesNotContain(played, g.Decks!.Hands[0]);
        Assert.Contains(played, g.Decks.Played[0]);
    }
}
