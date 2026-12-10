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
/// its logo and name, Youth Protection footer, its colors) to the whole unit, a patrol or den, chosen member types, a
/// channel's members, or members chosen by name.
/// Every email sent is kept (SentEmail): its sender and the unit's Youth Protection Officers can read it.
/// </summary>
[Authorize, Route("api/email")]
public class EmailController(AppDbContext db, Notifier notifier, EmailTemplates templates, MemberEmails memberEmails, Audit audit) : ApiControllerBase
{
    public const int MaxSubject = 200, MaxBody = 20000;

    /// <param name="Subject">The subject (the unit's name is put in front).</param>
    /// <param name="Body">The message, in Markdown (sent as is for the plain-text part of the email).</param>
    /// <param name="GroupId">The patrol or den (a Unit row), for Target "group".</param>
    /// <param name="Target">"unit" (everyone), "group" (a patrol or den: GroupId), "types" (member types: UserTypes),
    /// "channel" (a channel's members: ChannelId) or "people" (members chosen by name: UserIds).</param>
    /// <param name="UserTypes">Member types (UserType flags), for Target "types".</param>
    /// <param name="CopyMe">Also send to the sender.</param>
    /// <param name="ChannelId">The channel, for Target "channel" (one you're in; Youth Protection Officers: any).</param>
    /// <param name="UserIds">The members, for Target "people".</param>
    public record EmailRequest(string? Subject, string? Body, string? Target, int? GroupId, int UserTypes, bool CopyMe = true,
        int? ChannelId = null, int[]? UserIds = null);

    /// <summary>Most members one email can be addressed to by name (more: use a group, member types or the whole unit).</summary>
    public const int MaxPeople = 500;

    /// <summary>User Managers, Content Writers and Event Managers can email members.</summary>
    private bool CanSend => Me.IsApproved && (Me.Has(SystemRoles.UserManager) || Me.Has(SystemRoles.ContentWriter) || Me.Has(SystemRoles.EventManager));

    /// <summary>Youth Protection Officers read every member's sent email.</summary>
    private bool IsYpo => Me.IsApproved && Me.Has(SystemRoles.YouthProtectionOfficer);

    /// <summary>Whether you can send email to members, and whether you can read everyone's sent email (Youth Protection Officer).</summary>
    [HttpGet("can-send")]
    public IActionResult CanSendEmail() => Ok(new { canSend = CanSend, canReadAll = IsYpo });

    /// <summary>
    /// The channels you can email: the ones you're in, as on Messages (a Youth Protection Officer: every channel), with
    /// how many members each has.
    /// </summary>
    [HttpGet("channels")]
    public async Task<IActionResult> Channels()
    {
        if (!CanSend) return Forbidden();
        var me = Me.Id;
        var q = db.Channels.AsNoTracking();
        if (!IsYpo) q = q.Where(c => c.Members.Any(m => m.UserId == me));
        return Ok(await q.OrderBy(c => c.Name)
            .Select(c => new { c.Id, c.Name, members = c.Members.Count(m => m.User.IsActive && m.User.ApprovedAt != null) }).ToListAsync());
    }

    /// <summary>Who an email would reach, and the email itself as it will look (HTML).</summary>
    [HttpPost("preview")]
    public async Task<IActionResult> Preview([FromBody] EmailRequest req)
    {
        if (!CanSend) return Forbidden();
        if (req.Subject?.Length > MaxSubject || req.Body?.Length > MaxBody)
            return Problem400($"Keep the subject under {MaxSubject} characters and the message under {MaxBody:N0}.");
        var r = await RecipientsAsync(req);
        if (r.Error != null) return Problem400(r.Error);
        var subject = string.IsNullOrWhiteSpace(req.Subject) ? "(no subject)" : req.Subject.Trim();
        var body = string.IsNullOrWhiteSpace(req.Body) ? "Your message appears here." : req.Body.Trim();
        var (html, _) = templates.Render(Tenant.Org, subject, templates.Markdown(Tenant.Org, body), body);
        return Ok(new { recipients = r.Emails.Count, r.Members, r.Guardians, r.YouthLeftOut, audience = r.Description, html });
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
        // Your own sent email stays readable after you lose the roles that let you send it.
        if (!all && !Me.IsApproved) return Forbidden();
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
        var recipients = m.Recipients.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        // Youth Protection: youth members' addresses are for User Managers and Youth Protection Officers; others see the name.
        if (!YouthPrivacy.SeesYouthContact(Me))
        {
            var youth = (await db.Users.AsNoTracking().Where(u => u.UserType == UserType.Scout && u.Email != null).Select(u => u.Email!).ToListAsync())
                .Select(e => e.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            recipients = recipients.Select(r =>
            {
                var lt = r.LastIndexOf('<');
                var address = lt >= 0 && r.EndsWith('>') ? r[(lt + 1)..^1] : r;
                return !youth.Contains(address.Trim()) ? r : lt > 0 ? r[..lt].Trim() + " (youth member: address hidden)" : "Youth member (address hidden)";
            }).ToArray();
        }
        return Ok(new
        {
            m.Id, m.SentAt, m.Subject, m.Audience, m.Body, m.Html, m.RecipientCount, m.SenderUserId, m.sender, m.senderEmail,
            recipients,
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
        var q = db.Users.AsNoTracking();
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
                q = q.OfTypes(types);
                description = string.Join(", ", Enum.GetValues<UserType>().Where(t => t != UserType.None && types.HasFlag(t)).Select(UserTypes.Label));
                break;
            case "channel":
                var channel = req.ChannelId is int cid ? await db.Channels.AsNoTracking().FirstOrDefaultAsync(c => c.Id == cid) : null;
                // Channels are private to their members: you can email one you're in (Youth Protection Officers: any).
                if (channel == null || (!IsYpo && !await db.ChannelMembers.AnyAsync(m => m.ChannelId == channel.Id && m.UserId == Me.Id)))
                    return Fail("Choose a channel you're in.");
                var channelId = channel.Id;
                q = q.Where(u => db.ChannelMembers.Any(m => m.ChannelId == channelId && m.UserId == u.Id));
                description = $"Channel: {channel.Name}";
                break;
            case "people":
                var ids = (req.UserIds ?? []).Distinct().ToList();
                if (ids.Count == 0) return Fail("Choose at least one member.");
                if (ids.Count > MaxPeople) return Fail($"Choose at most {MaxPeople} members (or send to a group, member types or the whole unit).");
                q = q.Where(u => ids.Contains(u.Id));
                var chosen = await q.Where(u => u.IsActive && u.ApprovedAt != null).OrderBy(u => u.DisplayName).Select(u => u.DisplayName).ToListAsync();
                if (chosen.Count == 0) return Fail("Choose at least one member.");
                description = "Members: " + (chosen.Count <= 5 ? string.Join(", ", chosen) : string.Join(", ", chosen.Take(4)) + $" and {chosen.Count - 4} more");
                break;
            default:
                return Fail("Choose who to send to.");
        }

        // Youth Protection rules (guardians copied; in a pack, instead of the Cub Scout): see MemberEmails.
        var members = await MemberEmails.MembersAsync(q);
        if (req.Target?.Trim().ToLowerInvariant() == "people" && await OneToOneWithYouthAsync(members) is { } youthError) return Fail(youthError);
        var people = await memberEmails.ForAsync(members);
        var own = members.Where(m => !string.IsNullOrWhiteSpace(m.Email)).Select(m => m.Email!.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var guardians = people.Count(p => !own.Contains(p.Email));
        if (req.CopyMe && Me.User is { Email: { Length: > 0 } myEmail } me) people.Add(new(myEmail.Trim(), me.DisplayName));
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in people) names.TryAdd(p.Email, p.Name);
        var emails = people.Select(p => p.Email).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var youthLeftOut = Tenant.Org is { } org && !UnitTypes.Get(org.UnitType).YouthEmail ? members.Count(m => m.UserType == UserType.Scout) : 0;
        if (description.Length > 300) description = description[..299] + "…";   // SentEmail.Audience's length
        return new(emails, names, members.Count, guardians, youthLeftOut, description);
    }

    /// <summary>
    /// Youth Protection: members chosen by name may include a youth member only when the email isn't one-to-one with them:
    /// a guardian is copied, or a second registered leader (besides the sender) gets it too. Groups, member types, channels
    /// and the whole unit always reach other adults.
    /// </summary>
    private async Task<string?> OneToOneWithYouthAsync(List<MemberEmails.Member> members)
    {
        var byMember = await memberEmails.ByMemberAsync(members);
        var alone = members.Where(m => m.UserType == UserType.Scout && !string.IsNullOrWhiteSpace(m.Email)
                                       && byMember[m.Id].All(a => string.Equals(a.Email, m.Email!.Trim(), StringComparison.OrdinalIgnoreCase)))
            .Select(m => m.DisplayName).ToList();
        if (alone.Count == 0) return null;
        const UserType leaders = UserType.RegisteredLeader | UserType.ExternalRegisteredLeader;
        if (members.Any(m => m.Id != Me.Id && (m.UserType & leaders) != 0 && !string.IsNullOrWhiteSpace(m.Email))) return null;
        return $"{string.Join(", ", alone)} {(alone.Count == 1 ? "has" : "have")} no guardian to copy. Youth Protection: add another "
               + "registered leader to the email, or ask a User Manager to link a guardian.";
    }

    private static Recipients Fail(string error) => new([], [], 0, 0, 0, "", error);

    private string GroupWord() => Tenant.Org is { } org ? UnitTypes.Get(org.UnitType).Words.Group : "group";
}
