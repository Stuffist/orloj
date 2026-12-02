using System.Text.Json;
using Microsoft.JSInterop;
using Olomoc.Models;
using Olomoc.Services;
using Olomoc.Solo;
using Olomoc.Tournaments;

namespace Olomoc.Online.Services;

/// <summary>
/// The solo game of the device, against the System: an online game kept in localStorage (one at a time)
/// whose rules run here, with no server (works offline). The player's commands go through
/// <see cref="SoloRules.Apply"/>, which has the System answer them; the System's turn, the victory points
/// and the Anomaly through the methods below. Each change is saved.
/// </summary>
public sealed class SoloChannel(IJSRuntime js, CatalogService catalog, TableAssets files) : IGameChannel
{
    public const string StorageKey = "olomoc.solo";
    private static readonly IReadOnlySet<int> Both = new HashSet<int> { SoloGame.PlayerSeat, SoloGame.SystemSeat };

    private Task? _loading;

    /// <summary>The solo game in progress (null: none).</summary>
    public OnlineGame? Game { get; private set; }

    /// <summary>The game changed (a command, the System, the player's side): read the view again.</summary>
    public event Func<Task>? Changed;

    public Task EnsureLoadedAsync() => _loading ??= LoadAsync();

    private async Task LoadAsync()
    {
        await catalog.EnsureLoadedAsync();
        await files.EnsureLoadedAsync();
        try
        {
            Game = Read(await js.InvokeAsync<string?>("localStorage.getItem", StorageKey));
            // Its other windows (Hors Bloc, sides detached): each change saved there is taken here.
            await js.InvokeAsync<int>("olomoc.onStorage", DotNetObjectReference.Create(this), StorageKey, nameof(OnStoredAsync));
        }
        catch (JSException) { /* storage unavailable: no game to resume */ }
    }

    private static OnlineGame? Read(string? json)
    {
        try { return json is { Length: > 0 } && JsonSerializer.Deserialize<OnlineGame>(json, TournamentJson.Options) is { Solo: not null } g ? g : null; }
        catch (JsonException) { return null; }
    }

    /// <summary>The solo game saved by another window of the site (or given up there): taken back here.</summary>
    [JSInvokable]
    public async Task OnStoredAsync(string? json)
    {
        Game = Read(json);
        if (Changed is { } changed) await changed();
    }

    /// <summary>A new solo game (the one in progress is replaced); the problems that prevented it.</summary>
    public async Task<IReadOnlyList<Problem>> StartAsync(SoloOptions options)
    {
        var (g, problems) = SoloRules.Create(options, catalog, files.Manifest, Random.Shared, DateTimeOffset.UtcNow);
        if (g is null) return problems;
        Game = g;
        await SaveAsync();
        return [];
    }

    /// <summary>The solo game given up (erased from the device).</summary>
    public async Task AbandonAsync()
    {
        Game = null;
        try { await js.InvokeVoidAsync("localStorage.removeItem", StorageKey); }
        catch (JSException) { /* storage unavailable */ }
    }

    public Task<OnlineView?> GetViewAsync() =>
        Task.FromResult(Game is { } g ? OnlineRules.View(g, SoloGame.PlayerSeat, Both) : null);

    public async Task<OnlineResult> SendAsync(OnlineCommand command)
    {
        if (Game is not { } g) return new([Problem.Of("soloNone")]);
        var result = SoloRules.Apply(g, command, catalog, files.Manifest, Random.Shared, DateTimeOffset.UtcNow);
        if (result.Ok) await SaveAsync();
        return result;
    }

    /// <summary>The System's sheet changed by the player (wounds, tokens, Bile…).</summary>
    public async Task<OnlineResult> UpdateSystemAsync(GameState state, string? note)
    {
        if (Game is not { } g) return new([Problem.Of("soloNone")]);
        var result = SoloRules.UpdateSystem(g, state, note, catalog, files.Manifest, Random.Shared, DateTimeOffset.UtcNow);
        if (result.Ok) await SaveAsync();
        return result;
    }

    /// <summary>The System plays its card of the phase revealed last.</summary>
    public Task<Problem?> PlayAsync() => DoAsync(g => SoloRules.Play(g, catalog, files.Manifest, Random.Shared, DateTimeOffset.UtcNow));

    /// <summary>The attack resolved: the System goes on.</summary>
    public Task<Problem?> ContinueAsync() => DoAsync(g => SoloRules.Continue(g, catalog, files.Manifest, Random.Shared, DateTimeOffset.UtcNow));

    public Task<Problem?> PassAsync() => DoAsync(g => SoloRules.Pass(g, DateTimeOffset.UtcNow));

    public Task<Problem?> CreditAsync(string cogId, int? attackerRank) => DoAsync(g => SoloRules.Credit(g, cogId, attackerRank, DateTimeOffset.UtcNow));

    public Task<Problem?> DriftAnomalyAsync() => DoAsync(g => SoloRules.DriftAnomaly(g, Random.Shared, DateTimeOffset.UtcNow));

    private async Task<Problem?> DoAsync(Func<OnlineGame, Problem?> action)
    {
        if (Game is not { } g) return Problem.Of("soloNone");
        var problem = action(g);
        if (problem is null) await SaveAsync();
        return problem;
    }

    private async Task SaveAsync()
    {
        if (Game is null) return;
        try { await js.InvokeVoidAsync("localStorage.setItem", StorageKey, JsonSerializer.Serialize(Game, TournamentJson.Options)); }
        catch (JSException) { /* private browsing…: the game lives as long as the tab */ }
        if (Changed is { } changed) await changed();
    }
}
