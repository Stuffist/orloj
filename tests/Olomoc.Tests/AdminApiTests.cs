using System.Net;
using Olomoc.Tournaments;
using Xunit;
using static Olomoc.Tests.TestServers;

namespace Olomoc.Tests;

/// <summary>Admin panel (/api/admin and /api/admin/accounts): "Root" is admin, "Bob" a player.</summary>
public sealed class AdminApiTests : IAsyncDisposable
{
    private readonly TestServers _servers = new();

    public ValueTask DisposeAsync() => _servers.DisposeAsync();

    private async Task<(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> Server, HttpClient Root, HttpClient Bob)> StartAsync()
    {
        var (server, clients) = await _servers.WithAccounts("Root", "Root", "Bob");
        return (server, clients[0], clients[1]);
    }

    [Fact]
    public async Task Restricted_to_admins()
    {
        var (server, root, bob) = await StartAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await server.CreateClient().GetAsync("/api/admin/overview")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await bob.GetAsync("/api/admin/overview")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(bob, HttpMethod.Delete, "/api/admin/accounts/Root")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await root.GetAsync("/api/admin/overview")).StatusCode);
    }

    [Fact]
    public async Task New_admin_link_and_deletion_of_a_tournament()
    {
        var (_, root, bob) = await StartAsync();
        var created = await Read<TournamentCreated>(await Post(bob, "/api/tournaments",
            new CreateTournamentRequest("Open de Lyon", new DateOnly(2026, 11, 7), 3, 1)));
        var code = created.Code;

        var link = await Read<TournamentCreated>(await Post(root, $"/api/admin/tournaments/{code}/organizer-link"));
        async Task<bool> IsOrganizer(string token) =>
            (await Read<TournamentView>(await Send(bob, HttpMethod.Get, $"/api/tournaments/{code}", null, (TournamentHeaders.Organizer, token)))).IsOrganizer;
        Assert.False(await IsOrganizer(created.OrganizerToken));     // old link: refused
        Assert.True(await IsOrganizer(link.OrganizerToken));

        Assert.Equal(HttpStatusCode.NoContent, (await Send(root, HttpMethod.Delete, $"/api/admin/tournaments/{code}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync($"/api/tournaments/{code}")).StatusCode);
    }

    [Fact]
    public async Task Accounts_locked_after_five_failures_unlocked_and_deleted()
    {
        var (server, root, _) = await StartAsync();

        // Locked after 5 attempts, even with the right password; unlocked by the admin.
        var other = server.CreateClient();
        for (var i = 0; i < 5; i++) await Login(other, "Bob", "mauvais!!");
        Assert.Equal(["lockedOut"], await Keys(await Login(other, "Bob")));
        Assert.Equal(HttpStatusCode.NoContent, (await Post(root, "/api/admin/accounts/bob/unlock")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Login(other, "Bob")).StatusCode);

        // Deletion: never oneself.
        Assert.Equal(["ownAccount"], await Keys(await Send(root, HttpMethod.Delete, "/api/admin/accounts/Root")));
        Assert.Equal(HttpStatusCode.NoContent, (await Send(root, HttpMethod.Delete, "/api/admin/accounts/Bob")).StatusCode);
        Assert.Equal(["credentials"], await Keys(await Login(other, "Bob")));
    }
}
