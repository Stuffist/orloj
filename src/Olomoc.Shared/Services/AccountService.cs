using Olomoc.Accounts;
using Olomoc.Tournaments;

namespace Olomoc.Services;

/// <summary>Account as seen by the cabal library: who is signed in, and the upload of changes.</summary>
public interface ICabalCloud
{
    /// <summary>Username of the signed-in account (session checked once), or null.</summary>
    Task<string?> CurrentUserAsync();

    /// <summary>Sign-in, sign-out, account change.</summary>
    event Action? Changed;

    Task<ApiResult<CabalSyncResult>> SyncCabalsAsync(IReadOnlyList<CabalChange> changes);

    /// <summary>A cabal of the account made public or private.</summary>
    Task<ApiResult<bool>> SetCabalVisibilityAsync(string name, bool isPublic);
}

/// <summary>
/// Session account (/api/account, same origin: the session cookie goes with each call). Shared
/// by the apps: signed in in the builder, signed in in the tournaments. Optional account: without
/// it, everything works as before.
/// </summary>
public sealed class AccountService : ICabalCloud
{
    private const string Root = "/api/account";

    private readonly ApiClient _api;

    public AccountService(ApiClient api)
    {
        _api = api;
        api.SignedOut += () => { if (Current is not null) Set(null); };     // session closed elsewhere (password changed…)
    }

    private Task? _loading;

    /// <summary>Signed-in account, or null.</summary>
    public AccountView? Current { get; private set; }

    public bool Loaded { get; private set; }

    public event Action? Changed;

    public Task EnsureLoadedAsync() => _loading ??= RefreshAsync();

    public async Task RefreshAsync()
    {
        var me = await SendAsync<AccountView>(HttpMethod.Get, "me", null);
        if (me.Ok || me.Problems.Any(p => p.Key == "signedOut")) Set(me.Value);
        else if (!Loaded) Set(null);          // server unreachable: no account displayed
    }

    public Task<ApiResult<AccountView>> RegisterAsync(RegisterRequest request) => SignInAsync("register", request);

    public Task<ApiResult<AccountView>> LoginAsync(LoginRequest request) => SignInAsync("login", request);

    /// <summary>New password from the link received: signs this device in.</summary>
    public Task<ApiResult<AccountView>> ResetPasswordAsync(ResetPasswordRequest request) => SignInAsync("reset", request);

    public async Task LogoutAsync()
    {
        await SendAsync<bool>(HttpMethod.Post, "logout", null);
        Set(null);
    }

    public Task<ApiResult<bool>> LogoutOthersAsync() => SendAsync<bool>(HttpMethod.Post, "logout-others", null);

    public Task<ApiResult<bool>> ChangePasswordAsync(ChangePasswordRequest request) => SendAsync<bool>(HttpMethod.Post, "password", request);

    public async Task<ApiResult<AccountView>> ChangeEmailAsync(ChangeEmailRequest request)
    {
        var result = await SendAsync<AccountView>(HttpMethod.Post, "email", request);
        if (result.Ok) Set(result.Value);
        return result;
    }

    public Task<ApiResult<bool>> SendConfirmationAsync(string language) =>
        SendAsync<bool>(HttpMethod.Post, "confirm/send", new LanguageRequest(language));

    public async Task<ApiResult<bool>> ConfirmEmailAsync(ConfirmEmailRequest request)
    {
        var result = await SendAsync<bool>(HttpMethod.Post, "confirm", request);
        if (result.Ok && Current is not null) await RefreshAsync();
        return result;
    }

    public Task<ApiResult<bool>> ForgotPasswordAsync(ForgotPasswordRequest request) => SendAsync<bool>(HttpMethod.Post, "forgot", request);

    public async Task<ApiResult<bool>> DeleteAsync(DeleteAccountRequest request)
    {
        var result = await SendAsync<bool>(HttpMethod.Post, "delete", request);
        if (result.Ok) Set(null);
        return result;
    }

    public async Task<string?> CurrentUserAsync()
    {
        await EnsureLoadedAsync();
        return Current?.UserName;
    }

    public Task<ApiResult<CabalSyncResult>> SyncCabalsAsync(IReadOnlyList<CabalChange> changes) =>
        SendAsync<CabalSyncResult>(HttpMethod.Post, "cabals/sync", new CabalSyncRequest(changes));

    public Task<ApiResult<bool>> SetCabalVisibilityAsync(string name, bool isPublic) =>
        SendAsync<bool>(HttpMethod.Put, "cabals/visibility", new CabalVisibilityRequest(name, isPublic));

    private async Task<ApiResult<AccountView>> SignInAsync(string action, object request)
    {
        var result = await SendAsync<AccountView>(HttpMethod.Post, action, request);
        if (result.Ok) Set(result.Value);
        return result;
    }

    private void Set(AccountView? account)
    {
        Current = account;
        Loaded = true;
        Changed?.Invoke();
    }

    private Task<ApiResult<T>> SendAsync<T>(HttpMethod method, string path, object? body) =>
        _api.SendAsync<T>(method, path.StartsWith('/') ? path : $"{Root}/{path}", body);
}
