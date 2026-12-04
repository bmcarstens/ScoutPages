using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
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
public class InvitationsController(AppDbContext db, Notifier notifier, BrandingStore branding, Audit audit) : ApiControllerBase
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(14);
    /// <summary>Open invitations a member without a managing role may have at once (stops the form being used for spam).</summary>
    private const int MaxOpenPerMember = 20;

    private bool IsManager => Me.Has(SystemRoles.UserManager) || Me.Has(SystemRoles.SystemManager);

    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static string NewToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');

    private static string LinkPath(string token) => "/register?invite=" + Uri.EscapeDataString(token);

    public record InviteRequest(string? Email, string? DisplayName, string? Message);

    /// <summary>Emails an invitation (approved members). Returns the link too, in case email isn't set up.</summary>
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] InviteRequest req)
    {
        var email = req.Email?.Trim() ?? "";
        if (!MailAddress.TryCreate(email, out var parsed) || parsed.Address != email) return Problem400("Enter a valid email address.");
        var normalized = email.ToUpperInvariant();
        if (await db.Users.AnyAsync(u => u.NormalizedEmail == normalized && !u.IsDeleted)) return Problem400($"{email} already has an account.");
        if (!IsManager && await db.Invitations.CountAsync(i => i.InvitedByUserId == Me.Id && i.AcceptedAt == null && i.ExpiresAt > DateTime.UtcNow) >= MaxOpenPerMember)
            return Problem400($"You have {MaxOpenPerMember} open invitations. Revoke some or wait for them to be used.");

        var token = NewToken();
        var invite = new Invitation
        {
            Email = email, DisplayName = string.IsNullOrWhiteSpace(req.DisplayName) ? null : req.DisplayName.Trim(),
            TokenHash = Hash(token), InvitedByUserId = Me.Id, AutoApprove = IsManager, ExpiresAt = DateTime.UtcNow.Add(Lifetime),
        };
        db.Invitations.Add(invite);
        await db.SaveChangesAsync();
        await audit.LogAsync("InvitationSent", "Invitation", invite.Id, $"{email} autoApprove={invite.AutoApprove}");
        Send(invite, token, req.Message);
        return Ok(new { invite.Id, link = LinkPath(token) });
    }

    private void Send(Invitation invite, string token, string? message)
    {
        var site = branding.Current.SiteName;
        var body = $"{Me.User!.DisplayName} invited you to join {site}."
                   + (string.IsNullOrWhiteSpace(message) ? "" : $"\n\n\"{message.Trim()}\"")
                   + (invite.AutoApprove ? "\n\nYour account will be ready to use as soon as you sign up."
                       : "\n\nAfter you sign up, a User Manager will approve your account.")
                   + $"\n\nThe link works for {invite.Email} and expires on {invite.ExpiresAt:MMMM d, yyyy}.";
        notifier.Send([invite.Email], $"You're invited to {site}", body, LinkPath(token));
    }

    /// <summary>Managers see every invitation; other members see their own.</summary>
    [HttpGet]
    public async Task<IActionResult> List()
    {
        var now = DateTime.UtcNow;
        var q = db.Invitations.AsNoTracking();
        if (!IsManager) q = q.Where(i => i.InvitedByUserId == Me.Id);
        return Ok(await q.OrderByDescending(i => i.CreatedAt).Take(200).Select(i => new
        {
            i.Id, i.Email, i.DisplayName, i.AutoApprove, i.CreatedAt, i.ExpiresAt, i.AcceptedAt, i.AcceptedUserId,
            invitedBy = i.InvitedBy.DisplayName, mine = i.InvitedByUserId == Me.Id,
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

    /// <summary>Emails a fresh link (the old one stops working) and restarts the expiry.</summary>
    [HttpPost("{id:int}/resend")]
    public async Task<IActionResult> Resend(int id)
    {
        var (invite, error) = await LoadOwnOpenAsync(id);
        if (error != null) return error;
        var token = NewToken();
        invite!.TokenHash = Hash(token);
        invite.ExpiresAt = DateTime.UtcNow.Add(Lifetime);
        await db.SaveChangesAsync();
        await audit.LogAsync("InvitationResent", "Invitation", id, invite.Email);
        Send(invite, token, null);
        return Ok(new { invite.Id, link = LinkPath(token) });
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

    /// <summary>Public: the sign-up page shows who sent the invitation.</summary>
    [AllowAnonymous, HttpGet("lookup")]
    public async Task<IActionResult> Lookup([FromQuery] string token)
    {
        var hash = Hash(token ?? "");
        var invite = await db.Invitations.AsNoTracking()
            .Where(i => i.TokenHash == hash && i.AcceptedAt == null && i.ExpiresAt > DateTime.UtcNow)
            .Select(i => new { i.Email, i.DisplayName, i.AutoApprove, invitedBy = i.InvitedBy.DisplayName, i.ExpiresAt })
            .FirstOrDefaultAsync();
        return invite == null ? NotFound(new { error = "This invitation link is invalid or has expired. Ask for a new one." }) : Ok(invite);
    }
}
