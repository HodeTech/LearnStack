using Scalar.AspNetCore;

namespace LearnStack.Api.Common;

/// <summary>Standard 11. Apply last, including after an error writer clears the response.</summary>
internal static class BrowserResponseHeaders
{
    private const string Locked = "default-src 'none'; base-uri 'none'; frame-ancestors 'none'; form-action 'none'";

    internal static void UseBrowserResponseHeaders(this WebApplication app)
    {
        var production = app.Environment.IsProduction();
        app.Use((context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                Apply(context, production);
                return Task.CompletedTask;
            });
            return next(context);
        });
    }

    internal static void Apply(HttpContext context, bool production)
    {
        var headers = context.Response.Headers;
        if (production && context.Request.IsHttps)
            headers.StrictTransportSecurity = "max-age=31536000; includeSubDomains; preload";
        headers.XContentTypeOptions = "nosniff";
        headers.XFrameOptions = "DENY";
        headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
        headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), usb=()";
        headers["Cross-Origin-Opener-Policy"] = "same-origin";
        headers["Cross-Origin-Resource-Policy"] = "same-site";

        // Only Scalar creates a script nonce. Its dynamic styles and local bundle
        // are confined to the console. Test requests stay on the API origin.
        if (context.Items.TryGetValue(ScalarOptions.NonceHttpContextItemKey, out var value)
            && value is string { Length: > 0 } nonce)
        {
            headers.CacheControl = "no-store";
            headers.ContentSecurityPolicy = Locked
                + $"; script-src 'nonce-{nonce}'; style-src 'self' 'unsafe-inline'; connect-src 'self'"
                + "; img-src 'self' data: blob:; font-src 'self' data:; worker-src 'self' blob:";
        }
        else
        {
            headers.ContentSecurityPolicy = Locked;
        }
    }
}
