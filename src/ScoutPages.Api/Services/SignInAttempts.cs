using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ScoutPages.Core.Entities;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Services;

/// <summary>
/// Password checks and the lockout count (wrong passwords and two-step codes), safe when requests arrive at the same time.
/// Identity's own counting saves the whole user row with an optimistic-concurrency check: two wrong answers at once made
/// one of them fail and leave the row pending, so the next save in that request threw. Here the count goes up (and the
/// lockout starts) with single atomic UPDATE statements, so parallel attempts are all counted and nothing is left pending.
/// </summary>
public class SignInAttempts(UserManager<User> users, AppDbContext db, IOptions<IdentityOptions> options)
{
    /// <summary>Checks the password: LockedOut (before or because of this attempt), Failed or Success.</summary>
    public async Task<SignInResult> CheckPasswordAsync(User user, string? password)
    {
        if (await IsLockedOutAsync(user)) return SignInResult.LockedOut;
        if (await users.CheckPasswordAsync(user, password ?? ""))
        {
            await SucceededAsync(user);
            return SignInResult.Success;
        }
        return await FailedAsync(user) ? SignInResult.LockedOut : SignInResult.Failed;
    }

    /// <summary>Locked out right now (read from the database, not the possibly stale loaded user).</summary>
    public async Task<bool> IsLockedOutAsync(User user)
    {
        var now = DateTimeOffset.UtcNow;
        var row = await db.Users.AsNoTracking().Where(u => u.Id == user.Id).Select(u => new { u.LockoutEnabled, u.LockoutEnd }).FirstOrDefaultAsync();
        return row != null && row.LockoutEnabled && row.LockoutEnd > now;
    }

    /// <summary>Counts a wrong password or code; true when this attempt locked the account.</summary>
    public async Task<bool> FailedAsync(User user)
    {
        var lockout = options.Value.Lockout;
        await db.Users.Where(u => u.Id == user.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.AccessFailedCount, u => u.AccessFailedCount + 1));
        var until = DateTimeOffset.UtcNow.Add(lockout.DefaultLockoutTimeSpan);
        // Only the attempt that reaches the limit locks it (and starts the count over), as Identity does.
        var locked = await db.Users.Where(u => u.Id == user.Id && u.LockoutEnabled && u.AccessFailedCount >= lockout.MaxFailedAccessAttempts)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.LockoutEnd, until).SetProperty(u => u.AccessFailedCount, 0)) > 0;
        Detach(user);
        return locked;
    }

    /// <summary>A right password or code: the count of wrong ones starts over.</summary>
    public async Task SucceededAsync(User user)
    {
        await db.Users.Where(u => u.Id == user.Id && u.AccessFailedCount > 0)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.AccessFailedCount, 0));
        Detach(user);
    }

    /// <summary>
    /// Nothing about the user stays pending in this request's context: a later save (the audit log) must not try to
    /// write a stale copy of the row (Identity may have tried, for example to upgrade the password hash).
    /// </summary>
    private void Detach(User user)
    {
        var entry = db.ChangeTracker.Entries<User>().FirstOrDefault(e => e.Entity.Id == user.Id);
        if (entry != null && entry.State == EntityState.Modified) entry.State = EntityState.Unchanged;
    }
}
