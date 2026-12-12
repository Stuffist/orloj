using Olomoc.Models;
using Olomoc.Tournaments;
using Olomoc.Tournaments.Stats;
using Olomoc.Zones;
using Xunit;

namespace Olomoc.Tests;

/// <summary>Dystopian Encounters: rules of a game entered in a zone, untrusted settings, statistics, dominance.</summary>
public class ZoneTests
{
    // Light: RUBIN, LIBUS, URKARAS, DYKOVIAN. Darkness: MAISEL, OTHERS, BLOCKHAUS.
    private static readonly DateOnly Today = new(2026, 10, 26);

    private static Zone OpenZone => new() { Code = "ZZZZZZ", Name = "Club", StartDate = new(2026, 1, 1), EndDate = new(2026, 12, 31) };

    /// <summary>A complete scenario: agenda and both decks.</summary>
    internal static Scenario FullScenario(string id = "SABOTAGE", string? name = null) => new(id, name, Decks.Artifacts[0], Decks.Ministries[0]);

    // A player with a legal cabal of their faction (an unknown faction: none).
    private static ZonePlayer Player(string faction, string? name = null) =>
        new(faction, name, AppData.Value.Catalog.AllFactions.Any(f => f.Code == faction) ? AppData.Value.LegalCabal(faction) : null);

    // Complete games: cabals, P1, end of the game, scenario and decks (all required).
    private static ZoneGame Duel(string a, string b, int vpA, int vpB, string? nameA = null) =>
        new(GameFormat.Duel, Today, new ZoneSide([Player(a, nameA)], vpA), new ZoneSide([Player(b)], vpB),
            TableSide.A, GameEnd.FourthCycle, FullScenario());

    private static string[] Problems(ZoneGame game, Zone? zone = null, bool manager = false) =>
        ZoneRules.CheckGame(game, zone ?? OpenZone, AppData.Value.Catalog, Today, manager).Problems.Select(p => p.Key).ToArray();

    [Fact]
    public void Games_checked_and_cleaned()
    {
        var game = Duel("RUBIN", "MAISEL", 7, 4, nameA: "  Ana  ") with { Scenario = FullScenario(name: "ignored") };
        var (clean, problems) = ZoneRules.CheckGame(game, OpenZone, AppData.Value.Catalog, Today, manager: false);
        Assert.Empty(problems);
        Assert.Equal(("Ana", TableSide.A), (clean!.A.Players[0].Name, clean.Winner));
        Assert.Null(clean.Scenario!.Name);                      // official agenda: no name kept

        Assert.Equal(["zonePlayers"], Problems(game with { Format = GameFormat.Teams }));
        Assert.Equal(["zoneFaction"], Problems(Duel("NOPE", "MAISEL", 5, 3)));
        Assert.Equal(["zoneVictoryPoints"], Problems(Duel("RUBIN", "MAISEL", -1, 3)));
        Assert.Equal(["zoneScenario", "zoneFirst", "zoneEnd"], Problems(game with { Scenario = null, First = null, End = null }));
        Assert.Equal(["zoneDecks"], Problems(game with { Scenario = new Scenario("SABOTAGE") }));
        Assert.Equal(["playedOnFuture"], Problems(game with { PlayedOn = Today.AddDays(2) }));
        Assert.Equal(["playedOnOutside"], Problems(game with { PlayedOn = new(2025, 12, 31) }));

        // The cabal: legal, of the player's faction, 3 cogs in a duel.
        var cabal = AppData.Value.Cabal("Assaut", "MAISEL", AppData.Assault);
        Assert.Equal(["cabalFaction"], Problems(game with { A = new ZoneSide([new ZonePlayer("RUBIN", null, cabal)], 5) }));
        Assert.Equal(["zoneCabal"], Problems(game with { B = new ZoneSide([new ZonePlayer("MAISEL")], 3) }));
        Assert.Equal(["cabalCogs"], Problems(game with { B = new ZoneSide([new ZonePlayer("MAISEL", null, cabal with { Cogs = cabal.Cogs.Where(s => s.Rank != 2).ToList() })], 3) }));

        // A closed zone: its managers only.
        var closed = OpenZone;
        closed.Closed = true;
        Assert.Equal(["zoneClosed"], Problems(game, closed));
        Assert.Empty(Problems(game, closed, manager: true));
    }

    [Fact]
    public void Untrusted_photo_and_logo_refused()
    {
        Assert.Equal("image/jpeg", ZoneRules.PhotoType([0xFF, 0xD8, 0xFF, 0xE0]));
        Assert.Equal("image/png", ZoneRules.PhotoType([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00]));
        Assert.Null(ZoneRules.PhotoType("<svg onload=alert(1)>"u8));

        string[] Logo(string logo) => ZoneRules.CheckSettings("Club", null, null, null, logo).Select(p => p.Key).ToArray();
        Assert.Empty(Logo("https://example.org/logo.png"));
        Assert.All(new[] { "http://example.org/logo.png", "javascript:alert(1)", "https://user:pass@example.org/logo.png" }, l => Assert.Equal(["zoneLogo"], Logo(l)));
    }

    [Fact]
    public void Statistics_and_dominance()
    {
        StatsView Stats(params ZoneGame[] games) => StatsView.OfGames(1, games.Select(g => g.ToStatGame()).ToList());

        // Teams: both players count.
        var teams = new ZoneGame(GameFormat.Teams, Today, new ZoneSide([Player("RUBIN"), Player("LIBUS")], 8),
            new ZoneSide([Player("MAISEL"), Player("OTHERS")], 3), TableSide.B, GameEnd.Bile, FullScenario());
        var wins = Stats(teams).FactionWins.ToDictionary(w => w.Key);
        Assert.Equal((1, 1, 1, 1), (wins["RUBIN"].Games, wins["RUBIN"].Wins, wins["LIBUS"].Games, wins["LIBUS"].Wins));
        Assert.Equal((1, 0, 3), (wins["MAISEL"].Games, wins["MAISEL"].Wins, wins["MAISEL"].Vp));

        // Rubin wins two close games, Maisel one by a wide margin.
        var s = Stats(Duel("RUBIN", "MAISEL", 6, 5), Duel("RUBIN", "OTHERS", 6, 5), Duel("LIBUS", "MAISEL", 0, 20));
        Assert.Equal("RUBIN", ZoneDominance.Compute(s, DominanceMode.Wins).Faction);
        Assert.Equal("MAISEL", ZoneDominance.Compute(s, DominanceMode.VictoryPoints).Faction);      // 25 VP against Rubin's 12
        var rate = ZoneDominance.Compute(s, DominanceMode.WinRate);                                 // too few games yet
        Assert.Null(rate.Faction);
        Assert.True(rate.NeedsMoreGames);
        Assert.True(ZoneDominance.Compute(Stats(Duel("RUBIN", "MAISEL", 5, 3), Duel("LIBUS", "OTHERS", 5, 3)), DominanceMode.Wins).Tie);
    }

    [Fact]
    public void Tournament_results_as_zone_games_without_names()
    {
        var cabal = AppData.Value.Cabal("Assaut", "MAISEL", AppData.Assault);
        var t = new Tournament
        {
            Code = "TTTTTT", Date = new(2026, 11, 7), CabalsPerPlayer = 2,
            Players =
            [
                new() { Id = "a", Name = "Ana", Faction = "MAISEL", Cabals = [cabal, cabal] },
                new() { Id = "b", Name = "Bea", Faction = "RUBIN", Cabals = [cabal, cabal] },
                new() { Id = "c", Name = "Cid", Faction = "LIBUS", Cabals = [cabal, cabal] },
            ],
            Rounds =
            [
                new()
                {
                    Number = 2,
                    Tables =
                    [
                        new() { Number = 1, PlayerA = "a", PlayerB = "b", VpA = 7, VpB = 3, CabalA = 1, First = TableSide.B, End = GameEnd.Bile },
                        new() { Number = 2, PlayerA = "c" },                      // bye
                        new() { Number = 3, PlayerA = "c", PlayerB = "b" },       // no result yet
                    ],
                },
            ],
        };
        var g = Assert.Single(TournamentZone.Games(t)).Value;
        Assert.Equal((GameFormat.Duel, new DateOnly(2026, 11, 7), 7, 3), (g.Format, g.PlayedOn, g.A.Vp, g.B.Vp));
        Assert.All(g.Players, p => Assert.Null(p.Name));
        Assert.Null(g.B.Players[0].Cabal);                                     // two cabals, the one played unknown

        t.ExcludeFromStats = true;
        Assert.Empty(TournamentZone.Games(t));
    }
}
