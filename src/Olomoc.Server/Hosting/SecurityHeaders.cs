namespace Olomoc.Server.Hosting;

/// <summary>
/// Security headers of every response:
/// <list type="bullet">
/// <item>CSP: the site's scripts, styles and data only (Blazor WebAssembly: 'wasm-unsafe-eval'
/// to compile the runtime, inline styles for style= attributes); data:/blob: images
/// (QR codes, PNG card sheet), https: images (zone logos: a link set by the zone's managers,
/// never stored by the server; no Referer sent);</item>
/// <item>no display in a frame (frame-ancestors, X-Frame-Options): no clickjacking on the
/// admin page;</item>
/// <item>no Referer: outgoing links do not reveal the pages visited;</item>
/// <item>HSTS on HTTPS responses: the browser never goes back to HTTP for this host (behind
/// the reverse proxy, HTTPS recognized through X-Forwarded-Proto).</item>
/// </list>
/// </summary>
public static class SecurityHeaders
{
    public const string ContentSecurityPolicy =
        "default-src 'self'; " +
        "script-src 'self' 'wasm-unsafe-eval'; " +
        "style-src 'self' 'unsafe-inline'; " +
        "img-src 'self' data: blob: https:; " +
        "connect-src 'self'; " +
        "object-src 'none'; " +
        "base-uri 'self'; " +
        "form-action 'self'; " +
        "frame-ancestors 'none'";

    public const string StrictTransportSecurity = "max-age=31536000";

    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) => app.Use((ctx, next) =>
    {
        var headers = ctx.Response.Headers;
        headers.ContentSecurityPolicy = ContentSecurityPolicy;
        headers.XContentTypeOptions = "nosniff";
        headers.XFrameOptions = "DENY";
        headers["Referrer-Policy"] = "no-referrer";
        headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), usb=()";
        headers["Cross-Origin-Opener-Policy"] = "same-origin";
        if (ctx.Request.IsHttps) headers.StrictTransportSecurity = StrictTransportSecurity;
        return next();
    });
}

/// <summary>
/// API changes (POST, PUT, DELETE…) only from the site's own pages. The session cookie is
/// SameSite=Strict, but a sibling subdomain (another site of the same server) counts as the same
/// site: a form there could still send a bodiless POST with the cookie. Browsers say where a
/// request comes from (Sec-Fetch-Site); clients that do not (tests, scripts) carry no cookie of a
/// visitor and are let through.
/// </summary>
public static class SameOriginWrites
{
    public static IApplicationBuilder UseSameOriginWrites(this IApplicationBuilder app) => app.Use((ctx, next) =>
    {
        var request = ctx.Request;
        if (request.Path.StartsWithSegments("/api")
            && !HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method) && !HttpMethods.IsOptions(request.Method)
            && request.Headers["Sec-Fetch-Site"] is { Count: > 0 } site && site != "same-origin")
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        }
        return next();
    });
}
