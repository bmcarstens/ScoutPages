using ScoutPages.Core.Interfaces;
using ScoutPages.Core.Models;

namespace ScoutPages.Api.Services;

public class Notifier(EmailQueue queue, AppSettings settings, BrandingStore branding, TenantContext tenant, EmailTemplates templates)
{
    /// <param name="markdown">bodyText is Markdown (the Email members page); otherwise plain text.</param>
    /// <param name="actionLabel">The link button's text (default "Open in {unit}").</param>
    /// <returns>The email queued, or null when there was nobody to send to.</returns>
    public EmailMessage? Send(IEnumerable<string?> to, string subject, string bodyText, string? linkPath = null, bool markdown = false,
        string? actionLabel = null)
    {
        var recipients = to.Where(e => !string.IsNullOrWhiteSpace(e)).Select(e => e!).Distinct().ToList();
        if (recipients.Count == 0) return null;
        // Multi-unit deployments: the unit's own address (its custom domain or /slug/...), so the link opens the right unit.
        var link = linkPath == null ? null : OrgDirectory.Link(settings, tenant.Org, linkPath);
        var unitName = branding.For(tenant.OrganizationId).SiteName;
        // The unit's header (logo, name) and footer (Youth Protection for packs and troops), in its theme: EmailTemplates/.
        var (html, text) = templates.Render(tenant.Org, subject,
            markdown ? templates.Markdown(tenant.Org, bodyText) : EmailTemplates.TextToHtml(bodyText),
            // The plain-text part is the Markdown as written, without the backslashes that keep names and titles literal.
            markdown ? System.Text.RegularExpressions.Regex.Replace(bodyText, @"\\([\\`*_\[\]#<>!|~])", "$1") : bodyText, link, actionLabel);
        // A unit's mail comes from <slug>.<EMAIL_FROM local part>@<EMAIL_FROM domain> (troop-12.noreply@example.org),
        // under the unit's display name.
        var (fromAddress, fromName) = UnitSender();
        var message = new EmailMessage(recipients, $"[{unitName}] {subject}", html, text, fromAddress, fromName);
        queue.Enqueue(message);
        return message;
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
