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
        queue.Enqueue(new EmailMessage(recipients, $"[{branding.For(tenant.OrganizationId).SiteName}] {subject}", html, text));
    }
}
