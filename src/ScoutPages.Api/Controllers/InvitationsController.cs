using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using ScoutPages.Api.Services;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Enums;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Controllers;

/// <summary>
/// Any approved member can invite someone by email. Invitations from a User Manager or System Manager approve the
/// new account on sign-up; others leave it waiting for a User Manager like a normal registration.
/// </summary>
[Authorize, Route("api/invitations")]
public class InvitationsController(AppDbContext db, Notifier notifier, BrandingStore branding, Audit audit, ContactInvitations contacts,
    InvitationTokens tokens, IMemoryCache cache) : ApiControllerBase
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(14);
    /// <summary>Open invitations a member without a managing role may have at once (stops the form being used for spam).</summary>
    private const int MaxOpenPerMember = 20;

    private bool IsManager => Me.Has(SystemRoles.UserManager) || Me.Has(SystemRoles.SystemManager);
    /// <summary>Managers and Youth Protection Officers see everyone's invitations (YPOs can only look).</summary>
    private bool SeesAll => IsManager || (Me.IsApproved && Me.Has(SystemRoles.YouthProtectionOfficer));

    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public static string NewToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');

    public static string LinkPath(string token) => "/register?invite=" + Uri.EscapeDataString(token);

    /// <param name="UserType">The new member's type: the same as yours or less (see UserTypeNames.Rank). Fixed at sign-up.</param>
    public record InviteRequest(string? Email, string? DisplayName, string? Message, UserType? UserType = null);

    /// <summary>The 400/403 when the type isn't one an invitation from this member can be for, else null.</summary>
    private IActionResult? TypeProblem(UserType? type)
    {
        if (type is not { } t || !UserTypeNames.IsSingle(t)) return Problem400("Choose the new member's type.");
        if (UserTypeNames.Rank(t) > UserTypeNames.Rank(Me.Type))
            return Forbidden($"You can invite members of your own type ({UserTypeNames.Of(Me.Type)}) or less, not {UserTypeNames.WithArticle(t)}.");
        return null;
    }

    /// <summary>
    /// Emails an invitation (approved members). Returns the link too, in case email isn't set up: the shared form (see
    /// InvitationTokens), so signing up with it doesn't confirm the address.
    /// </summary>
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] InviteRequest req)
    {
        var email = req.Email?.Trim() ?? "";
        if (!MailAddress.TryCreate(email, out var parsed) || parsed.Address != email) return Problem400("Enter a valid email address.");
        if (TypeProblem(req.UserType) is { } typeProblem) return typeProblem;
        var normalized = email.ToUpperInvariant();
        if (await db.Users.Where(u => u.NormalizedEmail == normalized && !u.IsDeleted).Select(u => (bool?)u.IsContactOnly).FirstOrDefaultAsync() is { } contactOnly)
            return Problem400(contactOnly ? $"{email} is an emergency contact who hasn't claimed their account yet. Resend their invitation from the list below."
                : $"{email} already has an account.");
        if (!IsManager && await db.Invitations.CountAsync(i => i.InvitedByUserId == Me.Id && i.AcceptedAt == null && i.ExpiresAt > DateTime.UtcNow) >= MaxOpenPerMember)
            return Problem400($"You have {MaxOpenPerMember} open invitations. Revoke some or wait for them to be used.");

        var (invite, token) = await InviteAsync(email, req.DisplayName, req.Message, req.UserType!.Value);
        return Ok(new { invite.Id, link = LinkPath(tokens.SharedLink(token)) });
    }

    /// <summary>Saves and emails one invitation (checks done by the caller).</summary>
    private async Task<(Invitation Invite, string Token)> InviteAsync(string email, string? displayName, string? message, UserType type)
    {
        var invite = new Invitation
        {
            Email = email, DisplayName = string.IsNullOrWhiteSpace(displayName) ? null : displayName.Trim(),
            InvitedByUserId = Me.Id, AutoApprove = IsManager, ExpiresAt = DateTime.UtcNow.Add(Lifetime), UserType = type,
        };
        var token = tokens.Issue(invite);
        db.Invitations.Add(invite);
        await db.SaveChangesAsync();
        await audit.LogAsync("InvitationSent", "Invitation", invite.Id, $"{email} type={type} autoApprove={invite.AutoApprove}");
        await SendAsync(invite, token, message);
        return (invite, token);
    }

    public const int MaxImportRows = 500;
    public const long MaxImportBytes = 1024 * 1024;

    /// <summary>One row of a CSV import: Line is the row's line in the file (1 = first); Status is "invite" (checked
    /// only), "sent", or "skip" (with Reason).</summary>
    public record ImportRow(int Line, string Email, string? Name, string Status, string? Reason = null);

    /// <summary>
    /// User Manager or System Manager: invites everyone in a CSV file. Columns: email and (optional) name, found by a
    /// header row ("email", "name" / "display name" / "first name" + "last name"), else the first two columns. With
    /// send=false it only checks the rows (who would be invited, who is skipped and why); send=true invites them. The
    /// note goes in every email. Everyone in the file is invited as userType (the same as yours or less). Skipped: invalid
    /// addresses, members who already have an account, open invitations, and repeats in the file.
    /// </summary>
    [HttpPost("import"), RequestSizeLimit(MaxImportBytes + 64 * 1024)]
    public async Task<IActionResult> Import(IFormFile file, [FromForm] string? message, [FromForm] UserType? userType, [FromQuery] bool send = false)
    {
        if (!IsManager) return Forbidden("Only User Managers and System Managers can invite from a file.");
        if (TypeProblem(userType) is { } typeProblem) return typeProblem;
        if (file == null || file.Length == 0) return Problem400("Choose a CSV file.");
        if (file.Length > MaxImportBytes) return Problem400("The file must be 1 MB or less.");
        if (message?.Trim().Length > 500) return Problem400("The note can be at most 500 characters.");
        string text;
        using (var reader = new StreamReader(file.OpenReadStream(), Encoding.UTF8, detectEncodingFromByteOrderMarks: true)) text = await reader.ReadToEndAsync();
        var rows = CsvReader.Parse(text);
        if (rows.Count == 0) return Problem400("The file is empty.");

        // A header row names the columns; otherwise email is first and name second.
        static string Norm(string h) => new string(h.Trim().ToLowerInvariant().Where(char.IsLetter).ToArray());
        var header = rows[0].Select(Norm).ToList();
        int emailCol = 0, nameCol = 1, firstCol = -1, lastCol = -1, start = 0;
        if (header.Any(h => h is "email" or "emailaddress" or "email1"))
        {
            start = 1;
            emailCol = header.FindIndex(h => h is "email" or "emailaddress" or "email1");
            nameCol = header.FindIndex(h => h is "name" or "displayname" or "fullname");
            firstCol = header.FindIndex(h => h is "firstname" or "first" or "givenname");
            lastCol = header.FindIndex(h => h is "lastname" or "last" or "surname" or "familyname");
        }
        if (rows.Count - start > MaxImportRows) return Problem400($"A file can have at most {MaxImportRows} people. Split it into smaller files.");

        string Cell(string[] r, int i) => i >= 0 && i < r.Length ? r[i].Trim() : "";
        var existing = (await db.Users.Where(u => !u.IsDeleted && u.NormalizedEmail != null).Select(u => u.NormalizedEmail!).ToListAsync()).ToHashSet();
        var now = DateTime.UtcNow;
        var open = (await db.Invitations.Where(i => i.AcceptedAt == null && i.ExpiresAt > now).Select(i => i.Email).ToListAsync())
            .Select(e => e.ToUpperInvariant()).ToHashSet();
        var seen = new HashSet<string>();
        var result = new List<ImportRow>();
        for (var n = start; n < rows.Count; n++)
        {
            var r = rows[n];
            var email = Cell(r, emailCol);
            var name = Cell(r, nameCol);
            if (name.Length == 0 && (firstCol >= 0 || lastCol >= 0)) name = $"{Cell(r, firstCol)} {Cell(r, lastCol)}".Trim();
            if (name.Length > 200) name = name[..200];
            var line = n + 1;
            if (email.Length == 0 && r.All(c => string.IsNullOrWhiteSpace(c))) continue;
            string? reason =
                !MailAddress.TryCreate(email, out var parsed) || parsed.Address != email ? "Not a valid email address"
                : !seen.Add(email.ToUpperInvariant()) ? "Listed earlier in the file"
                : existing.Contains(email.ToUpperInvariant()) ? "Already has an account"
                : open.Contains(email.ToUpperInvariant()) ? "Already has an open invitation (resend it from the list)"
                : null;
            if (reason != null) { result.Add(new(line, email, name.Length == 0 ? null : name, "skip", reason)); continue; }
            if (!send) { result.Add(new(line, email, name.Length == 0 ? null : name, "invite")); continue; }
            await InviteAsync(email, name, message, userType!.Value);
            result.Add(new(line, email, name.Length == 0 ? null : name, "sent"));
        }
        if (send) await audit.LogAsync("InvitationsImported", detail: $"{file.FileName}: sent={result.Count(x => x.Status == "sent")} skipped={result.Count(x => x.Status == "skip")}");
        return Ok(new
        {
            rows = result,
            toInvite = result.Count(x => x.Status == "invite"), sent = result.Count(x => x.Status == "sent"), skipped = result.Count(x => x.Status == "skip"),
        });
    }

    private async Task SendAsync(Invitation invite, string token, string? message)
    {
        var unitAutoApprove = invite.UserType is { } type && Registration.AutoApprovable(type) && await Registration.AutoApproveAsync(db);
        var site = branding.Current.SiteName;
        var body = $"{Me.User!.DisplayName} invited you to join {site}"
                   + (invite.UserType is { } t ? $" as {UserTypeNames.WithArticle(t)}." : ".")
                   + (string.IsNullOrWhiteSpace(message) ? "" : $"\n\n\"{message.Trim()}\"")
                   + (invite.AutoApprove || unitAutoApprove ? "\n\nYour account will be ready to use as soon as you sign up."
                       : "\n\nAfter you sign up, a User Manager will approve your account.")
                   + $"\n\nThe link works for {invite.Email} and expires on {invite.ExpiresAt:MMMM d, yyyy}.";
        notifier.Send([invite.Email], $"You're invited to {site}", body, LinkPath(token), account: true);
    }

    /// <summary>Whether the unit approves everyone who registers (so every invitation's sign-up is approved).</summary>
    [HttpGet("settings")]
    public async Task<IActionResult> Settings() => Ok(new { unitAutoApprove = await Registration.AutoApproveAsync(db) });

    /// <summary>Managers and Youth Protection Officers see every invitation; other members see their own.</summary>
    [HttpGet]
    public async Task<IActionResult> List()
    {
        var now = DateTime.UtcNow;
        var q = db.Invitations.AsNoTracking();
        if (!SeesAll) q = q.Where(i => i.InvitedByUserId == Me.Id);
        var manager = IsManager;
        return Ok(await q.OrderByDescending(i => i.CreatedAt).Take(200).Select(i => new
        {
            i.Id, i.Email, i.DisplayName, i.AutoApprove, i.UserType, i.CreatedAt, i.ExpiresAt, i.AcceptedAt, i.AcceptedUserId,
            // An emergency contact's invitation: signing up claims the contact's account.
            isContactClaim = i.ClaimUserId != null,
            invitedBy = i.InvitedBy.DisplayName, mine = i.InvitedByUserId == Me.Id,
            canManage = manager || i.InvitedByUserId == Me.Id,
            // The link can be copied again (see Link): open, and sent since the token has been kept.
            canCopyLink = (manager || i.InvitedByUserId == Me.Id) && i.AcceptedAt == null && i.ExpiresAt > now && i.TokenProtected != null,
            status = i.AcceptedAt != null ? "Accepted" : i.ExpiresAt <= now ? "Expired" : "Open",
        }).ToListAsync());
    }

    private async Task<(Invitation? Invite, IActionResult? Error)> LoadOwnOpenAsync(int id)
    {
        var invite = await db.Invitations.FirstOrDefaultAsync(i => i.Id == id);
        if (invite == null) return (null, NotFound());
        if (invite.InvitedByUserId != Me.Id && !IsManager) return (null, Forbidden());
        if (invite.AcceptedAt != null) return (null, Problem400("This invitation has already been used."));
        return (invite, null);
    }

    /// <summary>Emails a fresh link (the old one stops working) and restarts the expiry. At most once every 2 minutes.</summary>
    [HttpPost("{id:int}/resend")]
    public async Task<IActionResult> Resend(int id)
    {
        var (invite, error) = await LoadOwnOpenAsync(id);
        if (error != null) return error;
        // Not a way to flood someone's inbox.
        var throttle = $"invite-resend:{invite!.Id}";
        if (cache.TryGetValue(throttle, out _)) return Problem400("This invitation was just sent. Wait a couple of minutes before sending it again.");
        cache.Set(throttle, true, TimeSpan.FromMinutes(2));
        var token = tokens.Issue(invite!);
        invite!.ExpiresAt = DateTime.UtcNow.Add(Lifetime);
        await db.SaveChangesAsync();
        await audit.LogAsync("InvitationResent", "Invitation", id, invite.Email);
        if (invite.ClaimUserId != null)
            await contacts.EmailAsync(invite, token, await db.Users.Where(u => u.Id == invite.InvitedByUserId).Select(u => u.DisplayName).FirstAsync());
        else await SendAsync(invite, token, null);
        return Ok(new { invite.Id, link = LinkPath(tokens.SharedLink(token)) });
    }

    /// <summary>
    /// The link of an open invitation, to copy and share another way (text message, chat): whoever sent it, or a User or
    /// System Manager. It still only works for that address, but it isn't the emailed link (see InvitationTokens): signing
    /// up with it doesn't confirm the address, and an emergency contact's account can only be claimed from the email.
    /// </summary>
    [HttpGet("{id:int}/link")]
    public async Task<IActionResult> Link(int id)
    {
        var (invite, error) = await LoadOwnOpenAsync(id);
        if (error != null) return error;
        if (invite!.ExpiresAt <= DateTime.UtcNow) return Problem400("This invitation has expired. Resend it for a new link.");
        if (tokens.Reveal(invite) is not { } token)
            return Problem400("This invitation's link can't be shown (it was sent before links were kept). Resend it for a new link.");
        await audit.LogAsync("InvitationLinkCopied", "Invitation", id, invite.Email);
        return Ok(new { invite.Id, link = LinkPath(tokens.SharedLink(token)) });
    }

    /// <summary>Cancels an open invitation: the inviter or a manager.</summary>
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Revoke(int id)
    {
        var (invite, error) = await LoadOwnOpenAsync(id);
        if (error != null) return error;
        db.Invitations.Remove(invite!); // soft delete: the link stops working
        await db.SaveChangesAsync();
        await audit.LogAsync("InvitationRevoked", "Invitation", id, invite!.Email);
        return NoContent();
    }

    /// <summary>
    /// Public: the sign-up page shows who sent the invitation. For an emergency contact's invitation (claim: true), also
    /// their name and whose emergency contact they are, to fill in the form. Not their phone: anyone holding the link sees
    /// this. sharedLink: the link was copied by whoever sent it, not the emailed one (see InvitationTokens).
    /// </summary>
    [AllowAnonymous, HttpGet("lookup")]
    public async Task<IActionResult> Lookup([FromQuery] string token)
    {
        var (raw, sharedLink) = tokens.Open(token);
        var hash = Hash(raw);
        var invite = await db.Invitations.AsNoTracking()
            .Where(i => i.TokenHash == hash && i.AcceptedAt == null && i.ExpiresAt > DateTime.UtcNow)
            .Select(i => new { i.Email, i.DisplayName, i.AutoApprove, i.UserType, invitedBy = i.InvitedBy.DisplayName, i.ExpiresAt, i.ClaimUserId })
            .FirstOrDefaultAsync();
        if (invite == null) return NotFound(new { error = "This invitation link is invalid or has expired. Ask for a new one." });
        var contact = invite.ClaimUserId == null ? null : await db.Users.AsNoTracking()
            .Where(u => u.Id == invite.ClaimUserId && u.IsContactOnly).Select(u => new { u.Id, u.DisplayName, u.UserName, u.UserType }).FirstOrDefaultAsync();
        // The type the account will have: the invitation's, or a claimed contact account's own (see AuthController.Register).
        UserType? userType = invite.UserType ?? (contact != null && UserTypeNames.IsSingle(contact.UserType) ? (UserType?)contact.UserType : null);
        var autoApprove = invite.AutoApprove || (userType is not { } ut || Registration.AutoApprovable(ut)) && await Registration.AutoApproveAsync(db);
        var contactFor = contact == null ? [] : await db.UserRelationships.AsNoTracking()
            .Where(r => r.RelatedUserId == contact.Id && r.Type == RelationshipType.EmergencyContact).Select(r => r.User.DisplayName).ToListAsync();
        return Ok(new
        {
            invite.Email, DisplayName = contact?.DisplayName ?? invite.DisplayName, AutoApprove = autoApprove, invite.invitedBy, invite.ExpiresAt,
            claim = contact != null, userName = contact?.UserName, contactFor, sharedLink, userType,
        });
    }
}
