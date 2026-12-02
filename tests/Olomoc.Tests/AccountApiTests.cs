using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Olomoc.Accounts;
using Olomoc.Tournaments;
using Xunit;
using static Olomoc.Tests.TestServers;

namespace Olomoc.Tests;

/// <summary>Accounts API; emails written to DATA_DIR/mail (no SMTP).</summary>
public sealed partial class AccountApiTests : IAsyncDisposable
{
    private readonly TestServers _servers = new();

    public ValueTask DisposeAsync() => _servers.DisposeAsync();

    private WebApplicationFactory<Program> Server(string admins = "", string publicUrl = "") =>
        _servers.Start(admins, ("PUBLIC_URL", publicUrl));

    // Session account, or null (204).
    private static async Task<AccountView?> Me(HttpClient http)
    {
        var response = await http.GetAsync("/api/account/me");
        response.EnsureSuccessStatusCode();
        return response.StatusCode == HttpStatusCode.NoContent ? null : await response.Content.ReadFromJsonAsync<AccountView>(TournamentJson.Options);
    }

    // ---- Emails written to disk ----

    private string[] Mails(string to) =>
        Directory.Exists(Path.Combine(_servers.Data, "mail"))
            ? Directory.GetFiles(Path.Combine(_servers.Data, "mail")).Order().Select(File.ReadAllText).Where(m => m.StartsWith($"To: {to}\n")).ToArray()
            : [];

    /// <summary>Waits for the n-th email to this address (sent in the background); returns its link (account, token).</summary>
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

    // ---- Tests ----

    [Fact]
    public async Task Register_sign_in_sign_out()
    {
        var http = Server().CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await Register(http, "Bohdan")).StatusCode);
        Assert.Equal(new AccountView("Bohdan", "bohdan@example.org", false, AccountRole.User), await Me(http));

        Assert.Equal(HttpStatusCode.NoContent, (await Post(http, "/api/account/logout")).StatusCode);
        Assert.Null(await Me(http));

        Assert.Equal(["credentials"], await Keys(await Login(http, "Bohdan", "mauvais!!")));
        Assert.Equal(HttpStatusCode.OK, (await Login(http, "bOHDAN")).StatusCode);          // username, case-insensitive
        await Post(http, "/api/account/logout");
        Assert.Equal(HttpStatusCode.OK, (await Login(http, "BOHDAN@example.org")).StatusCode);  // or by email
    }

    [Fact]
    public async Task Username_email_and_password_are_checked()
    {
        var server = Server();
        Assert.Equal(HttpStatusCode.OK, (await Register(server.CreateClient(), "Bohdan")).StatusCode);
        Assert.Equal(["userNameTaken"], await Keys(await Register(server.CreateClient(), "bohdan", "autre@example.org")));
        Assert.Equal(["emailTaken"], await Keys(await Register(server.CreateClient(), "Autre", "BOHDAN@example.org")));
        Assert.Equal(["userName", "email", "password"], await Keys(await Register(server.CreateClient(), "a b", "pas-un-email", "court")));
    }

    [Fact]
    public async Task Email_confirmed_through_the_link_received()
    {
        var server = Server();
        var http = server.CreateClient();
        await Register(http, "Bohdan");
        var (page, user, token) = await MailLink("bohdan@example.org", 1);
        Assert.Equal("confirm", page);
        Assert.Equal(["invalidLink"], await Keys(await Post(http, "/api/account/confirm", new ConfirmEmailRequest(user, token + "x"))));

        // Link opened on another device, without a session: it is enough.
        Assert.Equal(HttpStatusCode.NoContent, (await Post(server.CreateClient(), "/api/account/confirm", new ConfirmEmailRequest(user, token))).StatusCode);
        Assert.True((await Me(http))!.EmailConfirmed);
    }

    [Fact]
    public async Task Email_links_use_PUBLIC_URL_rather_than_the_request_host()
    {
        var http = Server(publicUrl: "https://orloj.example/").CreateClient();
        http.DefaultRequestHeaders.Host = "attacker.example";
        await Register(http, "Bohdan");
        await MailLink("bohdan@example.org", 1);
        var mail = Assert.Single(Mails("bohdan@example.org"));
        Assert.Contains("https://orloj.example/builder/account/confirm#user=", mail);
        Assert.DoesNotContain("attacker.example", mail);
    }

    [Fact]
    public async Task Forgotten_password_only_for_a_confirmed_email()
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
        Assert.Equal(HttpStatusCode.NoContent, (await Post(computer, "/api/account/forgot", forgot)).StatusCode);
        var (page, _, token) = await MailLink("bohdan@example.org", 2);
        Assert.Equal("reset", page);

        Assert.Equal(HttpStatusCode.OK, (await Post(computer, "/api/account/reset", new ResetPasswordRequest(user, token, "nouveau mot de passe"))).StatusCode);
        Assert.Null(await Me(phone));                                 // the other sessions are closed

        // Single-use link; old password refused, new one accepted.
        Assert.Equal(["invalidLink"], await Keys(await Post(computer, "/api/account/reset", new ResetPasswordRequest(user, token, "encore un autre"))));
        Assert.Equal(["credentials"], await Keys(await Login(phone, "Bohdan")));
        Assert.Equal(HttpStatusCode.OK, (await Login(phone, "Bohdan", "nouveau mot de passe")).StatusCode);
    }

    [Fact]
    public async Task Changing_the_password_signs_out_the_other_devices()
    {
        var server = Server();
        var phone = server.CreateClient();
        var computer = server.CreateClient();
        await Register(phone, "Bohdan");
        await Login(computer, "Bohdan");

        Assert.Equal(["wrongPassword"], await Keys(await Post(phone, "/api/account/password", new ChangePasswordRequest("mauvais!!", "nouveau mot de passe"))));
        Assert.Equal(HttpStatusCode.NoContent, (await Post(phone, "/api/account/password", new ChangePasswordRequest(Password, "nouveau mot de passe"))).StatusCode);
        Assert.NotNull(await Me(phone));
        Assert.Null(await Me(computer));
    }

    [Fact]
    public async Task Admin_through_the_variable_and_roles_kept_in_the_database()
    {
        // Admins at startup: username, case-insensitive; "Fantome" does not exist.
        var (_, clients) = await _servers.WithAccounts("root; Fantome", "Root", "Bob");
        var (root, bob) = (clients[0], clients[1]);
        Assert.True((await Me(root))!.IsAdmin);
        Assert.Equal(HttpStatusCode.Forbidden, (await bob.GetAsync("/api/admin/accounts")).StatusCode);

        // Editor: card catalog editor, right away, but not the roles.
        Assert.Equal(HttpStatusCode.OK, (await Send(root, HttpMethod.Put, "/api/admin/accounts/bob/role", new RoleRequest(AccountRole.Editor))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await bob.GetAsync("/api/admin/catalog/status")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await bob.GetAsync("/api/admin/accounts")).StatusCode);

        // Temporary password: Bob's sessions closed.
        var temporary = (await Read<TemporaryPassword>(await Post(root, "/api/admin/accounts/bob/reset-password"))).Password;
        Assert.Null(await Me(bob));
        Assert.Equal(HttpStatusCode.OK, (await Login(bob, "Bob", temporary)).StatusCode);

        // Removed from the list: still admin (the role is in the database; the variable only grants it).
        var rootLast = Server().CreateClient();
        await Login(rootLast, "Root");
        Assert.True((await Me(rootLast))!.IsAdmin);
    }

    [Fact]
    public async Task Session_kept_after_a_restart()
    {
        var first = Server().CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        var registered = await Register(first, "Bohdan");
        var cookie = registered.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("olomoc_session="));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);

        var again = Server().CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        again.DefaultRequestHeaders.Add("Cookie", cookie.Split(';')[0]);
        Assert.Equal("Bohdan", (await Me(again))!.UserName);
    }
}
