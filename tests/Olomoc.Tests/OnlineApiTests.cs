using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Olomoc.Models;
using Olomoc.Online;
using Olomoc.Server.Data;
using Olomoc.Server.Online;
using Olomoc.Server.Zones;
using Olomoc.Services;
using Olomoc.Tournaments;
using Olomoc.Tournaments.Stats;
using Olomoc.Zones;
using Xunit;
using static Olomoc.Tests.TestServers;

namespace Olomoc.Tests;

/// <summary>
/// Online games through the API and the SignalR hub: seats, spectators, synchronization, tournament
/// tables, and their results into the statistics (the zone receiving the online games, the purge).
/// </summary>
public sealed class OnlineApiTests : IAsyncDisposable
{
    private readonly TestServers _servers = new();

    public ValueTask DisposeAsync() => _servers.DisposeAsync();

    private WebApplicationFactory<Program> Server() => _servers.Start();

    private Task<HubConnection> Connect(WebApplicationFactory<Program> server) => _servers.Hub(server);

    // ---- Hub calls ----

    private static Task<OnlineJoin> Join(HubConnection hub, string code, string? token) => hub.InvokeAsync<OnlineJoin>("Join", code, token);

    private static Task<OnlineView?> View(HubConnection hub) => hub.InvokeAsync<OnlineView?>("GetView");

    private static Task<OnlineResult> Send(HubConnection hub, OnlineCommand command) => hub.InvokeAsync<OnlineResult>("Send", command);

    /// <summary>A command that must be accepted.</summary>
    private static async Task Ok(HubConnection hub, OnlineCommand command)
    {
        var r = await Send(hub, command);
        Assert.True(r.Ok, string.Join(", ", r.Problems.Select(p => p.Key)));
    }

    /// <summary>Both players' cabals chosen and ready.</summary>
    private static async Task Ready(HubConnection a, CabalExport cabalA, HubConnection b, CabalExport cabalB)
    {
        await Ok(a, new(OnlineCommandType.SetCabal, Cabal: cabalA));
        await Ok(b, new(OnlineCommandType.SetCabal, Cabal: cabalB));
        await Ok(a, new(OnlineCommandType.SetReady, Flag: true));
        await Ok(b, new(OnlineCommandType.SetReady, Flag: true));
    }

    /// <summary>Initiative rolled on both sides until there is a winner, who chooses « Visites ».</summary>
    private static async Task Begin(HubConnection a, HubConnection b)
    {
        for (var i = 0; i < 50 && (await View(a))!.Step == OnlineStep.Initiative; i++)
        {
            await Ok(a, new(OnlineCommandType.RollInitiative));
            await Ok(b, new(OnlineCommandType.RollInitiative));
        }
        var view = (await View(a))!;
        await Ok(view.First == view.Me ? a : b, new(OnlineCommandType.ChooseAgenda, "VISITS"));
    }

    /// <summary>Begun, then A's victory points set and a Bile at 3 for B: over.</summary>
    private static async Task PlayToTheEnd(HubConnection a, HubConnection b, int vpA = 0)
    {
        await Begin(a, b);
        var mine = (await View(a))!.Mine!;
        var state = OnlineTestGame.Copy(mine.State!);
        state.VictoryPoints = vpA;
        await Ok(a, new(OnlineCommandType.UpdateState, State: state, BasedOn: mine.StateRevision));
        var theirs = (await View(b))!.Mine!;
        var lost = OnlineTestGame.Copy(theirs.State!);
        lost.Bile = GameSession.MaxBile;
        await Ok(b, new(OnlineCommandType.UpdateState, State: lost, BasedOn: theirs.StateRevision));
        Assert.True((await View(a))!.Over);
    }

    /// <summary>A free game created by Ana (seat 0) with her cabal, joined by Bo (seat 1), both ready.</summary>
    private async Task<(OnlineCreated Created, HubConnection A, HubConnection B)> FreeGame(WebApplicationFactory<Program> server)
    {
        var (_, cabalA, cabalB) = await OnlineTestGame.Cabals();
        var created = await Read<OnlineCreated>(await Post(server.CreateClient(), "/api/online", new CreateOnlineRequest("Ana", cabalA)));
        var (a, b) = (await Connect(server), await Connect(server));
        Assert.Equal(0, (await Join(a, created.Code, created.Token)).View!.Me);
        Assert.Equal(1, (await Join(b, created.Code, created.InviteToken)).View!.Me);
        await Ok(b, new(OnlineCommandType.SetName, "Bo"));
        await Ok(b, new(OnlineCommandType.SetCabal, Cabal: cabalB));
        await Ok(a, new(OnlineCommandType.SetReady, Flag: true));
        await Ok(b, new(OnlineCommandType.SetReady, Flag: true));
        return (created, a, b);
    }

    private static async Task<string> ReceivingZone(WebApplicationFactory<Program> server, bool receives = true) =>
        (await server.Services.GetRequiredService<ZoneStore>().CreateAsync(z => { z.Name = "En ligne"; z.Kind = ZoneKind.Online; z.ReceivesOnline = receives; }))!.Code;

    private static async Task<ZoneGamesPage> Games(HttpClient http, string zone) => await Read<ZoneGamesPage>(await http.GetAsync($"/api/zones/{zone}/games"));

    // The game unchanged for 8 days, then the purge.
    private static async Task Age(WebApplicationFactory<Program> server, params string[] codes)
    {
        await using var db = await server.Services.GetRequiredService<IDbContextFactory<OlomocDb>>().CreateDbContextAsync();
        await db.Documents.Where(d => d.Kind == OnlineStore.Kind && codes.Contains(d.Code))
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.UpdatedAt, DateTime.UtcNow.AddDays(-8)));
    }

    private static Task<int> Purge(WebApplicationFactory<Program> server) =>
        OnlinePurge.PurgeAsync(server.Services.GetRequiredService<OnlineStore>(), server.Services.GetRequiredService<OnlineResults>());

    // ---- Games ----

    [Fact]
    public async Task Free_game_seats_secrets_spectators_and_a_restart()
    {
        var server = Server();
        var (created, a, b) = await FreeGame(server);
        var watcher = await Connect(server);
        Assert.Null((await Join(watcher, created.Code, null)).View!.Me);
        Assert.Equal("forbidden", (await Join(await Connect(server), created.Code, "faux")).Error);
        Assert.Equal("forbidden", (await Send(watcher, new OnlineCommand(OnlineCommandType.SetReady, Flag: true))).Problems[0].Key);
        Assert.Equal("A", (await View(b))!.Seats[0].Cabal!.Name);

        await Begin(a, b);
        Assert.Equal(OnlineStep.Cycle, (await View(a))!.Step);
        // A wounds one of their cogs: B and the spectator see it.
        var mine = (await View(a))!.Mine!;
        var session = new GameSession(mine.State!);
        session.Wound(0, 1, attack: false, ignoreProtection: false);
        await Ok(a, new(OnlineCommandType.UpdateState, State: session.State, BasedOn: mine.StateRevision));
        Assert.Equal(1, (await View(b))!.Seats[0].State!.Cogs[0].Marked);
        Assert.Equal(1, (await View(watcher))!.Seats[0].State!.Cogs[0].Marked);

        // The game survives a server restart.
        Assert.Equal(1, (await Join(await Connect(Server()), created.Code, created.InviteToken)).View!.Seats[0].State!.Cogs[0].Marked);
    }

    [Fact]
    public async Task A_confirmed_free_game_lands_once_in_the_zone_receiving_online_games()
    {
        var server = Server();
        var http = server.CreateClient();
        var zone = await ReceivingZone(server);
        await ReceivingZone(server, receives: false);          // another Online zone: not this one
        var (created, a, b) = await FreeGame(server);
        await PlayToTheEnd(a, b, vpA: 6);

        await Ok(b, new(OnlineCommandType.ConfirmResult, Vp: [7, 2]));
        var view = (await View(a))!;
        Assert.Equal((OnlineStep.Finished, true, (int?)1), (view.Step, view.Result!.Recorded, view.Result.ConfirmedBy));
        var game = Assert.Single((await Games(http, zone)).Games);
        Assert.Equal((true, false), (game.Online, game.CanEdit));
        Assert.Equal((GameFormat.Duel, 7, 2, GameEnd.Bile, "VISITS"), (game.Game.Format, game.Game.A.Vp, game.Game.B.Vp, game.Game.End, game.Game.Scenario?.Id));
        Assert.Equal(("MAISEL", "2R08"), (game.Game.A.Players[0].Faction, game.Game.A.Players[0].Cabal!.Cogs.Single(c => c.Rank == 2).Cog.Id));
        Assert.All(game.Game.Players, p => Assert.Null(p.Name));
        Assert.All(game.Game.Players, p => Assert.Null(p.Cabal!.Name));
        Assert.Equal(1, (await Read<StatsView>(await http.GetAsync("/api/stats/all"))).Games);

        // Not changed from the zone; corrected from the game: the same row; purged later, the zone keeps it.
        var refused = await TestServers.Send(http, HttpMethod.Put, $"/api/zones/{zone}/games/{game.Id}", game.Game);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal(["zoneGameFromOnline"], await Keys(refused));
        await Ok(a, new(OnlineCommandType.ConfirmResult, Vp: [8, 2]));
        var corrected = Assert.Single((await Games(http, zone)).Games);
        Assert.Equal((game.Id, 8), (corrected.Id, corrected.Game.A.Vp));
        await Age(server, created.Code);
        Assert.Equal(1, await Purge(server));
        Assert.Single((await Games(http, zone)).Games);
    }

    [Fact]
    public async Task The_purge_records_the_results_still_waiting_never_an_abandoned_game()
    {
        var server = Server();
        var http = server.CreateClient();
        // Confirmed without a receiving zone; finished but never confirmed (read from the sheets); still in the lobby.
        var (confirmed, a, b) = await FreeGame(server);
        await PlayToTheEnd(a, b);
        await Ok(a, new(OnlineCommandType.ConfirmResult, Vp: [4, 1]));
        Assert.False((await View(a))!.Result!.Recorded);
        var (unconfirmed, c, d) = await FreeGame(server);
        await PlayToTheEnd(c, d, vpA: 5);
        var (_, cabal, _) = await OnlineTestGame.Cabals();
        var abandoned = await Read<OnlineCreated>(await Post(http, "/api/online", new CreateOnlineRequest("Cy", cabal)));

        var zone = await ReceivingZone(server);
        await Age(server, confirmed.Code, unconfirmed.Code, abandoned.Code);
        Assert.Equal(3, await Purge(server));
        Assert.Null(await server.Services.GetRequiredService<OnlineStore>().LoadAsync(confirmed.Code));
        Assert.Equal([(4, 1), (5, 0)], (await Games(http, zone)).Games.Select(g => (g.Game.A.Vp, g.Game.B.Vp)).Order());
    }

    [Fact]
    public async Task A_tournament_table_played_online_its_result_written_on_the_table()
    {
        var server = Server();
        var http = server.CreateClient();
        await ReceivingZone(server);
        var (_, cabalA, cabalB) = await OnlineTestGame.Cabals();
        var t = await CreateTournament(http, new CreateTournamentRequest("Open", null, 3, 2));
        var ana = await RegisterPlayer(http, t.Code, "Ana", cabalA, cabalB);
        var bo = await RegisterPlayer(http, t.Code, "Bo", cabalA, cabalB);
        await StartAndPair(http, t);

        // Opened by either player (the same game), each with their player token; their registered cabals offered.
        var open = $"/api/tournaments/{t.Code}/rounds/1/tables/1/online";
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(http, open)).StatusCode);
        var code = (await Read<OnlineOpened>(await AsPlayer(http, HttpMethod.Post, open, ana.PlayerToken))).Code;
        Assert.Equal(code, (await Read<OnlineOpened>(await AsPlayer(http, HttpMethod.Post, open, bo.PlayerToken))).Code);
        var (a, b) = (await Connect(server), await Connect(server));
        var viewA = (await Join(a, code, ana.PlayerToken)).View!;
        Assert.Equal(("Ana", 2), (viewA.Mine!.Name, viewA.Mine.AllowedCabals.Count));
        await Join(b, code, bo.PlayerToken);

        // The cabals played recorded on the table (Ana: her 2nd, Bo: his 1st).
        await Ready(a, cabalB, b, cabalA);
        var table = (await Tournament(http, t.Code)).Rounds[0].Tables[0];
        Assert.Equal((code, table.PlayerA == ana.PlayerId ? 1 : 0, table.PlayerB == ana.PlayerId ? 1 : 0), (table.OnlineCode, table.CabalA, table.CabalB));

        // The result confirmed: on the table, with the end and P1.
        await PlayToTheEnd(a, b);
        var seatOfAna = (await View(a))!.Me!.Value;
        await Ok(a, new(OnlineCommandType.ConfirmResult, Vp: seatOfAna == 0 ? [9, 3] : [3, 9]));
        table = (await Tournament(http, t.Code)).Rounds[0].Tables[0];
        var (vpAna, vpBo) = table.PlayerA == ana.PlayerId ? (table.VpA, table.VpB) : (table.VpB, table.VpA);
        Assert.Equal((9, 3, GameEnd.Bile), (vpAna, vpBo, table.End));
        Assert.NotNull(table.First);

        // Then corrected by the organizer only; never in the zone receiving online games.
        Assert.Equal(HttpStatusCode.NoContent, (await Organizer(http, HttpMethod.Put, $"/api/tournaments/{t.Code}/rounds/1/tables/1", t.OrganizerToken, new ResultRequest(5, 5))).StatusCode);
        Assert.Equal("onlineResultRecorded", Assert.Single((await Send(b, new OnlineCommand(OnlineCommandType.ConfirmResult, Vp: [1, 1]))).Problems).Key);
        Assert.All(await Read<List<ZoneSummary>>(await http.GetAsync("/api/zones")), z => Assert.Equal(0, z.Games));
    }
}
