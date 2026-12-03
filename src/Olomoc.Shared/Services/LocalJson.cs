using System.Text.Json;
using Microsoft.JSInterop;

namespace Olomoc.Services;

/// <summary>
/// The device's storage (localStorage) as JSON. Unavailable (private browsing…) or unreadable: nothing,
/// without error (what is written then lives as long as the tab; an unreadable value is overwritten at
/// the next save).
/// </summary>
public static class LocalJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static async Task<T?> ReadJsonAsync<T>(this IJSRuntime js, string key) where T : class
    {
        try
        {
            return await js.InvokeAsync<string?>("localStorage.getItem", key) is { Length: > 0 } json
                ? JsonSerializer.Deserialize<T>(json, Options) : null;
        }
        catch (Exception e) when (e is JSException or JsonException) { return null; }
    }

    public static async Task WriteJsonAsync<T>(this IJSRuntime js, string key, T value)
    {
        try { await js.InvokeVoidAsync("localStorage.setItem", key, JsonSerializer.Serialize(value, Options)); }
        catch (JSException) { }
    }
}
