using Microsoft.EntityFrameworkCore;
using ScoutPages.Core.Enums;
using ScoutPages.Core.Interfaces;
using ScoutPages.Core.Models;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Services;

public class Notifier(EmailQueue queue, AppSettings settings, BrandingStore branding, TenantContext tenant, EmailTemplates templates, AppDbContext db)
{
    /// <param name="markdown">bodyText is Markdown (the Email members page); otherwise plain text.</param>
    /// <param name="actionLabel">The link button's text (default "Open in {unit}").</param>
    /// <param name="account">
    /// Account email (email confirmation, password reset, sign-in codes, invitations, security notices): sent even to an
    /// address that isn't confirmed yet. Everything else skips members whose email isn't confirmed.
    /// </param>
    /// <param name="copyGuardians">
    /// Youth Protection: email to a youth member goes to them with their guardians copied (Cc), so no adult emails a youth
    /// privately. False only for email carrying a secret (a sign-in code, a password reset or email confirmation link).
    /// </param>
    /// <returns>An email queued (they all have the same content), or null when there was nobody to send to.</returns>
    public EmailMessage? Send(IEnumerable<string?> to, string subject, string bodyText, string? linkPath = null, bool markdown = false,
        string? actionLabel = null, bool account = false, bool copyGuardians = true)
    {
        var recipients = to.Where(e => !string.IsNullOrWhiteSpace(e)).Select(e => e!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (!account) recipients = WithoutUnconfirmed(recipients);
        if (recipients.Count == 0) return null;
        var copied = copyGuardians ? CopiedYouth(recipients) : [];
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
        var fullSubject = $"[{unitName}] {subject}";
        // Youth (and siblings with the same guardians) get one email together with their guardians copied. Guardians who
        // were also recipients get that copy instead of their own.
        var onCopies = copied.SelectMany(c => c.To.Concat(c.Cc)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var rest = recipients.Where(e => !onCopies.Contains(e)).ToList();
        EmailMessage? first = null;
        foreach (var c in copied)
        {
            var m = new EmailMessage(c.To, fullSubject, html, text, fromAddress, fromName, c.Cc, tenant.Org?.Id);
            queue.Enqueue(m);
            first ??= m;
        }
        if (rest.Count > 0)
        {
            var m = new EmailMessage(rest, fullSubject, html, text, fromAddress, fromName, null, tenant.Org?.Id);
            queue.Enqueue(m);
            first = m;
        }
        return first;
    }

    private record Copy(List<string> To, List<string> Cc);

    /// <summary>
    /// The recipients who are this unit's youth members with confirmed guardians, grouped by the same guardians (siblings
    /// share one email), with those guardians' addresses to copy.
    /// </summary>
    private List<Copy> CopiedYouth(List<string> recipients)
    {
        var normalized = recipients.Select(e => e.ToUpperInvariant()).ToList();
        var youth = db.Users.AsNoTracking()
            .Where(u => u.UserType == UserType.Scout && !u.IsDeleted && u.NormalizedEmail != null && normalized.Contains(u.NormalizedEmail))
            .Select(u => new { u.Id, u.NormalizedEmail }).ToList();
        if (youth.Count == 0) return [];
        var ids = youth.Select(y => y.Id).ToList();
        var guardians = db.UserRelationships.AsNoTracking()
            .Where(r => r.Type == RelationshipType.Guardian && ids.Contains(r.UserId)
                        && r.RelatedUser.IsActive && !r.RelatedUser.IsDeleted && r.RelatedUser.ApprovedAt != null
                        && r.RelatedUser.Email != null && r.RelatedUser.EmailConfirmed)
            .Select(r => new { r.UserId, Email = r.RelatedUser.Email! }).ToList().ToLookup(g => g.UserId, g => g.Email.Trim());
        var byEmail = recipients.ToDictionary(e => e.ToUpperInvariant(), e => e);
        return youth
            .Select(y => (Email: byEmail[y.NormalizedEmail!], Cc: guardians[y.Id]
                .Where(g => !string.Equals(g, byEmail[y.NormalizedEmail!], StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList()))
            .Where(y => y.Cc.Count > 0)
            .GroupBy(y => string.Join(",", y.Cc).ToUpperInvariant())
            .Select(g => new Copy(g.Select(y => y.Email).Distinct(StringComparer.OrdinalIgnoreCase).ToList(), g.First().Cc))
            .ToList();
    }

    /// <summary>
    /// Drops the addresses of this unit's members who haven't confirmed their email (a new account, or a changed address):
    /// they get no notifications until they do. Addresses that aren't a member's (an invitation, a test) are kept.
    /// </summary>
    private List<string> WithoutUnconfirmed(List<string> recipients)
    {
        if (recipients.Count == 0) return recipients;
        var normalized = recipients.Select(e => e.ToUpperInvariant()).ToList();
        var unconfirmed = db.Users.AsNoTracking()
            .Where(u => !u.EmailConfirmed && u.NormalizedEmail != null && normalized.Contains(u.NormalizedEmail))
            .Select(u => u.NormalizedEmail!).ToHashSet();
        return unconfirmed.Count == 0 ? recipients : recipients.Where(e => !unconfirmed.Contains(e.ToUpperInvariant())).ToList();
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
