using System.Net;
using ScoutPages.Core.Interfaces;
using ScoutPages.Core.Models;

namespace ScoutPages.Api.Services;

public class Notifier(EmailQueue queue, AppSettings settings, BrandingStore branding, TenantContext tenant)
{
    public void Send(IEnumerable<string?> to, string subject, string bodyText, string? linkPath = null)
    {
        var recipients = to.Where(e => !string.IsNullOrWhiteSpace(e)).Select(e => e!).Distinct().ToList();
        if (recipients.Count == 0) return;
        // Multi-unit deployments: the unit's own address (its custom domain or /slug/...), so the link opens the right unit.
        var link = linkPath == null ? null : OrgDirectory.Link(settings, tenant.Org, linkPath);
        var html = $"<p>{WebUtility.HtmlEncode(bodyText).Replace("\n", "<br>")}</p>"
                   + (link == null ? "" : $"<p><a href=\"{WebUtility.HtmlEncode(link)}\">Open in {WebUtility.HtmlEncode(branding.For(tenant.OrganizationId).SiteName)}</a></p>");
        var text = bodyText + (link == null ? "" : $"\n\n{link}");
        var unitName = branding.For(tenant.OrganizationId).SiteName;
        // A unit's mail comes from <slug>.<EMAIL_FROM local part>@<EMAIL_FROM domain> (troop-12.noreply@example.org),
        // under the unit's display name.
        var (fromAddress, fromName) = UnitSender();
        queue.Enqueue(new EmailMessage(recipients, $"[{unitName}] {subject}", html, text, fromAddress, fromName));
    }

    /// <summary>The current unit's sender (address, display name), or nulls for EMAIL_FROM / EMAIL_FROM_NAME.</summary>
    public (string? Address, string? Name) UnitSender() =>
        tenant.Org is { } org ? (UnitAddress(settings.Email.FromAddress, org.Slug), branding.For(org.Id).SiteName) : (null, null);

    /// <summary>"noreply@example.org" + "troop-12" → "troop-12.noreply@example.org"; null if EMAIL_FROM has no @.</summary>
    public static string? UnitAddress(string from, string slug)
    {
        var at = from.LastIndexOf('@');
        return at <= 0 || string.IsNullOrWhiteSpace(slug) ? null : $"{slug.Trim().ToLowerInvariant()}.{from[..at]}{from[at..]}";
    }
}
