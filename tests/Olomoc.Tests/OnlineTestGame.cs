using System.Text.Json;
using Olomoc.Models;
using Olomoc.Online;
using Olomoc.Services;
using Olomoc.Tournaments;
using Xunit;

namespace Olomoc.Tests;

/// <summary>
/// Online games for the rules tests (real card catalog): Ana (seat 0) and Bo (seat 1), two Maisel
/// cabals; commands applied with a fixed random and the table's manifest.
/// </summary>
internal static class OnlineTestGame
{
    public static readonly DateTimeOffset Now = new(2026, 11, 25, 20, 0, 0, TimeSpan.Zero);

    public static readonly Lazy<TableManifest> Manifest = new(() =>
        JsonSerializer.Deserialize<TableManifest>(File.ReadAllText(Path.Combine(AppData.WwwRoot, "data", "olomoc-table.json")), TableAssets.Json)!);

    /// <summary>A: <see cref="AppData.Assault"/> (Phéromones, Carapace, Harmonium); B: <see cref="AppData.Steady"/> (Phéromones, Ration, Lumen).</summary>
    public static async Task<(AppData D, CabalExport A, CabalExport B)> Cabals()
    {
        var d = await AppData.GetAsync();
        return (d, d.Cabal("A", "MAISEL", AppData.Assault), d.Cabal("B", "MAISEL", AppData.Steady));
    }

    public static OnlineGame NewGame() => new() { Code = "ABCDEF", Seats = { new Seat(), new Seat() } };

    /// <summary>Both players named, cabals chosen and ready: the game is at the initiative.</summary>
    public static async Task<(AppData D, OnlineGame G)> Started()
    {
        var (d, cabalA, cabalB) = await Cabals();
        var g = NewGame();
        Ok(Do(g, 0, new(OnlineCommandType.SetName, "Ana"), d));
        Ok(Do(g, 1, new(OnlineCommandType.SetName, "Bo"), d));
        Ok(Do(g, 0, new(OnlineCommandType.SetCabal, Cabal: cabalA), d));
        Ok(Do(g, 1, new(OnlineCommandType.SetCabal, Cabal: cabalB), d));
        Ok(Do(g, 0, new(OnlineCommandType.SetReady, Flag: true), d));
        Ok(Do(g, 1, new(OnlineCommandType.SetReady, Flag: true), d));
        return (d, g);
    }

    /// <summary>Started, P1 given (Bo by default), agenda chosen: first cycle.</summary>
    public static async Task<(AppData D, OnlineGame G)> InCycle(string agenda = "VISITS", int first = 1)
    {
        var (d, g) = await Started();
        g.Step = OnlineStep.Agenda;
        g.First = first;
        Ok(Do(g, first, new(OnlineCommandType.ChooseAgenda, agenda), d));
        return (d, g);
    }

    /// <summary>In the cycles, Bo (P1) has chosen the decks (Rogue, Disinformation) and set up (« Placer + distribuer ») the variant.</summary>
    public static async Task<(AppData D, OnlineGame G)> SetUp(string agenda = "PROSPECTION", string? variant = "h-rise")
    {
        var (d, g) = await InCycle(agenda);
        Ok(Do(g, 1, new(OnlineCommandType.SetDecks, Decks: ["ROGUE", "DISINFORMATION"]), d));
        Ok(Do(g, 1, new(OnlineCommandType.SetUp, variant), d));
        return (d, g);
    }

    public static OnlineResult Do(OnlineGame g, int seat, OnlineCommand c, AppData d, int seed = 1) =>
        OnlineRules.Apply(g, seat, c, d.Catalog, new Random(seed), Now, Manifest.Value);

    /// <summary>What a seat (null: a spectator) is sent.</summary>
    public static OnlineView View(OnlineGame g, int? seat) => OnlineRules.View(g, seat, new HashSet<int>());

    /// <summary>A copy of a side's sheet, to change and send.</summary>
    public static GameState Copy(GameState s) => GameSession.FromJson(GameSession.ToJson(s))!;

    public static void Ok(OnlineResult r) => Assert.True(r.Ok, string.Join(", ", r.Problems.Select(p => p.Key)));

    /// <summary>The single problem of a refused command.</summary>
    public static string Key(OnlineResult r) => Assert.Single(r.Problems).Key;
}
