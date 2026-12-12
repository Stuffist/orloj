using System.Net;
using Olomoc.Accounts;
using Olomoc.Tournaments;
using Olomoc.Tournaments.Stats;
using Olomoc.Zones;
using Xunit;
using static Olomoc.Tests.TestServers;

namespace Olomoc.Tests;

/// <summary>
/// Zones API (/api/zones, /api/admin/zones), in-memory server. "Root" is admin, "Bob" manages the zones
/// he is given, "Carl" is a player.
/// </summary>
public sealed class ZoneApiTests : IAsyncDisposable
{
    private readonly TestServers _servers = new();

    public ValueTask DisposeAsync() => _servers.DisposeAsync();

    private static Task<HttpResponseMessage> Send(HttpClient http, HttpMethod method, string url, object? body = null, string? entry = null) =>
        TestServers.Send(http, method, url, body, entry is null ? [] : [(ZoneHeaders.Entry, entry)]);

    private async Task<(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> Server, HttpClient Root, HttpClient Bob, HttpClient Carl, HttpClient Anonymous)> StartAsync()
    {
        var (server, c) = await _servers.WithAccounts("Root", "Root", "Bob", "Carl");
        return (server, c[0], c[1], c[2], server.CreateClient());
    }

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private static ZoneAdminRequest Settings(string name = "Club du mardi", params string[] managers) =>
        new(name, "Mardi 18 h – 23 h", ZoneKind.Club, Today.AddDays(-30), null, false, DominanceMode.Wins, false, managers);

    private static async Task<string> CreateZone(HttpClient admin, ZoneAdminRequest settings)
    {
        var response = await Send(admin, HttpMethod.Post, "/api/admin/zones", settings);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await Read<ZoneCreated>(response)).Code;
    }

    // A duel, its players with a legal cabal of their faction.
    private static ZoneGame Duel(string a = "RUBIN", string b = "MAISEL", int vpA = 7, int vpB = 4) =>
        new(GameFormat.Duel, Today, new ZoneSide([new ZonePlayer(a, "Ana", AppData.Value.LegalCabal(a))], vpA),
            new ZoneSide([new ZonePlayer(b, null, AppData.Value.LegalCabal(b))], vpB), TableSide.A, GameEnd.FourthCycle, ZoneTests.FullScenario());

    private static async Task<ZoneGameCreated> Enter(HttpClient http, string zone, ZoneGame? game = null)
    {
        var response = await Send(http, HttpMethod.Post, $"/api/zones/{zone}/games", game ?? Duel());
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await Read<ZoneGameCreated>(response);
    }

    private static async Task<ZoneView> Zone(HttpClient http, string code) => await Read<ZoneView>(await http.GetAsync($"/api/zones/{code}"));

    private static async Task<ZoneGamesPage> Games(HttpClient http, string code) => await Read<ZoneGamesPage>(await http.GetAsync($"/api/zones/{code}/games"));

    [Fact]
    public async Task Only_zone_admins_create_and_delete_zones()
    {
        var (_, root, bob, _, anonymous) = await StartAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(anonymous, HttpMethod.Post, "/api/admin/zones", Settings())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(bob, HttpMethod.Post, "/api/admin/zones", Settings())).StatusCode);
        var code = await CreateZone(root, Settings());
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(bob, HttpMethod.Delete, $"/api/admin/zones/{code}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(root, HttpMethod.Delete, $"/api/admin/zones/{code}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync($"/api/zones/{code}")).StatusCode);
    }

    [Fact]
    public async Task A_game_changed_with_its_entry_token_or_by_the_zones_managers_only()
    {
        var (server, root, bob, carl, anonymous) = await StartAsync();
        var mine = await CreateZone(root, Settings("Club de Bob", "Bob"));
        var other = await CreateZone(root, Settings("Autre club"));
        var entry = await Enter(anonymous, mine);
        Assert.Equal("RUBIN", (await Zone(anonymous, mine)).Dominance.Faction);

        // Another device: refused without the token, accepted with it; the statistics computed again.
        var device = server.CreateClient();
        var changed = Duel(vpA: 2, vpB: 9);
        Assert.Equal(["zoneForbidden"], await Keys(await Send(device, HttpMethod.Put, $"/api/zones/{mine}/games/{entry.Id}", changed)));
        Assert.Equal(HttpStatusCode.NoContent, (await Send(device, HttpMethod.Put, $"/api/zones/{mine}/games/{entry.Id}", changed, entry.EditToken)).StatusCode);
        Assert.Equal("MAISEL", (await Zone(anonymous, mine)).Dominance.Faction);

        // Managers: their zone, not another one; its settings, not another account.
        var elsewhere = await Enter(anonymous, other);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(bob, HttpMethod.Delete, $"/api/zones/{other}/games/{elsewhere.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(bob, HttpMethod.Delete, $"/api/zones/{mine}/games/{entry.Id}")).StatusCode);
        Assert.Empty((await Games(anonymous, mine)).Games);
        var settings = new ZoneSettingsRequest("Club de Bob (mardi)", "Nouvelle salle", ZoneKind.Club, Today.AddDays(-30), null, false);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(carl, HttpMethod.Put, $"/api/zones/{mine}", settings)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(bob, HttpMethod.Put, $"/api/zones/{mine}", settings)).StatusCode);
        Assert.Equal("Club de Bob (mardi)", (await Zone(anonymous, mine)).Name);
    }

    [Fact]
    public async Task Photos_off_by_default_then_one_image_per_game_for_its_author()
    {
        var (_, root, _, _, anonymous) = await StartAsync();
        var zone = await CreateZone(root, Settings());
        var entry = await Enter(anonymous, zone);
        var photo = $"/api/zones/{zone}/games/{entry.Id}/photo";
        byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0xFF, 0xD9];
        Task<HttpResponseMessage> Upload(byte[] bytes, string? token)
        {
            var request = new HttpRequestMessage(HttpMethod.Put, photo) { Content = new ByteArrayContent(bytes) };
            request.Content.Headers.ContentType = new("image/jpeg");
            if (token is not null) request.Headers.Add(ZoneHeaders.Entry, token);
            return anonymous.SendAsync(request);
        }
        Assert.Equal(["photosOff"], await Keys(await Upload(jpeg, entry.EditToken)));

        Assert.Equal(HttpStatusCode.NoContent, (await Send(root, HttpMethod.Put, "/api/admin/settings", new SiteSettings(true))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Upload(jpeg, null)).StatusCode);
        Assert.Equal(["photoType"], await Keys(await Upload("pas une image"u8.ToArray(), entry.EditToken)));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await Upload([.. jpeg, .. new byte[ZoneRules.MaxPhotoBytes]], entry.EditToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Upload(jpeg, entry.EditToken)).StatusCode);

        var shown = await anonymous.GetAsync(photo);
        Assert.Equal("image/jpeg", shown.Content.Headers.ContentType?.MediaType);
        Assert.Equal(jpeg, await shown.Content.ReadAsByteArrayAsync());
        // Deleted with its game.
        Assert.Equal(HttpStatusCode.NoContent, (await Send(anonymous, HttpMethod.Delete, $"/api/zones/{zone}/games/{entry.Id}", entry: entry.EditToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync(photo)).StatusCode);
    }

    [Fact]
    public async Task Results_of_a_bound_tournament_follow_it_into_the_zone_without_names()
    {
        var (_, root, _, _, anonymous) = await StartAsync();
        var zone = await CreateZone(root, Settings());
        var t = await CreateTournament(anonymous, new CreateTournamentRequest("Open du club", Today, 3, 1, Zone: zone));
        var cabal = AppData.Value.Cabal("Assaut", "MAISEL", AppData.Assault);
        await RegisterPlayer(anonymous, t.Code, "Ana", cabal);
        await RegisterPlayer(anonymous, t.Code, "Bea", cabal);
        await StartAndPair(anonymous, t);
        var result = $"/api/tournaments/{t.Code}/rounds/1/tables/1";

        Assert.Equal(HttpStatusCode.NoContent, (await Organizer(anonymous, HttpMethod.Put, result, t.OrganizerToken, new ResultRequest(9, 4))).StatusCode);
        var game = Assert.Single((await Games(root, zone)).Games);
        Assert.Equal((t.Code, 9, 4), (game.Tournament, game.Game.A.Vp, game.Game.B.Vp));
        Assert.All(game.Game.Players, p => Assert.Null(p.Name));
        Assert.Equal(["zoneGameFromTournament"], await Keys(await Send(root, HttpMethod.Delete, $"/api/zones/{zone}/games/{game.Id}")));

        // Corrected: the same game; the tournament deleted: nothing left in the zone.
        await Organizer(anonymous, HttpMethod.Put, result, t.OrganizerToken, new ResultRequest(3, 8));
        var corrected = Assert.Single((await Games(anonymous, zone)).Games);
        Assert.Equal((game.Id, 3), (corrected.Id, corrected.Game.A.Vp));
        Assert.Equal(HttpStatusCode.NoContent, (await Organizer(anonymous, HttpMethod.Delete, $"/api/tournaments/{t.Code}", t.OrganizerToken)).StatusCode);
        Assert.Empty((await Games(anonymous, zone)).Games);
    }

    [Fact]
    public async Task Editors_export_the_data_behind_the_statistics_without_names()
    {
        var (_, root, bob, carl, anonymous) = await StartAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await carl.GetAsync("/api/admin/export")).StatusCode);
        await Send(root, HttpMethod.Put, "/api/admin/accounts/Bob/role", new RoleRequest(AccountRole.Editor));
        await Enter(anonymous, await CreateZone(root, Settings()), Duel("LIBUS", "OTHERS"));

        var response = await bob.GetAsync("/api/admin/export");
        Assert.Equal("application/zip", response.Content.Headers.ContentType?.MediaType);
        using var archive = new System.IO.Compression.ZipArchive(new MemoryStream(await response.Content.ReadAsByteArrayAsync()));
        Assert.Equal(["cards.csv", "data.json", "games.csv", "players.csv", "tournaments.csv", "zones.csv"], archive.Entries.Select(e => e.FullName).Order());
        using var reader = new StreamReader(archive.GetEntry("data.json")!.Open());
        Assert.DoesNotContain("Ana", await reader.ReadToEndAsync());
    }
}
