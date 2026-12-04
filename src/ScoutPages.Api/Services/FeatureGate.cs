using System.Text.RegularExpressions;

namespace ScoutPages.Api.Services;

/// <summary>
/// Refuses the Messaging and Equipment endpoints (and live messaging) while a System Manager has turned the
/// feature off on the Appearance page, and Messaging for member types it's turned off for. The web app hides them too;
/// this makes it hold for API clients.
/// </summary>
public partial class FeatureGate(RequestDelegate next)
{
    [GeneratedRegex(@"^/api/events/\d+/equipment(/|$)", RegexOptions.IgnoreCase)]
    private static partial Regex EventEquipment();

    public async Task InvokeAsync(HttpContext ctx, BrandingStore branding, CurrentUser me)
    {
        var path = ctx.Request.Path.Value ?? "";
        var b = branding.Current;
        var off =
            (!b.MessagingFor(me.Type) && (path.StartsWith("/api/channels", StringComparison.OrdinalIgnoreCase)
                                     || path.StartsWith("/hubs/messaging", StringComparison.OrdinalIgnoreCase)))
            ? "Messaging"
            : (!b.EquipmentEnabled && (path.StartsWith("/api/equipment", StringComparison.OrdinalIgnoreCase) || EventEquipment().IsMatch(path)))
            ? "Equipment" : null;
        if (off != null)
        {
            ctx.Response.StatusCode = StatusCodes.Status404NotFound;
            var error = off == "Messaging" && b.MessagingEnabled ? "Messaging is turned off for your member type." : $"{off} is turned off on this site.";
            await ctx.Response.WriteAsJsonAsync(new { error, featureOff = off.ToLowerInvariant() });
            return;
        }
        await next(ctx);
    }
}
