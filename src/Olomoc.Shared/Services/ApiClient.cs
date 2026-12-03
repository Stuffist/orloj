using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Olomoc.Tournaments;

namespace Olomoc.Services;

/// <summary>API response: the value, or the problems that prevented it.</summary>
public sealed record ApiResult<T>(T? Value, IReadOnlyList<Problem> Problems)
{
    public bool Ok => Problems.Count == 0;
}

/// <summary>
/// Calls to the site's API (same origin: the session cookie goes with each call). Each answer as an
/// <see cref="ApiResult{T}"/>: the value (<c>bool</c>: true on success; <c>string</c>: the body as
/// text), or the problems sent by the server; without them: "signedOut" (401), "tooManyRequests"
/// (429, request limit per address), "server" (its status), "network" (unreachable, too slow,
/// unreadable answer). Shown like the others.
/// </summary>
public sealed class ApiClient(HttpClient http)
{
    /// <summary>A 401: the session was closed elsewhere (password changed, signed out…).</summary>
    public event Action? SignedOut;

    /// <summary>A call with a JSON body (or none); headers with an empty value are left out.</summary>
    public Task<ApiResult<T>> SendAsync<T>(HttpMethod method, string url, object? body = null, params (string Name, string? Value)[] headers) =>
        SendContentAsync<T>(method, url, body is null ? null : JsonContent.Create(body, body.GetType(), options: TournamentJson.Options), headers);

    public async Task<ApiResult<T>> SendContentAsync<T>(HttpMethod method, string url, HttpContent? content, params (string Name, string? Value)[] headers)
    {
        using var request = new HttpRequestMessage(method, url) { Content = content };
        foreach (var (name, value) in headers)
            if (!string.IsNullOrEmpty(value)) request.Headers.Add(name, value);
        try
        {
            using var response = await http.SendAsync(request);
            if (response.IsSuccessStatusCode)
            {
                object? value = typeof(T) == typeof(bool) ? true
                    : typeof(T) == typeof(string) ? await response.Content.ReadAsStringAsync()
                    : response.StatusCode == HttpStatusCode.NoContent ? null
                    : await response.Content.ReadFromJsonAsync<T>(TournamentJson.Options);
                return new((T?)value, []);
            }
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                SignedOut?.Invoke();
                return Failure<T>("signedOut");
            }
            if (await ReadProblemsAsync(response) is { Count: > 0 } problems) return new(default, problems);
            return response.StatusCode == HttpStatusCode.TooManyRequests
                ? Failure<T>("tooManyRequests") : Failure<T>("server", ((int)response.StatusCode).ToString());
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or NotSupportedException)
        {
            return Failure<T>("network");
        }
    }

    private static async Task<IReadOnlyList<Problem>> ReadProblemsAsync(HttpResponseMessage response)
    {
        try { return (await response.Content.ReadFromJsonAsync<ProblemList>(TournamentJson.Options))?.Problems ?? []; }
        catch (Exception e) when (e is JsonException or NotSupportedException) { return []; }
    }

    private static ApiResult<T> Failure<T>(string key, params string[] args) => new(default, [Problem.Of(key, args)]);
}
