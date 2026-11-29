namespace AutoDev.Portal.Security;

/// <summary>
/// Response security headers (spec Sections 3.1 and 9.1): CSP with <c>script-src 'self'</c> (no inline script anywhere in the
/// portal), no framing, no sniffing and no referrer.
/// VERIFY(spec §9.1): Blazor's built-in reconnect UI under <c>style-src 'self'</c>; it is cosmetic if blocked.
/// </summary>
public static class SecurityHeaders
{
    /// <summary>The Content-Security-Policy value.</summary>
    public const string ContentSecurityPolicy =
        "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; " +
        "object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'";

    /// <summary>Adds the headers to every response.</summary>
    public static IApplicationBuilder UseAutoDevSecurityHeaders(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                IHeaderDictionary headers = context.Response.Headers;
                headers.ContentSecurityPolicy = ContentSecurityPolicy;
                headers.XContentTypeOptions = "nosniff";
                headers.XFrameOptions = "DENY";
                headers["Referrer-Policy"] = "no-referrer";
                return Task.CompletedTask;
            });
            await next(context);
        });
}
