using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ScoutPages.Api.Services;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Enums;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Controllers;

/// <summary>
/// Email to members: the sender writes a subject and message (Markdown), and it goes out in the unit's email template (header with
/// its logo and name, Youth Protection footer, its colors) to the whole unit, a patrol or den, or chosen member types.
/// Every email sent is kept (SentEmail): its sender and the unit's Youth Protection Officers can read it.
/// </summary>
[Authorize, Route("api/email")]
public class EmailController(AppDbContext db, Notifier notifier, EmailTemplates templates, Audit audit) : ApiControllerBase
{
    public const int MaxSubject = 200, MaxBody = 20000;

    /// <param name="Subject">The subject (the unit's name is put in front).</param>
    /// <param name="Body">The message, in Markdown (sent as is for the plain-text part of the email).</param>
    /// <param name="GroupId">The patrol or den (a Unit row), for Target "group".</param>
    /// <param name="Target">"unit" (everyone), "group" (a patrol or den: GroupId) or "types" (member types: UserTypes).</param>
    /// <param name="UserTypes">Member types (UserType flags), for Target "types".</param>
    /// <param name="CopyMe">Also send to the sender.</param>
    public record EmailRequest(string? Subject, string? Body, string? Target, int? GroupId, int UserTypes, bool CopyMe = true);

    /// <summary>Registered leaders, User Managers and System Managers can email members.</summary>
    private bool CanSend => Me.IsApproved && ((Me.Type & (UserType.RegisteredLeader | UserType.ExternalRegisteredLeader)) != 0
                                              || Me.Has(SystemRoles.UserManager) || Me.Has(SystemRoles.SystemManager));

    /// <summary>Youth Protection Officers read every member's sent email.</summary>
    private bool IsYpo => Me.IsApproved && Me.Has(SystemRoles.YouthProtectionOfficer);

    /// <summary>Whether you can send email to members, and whether you can read everyone's sent email (Youth Protection Officer).</summary>
    [HttpGet("can-send")]
    public IActionResult CanSendEmail() => Ok(new { canSend = CanSend, canReadAll = IsYpo });

    /// <summary>Who an email would reach, and the email itself as it will look (HTML).</summary>
    [HttpPost("preview")]
    public async Task<IActionResult> Preview([FromBody] EmailRequest req)
    {
        if (!CanSend) return Forbidden();
        var r = await RecipientsAsync(req);
        if (r.Error != null) return Problem400(r.Error);
        var subject = string.IsNullOrWhiteSpace(req.Subject) ? "(no subject)" : req.Subject.Trim();
        var body = string.IsNullOrWhiteSpace(req.Body) ? "Your message appears here." : req.Body.Trim();
        var (html, _) = templates.Render(Tenant.Org, subject, templates.Markdown(Tenant.Org, body), body);
        return Ok(new { recipients = r.Emails.Count, r.Members, r.Guardians, r.YouthLeftOut, html });
    }

    /// <summary>Sends the email (queued: it goes out in the background).</summary>
    [HttpPost("send")]
    public async Task<IActionResult> Send([FromBody] EmailRequest req)
    {
        if (!CanSend) return Forbidden();
        var subject = req.Subject?.Trim() ?? "";
        var body = req.Body?.Trim() ?? "";
        if (subject.Length == 0 || body.Length == 0) return Problem400("Enter a subject and a message.");
        if (subject.Length > MaxSubject || body.Length > MaxBody)
            return Problem400($"Keep the subject under {MaxSubject} characters and the message under {MaxBody:N0}.");
        var r = await RecipientsAsync(req);
        if (r.Error != null) return Problem400(r.Error);
        if (r.Emails.Count == 0) return Problem400("Nobody with an email address is in that group.");

        var message = notifier.Send(r.Emails, subject, body, markdown: true);
        if (message == null) return Problem400("Nobody with an email address is in that group.");
        // Kept as sent, for the sender and the Youth Protection Officers.
        var log = new SentEmail
        {
            SenderUserId = Me.Id, Audience = r.Description, Subject = subject, Body = body, Html = message.HtmlBody,
            RecipientCount = r.Emails.Count,
            Recipients = string.Join("\n", r.Emails.Select(e => r.Names.TryGetValue(e, out var n) && !string.IsNullOrWhiteSpace(n) ? $"{n} <{e}>" : e)),
        };
        db.SentEmails.Add(log);
        await db.SaveChangesAsync();
        await audit.LogAsync("EmailSent", nameof(SentEmail), log.Id, $"to={r.Description}; recipients={r.Emails.Count}; subject={subject}");
        return Ok(new { sent = r.Emails.Count, id = log.Id });
    }

    /// <summary>
    /// Sent email, newest first: your own, or with all=true every member's (Youth Protection Officers). Optionally
    /// filtered by a word in the subject, message, sender or recipients.
    /// </summary>
    [HttpGet("sent")]
    public async Task<IActionResult> SentList([FromQuery] bool all = false, [FromQuery] string? q = null, [FromQuery] int skip = 0, [FromQuery] int take = 50)
    {
        if (all && !IsYpo) return Forbidden("Only Youth Protection Officers can see everyone's email.");
        if (!all && !CanSend && !IsYpo) return Forbidden();
        var rows = db.SentEmails.AsNoTracking();
        if (!all) { var me = Me.Id; rows = rows.Where(m => m.SenderUserId == me); }
        if (!string.IsNullOrWhiteSpace(q))
        {
            var w = q.Trim();
            rows = rows.Where(m => m.Subject.Contains(w) || m.Body.Contains(w) || m.Recipients.Contains(w) || m.Sender.DisplayName.Contains(w));
        }
        var total = await rows.CountAsync();
        var items = await rows.OrderByDescending(m => m.SentAt).Skip(Math.Max(0, skip)).Take(Math.Clamp(take, 1, 200))
            .Select(m => new { m.Id, m.SentAt, m.Subject, m.Audience, m.RecipientCount, m.SenderUserId, sender = m.Sender.DisplayName })
            .ToListAsync();
        return Ok(new { total, items });
    }

    /// <summary>One sent email as it went out: message, HTML, and every recipient. The sender or a Youth Protection Officer.</summary>
    [HttpGet("sent/{id:int}")]
    public async Task<IActionResult> SentOne(int id)
    {
        var m = await db.SentEmails.AsNoTracking().Where(m => m.Id == id).Select(m => new
        {
            m.Id, m.SentAt, m.Subject, m.Audience, m.Body, m.Html, m.RecipientCount, m.Recipients, m.SenderUserId,
            sender = m.Sender.DisplayName, senderEmail = m.Sender.Email,
        }).FirstOrDefaultAsync();
        if (m == null) return NotFound();
        if (m.SenderUserId != Me.Id && !IsYpo) return Forbidden();
        if (m.SenderUserId != Me.Id) await audit.LogAsync("SentEmailViewed", nameof(SentEmail), m.Id);
        return Ok(new
        {
            m.Id, m.SentAt, m.Subject, m.Audience, m.Body, m.Html, m.RecipientCount, m.SenderUserId, m.sender, m.senderEmail,
            recipients = m.Recipients.Split('\n', StringSplitOptions.RemoveEmptyEntries),
        });
    }

    /// <param name="Emails">Every address it goes to.</param>
    /// <param name="Names">Member names by address, for the sent-email log.</param>
    /// <param name="Members">Members chosen (before guardians are added).</param>
    /// <param name="Guardians">Scouts' guardians copied.</param>
    /// <param name="YouthLeftOut">Cub Scouts not emailed directly (packs: their guardians are).</param>
    /// <param name="Description">The audience in words: "Whole unit", "Patrol: Eagles", "Youth, Unit Adults".</param>
    /// <param name="Error">Why the audience can't be used, if it can't.</param>
    private record Recipients(List<string> Emails, Dictionary<string, string> Names, int Members, int Guardians, int YouthLeftOut,
        string Description, string? Error = null);

    /// <summary>
    /// The chosen members' addresses (approved and active). Youth Protection: Scouts' confirmed guardians are always
    /// copied, and in a pack Cub Scouts themselves aren't emailed (their parents are).
    /// </summary>
    private async Task<Recipients> RecipientsAsync(EmailRequest req)
    {
        var q = db.Users.AsNoTracking().Where(u => u.IsActive && u.ApprovedAt != null);
        string description;
        switch (req.Target?.Trim().ToLowerInvariant())
        {
            case "unit" or null or "":
                description = "Whole unit";
                break;
            case "group":
                var group = req.GroupId is int gid ? await db.Units.AsNoTracking().FirstOrDefaultAsync(g => g.Id == gid) : null;
                if (group == null) return Fail($"Choose a {GroupWord()}.");
                q = q.Where(u => u.UnitId == group.Id);
                description = $"{char.ToUpper(GroupWord()[0])}{GroupWord()[1..]}: {group.Name}";
                break;
            case "types":
                var types = (UserType)req.UserTypes & BrandingStore.AllMemberTypes;
                if (types == UserType.None) return Fail("Choose at least one member type.");
                q = q.Where(u => (u.UserType & types) != 0);
                description = string.Join(", ", Enum.GetValues<UserType>().Where(t => t != UserType.None && types.HasFlag(t)).Select(UserTypes.Label));
                break;
            default:
                return Fail("Choose who to send to.");
        }

        var members = await q.Select(u => new { u.Id, u.Email, u.UserType, u.DisplayName }).ToListAsync();
        var scoutIds = members.Where(m => m.UserType == UserType.Scout).Select(m => m.Id).ToList();
        var guardians = scoutIds.Count == 0 ? [] : await db.UserRelationships.AsNoTracking()
            .Where(r => r.Type == RelationshipType.Guardian && scoutIds.Contains(r.UserId)
                        && r.RelatedUser.IsActive && !r.RelatedUser.IsDeleted && r.RelatedUser.ApprovedAt != null && r.RelatedUser.Email != null)
            .Select(r => new { Email = r.RelatedUser.Email!, r.RelatedUser.DisplayName }).Distinct().ToListAsync();
        var pack = Tenant.Org?.UnitType == OrgType.Pack;
        var people = members.Where(m => !(pack && m.UserType == UserType.Scout)).Select(m => (m.Email, m.DisplayName))
            .Concat(guardians.Select(g => ((string?)g.Email, g.DisplayName)))
            .Concat(req.CopyMe && Me.User is { } me ? [(me.Email, me.DisplayName)] : [])
            .Where(p => !string.IsNullOrWhiteSpace(p.Item1)).Select(p => (Email: p.Item1!.Trim(), Name: p.Item2))
            .ToList();
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in people) names.TryAdd(p.Email, p.Name);
        var emails = people.Select(p => p.Email).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return new(emails, names, members.Count, guardians.Count, pack ? scoutIds.Count : 0, description);
    }

    private static Recipients Fail(string error) => new([], [], 0, 0, 0, "", error);

    private string GroupWord() => Tenant.Org?.UnitType switch { OrgType.Pack => "den", OrgType.Troop => "patrol", _ => "group" };
}
