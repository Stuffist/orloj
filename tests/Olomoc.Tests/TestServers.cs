using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Olomoc.Accounts;
using Olomoc.Models;
using Olomoc.Tournaments;
using Xunit;

namespace Olomoc.Tests;

/// <summary>
/// The site started in memory for the API tests, on a temporary data folder shared by every server of
/// a test (a new server = a restart). Rate limits lifted, unless a test sets one. Each HttpClient
/// keeps its cookies: one client = one device.
/// </summary>
public sealed class TestServers : IAsyncDisposable
{
    public const string Password = "motdepasse";

    private static readonly Dictionary<string, string> Relaxed = new()
    {
        ["SESSION_CHECK_SECONDS"] = "0",
        ["RATE_ACCOUNTS_PER_HOUR"] = "1000",
        ["RATE_CREATE_PER_HOUR"] = "1000",
        ["RATE_LOGINS_PER_15_MINUTES"] = "1000",
        ["RATE_MAILS_PER_HOUR"] = "1000",
        ["RATE_READS_PER_MINUTE"] = "10000",
        ["RATE_WRITES_PER_MINUTE"] = "10000",
        ["RATE_ZONE_ENTRIES_PER_HOUR"] = "1000",
    };

    private readonly List<WebApplicationFactory<Program>> _servers = new();
    private readonly List<HubConnection> _hubs = new();

    public string Data { get; } = Path.Combine(Path.GetTempPath(), "olomoc-tests-" + Guid.NewGuid().ToString("N"));

    /// <summary>A server on the folder; <paramref name="admins"/>: OLOMOC_ADMINS (granted at startup).</summary>
    public WebApplicationFactory<Program> Start(string admins = "", params (string Key, string Value)[] settings)
    {
        var server = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("DATA_DIR", Data).UseSetting("OLOMOC_ADMINS", admins);
            foreach (var (key, value) in Relaxed.Concat(settings.Select(s => KeyValuePair.Create(s.Key, s.Value))))
                b.UseSetting(key, value);
        });
        _servers.Add(server);
        return server;
    }

    /// <summary>
    /// Accounts created (password <see cref="Password"/>), then the server restarted with
    /// <paramref name="admins"/>; one client signed in per name.
    /// </summary>
    public async Task<(WebApplicationFactory<Program> Server, HttpClient[] Clients)> WithAccounts(string admins, params string[] names)
    {
        var first = Start();
        foreach (var name in names)
            Assert.Equal(HttpStatusCode.OK, (await Register(first.CreateClient(), name)).StatusCode);
        var server = Start(admins);
        var clients = new HttpClient[names.Length];
        for (var i = 0; i < names.Length; i++)
        {
            clients[i] = server.CreateClient();
            Assert.Equal(HttpStatusCode.OK, (await Login(clients[i], names[i])).StatusCode);
        }
        return (server, clients);
    }

    /// <summary>SignalR client of the online games (long polling: no WebSocket in memory).</summary>
    public async Task<HubConnection> Hub(WebApplicationFactory<Program> server)
    {
        var hub = new HubConnectionBuilder()
            .WithUrl(new Uri(server.Server.BaseAddress, "/hubs/online"), o =>
            {
                o.HttpMessageHandlerFactory = _ => server.Server.CreateHandler();
                o.Transports = HttpTransportType.LongPolling;
            })
            .AddJsonProtocol(o => TournamentJson.Configure(o.PayloadSerializerOptions))
            .Build();
        await hub.StartAsync();
        _hubs.Add(hub);
        return hub;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var hub in _hubs) await hub.DisposeAsync();
        _servers.ForEach(s => s.Dispose());
        TestDb.Delete(Data);
    }

    // ---- Requests ----

    /// <summary>A request with its JSON body and headers (organizer, player, entry tokens…).</summary>
    public static Task<HttpResponseMessage> Send(HttpClient http, HttpMethod method, string url, object? body = null, params (string Name, string Value)[] headers)
    {
        var request = new HttpRequestMessage(method, url);
        if (body is not null) request.Content = JsonContent.Create(body, body.GetType(), options: TournamentJson.Options);
        foreach (var (name, value) in headers) request.Headers.Add(name, value);
        return http.SendAsync(request);
    }

    public static Task<HttpResponseMessage> Post(HttpClient http, string url, object? body = null, params (string Name, string Value)[] headers) =>
        Send(http, HttpMethod.Post, url, body, headers);

    /// <summary>The body of a successful response.</summary>
    public static async Task<T> Read<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(TournamentJson.Options))!;
    }

    /// <summary>The problems of a refused request.</summary>
    public static async Task<IReadOnlyList<Problem>> Problems(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<ProblemList>(TournamentJson.Options))!.Problems;

    public static async Task<string[]> Keys(HttpResponseMessage response) => (await Problems(response)).Select(p => p.Key).ToArray();

    public static Task<HttpResponseMessage> Register(HttpClient http, string name, string? email = null, string password = Password) =>
        Post(http, "/api/account/register", new RegisterRequest(name, email ?? $"{name.ToLowerInvariant()}@example.org", password, "fr"));

    public static Task<HttpResponseMessage> Login(HttpClient http, string login, string password = Password) =>
        Post(http, "/api/account/login", new LoginRequest(login, password));

    // ---- Tournaments ----

    public static Task<HttpResponseMessage> Organizer(HttpClient http, HttpMethod method, string url, string token, object? body = null) =>
        Send(http, method, url, body, (TournamentHeaders.Organizer, token));

    public static Task<HttpResponseMessage> AsPlayer(HttpClient http, HttpMethod method, string url, string token, object? body = null) =>
        Send(http, method, url, body, (TournamentHeaders.Player, token));

    public static async Task<TournamentCreated> CreateTournament(HttpClient http, CreateTournamentRequest request)
    {
        var response = await Post(http, "/api/tournaments", request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await Read<TournamentCreated>(response);
    }

    /// <summary>A Maisel player registered with these cabals.</summary>
    public static async Task<PlayerRegistered> RegisterPlayer(HttpClient http, string code, string name, params CabalExport[] cabals)
    {
        var response = await Post(http, $"/api/tournaments/{code}/players", new RegistrationRequest(name, "MAISEL", [.. cabals]));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await Read<PlayerRegistered>(response);
    }

    /// <summary>Registrations closed, the next round paired.</summary>
    public static async Task StartAndPair(HttpClient http, TournamentCreated t)
    {
        Assert.Equal(HttpStatusCode.NoContent, (await Organizer(http, HttpMethod.Post, $"/api/tournaments/{t.Code}/start", t.OrganizerToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Organizer(http, HttpMethod.Post, $"/api/tournaments/{t.Code}/rounds", t.OrganizerToken)).StatusCode);
    }

    public static async Task<TournamentView> Tournament(HttpClient http, string code, params (string Name, string Value)[] headers) =>
        await Read<TournamentView>(await Send(http, HttpMethod.Get, $"/api/tournaments/{code}", null, headers));
}
