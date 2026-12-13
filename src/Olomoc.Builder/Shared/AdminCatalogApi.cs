using System.Net.Http.Json;
using Olomoc.Models;
using Olomoc.Services;
using Olomoc.Tournaments;

namespace Olomoc.Builder.Shared;

/// <summary>
/// Card catalog editor (editors and admins): complete catalog (drafts included, as served to an
/// admin), texts of each language, state of the changes, and saving (/api/admin/catalog).
/// Independent of CatalogService: read again after each save.
/// </summary>
public sealed class AdminCatalogApi(ApiClient api, HttpClient http)
{
    private const string Root = "/api/admin/catalog";
    public const string ExportUrl = Root + "/export";

    public Catalog Catalog { get; private set; } = new();
    public FactionReference Factions { get; private set; } = new();
    public Dictionary<string, CardTexts> Texts { get; private set; } = new();
    public CatalogStatus Status { get; private set; } = new(new(), []);

    /// <summary>Reads everything again; problems: not an admin (forbidden, signedOut), network…</summary>
    public async Task<IReadOnlyList<Problem>> LoadAsync()
    {
        var status = await SendAsync<CatalogStatus>(HttpMethod.Get, "status", null);
        if (!status.Ok) return status.Problems;
        try
        {
            Status = status.Value!;
            Catalog = await http.GetFromJsonAsync<Catalog>(Assets.Base + "data/olomoc-catalog.json", TournamentJson.Options) ?? new();
            Factions = await http.GetFromJsonAsync<FactionReference>(Assets.Base + "data/olomoc-factions.json", TournamentJson.Options) ?? new();
            var texts = new Dictionary<string, CardTexts>();
            foreach (var language in Status.Languages)
                texts[language] = await http.GetFromJsonAsync<CardTexts>($"{Assets.Base}i18n/{language}/cards.json", TournamentJson.Options) ?? new();
            Texts = texts;
            return [];
        }
        catch (HttpRequestException) { return [Problem.Of("network")]; }
    }

    /// <summary>"new", "modified" or null for an entry of a collection (cogs, equipment, showcase, factions).</summary>
    public string? StatusOf(string collection, string key) => Status.Entries.GetValueOrDefault(collection)?.GetValueOrDefault(key);

    public Task<ApiResult<bool>> SaveCogAsync(CogEdit edit) => SendAsync<bool>(HttpMethod.Put, $"cogs/{Uri.EscapeDataString(edit.Cog.Id)}", edit);

    public Task<ApiResult<bool>> SaveEquipmentAsync(EquipmentEdit edit) =>
        SendAsync<bool>(HttpMethod.Put, $"equipment/{Uri.EscapeDataString(edit.Equipment.Id)}", edit);

    public Task<ApiResult<bool>> SaveShowcaseAsync(ShowcaseEdit edit) =>
        SendAsync<bool>(HttpMethod.Put, $"showcase/{Uri.EscapeDataString(edit.Cabal.Id)}", edit);

    public Task<ApiResult<bool>> SaveFactionAsync(string code, FactionEdit edit) => SendAsync<bool>(HttpMethod.Put, $"factions/{code}", edit);

    public Task<ApiResult<bool>> SetPublishedAsync(string collection, string id, bool published) =>
        SendAsync<bool>(HttpMethod.Put, $"{collection}/{Uri.EscapeDataString(id)}/published", new PublishedRequest(published));

    /// <summary>Cancels the changes of an entry (repository version); a new entry disappears.</summary>
    public Task<ApiResult<bool>> RevertAsync(string collection, string id) =>
        SendAsync<bool>(HttpMethod.Delete, $"{collection}/{Uri.EscapeDataString(id)}", null);

    private Task<ApiResult<T>> SendAsync<T>(HttpMethod method, string path, object? body) => api.SendAsync<T>(method, $"{Root}/{path}", body);
}
