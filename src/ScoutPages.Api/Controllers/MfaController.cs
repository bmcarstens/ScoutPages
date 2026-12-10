using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using ScoutPages.Api.Services;
using ScoutPages.Core.Entities;

namespace ScoutPages.Api.Controllers;

/// <summary>
/// Your own two-step verification (MFA) for email-and-password sign-in: set it up with an authenticator app or email
/// codes, get new recovery codes, or turn it off. Turning it on or off ends your other sessions, so those answers carry
/// a new token for this one. Not while emulating someone. Wrong codes count toward the account's lockout, as at sign-in,
/// so a stolen session can't guess its way to new recovery codes or turn two-step verification off.
/// </summary>
[Authorize, Route("api/auth/mfa")]
public class MfaController(UserManager<User> users, MfaService mfa, TokenService tokens, Audit audit, SignInAttempts attempts) : ApiControllerBase
{
    private async Task<User?> MeAsync() => Me.EmulatedBy != null ? null : await users.FindByIdAsync(Me.Id.ToString());

    /// <summary>
    /// Checks a code (counting a wrong one toward the lockout): null when right, else the 400 to answer (not 401, which
    /// would sign the member out of the web app).
    /// </summary>
    private async Task<IActionResult?> CheckCodeAsync(User u, string? code, bool recovery, string? method, string wrong)
    {
        if (await attempts.IsLockedOutAsync(u)) return Problem400("Too many wrong codes. Try again later.");
        if (!await mfa.VerifyAsync(u, code, recovery, method))
        {
            await attempts.FailedAsync(u);
            await audit.LogAsync("MfaCodeFailed", "User", u.Id);
            return Problem400(wrong);
        }
        await attempts.SucceededAsync(u);
        return null;
    }

    public record CodeRequest(string? Code, bool Recovery = false);

    /// <summary>Whether it's on, how, and how many recovery codes are left.</summary>
    [HttpGet]
    public async Task<IActionResult> Status()
    {
        var u = await users.FindByIdAsync(Me.Id.ToString());
        if (u == null) return NotFound();
        var on = MfaService.Required(u);
        return Ok(new
        {
            enabled = on, method = on ? u.MfaMethod : null, recoveryCodesLeft = on ? await users.CountRecoveryCodesAsync(u) : 0,
            hasPassword = await users.HasPasswordAsync(u), sentTo = MfaService.Mask(u.Email), canChange = Me.EmulatedBy == null,
        });
    }

    /// <summary>Authenticator app, step 1: a new key and its QR code address (otpauth://).</summary>
    [HttpPost("authenticator/start")]
    public async Task<IActionResult> StartAuthenticator()
    {
        if (await MeAsync() is not { } u) return Forbidden("You can't change two-step verification while emulating someone.");
        if (MfaService.Required(u)) return Problem400("Two-step verification is already on. Turn it off first to change how it works.");
        var (key, uri) = await mfa.NewAuthenticatorKeyAsync(u);
        return Ok(new { key, uri, token = tokens.Create(u) });
    }

    /// <summary>Authenticator app, step 2: the app's current code turns it on; the answer has the recovery codes.</summary>
    [HttpPost("authenticator/confirm")]
    public async Task<IActionResult> ConfirmAuthenticator([FromBody] CodeRequest req)
    {
        if (await MeAsync() is not { } u) return Forbidden("You can't change two-step verification while emulating someone.");
        if (MfaService.Required(u)) return Problem400("Two-step verification is already on.");
        if (await CheckCodeAsync(u, req.Code, false, MfaService.Authenticator, "That code isn't right. Check the app's clock and enter the code it shows now.") is { } wrong)
            return wrong;
        var codes = await mfa.EnableAsync(u, MfaService.Authenticator);
        await audit.LogAsync("MfaEnabled", "User", u.Id, "authenticator app");
        return Ok(new { recoveryCodes = codes, token = tokens.Create(u) });
    }

    /// <summary>Emails you a code: to set up email codes, or (when they're your method) to turn it off or get new recovery codes.</summary>
    [HttpPost("email/send")]
    public async Task<IActionResult> SendEmailCode()
    {
        if (await MeAsync() is not { } u) return Forbidden("You can't change two-step verification while emulating someone.");
        if (MfaService.Required(u) && u.MfaMethod != MfaService.Email) return Problem400("You use an authenticator app: enter its code.");
        if (!await mfa.SendEmailCodeAsync(u, MfaService.Required(u) ? "confirm a change to two-step verification" : "turn on two-step verification"))
            return Problem400("A code was just sent. Wait a moment before asking for another.");
        return Ok(new { sentTo = MfaService.Mask(u.Email) });
    }

    /// <summary>Email codes: the emailed code turns it on; the answer has the recovery codes.</summary>
    [HttpPost("email/confirm")]
    public async Task<IActionResult> ConfirmEmail([FromBody] CodeRequest req)
    {
        if (await MeAsync() is not { } u) return Forbidden("You can't change two-step verification while emulating someone.");
        if (MfaService.Required(u)) return Problem400("Two-step verification is already on.");
        if (await CheckCodeAsync(u, req.Code, false, MfaService.Email, "That code isn't right, or it expired. Send a new one.") is { } wrong) return wrong;
        var codes = await mfa.EnableAsync(u, MfaService.Email);
        await audit.LogAsync("MfaEnabled", "User", u.Id, "email codes");
        return Ok(new { recoveryCodes = codes, token = tokens.Create(u) });
    }

    /// <summary>New recovery codes (the old ones stop working), with a current code or a recovery code.</summary>
    [HttpPost("recovery-codes")]
    public async Task<IActionResult> NewRecoveryCodes([FromBody] CodeRequest req)
    {
        if (await MeAsync() is not { } u) return Forbidden("You can't change two-step verification while emulating someone.");
        if (!MfaService.Required(u)) return Problem400("Two-step verification is off.");
        if (await CheckCodeAsync(u, req.Code, req.Recovery, null, "That code isn't right.") is { } wrong) return wrong;
        var codes = (await users.GenerateNewTwoFactorRecoveryCodesAsync(u, MfaService.RecoveryCodeCount))?.ToList() ?? [];
        await audit.LogAsync("MfaRecoveryCodesRenewed", "User", u.Id);
        return Ok(new { recoveryCodes = codes });
    }

    /// <summary>Turns it off, with a current code or a recovery code.</summary>
    [HttpPost("disable")]
    public async Task<IActionResult> Disable([FromBody] CodeRequest req)
    {
        if (await MeAsync() is not { } u) return Forbidden("You can't change two-step verification while emulating someone.");
        if (!MfaService.Required(u)) return Problem400("Two-step verification is already off.");
        if (await CheckCodeAsync(u, req.Code, req.Recovery, null, "That code isn't right.") is { } wrong) return wrong;
        await mfa.DisableAsync(u);
        await audit.LogAsync("MfaDisabled", "User", u.Id);
        return Ok(new { token = tokens.Create(u) });
    }
}
