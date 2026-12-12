using System.Text.Json;
using Olomoc.Models;
using Olomoc.Server.Data;
using Olomoc.Server.Tournaments;
using Olomoc.Tournaments;
using Olomoc.Tournaments.Stats;
using Xunit;

namespace Olomoc.Tests;

/// <summary>
/// Tournament: standings, pairings (Swiss, no rematch nor mirror), rules of the phases and
/// registrations, statistics and anonymous archive, storage (purge, backups).
/// </summary>
public sealed class TournamentTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "olomoc-store-" + Guid.NewGuid().ToString("N"));

    public void Dispose() => TestDb.Delete(_dir);

    // Players of all different factions: no mirror match possible.
    private static Tournament NewTournament(int players) => WithFactions(Enumerable.Range(0, players).Select(i => $"F{i}").ToArray());

    private static Tournament WithFactions(params string[] factions)
    {
        // One cabal per player: the cabal played is implicit.
        var t = new Tournament { Code = "TEST", Name = "Test", RoundCount = 10, CabalsPerPlayer = 1, Phase = TournamentPhase.Started };
        for (var i = 0; i < factions.Length; i++)
            t.Players.Add(new Player { Id = $"p{i}", Name = $"Joueur {i}", Faction = factions[i] });
        return t;
    }

    private static Round Pair(Tournament t, int seed = 1) => TournamentRules.PairNext(t, seed).Round;

    // Results: player A of each table wins if win(A, B), otherwise loses; VP 10 to 4.
    private static void Play(Round round, Func<string, string, bool> aWins)
    {
        foreach (var table in round.Tables.Where(x => !x.IsBye))
        {
            var a = aWins(table.PlayerA, table.PlayerB!);
            (table.VpA, table.VpB) = a ? (10, 4) : (4, 10);
        }
    }

    private static bool Lower(string a, string b) => int.Parse(a[1..]) < int.Parse(b[1..]);

    private static void AssertNoRematch(Tournament t)
    {
        var seen = new HashSet<(string, string)>();
        foreach (var x in t.Rounds.SelectMany(r => r.Tables).Where(x => !x.IsBye))
            Assert.True(seen.Add(string.CompareOrdinal(x.PlayerA, x.PlayerB) < 0 ? (x.PlayerA, x.PlayerB!) : (x.PlayerB!, x.PlayerA)), $"rematch {x.PlayerA} v. {x.PlayerB}");
    }

    private static void AssertEveryoneOnce(Tournament t, Round round)
    {
        var ids = round.Tables.SelectMany(x => new[] { x.PlayerA, x.PlayerB }).OfType<string>().ToList();
        Assert.Equal(t.ActivePlayers.Select(p => p.Id).Order(), ids.Order());
    }

    // ---- Standings and pairings ----

    [Fact]
    public void Standings_points_then_difference_then_VP_drops_last()
    {
        var t = NewTournament(5);
        t.Rounds.Add(new Round
        {
            Number = 1,
            Tables =
            {
                new Table { Number = 1, PlayerA = "p0", PlayerB = "p1", VpA = 12, VpB = 2 },   // p0 +10
                new Table { Number = 2, PlayerA = "p2", PlayerB = "p3", VpA = 8, VpB = 8 },    // draw
                new Table { Number = 3, PlayerA = "p4" },                                     // bye: 7-0
            },
        });
        var s = Standings.Compute(t);
        Assert.Equal(["p0", "p4", "p2", "p3", "p1"], s.Select(x => x.PlayerId));
        Assert.Equal([3, 3, 1, 1, 0], s.Select(x => x.Points));
        Assert.Equal([10, 7, 0, 0, -10], s.Select(x => x.Diff));
        Assert.Equal([1, 2, 3, 3, 5], s.Select(x => x.Rank));          // p2 and p3 perfectly tied

        // Dropped: at the end, ranked among themselves.
        t.Players[0].Dropped = true;
        t.Players[2].Dropped = true;
        Assert.Equal(["p4", "p3", "p1", "p0", "p2"], Standings.Compute(t).Select(x => x.PlayerId));
    }

    [Fact]
    public void Swiss_without_rematch_over_all_possible_rounds()
    {
        // 8 players, 7 rounds: each one meets all the others exactly once.
        var t = NewTournament(8);
        t.RoundCount = 7;
        for (var r = 0; r < 7; r++)
        {
            var round = Pair(t, seed: r);
            AssertEveryoneOnce(t, round);
            Play(round, Lower);
        }
        AssertNoRematch(t);
        Assert.Equal(28, t.Rounds.Sum(r => r.Tables.Count));
    }

    [Fact]
    public void Swiss_pairs_by_points_group()
    {
        var t = NewTournament(8);
        Play(Pair(t), Lower);
        Play(Pair(t), Lower);
        var standing = Standings.Compute(t).ToDictionary(s => s.PlayerId, s => s.Points);
        Assert.All(Pair(t).Tables, x => Assert.Equal(standing[x.PlayerA], standing[x.PlayerB!]));
    }

    [Theory]
    [InlineData(EventFormat.Tournament)]
    [InlineData(EventFormat.Encounter)]
    public void Big_event_fast_without_rematch_nor_mirror(EventFormat format)
    {
        var rng = new Random(42);
        var t = WithFactions(Enumerable.Range(0, 64).Select(i => $"F{i % 8}").ToArray());     // 8 players per faction
        t.Format = format;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (var r = 0; r < 7; r++)
        {
            var outcome = TournamentRules.PairNext(t, seed: r);
            Assert.Equal((0, 0), (outcome.Rematches, outcome.Mirrors));
            AssertEveryoneOnce(t, outcome.Round);
            Play(outcome.Round, (_, _) => rng.Next(2) == 0);
        }
        AssertNoRematch(t);
        Assert.True(watch.ElapsedMilliseconds < 5000, $"{watch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void Byes_go_round_dropped_players_are_not_paired()
    {
        var t = NewTournament(5);
        var byes = new List<string>();
        for (var r = 0; r < 5; r++)
        {
            var round = Pair(t, seed: r);
            byes.Add(Assert.Single(round.Tables, x => x.IsBye).PlayerA);
            Play(round, Lower);
        }
        Assert.Equal(5, byes.Distinct().Count());

        Assert.Null(TournamentRules.SetDropped(t, "p4", true));
        var next = Pair(t);
        AssertEveryoneOnce(t, next);
        Assert.DoesNotContain(next.Tables, x => x.IsBye);
    }

    [Fact]
    public void Rematch_or_mirror_only_when_unavoidable_and_reported()
    {
        var t = NewTournament(4);
        for (var r = 0; r < 3; r++) Play(Pair(t, seed: r), Lower);
        Assert.Equal(2, TournamentRules.PairNext(t, seed: 9).Rematches);       // 4th round with 4 players

        // Two A, two B: after A–B twice, only the mirror matches are not rematches.
        var encounter = WithFactions("A", "A", "B", "B");
        encounter.Format = EventFormat.Encounter;
        for (var r = 0; r < 2; r++)
        {
            var outcome = TournamentRules.PairNext(encounter, seed: r);
            Assert.Equal(0, outcome.Mirrors);
            Play(outcome.Round, Lower);
        }
        var third = TournamentRules.PairNext(encounter, seed: 2);
        Assert.Equal((0, 2), (third.Rematches, third.Mirrors));
    }

    // ---- Phases, results, registrations ----

    [Fact]
    public void Rounds_follow_one_another_once_complete_undone_while_without_result()
    {
        var t = NewTournament(4);
        t.Phase = TournamentPhase.Registration;
        Assert.Equal("notStarted", TournamentRules.CanPair(t)?.Key);
        Assert.Null(TournamentRules.Start(t));

        Pair(t);
        Assert.Null(TournamentRules.SetResult(t, 1, 1, 3, 2));
        Assert.Equal("roundIncomplete", TournamentRules.CanPair(t)?.Key);
        Assert.Equal("roundHasResults", TournamentRules.UndoLastRound(t)?.Key);
        Assert.Null(TournamentRules.SetResult(t, 1, 1, null, null));
        Assert.Null(TournamentRules.UndoLastRound(t));
        Assert.Empty(t.Rounds);

        Pair(t);
        Assert.Null(TournamentRules.SetResult(t, 1, 1, 7, 7));
        Assert.Null(TournamentRules.SetResult(t, 1, 2, 9, 3));
        Assert.Null(TournamentRules.CanPair(t));
        t.RoundCount = 1;
        Assert.Equal("noMoreRounds", TournamentRules.CanPair(t)?.Key);
        Assert.Null(TournamentRules.Finish(t));
        Assert.Equal("finished", TournamentRules.SetResult(t, 1, 1, 1, 1)?.Key);
    }

    [Fact]
    public void Players_swapped_until_their_table_has_a_result_cabal_played_checked()
    {
        var t = NewTournament(5);
        t.CabalsPerPlayer = 2;
        var round = Pair(t);
        var (t1, t2, bye) = (round.Tables[0], round.Tables[1], round.Tables.Single(x => x.IsBye));
        var (a, b, c, d, e) = (t1.PlayerA, t1.PlayerB!, t2.PlayerA, t2.PlayerB!, bye.PlayerA);

        Assert.Null(TournamentRules.SwapPlayers(t, 1, a, d));
        Assert.Equal((d, b, c, a), (t1.PlayerA, t1.PlayerB, t2.PlayerA, t2.PlayerB));
        Assert.Null(TournamentRules.SwapPlayers(t, 1, e, b));                                 // with the bye
        Assert.Equal(b, bye.PlayerA);
        AssertEveryoneOnce(t, round);

        Assert.Equal("cabalPlayed", TournamentRules.SetResult(t, 1, t1.Number, 7, 3, 0, 2)?.Key);     // out of bounds
        Assert.Null(TournamentRules.SetResult(t, 1, t1.Number, 6, 2, null, 1));                       // only one known
        Assert.Equal(((int?)null, (int?)1), (t1.CabalA, t1.CabalB));
        Assert.Equal("tableHasResult", TournamentRules.SwapPlayers(t, 1, d, c)?.Key);
    }

    [Fact]
    public void Scenarios_planned_or_drawn_without_repeats()
    {
        var t = NewTournament(2);
        t.RoundCount = 3;
        Assert.Null(TournamentRules.SetScenarios(t, [new Scenario("SABOTAGE"), null, new Scenario(Agendas.Other, "  Le bal  ")]));
        Assert.Equal(new Scenario(Agendas.Other, "Le bal"), t.ScenarioOf(3));              // name cleaned up
        Assert.Equal("scenario", TournamentRules.SetScenarios(t, [new Scenario("INCONNU")])?.Key);
        Assert.Equal("scenarioCount", TournamentRules.SetScenarios(t, [null, null, null, new Scenario("VISITS")])?.Key);

        for (var seed = 0; seed < 20; seed++)
        {
            Assert.Equal(Agendas.All.Order(), Agendas.Draw([], 10, 0, new Random(seed)).Select(s => s!.Id).Order());     // 10 rounds: each agenda once
            // Rounds 1 and 2 already paired: kept, their agendas excluded; a custom scenario kept too.
            Scenario?[] current = [new Scenario("SABOTAGE"), new Scenario(Agendas.Other, "Maison"), null, new Scenario(Agendas.Other, "Bal"), new Scenario("VISITS")];
            var drawn = Agendas.Draw(current, 6, 2, new Random(seed));
            Assert.Equal((current[0], "Bal"), (drawn[0], drawn[3]!.Name));
            var later = new[] { drawn[2], drawn[4], drawn[5] }.Select(s => s!.Id).ToList();
            Assert.Equal(later.Distinct(), later);
            Assert.DoesNotContain("SABOTAGE", later);
        }
    }

    [Fact]
    public async Task Registration_checked()
    {
        var d = await AppData.GetAsync();
        var (a, b) = (d.Cabal("A", "MAISEL", AppData.Assault), d.Cabal("B", "MAISEL", AppData.Steady));
        var t = new Tournament();
        Assert.Empty(TournamentRules.CheckRegistration(t, d.Catalog, "Ana", "MAISEL", [a, b]));

        t.Players.Add(new Player { Id = "x", Name = "Ana", Faction = "MAISEL" });
        var problems = TournamentRules.CheckRegistration(t, d.Catalog, " ana ", "MAISEL",
            [a with { Faction = new CodeName("RUBIN", "Réseau Rubin") }, b with { Cogs = b.Cogs.Take(2).ToList() }]);
        Assert.Contains(problems, p => p.Key == "nameTaken");
        Assert.Contains(problems, p => p is { Key: "cabalFaction", Cabal: 0 });
        Assert.Contains(problems, p => p is { Key: "cabalCogs", Cabal: 1 });                         // 2 cogs: 2 v 2 only
        Assert.Contains(TournamentRules.CheckRegistration(t, d.Catalog, "Bo", "MAISEL", [a, b with { Cogs = b.Cogs.Take(1).ToList() }]),
            p => p is { Key: "cabalIllegal", Cabal: 1, Legality.Key: "composition" });

        t.Phase = TournamentPhase.Started;
        Assert.Equal("registrationClosed", Assert.Single(TournamentRules.CheckRegistration(t, d.Catalog, "Bo", "MAISEL", [a, b])).Key);
    }

    // ---- Statistics and archive ----

    [Fact]
    public void Statistics_per_faction_and_per_rank_3_cog_played()
    {
        static IReadOnlyList<ArchivedSlot> Cabal(string r3, string r2, string r1) => [new(1, r1, null), new(2, r2, null), new(3, r3, "E1")];
        // Maisel: p0 (two cabals), p1; Rubin: p2, p3.
        var sample = new ArchivedTournament(1, "AAAAAA", new DateOnly(2026, 10, 1), DateTimeOffset.UtcNow, 2,
            [
                new ArchivedPlayer(0, "MAISEL", [Cabal("A3", "A2", "A1"), Cabal("B3", "A2", "B1")]),
                new ArchivedPlayer(1, "MAISEL", [Cabal("A3", "C2", "C1")]),
                new ArchivedPlayer(2, "RUBIN", [Cabal("R3", "R2", "R1")]),
                new ArchivedPlayer(3, "RUBIN", [Cabal("S3", "R2", "S1")]),
            ],
            [
                new ArchivedGame(0, 2, 0, 0, 10, 5),         // Maisel (A3) beats Rubin (R3)
                new ArchivedGame(1, 0, 0, 1, 6, 6),          // Maisel v. Maisel, draw: A3 and B3
                new ArchivedGame(3, 1, null, 0, 2, 8),       // Rubin (unknown cabal) loses to Maisel (A3)
            ]);
        var s = TournamentStats.Compute([sample]);
        Assert.Equal((1, 4, 3), (s.Tournaments, s.Players, s.Games));
        var wins = s.FactionWins.ToDictionary(w => w.Key);
        Assert.Equal((4, 2, 2, 0), (wins["MAISEL"].Games, wins["MAISEL"].Wins, wins["MAISEL"].Draws, wins["MAISEL"].Losses));
        Assert.Equal((2, 0, 2), (wins["RUBIN"].Games, wins["RUBIN"].Wins, wins["RUBIN"].Losses));
        var rank3 = s.Rank3Wins.ToDictionary(w => w.Key);
        Assert.Equal((3, 2, 1), (rank3["A3"].Games, rank3["A3"].Wins, rank3["A3"].Draws));
        Assert.False(rank3.ContainsKey("S3"));                            // unknown cabal played: not counted
    }

    [Fact]
    public async Task Archive_of_a_tournament_without_anything_personal()
    {
        var cabal = (await AppData.GetAsync()).Cabal("Secrète", "MAISEL", AppData.Assault);
        var t = new Tournament
        {
            Code = "BBBBBB", Name = "Open", CabalsPerPlayer = 1, Phase = TournamentPhase.Finished, OrganizerTokenHash = "HASH-ORGA",
            Players =
            {
                new Player { Id = "id-ana", Name = "Ana Lys", Faction = "MAISEL", TokenHash = "HASH-ANA", Cabals = { cabal } },
                new Player { Id = "id-bo", Name = "Bo", Faction = "MAISEL", TokenHash = "HASH-BO", Cabals = { cabal } },
                new Player { Id = "id-cy", Name = "Cy", Faction = "MAISEL", TokenHash = "HASH-CY", Cabals = { cabal } },
            },
            Rounds =
            {
                new Round { Number = 1, Tables = { new Table { Number = 1, PlayerA = "id-ana", PlayerB = "id-bo", VpA = 9, VpB = 4, CabalA = 0, CabalB = 0 }, new Table { Number = 2, PlayerA = "id-cy" } } },
                new Round { Number = 2, Tables = { new Table { Number = 1, PlayerA = "id-cy", PlayerB = "id-ana" } } },   // without a result
            },
            Scenarios = { new Scenario(Agendas.Other, "Bal masqué chez Ana") },
        };
        var archive = ArchivedTournament.From(t, DateTimeOffset.UtcNow);
        var json = JsonSerializer.Serialize(archive, TournamentJson.Options);
        Assert.All(new[] { "Ana Lys", "Bo\"", "HASH-", "Secrète", "id-", "Bal masqué" }, secret => Assert.DoesNotContain(secret, json));
        var game = Assert.Single(archive.Games);                         // bye and game without a result excluded
        Assert.Equal((0, 1, 9, 4), (game.A, game.B, game.VpA, game.VpB));
    }

    // ---- Storage ----

    [Fact]
    public async Task Purge_of_inactive_past_or_undated_never_upcoming_tournaments()
    {
        var today = new DateOnly(2026, 10, 13);
        var db = await TestDb.OpenAsync(_dir);
        var store = new TournamentStore(db);
        async Task<string> Add(DateOnly? date, int daysSinceChange)
        {
            var t = await store.CreateAsync(t => { t.Name = "T"; t.Date = date; });
            db.Change(TournamentStore.Kind, t!.Code, row => row.UpdatedAt = DateTime.UtcNow.AddDays(-daysSinceChange));
            return t.Code;
        }
        var oldPast = await Add(today.AddDays(-100), 95);
        var oldUndated = await Add(null, 95);
        var oldFuture = await Add(today.AddDays(200), 400);
        var recentPast = await Add(today.AddDays(-100), 10);

        Assert.Equal(2, await store.PurgeAsync(TimeSpan.FromDays(90), today));
        Assert.Null(await store.LoadAsync(oldPast));
        Assert.Null(await store.LoadAsync(oldUndated));
        Assert.NotNull(await store.LoadAsync(oldFuture));
        Assert.NotNull(await store.LoadAsync(recentPast));
    }

    [Fact]
    public async Task Daily_backup_the_seven_most_recent_kept_each_a_complete_database()
    {
        var db = await TestDb.OpenAsync(_dir);
        var code = (await new TournamentStore(db).CreateAsync(t => t.Name = "Sauvé"))!.Code;
        var backup = new DbBackup(_dir, Microsoft.Extensions.Logging.Abstractions.NullLogger<DbBackup>.Instance);

        var day = new DateTime(2026, 10, 1);
        Assert.NotNull(await backup.BackupAsync(day));
        Assert.Null(await backup.BackupAsync(day.AddHours(5)));            // already made that day
        for (var i = 1; i <= 8; i++) await backup.BackupAsync(day.AddDays(i));

        var files = Directory.GetFiles(Path.Combine(_dir, "backups")).Select(Path.GetFileName).Order().ToList();
        Assert.Equal((DbBackup.Keep, "olomoc-20261003.db"), (files.Count, files[0]));

        var copy = Path.Combine(_dir, "copie");
        Directory.CreateDirectory(copy);
        File.Copy(Path.Combine(_dir, "backups", "olomoc-20261009.db"), Path.Combine(copy, OlomocDb.FileName));
        Assert.Equal("Sauvé", (await new TournamentStore(await TestDb.OpenAsync(copy)).LoadAsync(code))!.Name);
    }
}
