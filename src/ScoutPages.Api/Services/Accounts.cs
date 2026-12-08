using System.Net.Mail;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Enums;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Services;

/// <summary>
/// Usernames: what a member signs in with (with their password), separate from their email. Unique within a unit. Either
/// letters, digits, dots, dashes and underscores (3 to 50), or an email address (any, not only the member's own). An email
/// username can't be another member's email, and an email can't be another member's username (UnitUserValidator), so
/// signing in with an email always means one account.
/// </summary>
public static partial class UserNames
{
    public const int MinLength = 3, MaxLength = 50, MaxEmailLength = 256;

    [GeneratedRegex(@"^[A-Za-z0-9._-]+$")]
    private static partial Regex Allowed();

    /// <summary>Why the username can't be used (not counting whether it's taken), or null when it's fine.</summary>
    /// <param name="ownEmail">Unused: any email address can be a username (kept for callers).</param>
    public static string? Problem(string? name, string? ownEmail = null)
    {
        name = name?.Trim() ?? "";
        if (name.Contains('@'))
            return name.Length <= MaxEmailLength && IsEmail(name) ? null : "A username with @ must be a valid email address.";
        if (name.Length < MinLength || name.Length > MaxLength) return $"A username is {MinLength} to {MaxLength} characters (or an email address).";
        return Allowed().IsMatch(name) ? null : "A username can only have letters, numbers, dots (.), dashes (-) and underscores (_), or be an email address.";
    }

    public static bool IsEmail(string? value) =>
        !string.IsNullOrWhiteSpace(value) && MailAddress.TryCreate(value.Trim(), out var parsed) && parsed.Address == value.Trim();

    /// <summary>Whether another account in this unit (deleted ones included: their names stay reserved) has the username.</summary>
    public static Task<bool> TakenAsync(AppDbContext db, string name, int exceptUserId = 0)
    {
        var normalized = name.Trim().ToUpperInvariant();
        return db.Users.IgnoreQueryFilters(QueryFilters.AllButTenant).AnyAsync(u => u.Id != exceptUserId && u.NormalizedUserName == normalized);
    }

    /// <summary>A free username made from the email's first part, else the name ("jane.doe", "jane.doe2"…).</summary>
    public static async Task<string> SuggestAsync(AppDbContext db, string? email, string? displayName)
    {
        var stem = !string.IsNullOrWhiteSpace(email) && email.Contains('@') ? Stem(email[..email.IndexOf('@')]) : "";
        if (stem.Length < MinLength) stem = Stem(displayName ?? "");
        if (stem.Length < MinLength) stem += "member";
        for (var n = 1; ; n++)
        {
            var candidate = n == 1 ? stem : stem + n;
            if (!await TakenAsync(db, candidate)) return candidate;
        }
    }

    /// <summary>Lower case letters, digits, dots, dashes and underscores; spaces become dots.</summary>
    private static string Stem(string source)
    {
        var sb = new StringBuilder();
        foreach (var c in source.Trim().ToLowerInvariant())
        {
            if (c is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '-' or '_') sb.Append(c);
            else if (char.IsWhiteSpace(c) && sb.Length > 0 && sb[^1] != '.') sb.Append('.');
        }
        var stem = sb.ToString().Trim('.', '-', '_');
        return stem.Length > MaxLength - 4 ? stem[..(MaxLength - 4)] : stem;
    }
}

/// <summary>
/// Accounts are per unit and emails are optional (youth and emergency contacts may have none), so Identity's own
/// unique-email check is off. This one: a valid address, and no other member of the unit with it.
/// </summary>
public class UnitUserValidator(AppDbContext db) : IUserValidator<User>
{
    public async Task<IdentityResult> ValidateAsync(UserManager<User> manager, User user)
    {
        var errors = new List<IdentityError>();
        if (!string.IsNullOrWhiteSpace(user.Email))
        {
            var email = user.Email.Trim();
            if (!MailAddress.TryCreate(email, out var parsed) || parsed.Address != email)
                errors.Add(new IdentityError { Code = "InvalidEmail", Description = $"{email} isn't a valid email address." });
            else
            {
                var normalized = manager.NormalizeEmail(email);
                if (await db.Users.AnyAsync(u => u.Id != user.Id && u.NormalizedEmail == normalized))
                    errors.Add(new IdentityError { Code = "DuplicateEmail", Description = $"Another account here already uses {email}." });
                // Sign-in looks up usernames first: an email that's someone else's username would sign in to their account.
                else if (await db.Users.IgnoreQueryFilters(QueryFilters.AllButTenant).AnyAsync(u => u.Id != user.Id && u.NormalizedUserName == manager.NormalizeName(email)))
                    errors.Add(new IdentityError { Code = "DuplicateEmail", Description = $"Another account here uses {email} as its username." });
            }
        }
        // Deleted accounts keep their usernames (the unique index includes them); Identity's own check can't see them.
        if (!string.IsNullOrWhiteSpace(user.UserName))
        {
            var name = manager.NormalizeName(user.UserName);
            if (await db.Users.IgnoreQueryFilters(QueryFilters.AllButTenant).AnyAsync(u => u.Id != user.Id && u.IsDeleted && u.NormalizedUserName == name))
                errors.Add(new IdentityError { Code = "DuplicateUserName", Description = $"The username {user.UserName} is taken." });
            // An email as the username: not another member's email (signing in with it must mean their account).
            else if (user.UserName.Contains('@') && await db.Users.AnyAsync(u => u.Id != user.Id && u.NormalizedEmail == manager.NormalizeEmail(user.UserName)))
                errors.Add(new IdentityError { Code = "DuplicateUserName", Description = $"{user.UserName} is another member's email, so it can't be your username." });
        }
        return errors.Count == 0 ? IdentityResult.Success : IdentityResult.Failed(errors.ToArray());
    }
}

/// <summary>
/// Email confirmation. A member gets no email notifications (see Notifier) until they open the link sent to their
/// address; changing the address makes it unconfirmed again. The link is tied to the address it was sent to and works
/// for 2 hours (a new one can be sent from the profile).
/// </summary>
public class EmailConfirmation(UserManager<User> users, Notifier notifier, BrandingStore branding, IMemoryCache cache)
{
    private static string Purpose(User u) => "ConfirmEmail:" + (u.Email ?? "").Trim().ToUpperInvariant();

    /// <summary>Emails the link. False when there's no address, or one was sent to it in the last minute.</summary>
    public async Task<bool> SendAsync(User u)
    {
        if (string.IsNullOrWhiteSpace(u.Email) || u.EmailConfirmed) return false;
        var throttle = $"confirm-email:{u.Id}:{u.Email.ToUpperInvariant()}";
        if (cache.TryGetValue(throttle, out _)) return false;
        cache.Set(throttle, true, TimeSpan.FromMinutes(1));
        var token = await users.GenerateUserTokenAsync(u, TokenOptions.DefaultProvider, Purpose(u));
        var site = branding.For(u.OrganizationId).SiteName;
        notifier.Send([u.Email], "Confirm your email address",
            $"Hi {u.DisplayName}, please confirm that {u.Email} is your email address for {site}. Until you do, {site} won't send you " +
            "any email notifications. The link works for 2 hours; you can ask for a new one on your profile.\n\n" +
            "If you don't have an account there, ignore this email.",
            $"/confirm-email?user={u.Id}&token={Uri.EscapeDataString(token)}", actionLabel: "Confirm my email", account: true,
            copyGuardians: false); // carries a confirmation link
        return true;
    }

    public Task<bool> VerifyAsync(User u, string token) =>
        string.IsNullOrWhiteSpace(u.Email) ? Task.FromResult(false) : users.VerifyUserTokenAsync(u, TokenOptions.DefaultProvider, Purpose(u), token);
}

/// <summary>
/// Youth Protection: a youth member's email, phone and date of birth are shown only to User Managers and Youth Protection
/// Officers (and to the youth and their guardians, whose own details they are). Everyone else sees their age. They're
/// never in a download (CSV), whoever asks.
/// </summary>
public static class YouthPrivacy
{
    /// <summary>User Managers and Youth Protection Officers.</summary>
    public static bool SeesYouthContact(CurrentUser me) =>
        me.IsAuthenticated && (me.Has(SystemRoles.UserManager) || me.Has(SystemRoles.YouthProtectionOfficer));

    /// <summary>The value, or null for a youth member's detail the viewer can't see.</summary>
    public static T? Shown<T>(CurrentUser me, UserType subjectType, T? value) =>
        subjectType == UserType.Scout && !SeesYouthContact(me) ? default : value;

    public static int? Age(DateOnly? dateOfBirth)
    {
        if (dateOfBirth is not { } dob) return null;
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var age = today.Year - dob.Year;
        if (dob.AddYears(age) > today) age--;
        return age < 0 ? null : age;
    }
}
