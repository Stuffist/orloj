using Olomoc.Models;
using Olomoc.Services;
using Xunit;

namespace Olomoc.Tests;

/// <summary>Play mode: life line (rulebook p.16), Darkness and Bile (p.17), abilities (p.20), cycles (p.33-35).</summary>
public class GameSessionTests
{
    // Legal Maisel cabal: rank 1 Petra Kantor (RRRRSTSSSSSS), rank 2 Le Chasseur, rank 3 Bohdan Gross.
    private static (GameSession G, int Petra, int Bohdan) NewGame(string rank3Equipment = "E03" /* Phéromones */)
    {
        var d = AppData.Value;
        var g = new GameSession(GameSession.NewGame("Test", "MAISEL",
            [d.Cog("1R01"), d.Cog("2R08"), d.Cog("3R06")],
            [d.Equipment("E11" /* Harmonium */), d.Equipment("D01" /* Carapace */), d.Equipment(rank3Equipment)]));
        return (g, g.State.Cogs.FindIndex(c => c.CogId == "1R01"), g.State.Cogs.FindIndex(c => c.CogId == "3R06"));
    }

    [Fact]
    public void Wounds_and_healing_as_in_the_rulebook()
    {
        var (g, petra, bohdan) = NewGame();
        // 5 wounds, one reinforced HP left to mark: 4 HP marked.
        var first = g.Wound(petra, 5, attack: true, ignoreProtection: false);
        Assert.Equal((true, 4), (first.Protected, first.Marked));
        // 3 wounds: the second HP to mark is tainted, the third wound is ignored, +1 Darkness.
        var second = g.Wound(petra, 3, attack: true, ignoreProtection: false);
        Assert.Equal((2, 1, true), (second.Marked, second.TaintedMarked, second.Stopped));
        Assert.Equal((6, 1), (g.State.Cogs[petra].Marked, g.State.Cogs[petra].Darkness));

        // Healing: the rightmost marked HP, no more than marked.
        g.Wound(bohdan, 5, attack: false, ignoreProtection: false);
        Assert.Equal(2, g.Heal(bohdan, 2));
        Assert.Equal(3, g.Heal(bohdan, 10));
    }

    [Fact]
    public void Darkness_Bile_Hunt_and_cycles_end_the_game()
    {
        // Darkness beyond 3 goes to the Bile; defeat at 3 Bile, no more end of cycle.
        var (g, petra, bohdan) = NewGame();
        Assert.Equal(0, g.AdjustDarkness(petra, 3));
        Assert.Equal(1, g.AdjustDarkness(petra, 1));
        Assert.Equal(1, g.State.Bile);
        g.AdjustDarkness(petra, 2);
        Assert.True(g.IsLost);
        Assert.Equal(0, g.EndCycle());

        // End of cycle: +1 Bile per corrupted cog in play, action tokens back.
        (g, petra, bohdan) = NewGame();
        g.AdjustDarkness(petra, 3);
        g.AdjustDarkness(bohdan, 3);
        g.State.Cogs[bohdan].Checked = g.State.Cogs[bohdan].LifeLine.Select(_ => true).ToList();   // out of action: no longer counts
        g.AdjustActions(petra, -3);
        Assert.Equal(1, g.EndCycle());
        Assert.Equal((1, 2, GameSession.ActionsPerCycle), (g.State.Bile, g.State.Cycle, g.State.Cogs[petra].Actions));

        // Hunt: +1 per cog out of action (removed when it comes back), the end at 3; or after 4 cycles.
        (g, _, bohdan) = NewGame();
        Assert.True(g.Wound(bohdan, 50, attack: false, ignoreProtection: false).HuntGained);
        g.Heal(bohdan, 1);
        Assert.Equal(0, g.State.Hunt);
        g.AdjustHunt(3);
        Assert.True(g.IsOver);
        (g, _, _) = NewGame();
        for (var i = 0; i < GameSession.Cycles; i++) g.EndCycle();
        Assert.True(g.IsFinished);
    }

    [Fact]
    public void Abilities_limited_and_paid_with_tokens()
    {
        var d = AppData.Value;
        var (g, petra, bohdan) = NewGame(rank3Equipment: "E15" /* Pilules stabilisantes */);
        var pills = d.Equipment("E15").Abilities[0];
        var key = GameSession.AbilityKey("E15", 0);
        for (var i = 0; i < 3; i++) Assert.True(g.Use(bohdan, key, pills));
        Assert.Equal(AbilityBlock.Exhausted, g.CanUse(bohdan, key, pills));
        g.EndCycle();                                         // limit per game: not reset
        Assert.Equal(0, g.UsesLeft(bohdan, key, pills));

        Assert.True(g.Use(petra, GameSession.AbilityKey("1R01", 0), d.Cog("1R01").Abilities[0]));   // Vétéran brisée: 1 Darkness token
        Assert.Equal(1, g.State.Cogs[petra].Darkness);
        g.AdjustActions(petra, -GameSession.ActionsPerCycle);
        Assert.Equal(AbilityBlock.NoActions, g.CanUse(petra, GameSession.AbilityKey("E18", 0), d.Equipment("E18" /* Avis de démolition */).Abilities[0]));
    }

    [Fact]
    public void Undo_and_JSON_save_round_trip()
    {
        var (g, petra, _) = NewGame();
        g.Wound(petra, 5, attack: true, ignoreProtection: false);
        g.EndCycle();
        g.Undo();
        Assert.Equal(1, g.State.Cycle);
        g.Undo();
        Assert.Equal(0, g.State.Cogs[petra].Marked);
        Assert.False(g.CanUndo);

        g.Wound(petra, 3, attack: true, ignoreProtection: false);
        g.SetStunned(1, true);
        var json = GameSession.ToJson(g.State);
        Assert.Equal(json, GameSession.ToJson(GameSession.FromJson(json)!));
        Assert.Null(GameSession.FromJson("{ pas du json"));
        Assert.Null(GameSession.FromJson("{\"version\":99,\"cogs\":[]}"));
    }
}
