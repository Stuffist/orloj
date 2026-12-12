using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Olomoc.Server.Hosting;
using Xunit;

namespace Olomoc.Tests;

/// <summary>The site's host, started in memory: redirects, the app and its sections, shared files, security headers, CSRF.</summary>
public class ServerTests(TempDataServer factory) : IClassFixture<TempDataServer>
{
    private HttpClient Client() => factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    [Theory]
    [InlineData("/", HttpStatusCode.Redirect, "/builder/")]
    [InlineData("/builder?x=1", HttpStatusCode.Redirect, "/builder/?x=1")]
    [InlineData("/zones/ABCDEF/manage?x=1", HttpStatusCode.MovedPermanently, "/bloc/ABCDEF/manage?x=1")]     // the Block's former address
    [InlineData("/_framework/blazor.webassembly.js", HttpStatusCode.OK, null)]
    [InlineData("/service-worker.js", HttpStatusCode.OK, null)]
    [InlineData(Assets.Base + "data/olomoc-catalog.json", HttpStatusCode.OK, null)]
    [InlineData("/builder/absent.json", HttpStatusCode.NotFound, null)]                                    // no fallback to index.html
    [InlineData("/autre", HttpStatusCode.NotFound, null)]
    public async Task Routes(string path, HttpStatusCode status, string? location)
    {
        var response = await Client().GetAsync(path);
        Assert.Equal((status, location), (response.StatusCode, response.Headers.Location?.OriginalString));
    }

    // A single app: every section route returns the same index.html (base "/"), with the security headers.
    [Theory]
    [InlineData("/builder/play")]
    [InlineData("/pairings/t/ABCDEF/admin")]
    [InlineData("/online/g/ABCDEF")]
    public async Task App_sections_with_the_security_headers(string path)
    {
        var response = await Client().GetAsync(path);
        response.EnsureSuccessStatusCode();
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("<base href=\"/\" />", html);
        Assert.Contains("_framework/blazor.webassembly.js", html);
        string Header(string name) => string.Join(",", response.Headers.TryGetValues(name, out var v) ? v : []);
        Assert.Equal(("no-cache", SecurityHeaders.ContentSecurityPolicy, "DENY", "nosniff"),
            (response.Headers.CacheControl?.ToString(), Header("Content-Security-Policy"), Header("X-Frame-Options"), Header("X-Content-Type-Options")));
    }

    // CSRF: a change sent by another site (a sibling subdomain included) is refused before reaching
    // the API; from the site itself, or from a client that is not a browser, it goes through (here:
    // 401, no session).
    [Theory]
    [InlineData("same-site", HttpStatusCode.Forbidden)]
    [InlineData("cross-site", HttpStatusCode.Forbidden)]
    [InlineData("same-origin", HttpStatusCode.Unauthorized)]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    public async Task Api_changes_from_the_site_only(string? fetchSite, HttpStatusCode expected)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/account/logout-others");
        if (fetchSite is not null) request.Headers.Add("Sec-Fetch-Site", fetchSite);
        Assert.Equal(expected, (await Client().SendAsync(request)).StatusCode);
    }
}

/// <summary>Site started in memory on a temporary data folder (not the development one).</summary>
public sealed class TempDataServer : WebApplicationFactory<Program>
{
    private readonly string _data = Path.Combine(Path.GetTempPath(), "olomoc-server-" + Guid.NewGuid().ToString("N"));

    protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.UseSetting("DATA_DIR", _data);

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        TestDb.Delete(_data);
    }
}
