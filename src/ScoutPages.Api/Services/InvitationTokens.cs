using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using ScoutPages.Api.Controllers;
using ScoutPages.Core.Entities;

namespace ScoutPages.Api.Services;

/// <summary>
/// An invitation link's token. Sign-up finds the invitation by the token's hash (Invitation.TokenHash); the token itself is
/// also kept encrypted with the server's Data Protection keys (Invitation.TokenProtected), so whoever sent it can copy the
/// link again from the invitation list.
/// <para>
/// Only the email carries the token itself. The link shown to whoever sent the invitation (to copy and share another
/// way) is the token wrapped with the server's keys (SharedLink), which they can't unwrap: it works the same for signing
/// up, but sign-up can tell it wasn't the emailed link, so it doesn't prove the invited address is the new member's
/// (and can't claim an emergency contact's account). Otherwise whoever sent it could sign up as the invited address.
/// </para>
/// </summary>
public class InvitationTokens(IDataProtectionProvider dp)
{
    private readonly IDataProtector protector = dp.CreateProtector("ScoutPages.Invitations.Token");
    private readonly IDataProtector shared = dp.CreateProtector("ScoutPages.Invitations.Shared");
    /// <summary>Starts a shared link's token. Never in an emailed token (URL-safe base64 has no "~").</summary>
    private const string SharedPrefix = "~";

    /// <summary>The token to show whoever sent the invitation, for copying (see the class summary).</summary>
    public string SharedLink(string token) => SharedPrefix + shared.Protect(token);

    /// <summary>
    /// The emailed token in an invitation link (sign-up finds the invitation by its hash), and whether the link was the
    /// shared one (shown to the sender) rather than the one emailed to the invited address. A damaged shared link gives a
    /// token that matches no invitation.
    /// </summary>
    public (string Token, bool Shared) Open(string? value)
    {
        if (value == null || !value.StartsWith(SharedPrefix, StringComparison.Ordinal)) return (value ?? "", false);
        try { return (shared.Unprotect(value[SharedPrefix.Length..]), true); }
        catch (CryptographicException) { return ("", true); }
    }

    /// <summary>Gives the invitation a new token (any earlier link stops working) and returns it.</summary>
    public string Issue(Invitation invite)
    {
        var token = InvitationsController.NewToken();
        invite.TokenHash = InvitationsController.Hash(token);
        invite.TokenProtected = protector.Protect(token);
        return token;
    }

    /// <summary>
    /// The invitation's current token, or null when it can't be had: sent before tokens were kept, or the server's keys
    /// have changed since (resending gives it a new one).
    /// </summary>
    public string? Reveal(Invitation invite)
    {
        if (string.IsNullOrEmpty(invite.TokenProtected)) return null;
        try
        {
            var token = protector.Unprotect(invite.TokenProtected);
            return InvitationsController.Hash(token) == invite.TokenHash ? token : null;
        }
        catch (CryptographicException) { return null; }
    }
}
