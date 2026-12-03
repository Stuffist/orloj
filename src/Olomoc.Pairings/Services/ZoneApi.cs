using Olomoc.Services;
using Olomoc.Tournaments;
using Olomoc.Tournaments.Stats;
using Olomoc.Zones;

namespace Olomoc.Pairings.Services;

/// <summary>
/// Calls to the zones API (/api/zones, same origin; session cookie for the managers and admins).
/// The entry token of a game entered from this device goes in a header. Server unreachable or
/// overloaded: "network" or "tooManyRequests" problem.
/// </summary>
public sealed class ZoneApi(ApiClient api)
{
    private const string Root = "/api/zones", Admin = "/api/admin/zones";

    public Task<ApiResult<List<ZoneSummary>>> ListAsync() => SendAsync<List<ZoneSummary>>(HttpMethod.Get, Root, null);

    public Task<ApiResult<StatsView>> AllStatsAsync(StatsPeriod? period = null) =>
        SendAsync<StatsView>(HttpMethod.Get, $"{Root}/stats" + TournamentApi.Query(period), null);

    public Task<ApiResult<ZoneView>> GetAsync(string code) => SendAsync<ZoneView>(HttpMethod.Get, $"{Root}/{Esc(code)}", null);

    public Task<ApiResult<ZoneGamesPage>> GamesAsync(string code, long? before) =>
        SendAsync<ZoneGamesPage>(HttpMethod.Get, $"{Root}/{Esc(code)}/games" + (before is { } b ? $"?before={b}" : ""), null);

    public Task<ApiResult<ZoneGameCreated>> AddGameAsync(string code, ZoneGame game) =>
        SendAsync<ZoneGameCreated>(HttpMethod.Post, $"{Root}/{Esc(code)}/games", game);

    public Task<ApiResult<bool>> UpdateGameAsync(string code, long id, ZoneGame game, string? token) =>
        SendAsync<bool>(HttpMethod.Put, $"{Root}/{Esc(code)}/games/{id}", game, token);

    public Task<ApiResult<bool>> DeleteGameAsync(string code, long id, string? token) =>
        SendAsync<bool>(HttpMethod.Delete, $"{Root}/{Esc(code)}/games/{id}", null, token);

    /// <summary>Address of a game's photo (<paramref name="version"/>: changes after an upload, so that it is read again).</summary>
    public static string PhotoUrl(string code, long id, long version = 0) =>
        $"{Root}/{Esc(code)}/games/{id}/photo" + (version > 0 ? $"?v={version}" : "");

    /// <summary>Photo of a game (an image already reduced by the browser).</summary>
    public async Task<ApiResult<bool>> UploadPhotoAsync(string code, long id, byte[] image, string contentType, string? token)
    {
        using var content = new ByteArrayContent(image);
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
        return await api.SendContentAsync<bool>(HttpMethod.Put, $"{Root}/{Esc(code)}/games/{id}/photo", content, (ZoneHeaders.Entry, token));
    }

    public Task<ApiResult<bool>> DeletePhotoAsync(string code, long id, string? token) =>
        SendAsync<bool>(HttpMethod.Delete, $"{Root}/{Esc(code)}/games/{id}/photo", null, token);

    /// <summary>Settings (managers and admins).</summary>
    public Task<ApiResult<bool>> UpdateSettingsAsync(string code, ZoneSettingsRequest request) =>
        SendAsync<bool>(HttpMethod.Put, $"{Root}/{Esc(code)}", request);

    public Task<ApiResult<ZoneCreated>> CreateAsync(ZoneAdminRequest request) =>
        SendAsync<ZoneCreated>(HttpMethod.Post, Admin, request);

    public Task<ApiResult<bool>> AdminUpdateAsync(string code, ZoneAdminRequest request) =>
        SendAsync<bool>(HttpMethod.Put, $"{Admin}/{Esc(code)}", request);

    public Task<ApiResult<bool>> DeleteAsync(string code) => SendAsync<bool>(HttpMethod.Delete, $"{Admin}/{Esc(code)}", null);

    private static string Esc(string code) => Uri.EscapeDataString(code);

    private Task<ApiResult<T>> SendAsync<T>(HttpMethod method, string url, object? body, string? entryToken = null) =>
        api.SendAsync<T>(method, url, body, (ZoneHeaders.Entry, entryToken));
}
