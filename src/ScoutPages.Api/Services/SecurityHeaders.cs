namespace ScoutPages.Api.Services;

/// <summary>
/// Security headers on every response:
/// <list type="bullet">
/// <item>X-Content-Type-Options: nosniff (downloads are never MIME-sniffed);</item>
/// <item>X-Frame-Options: DENY and CSP frame-ancestors 'none' (the site can't be framed: clickjacking);</item>
/// <item>Content-Security-Policy: scripts only from this site (no inline script), so injected markup can't run code. Styles
///   allow inline (Angular component styles); images may come from https (pictures linked in posts) and blob:/data:
///   (photos and documents opened in the browser); frames only Google Maps (the event map);</item>
/// <item>Referrer-Policy and Permissions-Policy;</item>
/// <item>Cache-Control: no-store on API responses that don't set their own (personal data isn't kept by browsers or proxies),
///   and no-cache on the app's start page so a new version is picked up.</item>
/// </list>
/// Strict-Transport-Security comes from UseHsts (HTTPS only, not in development); the Server header is turned off in Kestrel.
/// The API docs page (/swagger) uses inline script, so it gets no Content-Security-Policy, but only when the docs are on:
/// otherwise /swagger/... is the app's own page like any other address, and keeps the policy.
/// </summary>
public class SecurityHeaders(RequestDelegate next, bool apiDocsEnabled)
{
    public const string Policy =
        "default-src 'self'; " +
        "script-src 'self'; " +
        "style-src 'self' 'unsafe-inline'; " +
        "img-src 'self' data: blob: https:; " +
        "font-src 'self' data:; " +
        "connect-src 'self'; " +
        "media-src 'self' blob:; " +
        "object-src 'self' blob:; " +
        "frame-src 'self' https://maps.google.com https://www.google.com; " +
        "frame-ancestors 'none'; " +
        "base-uri 'self'; " +
        "form-action 'self'";

    public Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path;
        context.Response.OnStarting(() =>
        {
            var h = context.Response.Headers;
            h.XContentTypeOptions = "nosniff";
            h.XFrameOptions = "DENY";
            h["Referrer-Policy"] = "strict-origin-when-cross-origin";
            h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), usb=()";
            // A response that set its own (stricter) policy keeps it: uploaded SVG icons and logos are served with
            // "default-src 'none'; sandbox", which this must not replace.
            if (!(apiDocsEnabled && path.StartsWithSegments("/swagger")) && string.IsNullOrEmpty(h.ContentSecurityPolicy)) h.ContentSecurityPolicy = Policy;
            if (string.IsNullOrEmpty(h.CacheControl))
            {
                if (path.StartsWithSegments("/api") || path.StartsWithSegments("/hubs") || path.StartsWithSegments("/healthz"))
                {
                    h.CacheControl = "no-store";
                    h.Pragma = "no-cache";
                }
                // The app's start page and its version: always check for a new one (the scripts it loads have hashed names).
                else if (context.Response.ContentType?.StartsWith("text/html") == true || path.Value is "/" or "/index.html" or "/version.json")
                    h.CacheControl = "no-cache";
            }
            return Task.CompletedTask;
        });
        return next(context);
    }
}
