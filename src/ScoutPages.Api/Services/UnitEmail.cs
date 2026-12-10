using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Interfaces;
using ScoutPages.Core.Models;
using ScoutPages.Infrastructure.Data;
using ScoutPages.Infrastructure.Email;

namespace ScoutPages.Api.Services;

/// <summary>
/// A unit's own email provider (Admin > Email): SMTP (with backup SMTP servers), SendGrid or Mailgun, and the address its
/// email comes from. Kept in the unit's settings, encrypted with the server's data protection keys (passwords and API
/// keys are never sent back). Email from the unit goes through it first, then through the site's provider and backups.
/// </summary>
public class UnitEmail(AppDbContext db, IDataProtectionProvider dp)
{
    public const string Key = "Email.OwnProvider";
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    private IDataProtector Protector => dp.CreateProtector("unit-email-settings");

    /// <summary>The unit's own email configuration, or null when it uses the site's (or it can't be read).</summary>
    public async Task<EmailSettings?> GetAsync(int organizationId, CancellationToken ct = default)
    {
        var row = await db.SiteSettings.IgnoreQueryFilters().AsNoTracking()
            .FirstOrDefaultAsync(s => s.OrganizationId == organizationId && s.Key == Key, ct);
        if (row == null || row.Value.Length == 0) return null;
        try { return JsonSerializer.Deserialize<EmailSettings>(Protector.Unprotect(row.Value), Json); }
        catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or JsonException) { return null; }
    }

    /// <summary>Saves the unit's own email configuration (null: back to the site's).</summary>
    public async Task SetAsync(int organizationId, EmailSettings? settings, CancellationToken ct = default)
    {
        var row = await db.SiteSettings.IgnoreQueryFilters().FirstOrDefaultAsync(s => s.OrganizationId == organizationId && s.Key == Key, ct);
        if (settings == null) { if (row != null) db.SiteSettings.Remove(row); }
        else
        {
            var value = Protector.Protect(JsonSerializer.Serialize(settings));
            if (row == null) db.SiteSettings.Add(new SiteSetting { OrganizationId = organizationId, Key = Key, Value = value });
            else row.Value = value;
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// What's wrong with a unit's email configuration, or null. Mailgun's address must be Mailgun's own (US or EU), so the
    /// settings can't point the server at another site.
    /// </summary>
    public static string? Problem(EmailSettings s)
    {
        var provider = s.Provider.Trim().ToLowerInvariant();
        if (provider is not ("smtp" or "sendgrid" or "mailgun")) return "Choose SMTP, SendGrid or Mailgun.";
        if (!MimeKit.MailboxAddress.TryParse(s.FromAddress?.Trim() ?? "", out var from) || !from.Address.Contains('@') || from.Address != s.FromAddress.Trim())
            return "Enter the address the unit's email comes from (one that this provider is allowed to send from).";
        if ((s.FromName ?? "").Length > 100) return "Keep the sender name under 100 characters.";
        if (provider == "smtp" && Host(s.SmtpHost, s.SmtpPort) is { } p) return p;
        if (provider is "sendgrid" or "mailgun" && string.IsNullOrWhiteSpace(s.ApiKey)) return "Enter the API key.";
        if (provider == "mailgun")
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(s.ApiDomain ?? "", @"^[A-Za-z0-9]([A-Za-z0-9-]*[A-Za-z0-9])?(\.[A-Za-z0-9]([A-Za-z0-9-]*[A-Za-z0-9])?)+$"))
                return "Enter Mailgun's sending domain (such as mg.example.org).";
            if (!string.IsNullOrWhiteSpace(s.ApiBaseUrl) && s.ApiBaseUrl.TrimEnd('/') is not ("https://api.mailgun.net" or "https://api.eu.mailgun.net"))
                return "Mailgun's API address is https://api.mailgun.net (or https://api.eu.mailgun.net for the EU).";
        }
        List<SmtpServer> backups;
        try { backups = s.BackupServers(); }
        catch (Exception ex) when (ex is JsonException or FormatException) { return "Each backup SMTP server needs a host and port."; }
        if (backups.Count > 5) return "Add at most 5 backup SMTP servers.";
        foreach (var b in backups)
            if (Host(b.Host, b.Port) is { } bp) return "Backup SMTP: " + bp;
        return null;
    }

    private static string? Host(string? host, int port)
    {
        if (string.IsNullOrWhiteSpace(host) || Uri.CheckHostName(host.Trim()) is UriHostNameType.Unknown or UriHostNameType.Basic)
            return "Enter the SMTP server's name (such as smtp.example.org).";
        if (port is < 1 or > 65535) return "Enter the SMTP port (usually 587 or 465).";
        return null;
    }
}

/// <summary>
/// The email sender the app uses: for email from a unit with its own provider, that provider and its backups first; then
/// the site's provider (EMAIL_PROVIDER) and its backup SMTP servers (SMTP_BACKUP_SERVERS). With no way to send at all,
/// email is only logged (EMAIL_PROVIDER=none).
/// </summary>
public class RoutingEmailSender(AppSettings settings, UnitEmail unitEmail, IHttpClientFactory http, ILoggerFactory logs) : IEmailSender
{
    public async Task SendAsync(EmailMessage m, CancellationToken ct = default)
    {
        var (sender, unit) = await SenderForAsync(m.OrganizationId, ct);
        if (unit == null || sender is not FailoverEmailSender f) { await sender.SendAsync(m, ct); return; }
        // The unit's own provider sends from the unit's own address; the site's from the address the site gave the unit.
        var own = m with
        {
            FromAddress = string.IsNullOrWhiteSpace(unit.FromAddress) ? m.FromAddress : unit.FromAddress.Trim(),
            FromName = string.IsNullOrWhiteSpace(unit.FromName) ? m.FromName : unit.FromName.Trim(),
        };
        await f.SendAsync(m, r => r.UnitOwn ? own : m, ct);
    }

    /// <summary>The routes for a unit's email (its own, then the site's), with the unit's own configuration if it has one.</summary>
    public async Task<(IEmailSender Sender, EmailSettings? Unit)> SenderForAsync(int? organizationId, CancellationToken ct = default)
    {
        var unit = organizationId is { } id ? await unitEmail.GetAsync(id, ct) : null;
        var routes = new List<EmailRoute>();
        if (unit != null)
            try { routes.AddRange(FailoverEmailSender.RoutesFor(unit, () => http.CreateClient(), unitOwn: true)); }
            catch (Exception ex) when (ex is JsonException or FormatException) { logs.CreateLogger<RoutingEmailSender>().LogWarning("Unit {Id}'s backup SMTP servers can't be read", organizationId); }
        try { routes.AddRange(FailoverEmailSender.RoutesFor(settings.Email, () => http.CreateClient(), unitOwn: false)); }
        catch (Exception ex) when (ex is JsonException or FormatException) { logs.CreateLogger<RoutingEmailSender>().LogError("SMTP_BACKUP_SERVERS isn't a JSON list of servers: {Error}", ex.Message); }
        if (routes.Count == 0) return (new LogOnlyEmailSender(logs.CreateLogger<LogOnlyEmailSender>()), unit);
        return (new FailoverEmailSender(routes, logs.CreateLogger<FailoverEmailSender>()), unit);
    }
}
