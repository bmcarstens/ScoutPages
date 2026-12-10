using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using ScoutPages.Api.Hubs;
using ScoutPages.Api.Services;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Enums;
using ScoutPages.Core.Interfaces;
using ScoutPages.Core.Models;
using ScoutPages.Infrastructure.Data;
using ScoutPages.Infrastructure.Email;

namespace ScoutPages.Api.Controllers;

/// <summary>
/// System Manager only: read-only server configuration, emulating members, test accounts and site reset.
/// Secrets are never returned.
/// </summary>
[Authorize, Route("api/system")]
public class SystemController(AppDbContext db, AppSettings settings, IDocumentStorage storage, UserManager<User> users, SiteAssets assets,
    SignInManager<User> signIn, TokenService tokens, IDataProtectionProvider dp, IHubContext<MessagingHub> hub, Audit audit,
    ILogger<SystemController> log, BrandingStore branding, Notifier notifier, EmailTemplates templates, LocalLogin localLogin,
    UnitEmail unitEmail, RoutingEmailSender routing) : ApiControllerBase
{
    private const string TestPasswordKey = "TestAccounts.Password";
    private IDataProtector TestPasswordProtector => dp.CreateProtector("test-account-password");
    /// <summary>A real System Manager session (not someone being emulated).</summary>
    private bool IsSm => Me.Has(SystemRoles.SystemManager) && Me.EmulatedBy == null;
    /// <summary>
    /// A System Manager of the unit that runs the site: the System Admin unit (multi-unit deployments) or the one unit.
    /// Only they see how the server is set up (environment variables, storage, email relay).
    /// </summary>
    private bool IsSiteOperator => IsSm && (!settings.MultiUnit || Tenant.Org?.IsSystemAdmin == true);

    public record Setting(string Label, string Value);

    /// <summary>
    /// Site operator (see IsSiteOperator): every environment variable the server reads, with what it does. Values are
    /// never returned.
    /// </summary>
    [HttpGet("environment")]
    public IActionResult EnvironmentVariables()
    {
        if (!IsSiteOperator) return Forbidden();
        string[] order = ["Site", "Database", "Storage", "Email", "Sign-in"];
        return Ok(EnvConfig.Documentation().OrderBy(v => Array.IndexOf(order, v.Section))
            .Select(v => new { name = v.Env, section = v.Section, description = v.Description }));
    }

    /// <summary>
    /// Site operator (see IsSiteOperator): read-only server configuration (API URL, database, storage location, email
    /// relay). Secrets are never returned.
    /// </summary>
    [HttpGet("server")]
    public IActionResult Server()
    {
        if (!IsSiteOperator) return Forbidden();
        return Ok(new
        {
            apiUrl = $"{Request.Scheme}://{Request.Host}{Request.PathBase}/api",
            publicUrl = settings.PublicUrl,
            multiUnit = settings.MultiUnit,
            database = DatabaseSetup.Normalize(settings.Database.Provider),
            localLogin = settings.Auth.AllowLocalLogin,
            storage = StorageInfo(settings.Storage, storage.EncryptionEnabled),
            email = EmailInfo(settings.Email),
        });
    }

    /// <summary>
    /// Site operator (see IsSiteOperator): document encryption and changing its key (STORAGE_ENCRYPTION_NEW_KEY): the
    /// rotation's state (off, waiting, running, complete, failed) and progress, where the files are, and where the current
    /// key comes from. No key, key id or credential is returned.
    /// </summary>
    [HttpGet("encryption")]
    public IActionResult Encryption([FromServices] KeyRotationStatus rotation)
    {
        if (!IsSiteOperator) return Forbidden();
        var info = StorageInfo(settings.Storage, storage.EncryptionEnabled);
        return Ok(new
        {
            encrypted = storage.EncryptionEnabled,
            keySource = settings.Storage.GeneratedKeyFile != null ? "generated" : "environment",
            newKeySet = !string.IsNullOrWhiteSpace(settings.Storage.NewEncryptionKey),
            rotationPending = storage.RotationPending,
            provider = info.FirstOrDefault(s => s.Label == "Provider")?.Value,
            location = info.FirstOrDefault(s => s.Label == "Location")?.Value,
            rotation = rotation.Snapshot(),
        });
    }

    /// <summary>System Manager: the unit's settings and site title.</summary>
    [HttpGet]
    public async Task<IActionResult> Info()
    {
        if (!IsSm) return Forbidden();
        return Ok(new
        {
            siteName = branding.Current.SiteName,
            unitType = UnitType,
            // The unit: its own settings (name, address, type), changed with PUT /api/units/current.
            unit = new { Tenant.Require.Id, Tenant.Require.Slug, Tenant.Require.Name, Tenant.Require.UnitType, Tenant.Require.IsSystemAdmin, Tenant.Require.CustomDomain,
                Tenant.Require.City, Tenant.Require.State, Tenant.Require.Unlisted },
            multiUnit = settings.MultiUnit,
            unitUrl = OrgDirectory.Link(settings, Tenant.Require, "/"),
            slugUrl = settings.PublicUrl.TrimEnd('/') + (settings.MultiUnit ? "/" + Tenant.Require.Slug : ""),
            emailFrom = await EmailFromAsync(),
        });
    }

    internal static List<Setting> StorageInfo(StorageSettings s, bool encrypted)
    {
        var list = s.Provider.Trim().ToLowerInvariant() switch
        {
            "azure" or "azureblob" => new List<Setting>
            {
                new("Provider", "Azure Blob Storage"),
                new("Location", $"{AzureEndpoint(s.AzureConnectionString)}/{s.AzureContainer}"),
            },
            "s3" or "aws" => new List<Setting>
            {
                new("Provider", string.IsNullOrWhiteSpace(s.S3ServiceUrl) ? "Amazon S3" : "S3-compatible"),
                new("Location", $"s3://{s.S3Bucket}"),
                new("Region", s.S3Region),
                new("Endpoint", string.IsNullOrWhiteSpace(s.S3ServiceUrl) ? "AWS" : s.S3ServiceUrl),
                new("Credentials", string.IsNullOrWhiteSpace(s.S3AccessKey) ? "Default AWS credential chain" : "Access key"),
            },
            "gcs" or "google" => new List<Setting>
            {
                new("Provider", "Google Cloud Storage"),
                new("Location", $"gs://{s.GcsBucket}"),
                new("Credentials", GcsAccount(s.GcsCredentialsJson)),
            },
            _ => new List<Setting>
            {
                new("Provider", "Local disk"),
                new("Location", Path.GetFullPath(s.LocalPath)),
            },
        };
        list.Add(new("Encryption at rest", encrypted ? "AES-256-GCM" : "Off"));
        // Where the key is isn't shown (this list can be public before the first account): only that it needs a backup.
        if (encrypted && s.GeneratedKeyFile != null)
            list.Add(new("Encryption key", "Made by this server (storage.key in the data protection key folder): back it up"));
        return list;
    }

    private static string AzureEndpoint(string connectionString)
    {
        if (connectionString.Contains("UseDevelopmentStorage=true", StringComparison.OrdinalIgnoreCase)) return "Azurite (development storage)";
        var parts = connectionString.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2)).Where(kv => kv.Length == 2)
            .ToDictionary(kv => kv[0].Trim(), kv => kv[1].Trim(), StringComparer.OrdinalIgnoreCase);
        if (parts.TryGetValue("BlobEndpoint", out var endpoint)) return endpoint.TrimEnd('/');
        if (parts.TryGetValue("AccountName", out var account))
            return $"https://{account}.blob.{parts.GetValueOrDefault("EndpointSuffix", "core.windows.net")}";
        return "(not configured)";
    }

    private static string GcsAccount(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return "Application Default Credentials";
        try { return "Service account " + JsonDocument.Parse(json).RootElement.GetProperty("client_email").GetString(); }
        catch { return "Service account"; }
    }

    internal static List<Setting> EmailInfo(EmailSettings e)
    {
        var list = e.Provider.Trim().ToLowerInvariant() switch
        {
            "smtp" => new List<Setting>
            {
                new("Provider", "SMTP relay"),
                new("Relay", $"{e.SmtpHost}:{e.SmtpPort}"),
                new("Security", e.SmtpSecurity),
                new("Sign-in", string.IsNullOrEmpty(e.SmtpUsername) ? "None" : e.SmtpUsername),
            },
            "sendgrid" => new List<Setting>
            {
                new("Provider", "SendGrid API"),
                new("Relay", "https://api.sendgrid.com/v3/mail/send"),
            },
            "mailgun" => new List<Setting>
            {
                new("Provider", "Mailgun API"),
                new("Relay", $"{(string.IsNullOrWhiteSpace(e.ApiBaseUrl) ? "https://api.mailgun.net" : e.ApiBaseUrl.TrimEnd('/'))}/v3/{e.ApiDomain}/messages"),
            },
            _ => new List<Setting> { new("Provider", "None (emails are only written to the server log)") },
        };
        try
        {
            var backups = e.BackupServers();
            if (backups.Count > 0) list.Add(new("Backup SMTP", string.Join(", ", backups.Select(b => $"{b.Host}:{b.Port}"))));
        }
        catch (Exception ex) when (ex is JsonException or FormatException) { list.Add(new("Backup SMTP", "Not used: SMTP_BACKUP_SERVERS isn't a JSON list of servers")); }
        list.Add(new("From", $"{e.FromName} <{e.FromAddress}>"));
        return list;
    }

    // ───────────── Sign-in ─────────────

    /// <summary>System Manager: whether this unit allows email + password sign-in, and what else decides it (see LocalLogin).</summary>
    [HttpGet("sign-in")]
    public async Task<IActionResult> GetSignIn()
    {
        if (!IsSm) return Forbidden();
        var state = await localLogin.StateAsync();
        var passwordOnly = await db.Users.CountAsync(u => u.IsActive && u.PasswordHash != null && !u.IsTestAccount
            && !db.UserLogins.Any(l => l.UserId == u.Id));
        return Ok(new { state.Allowed, localLogin = state.UnitSetting, state.ServerAllows, state.NoSocial, passwordOnlyMembers = passwordOnly,
            autoApprove = await Registration.AutoApproveAsync(db) });
    }

    public record RegistrationRequest(bool AutoApprove);

    /// <summary>
    /// System Manager: whether everyone who registers is approved right away (off by default: a User Manager approves each
    /// new member). User Managers are still told about each new member.
    /// </summary>
    [HttpPut("registration")]
    public async Task<IActionResult> SaveRegistration([FromBody] RegistrationRequest req)
    {
        if (!IsSm) return Forbidden();
        await BrandingStore.SetAsync(db, Registration.AutoApproveKey, req.AutoApprove ? "true" : null);
        await db.SaveChangesAsync();
        await audit.LogAsync("RegistrationAutoApproveChanged", detail: req.AutoApprove ? "on" : "off");
        return NoContent();
    }

    public record SignInRequest(bool LocalLogin);

    /// <summary>
    /// System Manager: turns email + password sign-in on or off for this unit. Turning it off is refused while you have
    /// no social login yourself (you'd be locked out). Members who only have a password then sign in with a social login
    /// that uses the same email, linking it with their password, or ask a manager.
    /// </summary>
    [HttpPut("sign-in")]
    public async Task<IActionResult> SaveSignIn([FromBody] SignInRequest req)
    {
        if (!IsSm) return Forbidden();
        if (!req.LocalLogin && Me.EmulatedBy == null && !(await localLogin.StateAsync()).NoSocial
            && !await db.UserLogins.AnyAsync(l => l.UserId == Me.Id))
            return Problem400("Link a Google, Microsoft, Apple or Facebook sign-in to your own account first (Profile > Sign-in methods), or you'd be locked out.");
        await BrandingStore.SetAsync(db, LocalLogin.Key, req.LocalLogin ? "true" : "false");
        await db.SaveChangesAsync();
        await audit.LogAsync("LocalLoginChanged", detail: req.LocalLogin ? "on" : "off");
        return NoContent();
    }

    // ───────────── Welcome emails ─────────────

    /// <summary>
    /// System Manager: the welcome email for each member type (Markdown; {{name}} and {{unit}} are filled in). isDefault:
    /// the unit hasn't written its own, so the built-in message for its unit type is sent.
    /// </summary>
    [HttpGet("welcome")]
    public async Task<IActionResult> GetWelcome([FromServices] WelcomeMessages welcome)
    {
        if (!IsSm) return Forbidden();
        var all = await welcome.LoadAsync();
        return Ok(WelcomeMessages.Types.Select(t => new { userType = t, label = UserTypes.Label(t), all[t].Subject, all[t].Body, all[t].IsDefault }));
    }

    /// <summary>A welcome email to save. Reset: go back to the built-in message (Subject and Body are ignored).</summary>
    public record WelcomeRequest(UserType UserType, string? Subject, string? Body, bool Reset = false);

    /// <summary>System Manager: saves one member type's welcome email (a blank message turns it off; reset restores the default).</summary>
    [HttpPut("welcome")]
    public async Task<IActionResult> SaveWelcome([FromBody] WelcomeRequest req, [FromServices] WelcomeMessages welcome)
    {
        if (!IsSm) return Forbidden();
        if (!WelcomeMessages.Types.Contains(req.UserType)) return Problem400("Choose a member type.");
        if ((req.Subject?.Length ?? 0) > WelcomeMessages.MaxSubject || (req.Body?.Length ?? 0) > WelcomeMessages.MaxBody)
            return Problem400($"Keep the subject under {WelcomeMessages.MaxSubject} characters and the message under {WelcomeMessages.MaxBody:N0}.");
        await welcome.StoreAsync(req.UserType, new(req.Subject, req.Body), req.Reset);
        await db.SaveChangesAsync();
        await audit.LogAsync("WelcomeEmailChanged",
            detail: $"{UserTypes.Label(req.UserType)}: {(req.Reset ? "default" : string.IsNullOrWhiteSpace(req.Body) ? "off" : "set")}");
        var m = (await welcome.LoadAsync())[req.UserType];
        return Ok(new { userType = req.UserType, label = UserTypes.Label(req.UserType), m.Subject, m.Body, m.IsDefault });
    }

    /// <summary>System Manager: sends a member type's welcome email (as written, saved or not) to you only.</summary>
    [HttpPost("welcome/test")]
    public IActionResult TestWelcome([FromBody] WelcomeRequest req, [FromServices] WelcomeMessages welcome)
    {
        if (!IsSm) return Forbidden();
        if (Me.User?.Email is not { Length: > 0 } email) return Problem400("Your account has no email address.");
        if (welcome.SendTest(req.UserType, new(req.Subject, req.Body), email, Me.User.DisplayName) is { } error) return Problem400(error);
        return Ok(new { sentTo = email });
    }

    // ───────────── Email notifications ─────────────

    /// <summary>System Manager: automatic email (announcements, equipment receipts, reminders) and when reminders last went out.</summary>
    [HttpGet("notifications")]
    public async Task<IActionResult> GetNotifications()
    {
        if (!IsSm) return Forbidden();
        var s = await NotificationSettings.LoadAsync(db);
        var last = await NotificationSettings.LastReminderRunAsync(db);
        DateTime? next = null;
        if (s.RemindersOn)
        {
            // The first time at or after both the interval and 8 AM in the unit's time zone.
            var due = last?.AddDays(s.ReminderDays).AddHours(-2) ?? DateTime.UtcNow;
            var local = TimeZoneInfo.ConvertTimeFromUtc(due, s.Zone);
            if (local.Hour < ReminderService.SendFromHour) local = local.Date.AddHours(ReminderService.SendFromHour);
            next = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), s.Zone);
        }
        return Ok(new { settings = s, lastReminderRun = last, nextReminderRun = next, maxReminderDays = NotificationSettings.MaxReminderDays });
    }

    /// <summary>System Manager: changes the unit's automatic email.</summary>
    [HttpPut("notifications")]
    public async Task<IActionResult> SaveNotifications([FromBody] NotificationSettings req)
    {
        if (!IsSm) return Forbidden();
        if (req.ReminderDays < 0 || req.ReminderDays > NotificationSettings.MaxReminderDays)
            return Problem400($"Reminders can be every 1 to {NotificationSettings.MaxReminderDays} days (0 turns them off).");
        if (!string.IsNullOrWhiteSpace(req.TimeZone) && !TimeZoneInfo.TryFindSystemTimeZoneById(req.TimeZone.Trim(), out _))
            return Problem400($"Unknown time zone: {req.TimeZone}.");
        await req.StoreAsync(db);
        await db.SaveChangesAsync();
        await audit.LogAsync("NotificationSettingsChanged", detail: System.Text.Json.JsonSerializer.Serialize(req));
        return NoContent();
    }

    /// <summary>System Manager: sends the reminder email now (and starts the interval again from now).</summary>
    [HttpPost("notifications/send-reminders")]
    public async Task<IActionResult> SendRemindersNow([FromServices] Reminders reminders, CancellationToken ct)
    {
        if (!IsSm) return Forbidden();
        var sent = await reminders.RunAsync(ct);
        await audit.LogAsync("RemindersSent", detail: $"emails={sent}");
        return Ok(new { sent });
    }

    // ───────────── Email test ─────────────

    public record TestEmailRequest(string? To, string? Subject, string? Body);

    /// <summary>
    /// System Manager: sends one email now (not queued) from the unit's sender, so a failure is reported here. The site
    /// operator can send to any address; other units' System Managers only to their own, so the site can't be used to
    /// mail strangers.
    /// </summary>
    [HttpPost("test-email")]
    public async Task<IActionResult> TestEmail([FromBody] TestEmailRequest req, CancellationToken ct)
    {
        if (!IsSm) return Forbidden();
        var to = (req.To ?? "").Trim();
        if (!MimeKit.MailboxAddress.TryParse(to, out var parsed) || !parsed.Address.Contains('@'))
            return Problem400("Enter one email address to send to.");
        var myEmail = Me.User?.Email ?? "";
        if (!IsSiteOperator && !string.Equals(parsed.Address, myEmail, StringComparison.OrdinalIgnoreCase))
            return Problem400($"You can send a test only to your own address ({myEmail}).");
        var subject = string.IsNullOrWhiteSpace(req.Subject) ? $"Test email from {branding.Current.SiteName}" : req.Subject.Trim();
        var body = string.IsNullOrWhiteSpace(req.Body) ? "This is a test email." : req.Body.Trim();
        if (subject.Length > 200 || body.Length > 5000) return Problem400("Keep the subject under 200 characters and the message under 5,000.");

        var (fromAddress, fromName) = notifier.UnitSender();
        var own = await unitEmail.GetAsync(Tenant.Require.Id, ct);
        var from = await EmailFromAsync(ct);
        var provider = (own ?? settings.Email).Provider.Trim().ToLowerInvariant();
        var (html, text) = templates.Render(Tenant.Org, subject, EmailTemplates.TextToHtml(body), body);
        var (sender, _) = await routing.SenderForAsync(Tenant.Require.Id, ct);
        try
        {
            await routing.SendAsync(new EmailMessage([parsed.Address], subject, html, text, fromAddress, fromName, null, Tenant.Require.Id), ct);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Test email to {To} failed", parsed.Address);
            // 422, not 502: reverse proxies (Cloudflare, nginx) replace a 502 with their own "Bad Gateway" page, hiding the reason.
            // The relay's own message (its host, account, policy) is for whoever set it up: the site operator sees every
            // route's; a unit's System Manager sees their own provider's, and only the kind of failure for the site's.
            var error = ex is EmailSendException failed
                ? "Sending failed. " + string.Join(" ", failed.Failures.Select(f => IsSiteOperator || f.Route.UnitOwn
                    ? $"{f.Route.Label}: {f.Error.Message}"
                    : $"The site's email ({f.Error.GetType().Name}; the site operator can see the details in the server log)."))
                : IsSiteOperator ? $"Sending failed: {ex.Message}" : $"Sending failed ({ex.GetType().Name}). The site operator can see the details in the server log.";
            return UnprocessableEntity(new { error, from, provider });
        }
        await audit.LogAsync("TestEmailSent", detail: $"to={parsed.Address}");
        return Ok(new { sent = sender is FailoverEmailSender, from, to = parsed.Address, provider, own = own != null });
    }

    /// <summary>The sender this unit's email uses: "Troop 12 &lt;troop-12.noreply@example.org&gt;", or its own provider's.</summary>
    private string EmailFrom()
    {
        var (address, name) = notifier.UnitSender();
        return $"{name ?? settings.Email.FromName} <{address ?? settings.Email.FromAddress}>";
    }

    private async Task<string> EmailFromAsync(CancellationToken ct = default)
    {
        if (await unitEmail.GetAsync(Tenant.Require.Id, ct) is not { } own) return EmailFrom();
        var (_, name) = notifier.UnitSender();
        return $"{(string.IsNullOrWhiteSpace(own.FromName) ? name ?? settings.Email.FromName : own.FromName)} <{own.FromAddress}>";
    }

    // ───────────── The unit's own email provider ─────────────

    public record BackupServerDto(string? Host, int? Port, string? Security, string? Username, string? Password, bool HasPassword = false);
    public record EmailProviderRequest(string? Provider, string? FromAddress, string? FromName, string? SmtpHost, int? SmtpPort, string? SmtpSecurity,
        string? SmtpUsername, string? SmtpPassword, string? ApiKey, string? ApiDomain, string? ApiBaseUrl, List<BackupServerDto>? Backups);

    /// <summary>
    /// System Manager: the unit's own email provider (null: it uses the site's), without passwords or API keys (hasPassword,
    /// hasApiKey say whether they're set), and what the site's is.
    /// </summary>
    [HttpGet("email-provider")]
    public async Task<IActionResult> GetEmailProvider(CancellationToken ct)
    {
        if (!IsSm) return Forbidden();
        var own = await unitEmail.GetAsync(Tenant.Require.Id, ct);
        List<SmtpServer> backups = [];
        try { backups = own?.BackupServers() ?? []; } catch (Exception ex) when (ex is JsonException or FormatException) { }
        return Ok(new
        {
            own = own == null ? null : new
            {
                provider = own.Provider, own.FromAddress, own.FromName, own.SmtpHost, own.SmtpPort, own.SmtpSecurity, own.SmtpUsername,
                hasSmtpPassword = own.SmtpPassword.Length > 0, hasApiKey = own.ApiKey.Length > 0, own.ApiDomain, own.ApiBaseUrl,
                backups = backups.Select(b => new BackupServerDto(b.Host, b.Port, b.Security, b.Username, null, b.Password.Length > 0)),
            },
            // The site's provider: only its kind (and for the site operator, which is on Admin > Environment).
            site = settings.Email.Provider.Trim().ToLowerInvariant(),
            from = await EmailFromAsync(ct),
        });
    }

    /// <summary>
    /// System Manager: sets the unit's own email provider (SMTP with up to 5 backup SMTP servers, SendGrid or Mailgun) and
    /// the address its email comes from. A blank password or API key keeps the one saved, only for the same server and user name
    /// (a backup's: the saved backup with the same host and user name), so a saved password never goes to a new server. Its email goes through it first, then the site's. The System Manager confirms who
    /// they are first (X-Reauth), since all the unit's email (password resets included) would go through it.
    /// </summary>
    [HttpPut("email-provider")]
    public async Task<IActionResult> SetEmailProvider([FromBody] EmailProviderRequest req, [FromServices] Reauth reauth, CancellationToken ct)
    {
        if (!IsSm) return Forbidden();
        if (reauth.Check(Request) is { } refused) return refused;
        var old = await unitEmail.GetAsync(Tenant.Require.Id, ct);
        List<SmtpServer> oldBackups = [];
        try { oldBackups = old?.BackupServers() ?? []; } catch (Exception ex) when (ex is JsonException or FormatException) { }
        static string T(string? s) => (s ?? "").Trim();
        var provider = T(req.Provider).ToLowerInvariant();
        var backups = (req.Backups ?? []).Where(b => !string.IsNullOrWhiteSpace(b.Host)).Select(b => new SmtpServer
        {
            Host = T(b.Host), Port = b.Port ?? 587, Security = string.IsNullOrWhiteSpace(b.Security) ? "auto" : T(b.Security).ToLowerInvariant(),
            Username = T(b.Username),
            Password = !string.IsNullOrEmpty(b.Password) ? b.Password
                : oldBackups.FirstOrDefault(o => string.Equals(o.Host, T(b.Host), StringComparison.OrdinalIgnoreCase) && o.Username == T(b.Username))?.Password ?? "",
        }).ToList();
        var same = old != null && old.Provider == provider;
        var s = new EmailSettings
        {
            Provider = provider, FromAddress = T(req.FromAddress), FromName = T(req.FromName),
            SmtpHost = provider == "smtp" ? T(req.SmtpHost) : "", SmtpPort = req.SmtpPort ?? 587,
            SmtpSecurity = string.IsNullOrWhiteSpace(req.SmtpSecurity) ? "auto" : T(req.SmtpSecurity).ToLowerInvariant(),
            SmtpUsername = provider == "smtp" ? T(req.SmtpUsername) : "",
            SmtpPassword = provider != "smtp" ? "" : !string.IsNullOrEmpty(req.SmtpPassword) ? req.SmtpPassword : same && old!.SmtpUsername == T(req.SmtpUsername) && string.Equals(old.SmtpHost, T(req.SmtpHost), StringComparison.OrdinalIgnoreCase) ? old.SmtpPassword : "",
            ApiKey = provider is not ("sendgrid" or "mailgun") ? "" : !string.IsNullOrEmpty(req.ApiKey) ? req.ApiKey.Trim() : same ? old!.ApiKey : "",
            ApiDomain = provider == "mailgun" ? T(req.ApiDomain) : "", ApiBaseUrl = provider == "mailgun" ? T(req.ApiBaseUrl) : "",
            SmtpBackups = backups.Count == 0 ? "" : JsonSerializer.Serialize(backups),
        };
        if (s.SmtpSecurity is not ("auto" or "ssl" or "starttls" or "none") || backups.Any(b => b.Security is not ("auto" or "ssl" or "starttls" or "none")))
            return Problem400("SMTP security is auto, ssl, starttls or none.");
        if (UnitEmail.Problem(s) is { } problem) return Problem400(problem);
        await unitEmail.SetAsync(Tenant.Require.Id, s, ct);
        await audit.LogAsync("UnitEmailProviderSet", detail: $"provider={provider}; from={s.FromAddress}; backups={backups.Count}");
        return await GetEmailProvider(ct);
    }

    /// <summary>System Manager: the unit goes back to the site's email provider (its own settings are deleted).</summary>
    [HttpDelete("email-provider")]
    public async Task<IActionResult> ClearEmailProvider(CancellationToken ct)
    {
        if (!IsSm) return Forbidden();
        await unitEmail.SetAsync(Tenant.Require.Id, null, ct);
        await audit.LogAsync("UnitEmailProviderCleared");
        return NoContent();
    }

    // ───────────── Emulation ─────────────

    /// <summary>
    /// A short-lived token that signs the System Manager in as another member. Everything done with it is audited
    /// with the System Manager's id. Other System Managers can't be emulated, and emulation can't be chained.
    /// </summary>
    [HttpPost("emulate/{id:int}")]
    public async Task<IActionResult> Emulate(int id)
    {
        if (!IsSm) return Forbidden();
        if (id == Me.Id) return Problem400("You can't emulate yourself.");
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id && !u.IsDeleted);
        if (user == null) return NotFound();
        if (!user.IsActive) return Problem400("Inactive members can't be emulated.");
        if (await db.UserRoleAssignments.AnyAsync(r => r.UserId == id && r.Role.Title == SystemRoles.SystemManager))
            return Problem400("Another System Manager can't be emulated.");
        await audit.LogAsync("EmulationStarted", "User", id);
        return Ok(new { token = tokens.Create(user, emulatedBy: Me.Id), user.DisplayName });
    }

    // ───────────── Test accounts ─────────────

    /// <summary>The shared test account password, kept encrypted with the data-protection keys.</summary>
    private async Task<string?> StoredTestPasswordAsync()
    {
        var row = await db.SiteSettings.FirstOrDefaultAsync(s => s.Key == TestPasswordKey);
        if (row == null) return null;
        try { return TestPasswordProtector.Unprotect(row.Value); }
        catch (CryptographicException) { return null; } // keys were replaced: a new password is generated
    }

    private async Task<object> TestAccountListAsync() =>
        await db.Users.AsNoTracking().Where(u => u.IsTestAccount && !u.IsDeleted).OrderBy(u => u.Id)
            .Select(u => new { u.Id, u.Email, u.UserName, u.DisplayName, u.UserType, roles = u.RoleAssignments.Select(r => r.Role.Title) })
            .ToListAsync();

    /// <summary>System Manager: the shared test password and the current test accounts.</summary>
    [HttpGet("test-accounts")]
    public async Task<IActionResult> TestAccounts()
    {
        if (!IsSm) return Forbidden();
        return Ok(new { password = await StoredTestPasswordAsync(), localLogin = await localLogin.AllowedAsync(), accounts = await TestAccountListAsync() });
    }

    /// <summary>
    /// Creates sample members addressed to the System Manager's own mailbox (name+Tag@domain): one per role,
    /// 10 scouts (the first three with 1, 2 and 3 guardians, the rest with 1 or 2) spread over three sample
    /// patrols (or dens for a pack), 2 External Registered Leaders and 3 External Adults (emergency contacts for
    /// scouts 1-9). Scouts get a primary emergency contact; leaders and scouts get unit positions and some awards
    /// (Arrow of Light (Youth), Order of the Arrow…), adding any missing award with its emblem. They all share one stored password, and
    /// existing test accounts are reset to it. Real accounts that happen to use one of the addresses are left alone.
    /// The System Manager role is never given to a test account.
    /// </summary>
    private const int ScoutCount = 10;
    /// <summary>Scouts 1-3 have 1, 2 and 3 guardians (to try the guardian rules); the rest alternate 2 and 1.</summary>
    private static int GuardiansFor(int scout) => scout <= 3 ? scout : scout % 2 == 0 ? 2 : 1;

    [HttpPost("test-accounts")]
    public async Task<IActionResult> GenerateTestAccounts()
    {
        if (!IsSm) return Forbidden();
        var me = Me.User!;
        var email = me.Email ?? "";
        var at = email.LastIndexOf('@');
        if (at < 1) return Problem400("Your account needs an email address to base the test accounts on.");
        var local = email[..at].Split('+')[0];
        var domain = email[(at + 1)..];

        var org = UnitType;
        var ranks = await db.Ranks.Where(r => r.OrgType == org && r.Ordinal > 0).OrderBy(r => r.Ordinal).ToListAsync();
        // Sample patrols (troop), dens (pack) or groups for the scouts, from the unit type; existing ones with the same name are reused.
        var sample = UnitTypes.Get(org).Sample;
        string[] unitNames = sample.Groups.Where(g => !string.IsNullOrWhiteSpace(g)).Select(g => g.Trim()).Distinct().Take(10).ToArray();
        var existingUnits = await db.Units.Where(u => u.OrgType == org && unitNames.Contains(u.Name)).ToListAsync();
        foreach (var name in unitNames.Where(n => existingUnits.All(u => u.Name != n)))
            db.Units.Add(new Unit { Name = name, OrgType = org, IsSample = true });
        await db.SaveChangesAsync();
        var units = (await db.Units.Where(u => u.OrgType == org && unitNames.Contains(u.Name)).ToListAsync())
            .OrderBy(u => Array.IndexOf(unitNames, u.Name)).ToList();
        var swim = await db.SwimClassifications.OrderBy(s => s.Ordinal).ToListAsync();
        var roles = await db.Roles.Where(r => r.Title != SystemRoles.SystemManager).OrderBy(r => r.Title).ToListAsync();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        int created = 0, updated = 0;
        var skipped = new List<string>();

        await using var tx = await db.Database.BeginTransactionAsync();
        var password = await StoredTestPasswordAsync();
        if (password == null)
        {
            // Meets the Identity rules: 10+ characters with upper case, lower case and a digit.
            password = "Test-" + RandomNumberGenerator.GetHexString(12, lowercase: true) + "A1";
            var row = await db.SiteSettings.FirstOrDefaultAsync(s => s.Key == TestPasswordKey);
            if (row == null) db.SiteSettings.Add(row = new SiteSetting { Key = TestPasswordKey });
            row.Value = TestPasswordProtector.Protect(password);
            await db.SaveChangesAsync();
        }

        static void Check(IdentityResult r, string address)
        {
            if (!r.Succeeded) throw new InvalidOperationException($"{address}: " + string.Join(" ", r.Errors.Select(e => e.Description)));
        }

        async Task<User?> Ensure(string tag, string name, UserType type, int n)
        {
            var address = $"{local}+{tag}@{domain}";
            var u = await users.FindByEmailAsync(address);
            if (u != null)
            {
                // Only accounts this made earlier (flagged as test accounts) are reused and get the shared password. Any
                // other account with the address is a member's own, even one named like a test account: a member can
                // choose both their address and their name, so reusing it would hand them the test account's role.
                if (u.IsDeleted || !u.IsTestAccount) { skipped.Add(address); return null; }
                u.IsTestAccount = true;
                u.ApprovedAt ??= DateTime.UtcNow;
                // Sample accounts sign in with their email as the username (also ones changed since an earlier run).
                if (!string.Equals(u.UserName, address, StringComparison.OrdinalIgnoreCase) && !await UserNames.TakenAsync(db, address, u.Id))
                    Check(await users.SetUserNameAsync(u, address), address);
                if (!await users.CheckPasswordAsync(u, password))
                {
                    if (await users.HasPasswordAsync(u)) Check(await users.RemovePasswordAsync(u), address);
                    Check(await users.AddPasswordAsync(u, password), address);
                }
                updated++;
                return u;
            }
            u = new User
            {
                Email = address, UserName = address, EmailConfirmed = true, DisplayName = name, UserType = type, IsTestAccount = true,
                ApprovedAt = DateTime.UtcNow, ApprovedByUserId = Me.Id,
                Gender = n % 2 == 0 ? "Female" : "Male", TimeZone = me.TimeZone,
            };
            if (type == UserType.Scout)
            {
                // Ages from the unit type (11-17 in a troop, 6-10 in a pack); ranks spread across the unit's ranks.
                var (from, to) = (Math.Clamp(sample.YouthAgeFrom, 4, 25), Math.Clamp(sample.YouthAgeTo, 4, 25));
                if (to < from) to = from;
                u.DateOfBirth = today.AddYears(-(from + (n - 1) % (to - from + 1))).AddDays(-37 * n);
                u.RankId = ranks.Count > 0 ? ranks[(n - 1) % ranks.Count].Id : null;
                u.UnitId = units.Count > 0 ? units[(n - 1) % units.Count].Id : null;
                u.SwimClassificationId = swim.Count > 0 ? swim[(n - 1) % swim.Count].Id : null;
                u.SwimClassificationDate = swim.Count > 0 ? today : null;
            }
            else if (type == UserType.RegisteredLeader) u.DateOfBirth = new DateOnly(1980, 1, 1).AddYears(n);
            Check(await users.CreateAsync(u, password), address);
            created++;
            return u;
        }

        try
        {
            foreach (var role in roles)
            {
                var type = role.UserTypes.HasFlag(UserType.RegisteredLeader) ? UserType.RegisteredLeader
                    : Enum.GetValues<UserType>().FirstOrDefault(t => t != UserType.None && role.UserTypes.HasFlag(t), UserType.RegisteredLeader);
                var u = await Ensure(role.Title.Replace(" ", ""), $"Test {role.Title}", type, 1);
                if (u != null && !await db.UserRoleAssignments.AnyAsync(a => a.UserId == u.Id && a.RoleId == role.Id))
                    db.UserRoleAssignments.Add(new UserRoleAssignment { UserId = u.Id, RoleId = role.Id, AssignedByUserId = Me.Id });
            }
            var leaders = new List<User>();
            foreach (var u in await db.Users.Where(u => u.IsTestAccount && !u.IsDeleted && u.UserType == UserType.RegisteredLeader).OrderBy(u => u.Id).ToListAsync())
                leaders.Add(u);
            var externalAdults = new List<User?>();
            for (var e = 1; e <= 3; e++) externalAdults.Add(await Ensure($"ExternalAdult{e}", $"Test External Adult {e}", UserType.ExternalAdult, e));
            var scouts = new List<User?>();
            async Task Link(User? scout, User? other, RelationshipType type)
            {
                if (scout != null && other != null && !await db.UserRelationships.IgnoreQueryFilters(QueryFilters.AllButTenant).AnyAsync(r =>
                        !r.IsDeleted && r.UserId == scout.Id && r.RelatedUserId == other.Id && r.Type == type))
                    // Sample data: confirmed straight away (both sides are test accounts).
                    db.UserRelationships.Add(new UserRelationship { UserId = scout.Id, RelatedUserId = other.Id, Type = type,
                        RequestedByUserId = Me.Id, ConfirmedAt = DateTime.UtcNow });
            }
            for (var s = 1; s <= ScoutCount; s++)
            {
                var scout = await Ensure($"Youth{s}", $"Test Youth {s}", UserType.Scout, s);
                scouts.Add(scout);
                User? firstGuardian = null;
                for (var g = 1; g <= GuardiansFor(s); g++)
                {
                    var guardian = await Ensure($"Youth{s}Guardian{g}", $"Test Guardian {g} of Youth {s}", UserType.UnitAdult, g);
                    firstGuardian ??= guardian;
                    await Link(scout, guardian, RelationshipType.Guardian);
                }
                // External Adult 1, 2, 3 is the emergency contact for scouts 1/4/7, 2/5/8 and 3/6/9.
                var contact = s <= 9 ? externalAdults[(s - 1) % 3] : null;
                await Link(scout, contact, RelationshipType.EmergencyContact);
                // Primary emergency contact: the first guardian; scouts 4 and 8 use their External Adult.
                if (scout != null && scout.PrimaryContactUserId == null)
                    scout.PrimaryContactUserId = (s % 4 == 0 ? contact : null)?.Id ?? firstGuardian?.Id;
            }
            for (var m = 1; m <= 2; m++)
                // The address tag keeps its old name so accounts created before the rename still match.
                await Ensure($"MeritBadgeCounselor{m}", $"Test External Registered Leader {m}", UserType.ExternalRegisteredLeader, m);
            await db.SaveChangesAsync();
            await AddSamplePositionsAndAwardsAsync(org, leaders, scouts.Where(s => s != null).Cast<User>().ToList(), today);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch (InvalidOperationException ex)
        {
            return Problem400(ex.Message);
        }

        await audit.LogAsync("TestAccountsGenerated", detail: $"created={created} updated={updated} skipped={skipped.Count}");
        return Ok(new { password, localLogin = await localLogin.AllowedAsync(), created, updated, skipped, accounts = await TestAccountListAsync() });
    }

    /// <summary>
    /// Sample positions and awards: the unit's adult positions go to test leaders and its youth positions to test
    /// scouts (one each); leaders get adult awards, and some scouts Arrow of Light (Youth), Order of the Arrow and
    /// more. Awards missing from the list are added with their bundled emblem. Nothing is added twice.
    /// </summary>
    private async Task AddSamplePositionsAndAwardsAsync(OrgType org, List<User> leaders, List<User> scouts, DateOnly today)
    {
        async Task Give(User u, Position p)
        {
            if (!await db.UserPositions.AnyAsync(x => x.UserId == u.Id && x.PositionId == p.Id))
                db.UserPositions.Add(new UserPosition { UserId = u.Id, PositionId = p.Id });
        }
        var positions = await db.Positions.Where(p => p.OrgType == org).OrderBy(p => p.Id).ToListAsync();
        var adultPositions = positions.Where(p => p.UserType.HasFlag(UserType.RegisteredLeader)).ToList();
        var youthPositions = positions.Where(p => p.UserType.HasFlag(UserType.Scout)).ToList();
        for (var i = 0; i < adultPositions.Count && i < leaders.Count; i++) await Give(leaders[i], adultPositions[i]);
        for (var i = 0; i < youthPositions.Count && i < scouts.Count; i++) await Give(scouts[i], youthPositions[i]);

        async Task<Award?> AwardNamed(string title)
        {
            var known = UnitTypes.All.SelectMany(t => t.Awards?.Items ?? []).FirstOrDefault(a => a.Title == title);
            var award = await db.Awards.IgnoreQueryFilters(QueryFilters.AllButTenant).Where(a => a.Title == title).OrderBy(a => a.IsDeleted).FirstOrDefaultAsync();
            if (award == null)
            {
                if (known == null) return null;
                db.Awards.Add(award = new Award { Title = title, Description = known.Description });
            }
            else if (award.IsDeleted) { award.IsDeleted = false; award.DeletedAt = null; }
            await db.SaveChangesAsync();
            await assets.SetSeedIconAsync(db, "awards", award.Id, award, UnitCatalog.AwardIconName(known ?? new AwardDef { Title = title }));
            return award;
        }
        async Task GiveAward(User u, string title, int monthsAgo)
        {
            if (await AwardNamed(title) is not { } a || await db.UserAwards.AnyAsync(x => x.UserId == u.Id && x.AwardId == a.Id)) return;
            db.UserAwards.Add(new UserAward { UserId = u.Id, AwardId = a.Id, DateEarned = today.AddMonths(-monthsAgo), AwardedByUserId = Me.Id });
        }
        string[] adultAwards = ["Scouter Training Award", "Scouter's Key", "District Award of Merit", "Eagle Scout", "Order of the Arrow", "Silver Beaver"];
        for (var i = 0; i < leaders.Count; i++)
        {
            await GiveAward(leaders[i], adultAwards[i % adultAwards.Length], 12 + 6 * i);
            if (i == 0) await GiveAward(leaders[i], "Scouter's Key", 6);
        }
        for (var i = 0; i < scouts.Count; i++)
        {
            var n = i + 1;
            // The unit type's sample youth awards: the first to every other scout, the second to a few (a troop: Arrow of Light, OA).
            var youthAwards = UnitTypes.Get(org).Sample.YouthAwards;
            if (youthAwards.Count > 0 && n % 2 == 1) await GiveAward(scouts[i], youthAwards[0], 24 + n);
            if (youthAwards.Count > 1 && n is 3 or 5 or 7) await GiveAward(scouts[i], youthAwards[1], 3 + n);
            if (n == 6) await GiveAward(scouts[i], "Mile Swim BSA", 8);
            if (n == 2) await GiveAward(scouts[i], "50-Miler Award", 5);
        }
    }

    /// <summary>
    /// Removes every test account. Following the no-deletion rule they are flagged deleted (their RSVPs, messages
    /// and history stay), and their addresses are released so the accounts can be generated again.
    /// </summary>
    [HttpDelete("test-accounts")]
    public async Task<IActionResult> RemoveTestAccounts()
    {
        if (!IsSm) return Forbidden();
        var accounts = await db.Users.Where(u => u.IsTestAccount && !u.IsDeleted).ToListAsync();
        var ids = accounts.Select(u => u.Id).ToList();
        foreach (var u in accounts)
        {
            var released = $"removed-{u.Id}-{Guid.NewGuid():N}@test.invalid";
            u.Email = u.UserName = released;
            u.NormalizedEmail = u.NormalizedUserName = released.ToUpperInvariant();
            u.IsDeleted = true; u.DeletedAt = DateTime.UtcNow; u.IsActive = false; u.SecurityStamp = Guid.NewGuid().ToString();
        }
        db.UserRoleAssignments.RemoveRange(await db.UserRoleAssignments.Where(r => ids.Contains(r.UserId)).ToListAsync());
        db.UserRelationships.RemoveRange(await db.UserRelationships.IgnoreQueryFilters(QueryFilters.AllButTenant)
            .Where(r => !r.IsDeleted && (ids.Contains(r.UserId) || ids.Contains(r.RelatedUserId))).ToListAsync());
        await db.SaveChangesAsync();
        foreach (var id in ids)
            foreach (var c in await ChannelRules.RefreshForUserAsync(db, id))
                await hub.Clients.Group(MessagingHub.ChannelGroup(c.Id)).SendAsync("channelStatus", new { channelId = c.Id, c.IsDisabled });
        // Sample patrols/dens go too, unless a real member or an event still uses them.
        var sampleUnits = await db.Units.Where(u => u.IsSample
            && !db.Users.Any(x => x.UnitId == u.Id && !x.IsDeleted)
            && !db.EventUnits.Any(e => e.UnitId == u.Id)).ToListAsync();
        db.Units.RemoveRange(sampleUnits); // soft delete
        await db.SaveChangesAsync();
        await audit.LogAsync("TestAccountsRemoved", detail: $"count={ids.Count} units={sampleUnits.Count}");
        return Ok(new { removed = ids.Count, units = sampleUnits.Count });
    }

    // ───────────── Sample content ─────────────

    private const string Lorem1 = "Lorem ipsum dolor sit amet, consectetur adipiscing elit, sed do eiusmod tempor incididunt ut labore et dolore magna aliqua. Ut enim ad minim veniam, quis nostrud exercitation ullamco laboris nisi ut aliquip ex ea commodo consequat.";
    private const string Lorem2 = "Duis aute irure dolor in reprehenderit in voluptate velit esse cillum dolore eu fugiat nulla pariatur. Excepteur sint occaecat cupidatat non proident, sunt in culpa qui officia deserunt mollit anim id est laborum.";
    private const string Lorem3 = "Sed ut perspiciatis unde omnis iste natus error sit voluptatem accusantium doloremque laudantium, totam rem aperiam, eaque ipsa quae ab illo inventore veritatis et quasi architecto beatae vitae dicta sunt explicabo.";

    /// <summary>
    /// Adds a few upcoming events and posts filled with lorem ipsum, so the site can be tried out. Items whose
    /// title already exists are skipped, so running it twice doesn't duplicate them. A site reset removes them.
    /// </summary>
    [HttpPost("sample-content")]
    public async Task<IActionResult> GenerateSampleContent()
    {
        if (!IsSm) return Forbidden();
        // Times are picked in the System Manager's time zone (falling back to UTC), then stored as UTC.
        var tz = TimeZoneInfo.Utc;
        if (!string.IsNullOrWhiteSpace(Me.User!.TimeZone) && TimeZoneInfo.TryFindSystemTimeZoneById(Me.User.TimeZone, out var found)) tz = found;
        var today = TimeZoneInfo.ConvertTime(DateTime.UtcNow, tz).Date;
        DateTime At(DateTime day, int hour) => TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(day.AddHours(hour), DateTimeKind.Unspecified), tz);
        DateTime Next(DayOfWeek d, int weeksOut) => today.AddDays(((int)d - (int)today.DayOfWeek + 7) % 7 + 7 * weeksOut);

        var campout = Next(DayOfWeek.Friday, 3);
        var service = Next(DayOfWeek.Saturday, 1);
        var honor = Next(DayOfWeek.Tuesday, 5);
        var events = new List<Event>
        {
            new()
            {
                Title = "Spring Campout at Lorem Lake", Location = "Lorem Lake State Park, Site 12",
                Description = $"{Lorem1}\n\n{Lorem2}", StartDateTime = At(campout, 18), EndDateTime = At(campout.AddDays(2), 11),
                RsvpBy = At(campout.AddDays(-5), 21), RsvpUserTypes = UserType.Scout | UserType.RegisteredLeader, DriversNeeded = true, IsPublic = true, EquipmentRequired = true,
                Costs =
                {
                    new EventCost { Label = "Early registration", Amount = 40, AppliesUntil = At(campout.AddDays(-12), 23) },
                    new EventCost { Label = "Regular registration", Amount = 50 },
                },
                Questions =
                {
                    new EventQuestion
                    {
                        Text = "T-shirt size", Type = QuestionType.SelectOne, IsRequired = true, SortOrder = 0,
                        Options = { new() { Text = "Youth M", SortOrder = 0 }, new() { Text = "Adult S", SortOrder = 1 }, new() { Text = "Adult M", SortOrder = 2 },
                                    new() { Text = "Adult L", SortOrder = 3 }, new() { Text = "Adult XL", SortOrder = 4, AdditionalCost = 2 } },
                    },
                    new EventQuestion { Text = "Add a commemorative patch?", Type = QuestionType.Boolean, YesCost = 5, SortOrder = 1 },
                },
            },
            new()
            {
                Title = "Service Project: Ipsum Park Cleanup", Location = "Ipsum Park pavilion",
                Description = $"{Lorem3}\n\nBring gloves and a water bottle.", StartDateTime = At(service, 9), EndDateTime = At(service, 12),
                RsvpUserTypes = UserType.Scout | UserType.UnitAdult | UserType.RegisteredLeader | UserType.ExternalRegisteredLeader, IsPublic = true,
            },
            new()
            {
                Title = "Court of Honor", Location = "Dolor Community Center, Hall B",
                Description = $"{Lorem2}\n\n{Lorem1}", StartDateTime = At(honor, 19), EndDateTime = At(honor, 21),
                RsvpUserTypes = UserType.Scout | UserType.UnitAdult | UserType.RegisteredLeader,
                Questions = { new EventQuestion { Text = "Bringing a dish to share?", Type = QuestionType.Boolean, SortOrder = 0 } },
            },
        };
        var posts = new List<Post>
        {
            new() { Title = "Welcome to the new season", Description = $"{Lorem1}\n\n{Lorem3}", IsPublic = true },
            new() { Title = "Permission slips due for the campout", Description = $"{Lorem2}\n\nPlease confirm you've read this.",
                    Audience = UserType.UnitAdult, ReadRsvpRequired = true },
            new() { Title = "Leader meeting notes", Description = $"{Lorem3}\n\n{Lorem2}", Audience = UserType.RegisteredLeader },
        };

        var existingEvents = await db.Events.Select(e => e.Title).ToListAsync();
        var existingPosts = await db.Posts.Select(p => p.Title).ToListAsync();
        var newEvents = events.Where(e => !existingEvents.Contains(e.Title)).ToList();
        var newPosts = posts.Where(p => !existingPosts.Contains(p.Title)).ToList();
        foreach (var e in newEvents) { e.CreatedByUserId = Me.Id; e.IsSample = true; db.Events.Add(e); }
        foreach (var p in newPosts) { p.AuthorUserId = Me.Id; p.IsSample = true; db.Posts.Add(p); }
        await db.SaveChangesAsync();
        await audit.LogAsync("SampleContentGenerated", detail: $"events={newEvents.Count} posts={newPosts.Count}");
        return Ok(new { events = newEvents.Count, posts = newPosts.Count });
    }

    /// <summary>Tents, lanterns and water jugs are members' checkout gear; the rest is unit equipment.</summary>
    private static readonly (string Title, string Tag, string Type, bool MemberCheckout, EquipmentCondition Condition, string Location, int YearsOld)[] SampleEquipment =
    [
        ("Eureka Timberline 4-person tent", "T-01", "Tent", true, EquipmentCondition.Good, "Trailer, shelf A", 3),
        ("Eureka Timberline 4-person tent", "T-02", "Tent", true, EquipmentCondition.Good, "Trailer, shelf A", 3),
        ("Eureka Timberline 4-person tent", "T-03", "Tent", true, EquipmentCondition.Fair, "Trailer, shelf A", 6),
        ("Dining fly 12x12", "FLY-01", "Shelter", false, EquipmentCondition.Good, "Trailer, shelf B", 2),
        ("Two-burner propane stove", "ST-01", "Cooking", false, EquipmentCondition.New, "Trailer, cook bin", 0),
        ("Dutch oven, 12-inch", "DO-01", "Cooking", false, EquipmentCondition.Good, "Trailer, cook bin", 5),
        ("Patrol chuck box", "CB-01", "Cooking", false, EquipmentCondition.Good, "Trailer, floor", 4),
        ("Water jug, 5 gallon", "WJ-01", "Water", true, EquipmentCondition.Good, "Trailer, shelf C", 1),
        ("Water jug, 5 gallon", "WJ-02", "Water", true, EquipmentCondition.Poor, "Trailer, shelf C", 7),
        ("First aid kit, large", "FA-01", "First aid", false, EquipmentCondition.Good, "Scout room cabinet", 1),
        ("LED lantern", "LN-01", "Lighting", true, EquipmentCondition.Good, "Scout room cabinet", 2),
        ("Aluminum canoe, 17 ft", "CN-01", "Boat", false, EquipmentCondition.Fair, "Storage unit 14", 10),
    ];

    /// <summary>
    /// Adds a typical unit gear closet: tents, cooking gear, water, first aid and a canoe, each with an asset tag and a
    /// type. Tents, water jugs and the lantern are members' checkout gear; the rest is unit equipment. Items whose asset
    /// tag already exists are skipped. If the sample campout exists, the tents, a water jug and the lantern are made
    /// available for it, so event checkout can be tried. A site reset removes them.
    /// </summary>
    [HttpPost("sample-equipment")]
    public async Task<IActionResult> GenerateSampleEquipment()
    {
        if (!IsSm) return Forbidden();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var items = SampleEquipment;
        var existingTags = await db.Equipment.Where(e => e.AssetTag != null).Select(e => e.AssetTag!).ToListAsync();
        var added = items.Where(i => !existingTags.Contains(i.Tag))
            .Select(i => new Equipment
            {
                Title = i.Title, AssetTag = i.Tag, Type = i.Type, MemberCheckout = i.MemberCheckout, Condition = i.Condition, Location = i.Location, IsSample = true,
                DateAcquired = today.AddYears(-i.YearsOld),
            }).ToList();
        db.Equipment.AddRange(added);
        await db.SaveChangesAsync();

        var attached = 0;
        var campout = await db.Events.FirstOrDefaultAsync(e => e.Title == "Spring Campout at Lorem Lake");
        if (campout != null)
        {
            string[] forCampout = ["T-01", "T-02", "T-03", "WJ-01", "LN-01"];
            var gear = await db.Equipment.Where(e => e.AssetTag != null && forCampout.Contains(e.AssetTag)).Select(e => e.Id).ToListAsync();
            var already = await db.EventEquipment.Where(x => x.EventId == campout.Id).Select(x => x.EquipmentId).ToListAsync();
            foreach (var id in gear.Except(already)) { db.EventEquipment.Add(new EventEquipment { EventId = campout.Id, EquipmentId = id }); attached++; }
            await db.SaveChangesAsync();
        }
        await audit.LogAsync("SampleEquipmentGenerated", detail: $"items={added.Count} attachedToCampout={attached}");
        return Ok(new { items = added.Count, attachedToCampout = attached });
    }

    /// <summary>
    /// Removes the sample events and posts (no-deletion rule: they're hidden, with their RSVPs and links). Items made
    /// before the sample flag existed are matched only if they still carry the sample lorem ipsum text.
    /// </summary>
    [HttpDelete("sample-content")]
    public async Task<IActionResult> RemoveSampleContent()
    {
        if (!IsSm) return Forbidden();
        var events = await db.Events.Where(e => e.IsSample || (e.Description != null
            && (e.Description.StartsWith(Lorem1) || e.Description.StartsWith(Lorem2) || e.Description.StartsWith(Lorem3)))).ToListAsync();
        var posts = await db.Posts.Where(p => p.IsSample || p.Description.StartsWith(Lorem1) || p.Description.StartsWith(Lorem2) || p.Description.StartsWith(Lorem3)).ToListAsync();
        var eventIds = events.Select(e => e.Id).ToList();
        db.EventEquipment.RemoveRange(await db.EventEquipment.Where(x => eventIds.Contains(x.EventId)).ToListAsync());
        db.Events.RemoveRange(events); // soft delete
        db.Posts.RemoveRange(posts);
        await db.SaveChangesAsync();
        await audit.LogAsync("SampleContentRemoved", detail: $"events={events.Count} posts={posts.Count}");
        return Ok(new { events = events.Count, posts = posts.Count });
    }

    /// <summary>Removes the sample equipment (hidden, not erased) and its links to events.</summary>
    [HttpDelete("sample-equipment")]
    public async Task<IActionResult> RemoveSampleEquipment()
    {
        if (!IsSm) return Forbidden();
        var legacy = SampleEquipment.Select(i => i.Tag + "|" + i.Title).ToList();
        var items = (await db.Equipment.ToListAsync())
            .Where(e => e.IsSample || legacy.Contains(e.AssetTag + "|" + e.Title)).ToList();
        var ids = items.Select(e => e.Id).ToList();
        db.EventEquipment.RemoveRange(await db.EventEquipment.Where(x => ids.Contains(x.EquipmentId)).ToListAsync());
        db.Equipment.RemoveRange(items); // soft delete
        await db.SaveChangesAsync();
        await audit.LogAsync("SampleEquipmentRemoved", detail: $"items={items.Count}");
        return Ok(new { items = items.Count });
    }

    // ───────────── Sample channels ─────────────

    /// <summary>Who posts each sample message: a leader, scout, guardian or counselor by position in the member list.</summary>
    private enum Who { Leader1, Leader2, Scout1, Scout2, Scout3, Guardian1, Guardian2, Counselor, Me }

    private static readonly (string Name, (UserType Type, int Count)[] Members, (Who From, string Text)[] Messages)[] SampleChannels =
    [
        ("Patrol Leaders' Council",
            [(UserType.RegisteredLeader, 2), (UserType.Scout, 3)],
            [
                (Who.Leader1, "**Welcome to the PLC channel!** Agenda for Thursday:\n\n1. Campout menu\n2. Service project sign-ups\n3. Court of Honor program"),
                (Who.Scout1, "I'll bring ideas for the new patrol flag. Lorem ipsum dolor sit amet, consectetur adipiscing elit."),
                (Who.Scout2, "*Menu draft* for Saturday:\n- Breakfast: pancakes and sausage\n- Lunch: wraps\n- Dinner: foil packs"),
                (Who.Leader2, "Looks good. Check the menu-planning chapter in the [Scout Handbook](https://www.scouting.org/) for portions."),
                (Who.Scout3, "Sed ut perspiciatis unde omnis iste natus error sit voluptatem. Can we add a **peach cobbler**?"),
                (Who.Leader1, "> Can we add a peach cobbler?\n\nYes, if someone signs up for the Dutch oven. 🍑"),
            ]),
        ("Spring Campout Planning",
            [(UserType.RegisteredLeader, 2), (UserType.UnitAdult, 2), (UserType.Scout, 2)],
            [
                (Who.Leader1, "## Packing list\n- Sleeping bag rated to **30°F**\n- Rain gear\n- Mess kit and water bottle\n- Flashlight with spare batteries"),
                (Who.Guardian1, "What time is drop-off on Friday? Duis aute irure dolor in reprehenderit in voluptate."),
                (Who.Leader2, "Drop-off is **6:00 pm** at the church parking lot. Pick-up Sunday around 11."),
                (Who.Guardian2, "I can drive and have 3 open seats. Excepteur sint occaecat cupidatat non proident."),
                (Who.Scout1, "Do we need to bring our own tent?"),
                (Who.Leader1, "No: troop tents are checked out on the **Equipment** page. Pair up with your tent buddy before Thursday."),
            ]),
        ("Merit Badge Q&A",
            [(UserType.ExternalRegisteredLeader, 1), (UserType.RegisteredLeader, 1), (UserType.Scout, 3)],
            [
                (Who.Counselor, "Office hours this month for **First Aid** and **Camping**: Tuesdays, 7-8 pm. Bring your blue cards."),
                (Who.Scout1, "For First Aid requirement 5, does the *practice* demonstration count?"),
                (Who.Counselor, "It does if an adult signs off. Ut enim ad minim veniam, quis nostrud exercitation ullamco laboris."),
                (Who.Scout2, "Can I start Camping before my First Class?"),
                (Who.Leader1, "Yes, start any time. Log your nights in the spreadsheet so we can count them."),
                (Who.Scout3, "Thanks! Nemo enim ipsam voluptatem quia voluptas sit aspernatur aut odit aut fugit."),
            ]),
    ];

    /// <summary>
    /// Creates three channels with members and a conversation of Markdown messages. Members are test accounts when
    /// they exist, otherwise approved members, plus the System Manager. Each channel meets the two-adult rule or is
    /// skipped. Channels whose name already exists as a sample are skipped.
    /// </summary>
    [HttpPost("sample-channels")]
    public async Task<IActionResult> GenerateSampleChannels()
    {
        if (!IsSm) return Forbidden();
        var me = await db.Users.FirstAsync(u => u.Id == Me.Id);
        var pool = await db.Users.Where(u => u.IsActive && !u.IsDeleted && u.ApprovedAt != null && u.Id != me.Id)
            .OrderByDescending(u => u.IsTestAccount).ThenBy(u => u.Id).ToListAsync();
        var existing = await db.Channels.Where(c => c.IsSample).Select(c => c.Name).ToListAsync();
        int channels = 0, messages = 0;
        var skipped = new List<string>();

        foreach (var (name, spec, convo) in SampleChannels)
        {
            if (existing.Contains(name)) continue;
            var members = new List<User> { me };
            foreach (var (type, count) in spec)
                members.AddRange(pool.Where(u => u.UserType == type && !members.Contains(u)).Take(count));
            if (!ChannelRules.TwoDeepLeaders(members)) { skipped.Add(name); continue; }

            User Pick(UserType type, int index)
            {
                var ofType = members.Where(u => u.UserType == type && u.Id != me.Id).ToList();
                return index < ofType.Count ? ofType[index] : me;
            }
            User Sender(Who w) => w switch
            {
                Who.Leader1 => Pick(UserType.RegisteredLeader, 0),
                Who.Leader2 => Pick(UserType.RegisteredLeader, 1),
                Who.Scout1 => Pick(UserType.Scout, 0),
                Who.Scout2 => Pick(UserType.Scout, 1),
                Who.Scout3 => Pick(UserType.Scout, 2),
                Who.Guardian1 => Pick(UserType.UnitAdult, 0),
                Who.Guardian2 => Pick(UserType.UnitAdult, 1),
                Who.Counselor => members.FirstOrDefault(u => u.UserType == UserType.ExternalRegisteredLeader) ?? Pick(UserType.RegisteredLeader, 0),
                _ => me,
            };

            var channel = new Channel { Name = name, CreatedByUserId = me.Id, IsSample = true };
            db.Channels.Add(channel);
            await db.SaveChangesAsync();
            foreach (var m in members)
                db.ChannelMembers.Add(new ChannelMember { ChannelId = channel.Id, UserId = m.Id, AddedByUserId = me.Id });
            // Spread the conversation over the past few days, oldest first.
            var start = DateTime.UtcNow.AddDays(-3).AddHours(-channels * 5);
            for (var i = 0; i < convo.Length; i++)
                db.ChannelMessages.Add(new ChannelMessage
                {
                    ChannelId = channel.Id, UserId = Sender(convo[i].From).Id, Message = convo[i].Text, SentAt = start.AddHours(i * 9 + i * i),
                });
            await db.SaveChangesAsync();
            await ChannelRules.RefreshAsync(db, channel);
            channels++; messages += convo.Length;
        }
        if (channels == 0 && skipped.Count > 0)
            return Problem400("Each channel needs two Unit Registered Leaders (or one and an External Registered Leader). Generate test accounts first.");
        await audit.LogAsync("SampleChannelsGenerated", detail: $"channels={channels} messages={messages}");
        return Ok(new { channels, messages, skipped });
    }

    /// <summary>Removes the sample channels with their members and messages (hidden, not erased).</summary>
    [HttpDelete("sample-channels")]
    public async Task<IActionResult> RemoveSampleChannels()
    {
        if (!IsSm) return Forbidden();
        var channels = await db.Channels.Where(c => c.IsSample).ToListAsync();
        var ids = channels.Select(c => c.Id).ToList();
        db.ChannelMessages.RemoveRange(await db.ChannelMessages.Where(m => ids.Contains(m.ChannelId)).ToListAsync());
        db.ChannelMembers.RemoveRange(await db.ChannelMembers.Where(m => ids.Contains(m.ChannelId)).ToListAsync());
        db.ChannelGroups.RemoveRange(await db.ChannelGroups.Where(g => ids.Contains(g.ChannelId)).ToListAsync());
        db.Channels.RemoveRange(channels); // soft delete
        await db.SaveChangesAsync();
        await audit.LogAsync("SampleChannelsRemoved", detail: $"channels={channels.Count}");
        return Ok(new { channels = channels.Count });
    }

    // ───────────── Site reset ─────────────

    public record ResetRequest(bool RemoveMembers);

    /// <summary>
    /// Permanently deletes all content: events, posts, documents and their stored files (including photos and
    /// health forms), equipment and message channels. With RemoveMembers, every other member is deleted too.
    /// Kept: the System Manager's account, roles, ranks, dens/patrols, positions and the audit log.
    /// The System Manager confirms who they are first by signing in again (the X-Reauth header from POST /api/auth/reauth:
    /// password and two-step code, or their linked social account); never while emulating.
    /// </summary>
    [HttpPost("reset")]
    public async Task<IActionResult> ResetSite([FromBody] ResetRequest req, [FromServices] Reauth reauth)
    {
        if (!IsSm) return Forbidden();
        var me = await users.FindByIdAsync(Me.Id.ToString());
        if (me == null) return Forbidden();
        if (reauth.Check(Request) is { } refused)
        {
            await audit.LogAsync("SiteResetDenied", "User", me.Id, "identity not confirmed");
            return refused;
        }

        var myId = me.Id;
        // A blank path: the document's file was already deleted (a deleted account's photo and health forms).
        var files = (await db.Documents.IgnoreQueryFilters(QueryFilters.AllButTenant).Where(d => d.StoragePath != "").Select(d => d.StoragePath).ToListAsync()).Distinct().ToList();
        var counts = new Dictionary<string, int>();
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            // Children before parents: every foreign key is RESTRICT. ExecuteDelete bypasses the soft-delete rule.
            await db.EventQuestionResponses.IgnoreQueryFilters(QueryFilters.AllButTenant).ExecuteDeleteAsync();
            await db.EventRsvpDocuments.IgnoreQueryFilters(QueryFilters.AllButTenant).ExecuteDeleteAsync();
            await db.EventRsvps.IgnoreQueryFilters(QueryFilters.AllButTenant).ExecuteDeleteAsync();
            await db.EventQuestionOptions.IgnoreQueryFilters(QueryFilters.AllButTenant).ExecuteDeleteAsync();
            await db.EventQuestions.IgnoreQueryFilters(QueryFilters.AllButTenant).ExecuteDeleteAsync();
            await db.EventMessagePhotos.IgnoreQueryFilters(QueryFilters.AllButTenant).ExecuteDeleteAsync();
            await db.EventMessages.IgnoreQueryFilters(QueryFilters.AllButTenant).ExecuteDeleteAsync();
            await db.EventCosts.IgnoreQueryFilters(QueryFilters.AllButTenant).ExecuteDeleteAsync();
            await db.EventUnits.IgnoreQueryFilters(QueryFilters.AllButTenant).ExecuteDeleteAsync();
            await db.EventAssignments.IgnoreQueryFilters(QueryFilters.AllButTenant).ExecuteDeleteAsync();
            await db.EventAttendances.IgnoreQueryFilters(QueryFilters.AllButTenant).ExecuteDeleteAsync();
            await db.EventKioskLinks.IgnoreQueryFilters(QueryFilters.AllButTenant).ExecuteDeleteAsync();
            await db.EventDocuments.IgnoreQueryFilters(QueryFilters.AllButTenant).ExecuteDeleteAsync();
            await db.EventEquipment.IgnoreQueryFilters(QueryFilters.AllButTenant).ExecuteDeleteAsync();
            await db.EventEditors.IgnoreQueryFilters(QueryFilters.AllButTenant).ExecuteDeleteAsync();
            await db.EquipmentCheckouts.IgnoreQueryFilters(QueryFilters.AllButTenant).ExecuteDeleteAsync();
            counts["events"] = await db.Events.IgnoreQueryFilters(QueryFilters.AllButTenant).ExecuteDeleteAsync();
            counts["equipment"] = await db.Equipment.IgnoreQueryFilters(QueryFilters.AllButTenant).ExecuteDeleteAsync();
            await db.PostAnswers.IgnoreQueryFilters(QueryFilters.AllButTenant).ExecuteDeleteAsync();
            await db.PostResponses.IgnoreQueryFilters(QueryFilters.AllButTenant).ExecuteDeleteAsync();
            await db.PostQuestionOptions.IgnoreQueryFilters(QueryFilters.AllButTenant).ExecuteDeleteAsync();
            await db.PostQuestions.IgnoreQueryFilters(QueryFilters.AllButTenant).ExecuteDeleteAsync();
            await db.PostDocuments.IgnoreQueryFilters(QueryFilters.AllButTenant).ExecuteDeleteAsync();
            await db.PostRsvps.IgnoreQueryFilters(QueryFilters.AllButTenant).ExecuteDeleteAsync();
            await db.PostEditors.IgnoreQueryFilters(QueryFilters.AllButTenant).ExecuteDeleteAsync();
            counts["posts"] = await db.Posts.IgnoreQueryFilters(QueryFilters.AllButTenant).ExecuteDeleteAsync();
            await db.ChannelMessagePhotos.IgnoreQueryFilters(QueryFilters.AllButTenant).ExecuteDeleteAsync();
            await db.ChannelMessageDocuments.IgnoreQueryFilters(QueryFilters.AllButTenant).ExecuteDeleteAsync();
            await db.ChannelMessageEdits.IgnoreQueryFilters(QueryFilters.AllButTenant).ExecuteDeleteAsync();
            await db.ChannelGroups.IgnoreQueryFilters(QueryFilters.AllButTenant).ExecuteDeleteAsync();
            await db.ChannelMessages.IgnoreQueryFilters(QueryFilters.AllButTenant).ExecuteDeleteAsync();
            await db.ChannelMembers.IgnoreQueryFilters(QueryFilters.AllButTenant).ExecuteDeleteAsync();
            counts["channels"] = await db.Channels.IgnoreQueryFilters(QueryFilters.AllButTenant).ExecuteDeleteAsync();
            await db.DocumentSharedWith.IgnoreQueryFilters(QueryFilters.AllButTenant).ExecuteDeleteAsync();
            await db.Users.ExecuteUpdateAsync(s => s
                .SetProperty(u => u.PhotoDocumentId, (int?)null)
                .SetProperty(u => u.HealthDocumentId, (int?)null)
                .SetProperty(u => u.InsuranceDocumentId, (int?)null)
                .SetProperty(u => u.HealthDocumentDate, (DateOnly?)null)
                .SetProperty(u => u.HealthDocumentType, (HealthDocumentType?)null)
                .SetProperty(u => u.HealthFormTypeId, (int?)null));
            counts["documents"] = await db.Documents.IgnoreQueryFilters(QueryFilters.AllButTenant).ExecuteDeleteAsync();
            if (req.RemoveMembers)
            {
                await db.UserRelationships.IgnoreQueryFilters(QueryFilters.AllButTenant).ExecuteDeleteAsync();
                // Members point at each other as primary emergency contacts; clear that before deleting them.
                await db.Users.IgnoreQueryFilters(QueryFilters.AllButTenant).ExecuteUpdateAsync(s => s.SetProperty(u => u.PrimaryContactUserId, (int?)null));
                await db.UserPositions.IgnoreQueryFilters(QueryFilters.AllButTenant).Where(p => p.UserId != myId).ExecuteDeleteAsync();
                await db.UserAwards.IgnoreQueryFilters(QueryFilters.AllButTenant).Where(a => a.UserId != myId).ExecuteDeleteAsync();
                await db.UserRoleAssignments.IgnoreQueryFilters(QueryFilters.AllButTenant).Where(r => r.UserId != myId).ExecuteDeleteAsync();
                // Sign-in tables aren't per unit: only this unit's members (db.Users is limited to the unit).
                await db.UserLogins.Where(l => l.UserId != myId && db.Users.Any(u => u.Id == l.UserId)).ExecuteDeleteAsync();
                await db.UserTokens.Where(t => t.UserId != myId && db.Users.Any(u => u.Id == t.UserId)).ExecuteDeleteAsync();
                await db.UserClaims.Where(c => c.UserId != myId && db.Users.Any(u => u.Id == c.UserId)).ExecuteDeleteAsync();
                await db.Invitations.IgnoreQueryFilters(QueryFilters.AllButTenant).ExecuteDeleteAsync();
                counts["members"] = await db.Users.Where(u => u.Id != myId).ExecuteDeleteAsync();
                await db.SiteSettings.Where(s => s.Key == TestPasswordKey).ExecuteDeleteAsync();
            }
            await audit.LogAsync("SiteReset", detail: string.Join(" ", counts.Select(c => $"{c.Key}={c.Value}")));
            await tx.CommitAsync();
        }

        // Files go last, once nothing points at them. A failure only leaves an orphaned blob behind.
        var failed = 0;
        foreach (var path in files)
        {
            try { await storage.DeleteAsync(path); }
            catch (Exception ex) { failed++; log.LogWarning(ex, "Site reset: couldn't delete stored file {Path}", path); }
        }
        return Ok(new { counts, filesDeleted = files.Count - failed, filesFailed = failed });
    }

    // ───────────── Delete site (multi-unit deployments) ─────────────

    /// <summary>Confirm: the unit's address (slug), typed by the System Manager.</summary>
    public record DeleteSiteRequest(string? Confirm);

    /// <summary>
    /// Permanently deletes this unit: every member (the System Manager too), all content, settings and stored files,
    /// and the unit itself; its address becomes free. Only for units hosted on a multi-unit site: the System Admin unit
    /// (and a single-unit site's one unit) runs the site, so it can be reset but not deleted. The same confirmation as a
    /// reset (X-Reauth; never while emulating), plus the unit's address typed in Confirm. Recorded in the System Admin
    /// unit's audit log, since this unit's own log goes with it.
    /// </summary>
    [HttpPost("delete-site")]
    public async Task<IActionResult> DeleteSite([FromBody] DeleteSiteRequest req, [FromServices] Reauth reauth, [FromServices] UnitDeletion deletion,
        [FromServices] OrgDirectory orgs)
    {
        if (!IsSm) return Forbidden();
        var unit = Tenant.Require;
        if (!settings.MultiUnit || unit.IsSystemAdmin)
            return Problem400("This unit runs the site, so it can't be deleted. Reset it instead.");
        if (!string.Equals(req.Confirm?.Trim(), unit.Slug, StringComparison.OrdinalIgnoreCase))
            return Problem400($"Type the unit's address, {unit.Slug}, to confirm.");
        var me = await users.FindByIdAsync(Me.Id.ToString());
        if (me == null) return Forbidden();
        if (reauth.Check(Request) is { } refused)
        {
            await audit.LogAsync("SiteDeleteDenied", "User", me.Id, "identity not confirmed");
            return refused;
        }
        var r = await deletion.DeleteAsync(unit.Id);
        log.LogWarning("Unit {Id} ({Slug}, {Name}) deleted by {User} ({Email}): {Rows} rows, {Files} files ({Failed} not deleted)",
            unit.Id, unit.Slug, unit.Name, me.DisplayName, me.Email, r.Rows, r.Files, r.FilesFailed);
        if (orgs.SystemAdmin is { } root)
        {
            db.AuditLogs.Add(new AuditLog
            {
                OrganizationId = root.Id, Action = "UnitDeleted", EntityType = "Organization", EntityId = unit.Id,
                Detail = $"{unit.Name} ({unit.Slug}) deleted by its System Manager {me.DisplayName} ({me.Email}): {r.Rows} rows, {r.Files} files",
                IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString(),
            });
            await db.SaveChangesAsync();
        }
        return Ok(new { rows = r.Rows, files = r.Files, filesFailed = r.FilesFailed });
    }

    // ───────────── Unit type files (the site's operator) ─────────────

    /// <summary>
    /// The System Admin unit's (or a single-unit site's) System Managers: makes the unit type files, icons and lists in
    /// storage ("config/unit-types/") match the ones that come with ScoutPages, then reads the types again. Every file it
    /// replaces is backed up first; the site's own types, images and lists are left alone. Units keep the ranks,
    /// positions and icons they already have.
    /// </summary>
    [HttpPost("unit-types/refresh")]
    public async Task<IActionResult> RefreshUnitTypes([FromServices] IBlobStore blobs)
    {
        if (!IsSiteOperator) return Forbidden();
        var r = await UnitTypes.RefreshFromBundledAsync(blobs, log);
        await audit.LogAsync("UnitTypesRefreshed", detail: $"types={r.Types} icons={r.Icons} lists={r.Lists} unchanged={r.Unchanged} backup={r.Backup ?? "none"}");
        return Ok(new { types = r.Types, icons = r.Icons, lists = r.Lists, unchanged = r.Unchanged, backup = r.Backup });
    }
}
