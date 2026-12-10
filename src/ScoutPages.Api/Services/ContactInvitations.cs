using Microsoft.EntityFrameworkCore;
using ScoutPages.Api.Controllers;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Enums;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Services;

/// <summary>
/// Invitations for emergency contacts a member added from their profile (contact-only accounts, User.IsContactOnly):
/// the email says who listed them, and signing up with its link claims that account. Opening the link proves the address
/// is theirs, so the claimed account's email is confirmed.
/// </summary>
public class ContactInvitations(AppDbContext db, Notifier notifier, BrandingStore branding, Audit audit, InvitationTokens tokens)
{
    /// <summary>Saves and emails a claim invitation for a contact-only account with an email. Returns the link's path.</summary>
    public async Task<string?> SendAsync(User contact, User invitedBy, bool autoApprove)
    {
        if (string.IsNullOrWhiteSpace(contact.Email)) return null;
        var invite = new Invitation
        {
            Email = contact.Email.Trim(), DisplayName = contact.DisplayName,
            InvitedByUserId = invitedBy.Id, AutoApprove = autoApprove, ExpiresAt = DateTime.UtcNow.Add(InvitationsController.Lifetime),
            ClaimUserId = contact.Id,
            // The claimed account keeps the type it was made with (emergency contacts are External Adults); signing up
            // can't change it. A User Manager can change it afterwards.
            UserType = UserTypeNames.IsSingle(contact.UserType) ? contact.UserType : UserType.ExternalAdult,
        };
        var token = tokens.Issue(invite);
        db.Invitations.Add(invite);
        await db.SaveChangesAsync();
        await audit.LogAsync("ContactInvitationSent", "Invitation", invite.Id, $"{invite.Email} contact={contact.Id} autoApprove={autoApprove}");
        await EmailAsync(invite, token, invitedBy.DisplayName);
        return InvitationsController.LinkPath(token);
    }

    /// <summary>Emails a claim invitation (new, or resent with a fresh token).</summary>
    public async Task EmailAsync(Invitation invite, string token, string inviterName)
    {
        var site = branding.Current.SiteName;
        var forNames = await db.UserRelationships.AsNoTracking()
            .Where(r => r.RelatedUserId == invite.ClaimUserId && r.Type == RelationshipType.EmergencyContact)
            .Select(r => r.User.DisplayName).ToListAsync();
        var who = forNames.Count == 0 ? "a member" : string.Join(" and ", forNames);
        var body = $"{inviterName} added you as an emergency contact for {who} on {site}."
                   + "\n\nTo claim your account there, open the link below and choose a username and how you'll sign in. That also confirms this "
                   + "is your email address, so the unit can reach you."
                   + (invite.AutoApprove || (invite.UserType is not { } t || Registration.AutoApprovable(t)) && await Registration.AutoApproveAsync(db) ? "" : " A User Manager approves new accounts before they see members-only pages.")
                   + "\n\nYou don't need an account to stay an emergency contact: if you'd rather not, ignore this email."
                   + $"\n\nThe link works for {invite.Email} and expires on {invite.ExpiresAt:MMMM d, yyyy}.";
        notifier.Send([invite.Email], $"You're an emergency contact on {site}", body, InvitationsController.LinkPath(token),
            actionLabel: "Claim my account", account: true);
    }
}
