using Olomoc.Models;
using Olomoc.Services;

namespace Olomoc.Online.Services;

/// <summary>Creation of an online game (/api/online, same origin); everything else goes through the hub.</summary>
public sealed class OnlineApi(ApiClient api)
{
    public Task<ApiResult<OnlineCreated>> CreateAsync(string? name, CabalExport? cabal = null) =>
        api.SendAsync<OnlineCreated>(HttpMethod.Post, "/api/online", new CreateOnlineRequest(name, cabal));
}
