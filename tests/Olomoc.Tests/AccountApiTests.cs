using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Olomoc.Accounts;
using Olomoc.Models;
using Olomoc.Server.Tournaments;
using Olomoc.Services;
using Olomoc.Tournaments;
using Xunit;
using static Olomoc.Tests.TestServers;

namespace Olomoc.Tests;

/// <summary>
/// Accounts API (emails written to DATA_DIR/mail, no SMTP), roles and the admin panel, the card catalog
/// editor, the account's cabals.
/// </summary>
public sealed partial class AccountApiTests : IAsyncDisposable
{
    private readonly TestServers _servers = new();

    public ValueTask DisposeAsync() => _servers.DisposeAsync();

    private WebApplicationFactory<Program> Server(string publicUrl = "") => _servers.Start("", ("PUBLIC_URL", publicUrl));

    // Session account, or null (204).
    private static async Task<AccountView?> Me(HttpClient http)
    {
        var response = await http.GetAsync("/api/account/me");
        response.EnsureSuccessStatusCode();
        return response.StatusCode == HttpStatusCode.NoContent ? null : await response.Content.ReadFromJsonAsync<AccountView>(TournamentJson.Options);
    }

    private string[] Mails(string to) =>
        Directory.Exists(Path.Combine(_servers.Data, "mail"))
            ? Directory.GetFiles(Path.Combine(_servers.Data, "mail")).Order().Select(File.ReadAllText).Where(m => m.StartsWith($"To: {to}\n")).ToArray()
            : [];

    /// <summary>Waits for the n-th email to this address (sent in the background); returns its link (page, account, token).</summary>
    private async Task<(string Page, string User, string Token)> MailLink(string to, int count)
    {
        for (var i = 0; i < 100 && Mails(to).Length < count; i++) await Task.Delay(50);
        var mails = Mails(to);
        Assert.Equal(count, mails.Length);
        var m = LinkPattern().Match(mails[^1]);
        Assert.True(m.Success, mails[^1]);
        return (m.Groups[1].Value, Uri.UnescapeDataString(m.Groups[2].Value), Uri.UnescapeDataString(m.Groups[3].Value));
    }

    [GeneratedRegex(@"/builder/account/(\w+)#user=([^&\s]+)&token=(\S+)")]
    private static partial Regex LinkPattern();

    // ---- Accounts ----

    [Fact]
    public async Task Register_checked_sign_in_by_name_or_email_sign_out()
    {
        var server = Server();
        var http = server.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await Register(http, "Bohdan")).StatusCode);
        Assert.Equal(new AccountView("Bohdan", "bohdan@example.org", false, AccountRole.User), await Me(http));
        Assert.Equal(["userNameTaken"], await Keys(await Register(server.CreateClient(), "bohdan", "autre@example.org")));
        Assert.Equal(["emailTaken"], await Keys(await Register(server.CreateClient(), "Autre", "BOHDAN@example.org")));
        Assert.Equal(["userName", "email", "password"], await Keys(await Register(server.CreateClient(), "a b", "pas-un-email", "court")));

        Assert.Equal(HttpStatusCode.NoContent, (await Post(http, "/api/account/logout")).StatusCode);
        Assert.Null(await Me(http));
        Assert.Equal(["credentials"], await Keys(await Login(http, "Bohdan", "mauvais!!")));
        Assert.Equal(HttpStatusCode.OK, (await Login(http, "bOHDAN")).StatusCode);
        await Post(http, "/api/account/logout");
        Assert.Equal(HttpStatusCode.OK, (await Login(http, "BOHDAN@example.org")).StatusCode);
    }

    [Fact]
    public async Task Email_confirmed_through_a_link_on_PUBLIC_URL_whatever_the_request_host()
    {
        var server = Server(publicUrl: "https://orloj.example/");
        var http = server.CreateClient();
        http.DefaultRequestHeaders.Host = "attacker.example";
        await Register(http, "Bohdan");
        var (page, user, token) = await MailLink("bohdan@example.org", 1);
        var mail = Assert.Single(Mails("bohdan@example.org"));
        Assert.Contains("https://orloj.example/builder/account/confirm#user=", mail);
        Assert.DoesNotContain("attacker.example", mail);

        Assert.Equal("confirm", page);
        Assert.Equal(["invalidLink"], await Keys(await Post(http, "/api/account/confirm", new ConfirmEmailRequest(user, token + "x"))));
        // Opened on another device, without a session: it is enough.
        Assert.Equal(HttpStatusCode.NoContent, (await Post(server.CreateClient(), "/api/account/confirm", new ConfirmEmailRequest(user, token))).StatusCode);
        Assert.True((await Me(http))!.EmailConfirmed);
    }

    [Fact]
    public async Task Password_forgotten_for_a_confirmed_email_or_changed_closes_the_other_sessions()
    {
        var server = Server();
        var phone = server.CreateClient();
        await Register(phone, "Bohdan");
        var forgot = new ForgotPasswordRequest("bohdan", "en");

        // Unconfirmed email: no extra email.
        Assert.Equal(HttpStatusCode.NoContent, (await Post(server.CreateClient(), "/api/account/forgot", forgot)).StatusCode);
        var (_, user, confirmToken) = await MailLink("bohdan@example.org", 1);
        await Post(phone, "/api/account/confirm", new ConfirmEmailRequest(user, confirmToken));

        var computer = server.CreateClient();
        await Post(computer, "/api/account/forgot", forgot);
        var (page, _, token) = await MailLink("bohdan@example.org", 2);
        Assert.Equal("reset", page);
        Assert.Equal(HttpStatusCode.OK, (await Post(computer, "/api/account/reset", new ResetPasswordRequest(user, token, "nouveau mot de passe"))).StatusCode);
        Assert.Null(await Me(phone));
        Assert.Equal(["invalidLink"], await Keys(await Post(computer, "/api/account/reset", new ResetPasswordRequest(user, token, "encore un autre"))));   // single use
        Assert.Equal(["credentials"], await Keys(await Login(phone, "Bohdan")));
        Assert.Equal(HttpStatusCode.OK, (await Login(phone, "Bohdan", "nouveau mot de passe")).StatusCode);

        // Changed: the current password required; the other devices signed out.
        await Login(computer, "Bohdan", "nouveau mot de passe");
        Assert.NotNull(await Me(computer));
        Assert.Equal(["wrongPassword"], await Keys(await Post(phone, "/api/account/password", new ChangePasswordRequest("mauvais!!", "autre mot de passe"))));
        Assert.Equal(HttpStatusCode.NoContent, (await Post(phone, "/api/account/password", new ChangePasswordRequest("nouveau mot de passe", "autre mot de passe"))).StatusCode);
        Assert.NotNull(await Me(phone));
        Assert.Null(await Me(computer));
    }

    [Fact]
    public async Task Session_cookie_protected_and_kept_after_a_restart()
    {
        var first = Server().CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        var cookie = (await Register(first, "Bohdan")).Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("olomoc_session="));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);

        var again = Server().CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        again.DefaultRequestHeaders.Add("Cookie", cookie.Split(';')[0]);
        Assert.Equal("Bohdan", (await Me(again))!.UserName);
    }

    [Fact]
    public async Task Accounts_locked_after_five_failures_unlocked_or_deleted_by_an_admin()
    {
        var (server, clients) = await _servers.WithAccounts("Root", "Root", "Bob");
        var root = clients[0];
        var other = server.CreateClient();
        for (var i = 0; i < 5; i++) await Login(other, "Bob", "mauvais!!");
        Assert.Equal(["lockedOut"], await Keys(await Login(other, "Bob")));                   // even with the right password
        Assert.Equal(HttpStatusCode.NoContent, (await Post(root, "/api/admin/accounts/bob/unlock")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Login(other, "Bob")).StatusCode);

        Assert.Equal(["ownAccount"], await Keys(await Send(root, HttpMethod.Delete, "/api/admin/accounts/Root")));
        Assert.Equal(HttpStatusCode.NoContent, (await Send(root, HttpMethod.Delete, "/api/admin/accounts/Bob")).StatusCode);
        Assert.Equal(["credentials"], await Keys(await Login(other, "Bob")));
    }

    // ---- Roles ----

    [Fact]
    public async Task Admins_from_the_variable_kept_in_the_database_editors_for_the_catalog_only()
    {
        // Admins at startup: username, case-insensitive; "Fantome" does not exist.
        var (server, clients) = await _servers.WithAccounts("root; Fantome", "Root", "Bob");
        var (root, bob, visitor) = (clients[0], clients[1], server.CreateClient());
        Assert.True((await Me(root))!.IsAdmin);
        Assert.Equal(HttpStatusCode.OK, (await root.GetAsync("/api/admin/overview")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await visitor.GetAsync("/api/admin/overview")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await bob.GetAsync("/api/admin/overview")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(bob, HttpMethod.Delete, "/api/admin/accounts/Root")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await bob.GetAsync("/api/admin/catalog/status")).StatusCode);

        // Editor: the card catalog editor right away, not the accounts.
        Assert.Equal(HttpStatusCode.OK, (await Send(root, HttpMethod.Put, "/api/admin/accounts/bob/role", new RoleRequest(AccountRole.Editor))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await bob.GetAsync("/api/admin/catalog/status")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await bob.GetAsync("/api/admin/accounts")).StatusCode);

        // Temporary password: Bob's sessions closed.
        var temporary = (await Read<TemporaryPassword>(await Post(root, "/api/admin/accounts/bob/reset-password"))).Password;
        Assert.Null(await Me(bob));
        Assert.Equal(HttpStatusCode.OK, (await Login(bob, "Bob", temporary)).StatusCode);

        // Removed from the variable: still admin (the role is in the database; the variable only grants it).
        var rootLast = _servers.Start().CreateClient();
        await Login(rootLast, "Root");
        Assert.True((await Me(rootLast))!.IsAdmin);
    }

    // ---- Card catalog editor ----

    private const string Content = "/_content/Olomoc.Shared/";

    private static CogEdit NewCogEdit() => new(new Cog
    {
        Id = "9R99", Rank = 2, Ministries = ["HARMONY"], Stats = new Stats { Tech = 3, Melee = 2, Ranged = 1, Dodge = 4 },
        LifeLine = [HealthPointType.S, HealthPointType.S, HealthPointType.T, HealthPointType.S],
        Abilities = [new Ability { Timing = Timing.Active, DarknessCost = 1, Frequencies = [new Frequency { Count = 1, Per = "CYCLE" }] }],
    }, new()
    {
        ["fr"] = new CogText { Name = "Essai Rouage", Title = "Testeur", Abilities = [new AbilityText { Name = "Essayer", GameEffect = "Rien." }] },
        ["en"] = new CogText { Name = "Test Cog", Title = "Tester", Abilities = [new AbilityText { Name = "Try", GameEffect = "Nothing." }] },
    }, ["MAISEL", "LIBUS"], true);

    [Fact]
    public async Task A_new_cog_a_draft_for_the_admins_only_until_published_exported_to_commit_back()
    {
        var (server, clients) = await _servers.WithAccounts("Root", "Root");
        var (admin, visitor) = (clients[0], server.CreateClient());
        async Task<bool> Has(HttpClient http, string path, string collection) =>
            (await http.GetFromJsonAsync<JsonObject>(Content + path))![collection]!.AsArray().Any(e => e!["id"]!.GetValue<string>() == "9R99");
        Assert.Equal(HttpStatusCode.NoContent, (await Send(admin, HttpMethod.Put, "/api/admin/catalog/cogs/9R99", NewCogEdit())).StatusCode);

        Assert.True(await Has(admin, "data/olomoc-catalog.json", "cogs"));
        Assert.False(await Has(visitor, "data/olomoc-catalog.json", "cogs"));
        Assert.Null((await visitor.GetFromJsonAsync<JsonObject>(Content + "i18n/fr/cards.json"))!["cogs"]!["9R99"]);
        Assert.Null((await server.Services.GetRequiredService<ServerCatalog>().GetAsync()).CogById("9R99"));     // registrations

        // The export: the complete files, the draft without its "published" field.
        using (var zip = new ZipArchive(await (await admin.GetAsync("/api/admin/catalog/export")).Content.ReadAsStreamAsync()))
        {
            Assert.Equal(
                ["src/Olomoc.Shared/wwwroot/data/olomoc-catalog.json", "src/Olomoc.Shared/wwwroot/data/olomoc-factions.json",
                 "src/Olomoc.Shared/wwwroot/i18n/fr/cards.json", "src/Olomoc.Shared/wwwroot/i18n/en/cards.json"],
                zip.Entries.Select(e => e.FullName));
            using var reader = new StreamReader(zip.GetEntry("src/Olomoc.Shared/wwwroot/data/olomoc-catalog.json")!.Open());
            var text = await reader.ReadToEndAsync();
            Assert.Contains("\"id\": \"9R99\"", text);
            Assert.DoesNotContain("\"published\": false", text);
        }

        Assert.Equal(HttpStatusCode.NoContent, (await Send(admin, HttpMethod.Put, "/api/admin/catalog/cogs/9R99/published", new PublishedRequest(true))).StatusCode);
        Assert.True(await Has(visitor, "data/olomoc-catalog.json", "cogs"));
        Assert.NotNull((await server.Services.GetRequiredService<ServerCatalog>().GetAsync()).CogById("9R99"));

        // Deleted (new): gone, no change left.
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync("/api/admin/catalog/cogs/9R99")).StatusCode);
        Assert.False(await Has(admin, "data/olomoc-catalog.json", "cogs"));
        Assert.False(Directory.EnumerateFiles(Path.Combine(_servers.Data, "catalog"), "*.json", SearchOption.AllDirectories).Any());
    }

    [Fact]
    public async Task A_showcase_cabal_for_everyone_once_published_and_only_if_legal()
    {
        var (server, clients) = await _servers.WithAccounts("Root", "Root");
        var (admin, visitor) = (clients[0], server.CreateClient());
        var d = await AppData.GetAsync();
        ShowcaseEdit Edit(bool published, (string Cog, string? Card)[] slots, bool isNew = true) => new(new ShowcaseCabal
        {
            Id = "assaut", Faction = "MAISEL", Order = 10, Published = published,
            Cogs = slots.Select(s => new ShowcaseSlot { Cog = s.Cog, Equipment = s.Card }).ToList(),
        }, new() { ["fr"] = new NamedText { Name = "Assaut", Description = "Pour commencer." } }, isNew);
        async Task<bool> Has(HttpClient http) =>
            (await http.GetFromJsonAsync<JsonObject>(Content + "data/olomoc-catalog.json"))!["showcase"]?.AsArray()
                .Any(e => e!["id"]!.GetValue<string>() == "assaut") == true;
        async Task<HttpResponseMessage> Save(ShowcaseEdit edit) => await Send(admin, HttpMethod.Put, "/api/admin/catalog/showcase/assaut", edit);

        // Cards unknown: refused. Le Chasseur without the Harmonium that recruits him: illegal, a draft only.
        Assert.Equal(HttpStatusCode.BadRequest, (await Save(Edit(false, [("1R01", "E11"), ("2R08", "D01"), ("9R99", null)]))).StatusCode);
        (string, string?)[] illegal = [("1R01", "E08"), ("2R08", "D01"), ("3R06", "E03")];
        Assert.Equal(HttpStatusCode.BadRequest, (await Save(Edit(true, illegal))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Save(Edit(false, illegal))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(admin, HttpMethod.Put, "/api/admin/catalog/showcase/assaut/published", new PublishedRequest(true))).StatusCode);
        Assert.True(await Has(admin));
        Assert.False(await Has(visitor));
        Assert.Null((await visitor.GetFromJsonAsync<JsonObject>(Content + "i18n/fr/cards.json"))!["showcase"]?["assaut"]);

        // Legal: published, offered to everyone, the same cabal as the builder's.
        Assert.Equal(HttpStatusCode.NoContent, (await Save(Edit(true, AppData.Assault, isNew: false))).StatusCode);
        Assert.True(await Has(visitor));
        var catalog = await server.Services.GetRequiredService<ServerCatalog>().GetAsync();
        var offered = catalog.ToCabal(catalog.ShowcaseById("assaut")!);
        Assert.Equal("Assaut", offered.Name);
        Assert.True(CabalLibrary.SameCards(d.Cabal(null, "MAISEL", AppData.Assault), offered));

        // Deleted (new): gone, no change left.
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync("/api/admin/catalog/showcase/assaut")).StatusCode);
        Assert.False(await Has(admin));
        Assert.False(Directory.EnumerateFiles(Path.Combine(_servers.Data, "catalog"), "*.json", SearchOption.AllDirectories).Any());
    }

    // ---- The account's cabals ----

    [Fact]
    public async Task Account_cabals_the_most_recent_wins_deletion_included_public_unless_made_private()
    {
        var server = _servers.Start();
        var t0 = new DateTimeOffset(2026, 10, 1, 12, 0, 0, TimeSpan.Zero);
        async Task<HttpClient> Device(string user = "Bohdan")
        {
            var http = server.CreateClient();
            if (!(await Login(http, user)).IsSuccessStatusCode) (await Register(http, user)).EnsureSuccessStatusCode();
            return http;
        }
        static async Task<CabalSyncResult> Sync(HttpClient http, params CabalChange[] changes) =>
            await Read<CabalSyncResult>(await Post(http, "/api/account/cabals/sync", new CabalSyncRequest(changes)));
        static CabalChange Save(string name, DateTimeOffset at, string cog = "3R06") => new(name, at, CabalTests.SyncCabal(name, cog));

        var phone = await Device();
        var computer = await Device();
        await Sync(phone, Save("Ma cabale", t0.AddHours(2)), Save("Secrète", t0));
        Assert.Empty((await Sync(await Device("Autre"))).Cabals);                    // another account sees nothing

        // Older (same name, other case): ignored; newer: applied.
        var older = await Sync(computer, Save("MA CABALE ", t0.AddHours(1), "3R05"));
        Assert.Equal((0, "3R06"), (older.Applied, older.Cabals.First(c => c.Cabal.Name == "Ma cabale").Cabal.Cogs[0].Cog.Id));
        var newer = await Sync(computer, Save("ma cabale", t0.AddHours(3), "3R05"));
        Assert.Equal((1, "3R05"), (newer.Applied, newer.Cabals.First(c => c.Cabal.Name == "ma cabale").Cabal.Cogs[0].Cog.Id));
        // Deleted; the offline device sends back its old version: the deletion, more recent, holds.
        Assert.Single((await Sync(computer, new CabalChange("Ma cabale", t0.AddHours(4), null))).Cabals);
        Assert.Single((await Sync(phone, Save("Ma cabale", t0.AddHours(3.5)))).Cabals);

        // Offered to anyone by username, until made private.
        var anonymous = server.CreateClient();
        async Task<string[]> Offered(string user) =>
            (await anonymous.GetFromJsonAsync<List<CabalExport>>($"/api/accounts/{user}/cabals", TournamentJson.Options))!.Select(c => c.Name!).ToArray();
        Assert.Equal(["Secrète"], await Offered("bohdan"));
        Assert.Equal(HttpStatusCode.NoContent, (await Send(phone, HttpMethod.Put, "/api/account/cabals/visibility", new CabalVisibilityRequest("secrète", false))).StatusCode);
        Assert.Empty(await Offered("Bohdan"));
    }
}
