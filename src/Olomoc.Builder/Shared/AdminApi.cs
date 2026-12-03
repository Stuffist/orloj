using Olomoc.Accounts;
using Olomoc.Services;
using Olomoc.Tournaments;

namespace Olomoc.Builder.Shared;

/// <summary>
/// Admin panel (admins): /api/admin (overview, tournaments, online games, maintenance, log) and
/// /api/admin/accounts (accounts). Problems: "account.problem." keys.
/// </summary>
public sealed class AdminApi(ApiClient api)
{
    private const string Root = "/api/admin";

    public Task<ApiResult<AdminOverview>> OverviewAsync() => SendAsync<AdminOverview>(HttpMethod.Get, "overview", null);

    // ---- Accounts ----

    /// <summary>Username containing the search; without a search, the editors and admins, or the newest accounts.</summary>
    public Task<ApiResult<List<AdminAccount>>> AccountsAsync(string search, bool recent = false) =>
        SendAsync<List<AdminAccount>>(HttpMethod.Get, $"accounts?search={Uri.EscapeDataString(search.Trim())}&recent={(recent ? "true" : "false")}", null);

    public Task<ApiResult<AccountSummary>> SetRoleAsync(string userName, AccountRole role) =>
        SendAsync<AccountSummary>(HttpMethod.Put, $"accounts/{Name(userName)}/role", new RoleRequest(role));

    public Task<ApiResult<TemporaryPassword>> ResetPasswordAsync(string userName) =>
        SendAsync<TemporaryPassword>(HttpMethod.Post, $"accounts/{Name(userName)}/reset-password", null);

    public Task<ApiResult<bool>> UnlockAsync(string userName) => SendAsync<bool>(HttpMethod.Post, $"accounts/{Name(userName)}/unlock", null);

    public Task<ApiResult<bool>> LogoutAsync(string userName) => SendAsync<bool>(HttpMethod.Post, $"accounts/{Name(userName)}/logout", null);

    public Task<ApiResult<bool>> DeleteAccountAsync(string userName) => SendAsync<bool>(HttpMethod.Delete, $"accounts/{Name(userName)}", null);

    // ---- Tournaments ----

    public Task<ApiResult<List<AdminTournament>>> TournamentsAsync() => SendAsync<List<AdminTournament>>(HttpMethod.Get, "tournaments", null);

    /// <summary>New organizer token (the old admin link stops working).</summary>
    public Task<ApiResult<TournamentCreated>> NewOrganizerLinkAsync(string code) =>
        SendAsync<TournamentCreated>(HttpMethod.Post, $"tournaments/{code}/organizer-link", null);

    public Task<ApiResult<bool>> SetExcludeFromStatsAsync(string code, bool exclude) =>
        SendAsync<bool>(HttpMethod.Put, $"tournaments/{code}/stats", new StatsRequest(exclude));

    public Task<ApiResult<bool>> DeleteTournamentAsync(string code) => SendAsync<bool>(HttpMethod.Delete, $"tournaments/{code}", null);

    // ---- Online games ----

    public Task<ApiResult<List<AdminOnlineGame>>> OnlineGamesAsync() => SendAsync<List<AdminOnlineGame>>(HttpMethod.Get, "online", null);

    public Task<ApiResult<bool>> DeleteOnlineGameAsync(string code) => SendAsync<bool>(HttpMethod.Delete, $"online/{code}", null);

    // ---- Maintenance and log ----

    public Task<ApiResult<BackupResult>> BackupAsync() => SendAsync<BackupResult>(HttpMethod.Post, "maintenance/backup", null);

    public Task<ApiResult<PurgeResult>> PurgeAsync(PurgeKind kind) =>
        SendAsync<PurgeResult>(HttpMethod.Post, "maintenance/purge", new PurgeRequest(kind));

    public Task<ApiResult<List<AdminAction>>> AuditAsync() => SendAsync<List<AdminAction>>(HttpMethod.Get, "audit", null);

    /// <summary>Site settings (photos of the games of the Block).</summary>
    public Task<ApiResult<SiteSettings>> SettingsAsync() => SendAsync<SiteSettings>(HttpMethod.Get, "settings", null);

    public Task<ApiResult<bool>> SetSettingsAsync(SiteSettings settings) => SendAsync<bool>(HttpMethod.Put, "settings", settings);

    /// <summary>Reset of all the statistics (only what is recorded afterwards counts); cancelled: everything counts again.</summary>
    public Task<ApiResult<SiteSettings>> ResetStatsAsync() => SendAsync<SiteSettings>(HttpMethod.Post, "stats/reset", null);

    public Task<ApiResult<SiteSettings>> CancelStatsResetAsync() => SendAsync<SiteSettings>(HttpMethod.Delete, "stats/reset", null);

    private static string Name(string userName) => Uri.EscapeDataString(userName.Trim());

    private Task<ApiResult<T>> SendAsync<T>(HttpMethod method, string path, object? body) => api.SendAsync<T>(method, $"{Root}/{path}", body);
}
