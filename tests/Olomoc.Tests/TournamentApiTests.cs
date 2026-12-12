using System.Net;
using System.Net.Http.Json;
using Olomoc.Models;
using Olomoc.Tournaments;
using Xunit;
using static Olomoc.Tests.TestServers;

namespace Olomoc.Tests;

/// <summary>Tournaments API: organizer and player tokens, the organizer's password, limits.</summary>
public sealed class TournamentApiTests : IAsyncDisposable
{
    private readonly TestServers _servers = new();

    public ValueTask DisposeAsync() => _servers.DisposeAsync();

    private HttpClient Server(params (string Key, string Value)[] settings) => _servers.Start("", settings).CreateClient();

    private static readonly CreateTournamentRequest Open = new("Open de Lyon", new DateOnly(2026, 11, 7), 3, 2);

    private static (CabalExport A, CabalExport B) MaiselCabals() =>
        (AppData.Value.Cabal("A", "MAISEL", AppData.Assault), AppData.Value.Cabal("B", "MAISEL", AppData.Steady));

    [Fact]
    public async Task Tournament_end_to_end()
    {
        var http = Server();
        var (a, b) = MaiselCabals();
        var t = await CreateTournament(http, Open);
        var url = $"/api/tournaments/{t.Code}";
        (string, string) Orga = (TournamentHeaders.Organizer, t.OrganizerToken);

        // Registrations: 3 players; an illegal list is refused with its reasons.
        var ana = await RegisterPlayer(http, t.Code, "Ana", a, b);
        await RegisterPlayer(http, t.Code, "Bo", a, b);
        await RegisterPlayer(http, t.Code, "Cy", a, b);
        var refused = await Post(http, $"{url}/players", new RegistrationRequest("Dan", "MAISEL", [a, b with { Cogs = b.Cogs.Take(1).ToList() }]));
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.All(await Problems(refused), p => Assert.Equal(("cabalIllegal", 1), (p.Key, p.Cabal)));

        // Lists hidden from the public while registrations are open; visible to the player and the organizer.
        Assert.All((await Tournament(http, t.Code)).Players, p => Assert.Null(p.Cabals));
        var mine = await Tournament(http, t.Code, (TournamentHeaders.Player, ana.PlayerToken));
        Assert.NotNull(mine.Player(ana.PlayerId)!.Cabals);
        Assert.Null(mine.Players.First(p => p.Id != ana.PlayerId).Cabals);
        Assert.All((await Tournament(http, t.Code, Orga)).Players, p => Assert.Equal(2, p.Cabals!.Count));

        // Organizer actions: token required.
        Assert.Equal(HttpStatusCode.Forbidden, (await AsPlayer(http, HttpMethod.Post, $"{url}/start", ana.PlayerToken)).StatusCode);
        await StartAndPair(http, t);
        Assert.All((await Tournament(http, t.Code)).Players, p => Assert.NotNull(p.Cabals));

        // Round 1: one bye; round 2 refused as long as round 1 is not complete.
        var game = Assert.Single(Assert.Single((await Tournament(http, t.Code)).Rounds).Tables, x => !x.IsBye);
        Assert.Equal(HttpStatusCode.Conflict, (await Organizer(http, HttpMethod.Post, $"{url}/rounds", t.OrganizerToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Organizer(http, HttpMethod.Put, $"{url}/rounds/1/tables/{game.Number}", t.OrganizerToken, new ResultRequest(12, 5, 0, 1))).StatusCode);
        var leader = (await Tournament(http, t.Code)).Standings[0];
        Assert.Equal((game.PlayerA, 3, 7), (leader.PlayerId, leader.Points, leader.Diff));

        // A drop, then round 2 between the two remaining players; finished.
        Assert.Equal(HttpStatusCode.NoContent, (await Organizer(http, HttpMethod.Put, $"{url}/players/{game.PlayerB}/dropped", t.OrganizerToken, new DroppedRequest(true))).StatusCode);
        await Organizer(http, HttpMethod.Post, $"{url}/rounds", t.OrganizerToken);
        var table2 = (await Tournament(http, t.Code)).Rounds[1].Tables.Single();
        Assert.False(table2.Involves(game.PlayerB!));
        await Organizer(http, HttpMethod.Put, $"{url}/rounds/2/tables/{table2.Number}", t.OrganizerToken, new ResultRequest(8, 8, 1, 1));
        Assert.Equal(HttpStatusCode.NoContent, (await Organizer(http, HttpMethod.Post, $"{url}/finish", t.OrganizerToken)).StatusCode);

        // Export: complete, without the secrets; statistics: the finished tournament counts.
        var export = await (await Organizer(http, HttpMethod.Get, $"{url}/export", t.OrganizerToken)).Content.ReadAsStringAsync();
        Assert.Contains("\"name\":\"Open de Lyon\"", export);
        Assert.DoesNotContain(Olomoc.Server.Tournaments.Tokens.Hash(t.OrganizerToken), export);
        Assert.DoesNotContain(Olomoc.Server.Tournaments.Tokens.Hash(ana.PlayerToken), export);
        var stats = (await http.GetFromJsonAsync<Olomoc.Tournaments.Stats.StatsView>("/api/stats", TournamentJson.Options))!;
        Assert.Equal((1, 3, 2), (stats.Tournaments, stats.Players, stats.Games));

        // Kept after a restart; the code read whatever its case.
        Assert.Equal(3, (await Tournament(Server(), t.Code.ToLowerInvariant())).Players.Count);
    }

    [Fact]
    public async Task A_player_changes_or_withdraws_only_their_own_registration()
    {
        var http = Server();
        var (a, b) = MaiselCabals();
        var t = await CreateTournament(http, Open);
        var url = $"/api/tournaments/{t.Code}/players";
        var ana = await RegisterPlayer(http, t.Code, "Ana", a, b);
        var bo = await RegisterPlayer(http, t.Code, "Bo", a, b);

        var rename = new RegistrationRequest("Ana Lys", "MAISEL", [b, a]);
        Assert.Equal(HttpStatusCode.Forbidden, (await AsPlayer(http, HttpMethod.Put, $"{url}/{ana.PlayerId}", bo.PlayerToken, rename)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await AsPlayer(http, HttpMethod.Put, $"{url}/{ana.PlayerId}", ana.PlayerToken, rename)).StatusCode);
        Assert.Equal("Ana Lys", (await Tournament(http, t.Code)).Player(ana.PlayerId)!.Name);

        Assert.Equal(HttpStatusCode.Forbidden, (await AsPlayer(http, HttpMethod.Delete, $"{url}/{bo.PlayerId}", ana.PlayerToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await AsPlayer(http, HttpMethod.Delete, $"{url}/{bo.PlayerId}", bo.PlayerToken)).StatusCode);
        Assert.Single((await Tournament(http, t.Code)).Players);
    }

    [Fact]
    public async Task The_password_opens_the_administration_on_another_device()
    {
        var http = Server();
        var t = await CreateTournament(http, Open with { Password = "secret-du-club" });
        var url = $"/api/tournaments/{t.Code}";
        async Task<bool> IsOrganizer(string token) => (await Tournament(http, t.Code, (TournamentHeaders.Organizer, token))).IsOrganizer;

        Assert.Equal(HttpStatusCode.Forbidden, (await Post(http, $"{url}/organizer/login", new PasswordRequest("devine"))).StatusCode);
        var phone = await Read<OrganizerLogin>(await Post(http, $"{url}/organizer/login", new PasswordRequest("secret-du-club")));
        var tablet = await Read<OrganizerLogin>(await Post(http, $"{url}/organizer/login", new PasswordRequest("secret-du-club")));
        Assert.True(await IsOrganizer(phone.OrganizerToken));

        // Changed from the phone: it stays open, the tablet is closed, the link stays valid.
        Assert.Equal(HttpStatusCode.NoContent, (await Organizer(http, HttpMethod.Put, $"{url}/organizer/password", phone.OrganizerToken, new PasswordRequest("nouveau-secret"))).StatusCode);
        Assert.Equal((true, false, true), (await IsOrganizer(phone.OrganizerToken), await IsOrganizer(tablet.OrganizerToken), await IsOrganizer(t.OrganizerToken)));

        // Export: no password hash, no sessions.
        var export = await (await Organizer(http, HttpMethod.Get, $"{url}/export", t.OrganizerToken)).Content.ReadAsStringAsync();
        Assert.Contains("\"organizerPasswordHash\":\"\"", export);
        Assert.Contains("\"organizerSessionHashes\":[]", export);
    }

    [Fact]
    public async Task Password_attempts_and_reads_limited_per_address()
    {
        var http = Server(("RATE_LOGINS_PER_15_MINUTES", "10"));
        var t = await CreateTournament(http, Open with { Password = "secret-du-club" });
        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 11; i++)
            statuses.Add((await Post(http, $"/api/tournaments/{t.Code}/organizer/login", new PasswordRequest("devine" + i))).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, statuses[^1]);

        // Trying codes in bulk: beyond the limit, refused, whether the code exists or not.
        statuses.Clear();
        http = Server(("RATE_READS_PER_MINUTE", "3"));
        foreach (var code in new[] { t.Code, "ZZZZZZ", "YYYYYY", t.Code })
            statuses.Add((await http.GetAsync($"/api/tournaments/{code}")).StatusCode);
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.TooManyRequests], statuses);
    }
}
