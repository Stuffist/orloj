using System.Net;
using System.Net.Http.Json;
using Olomoc.Accounts;
using Olomoc.Models;
using Olomoc.Tournaments;
using Xunit;
using static Olomoc.Tests.TestServers;

namespace Olomoc.Tests;

/// <summary>Account cabals (/api/account/cabals/sync): for the same name, the most recent one wins.</summary>
public sealed class CabalSyncApiTests : IAsyncDisposable
{
    private readonly TestServers _servers = new();
    private readonly Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> _server;
    private static readonly DateTimeOffset T0 = new(2026, 10, 1, 12, 0, 0, TimeSpan.Zero);

    public CabalSyncApiTests() => _server = _servers.Start();

    public ValueTask DisposeAsync() => _servers.DisposeAsync();

    private static CabalChange Save(string name, DateTimeOffset at, string cog = "3R06") => new(name, at, CabalSyncTests.Cabal(name, cog));
    private static CabalChange Delete(string name, DateTimeOffset at) => new(name, at, null);

    /// <summary>New device signed in to the account (created if it does not exist).</summary>
    private async Task<HttpClient> Device(string user = "Bohdan")
    {
        var http = _server.CreateClient();
        if (!(await Login(http, user)).IsSuccessStatusCode) (await Register(http, user)).EnsureSuccessStatusCode();
        return http;
    }

    private static async Task<CabalSyncResult> Sync(HttpClient http, params CabalChange[] changes) =>
        await Read<CabalSyncResult>(await Post(http, "/api/account/cabals/sync", new CabalSyncRequest(changes)));

    private static string[] Names(CabalSyncResult r) => r.Cabals.Select(c => c.Cabal.Name!).ToArray();

    [Fact]
    public async Task Public_by_default_offered_by_username_until_made_private()
    {
        var bohdan = await Device();
        await Sync(bohdan, Save("Assaut", T0), Save("Secrète", T0.AddMinutes(1)));

        var anonymous = _server.CreateClient();
        async Task<string[]> Offered(string user) =>
            (await anonymous.GetFromJsonAsync<List<CabalExport>>($"/api/accounts/{user}/cabals", TournamentJson.Options))!.Select(c => c.Name!).ToArray();
        Assert.Equal(["Secrète", "Assaut"], await Offered("bohdan"));          // username: case-insensitive

        var hide = await Send(bohdan, HttpMethod.Put, "/api/account/cabals/visibility", new CabalVisibilityRequest("secrète", false));
        Assert.Equal(HttpStatusCode.NoContent, hide.StatusCode);
        Assert.Equal(["Assaut"], await Offered("Bohdan"));
    }

    [Fact]
    public async Task Saved_on_one_device_found_on_the_other()
    {
        var phone = await Device();
        await Sync(phone, Save("Ma cabale", T0), Save("Autre", T0.AddMinutes(1)));
        Assert.Equal(["Autre", "Ma cabale"], Names(await Sync(await Device())));      // most recent first
        Assert.Empty((await Sync(await Device("Autre"))).Cabals);                    // another account sees nothing
    }

    [Fact]
    public async Task For_the_same_name_the_most_recent_wins_deletion_included()
    {
        var phone = await Device();
        var computer = await Device();
        await Sync(phone, Save("Ma cabale", T0.AddHours(2), "3R06"));

        // Older (same name, different case): ignored.
        var older = await Sync(computer, Save("MA CABALE ", T0.AddHours(1), "3R05"));
        Assert.Equal(0, older.Applied);
        Assert.Equal("3R06", older.Cabals.Single().Cabal.Cogs[0].Cog.Id);
        var newer = await Sync(computer, Save("ma cabale", T0.AddHours(3), "3R05"));
        Assert.Equal(1, newer.Applied);
        Assert.Equal("3R05", newer.Cabals.Single().Cabal.Cogs[0].Cog.Id);

        // Deleted; the offline device sends back its old version: the deletion, more recent, holds.
        Assert.Empty((await Sync(computer, Delete("Ma cabale", T0.AddHours(4)))).Cabals);
        Assert.Empty((await Sync(phone, Save("Ma cabale", T0.AddHours(3.5)))).Cabals);
        Assert.Single((await Sync(phone, Save("Ma cabale", T0.AddHours(5)))).Cabals);
    }
}
