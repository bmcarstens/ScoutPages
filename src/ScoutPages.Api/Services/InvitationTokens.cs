using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using ScoutPages.Api.Controllers;
using ScoutPages.Core.Entities;

namespace ScoutPages.Api.Services;

/// <summary>
/// An invitation link's token. Sign-up finds the invitation by the token's hash (Invitation.TokenHash); the token itself is
/// also kept encrypted with the server's Data Protection keys (Invitation.TokenProtected), so whoever sent it can copy the
/// link again from the invitation list.
/// </summary>
public class InvitationTokens(IDataProtectionProvider dp)
{
    private readonly IDataProtector protector = dp.CreateProtector("ScoutPages.Invitations.Token");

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
