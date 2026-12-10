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
/// <para>
/// Each attempt is reserved (BeginAsync) before the password or code is checked: the count goes up first, only while it's
/// under the limit, so a burst of requests sent at once gets no more guesses than requests sent one by one. A right answer
/// then gives its reservation back (ReleaseAsync) or, when it completes the sign-in, clears the count (SucceededAsync).
/// </para>
/// </summary>
public class SignInAttempts(UserManager<User> users, AppDbContext db, IOptions<IdentityOptions> options)
{
    /// <summary>
    /// Checks the password: LockedOut (before or because of this attempt), Failed or Success. <paramref name="completes"/>:
    /// a right password finishes the sign-in, so the count of wrong answers starts over. False when a two-step code is
    /// still to come: wrong codes keep counting across sign-ins, so signing in again with the password doesn't buy more
    /// guesses at the code.
    /// </summary>
    public async Task<SignInResult> CheckPasswordAsync(User user, string? password, bool completes = true)
    {
        if (!await BeginAsync(user)) return SignInResult.LockedOut;
        if (await users.CheckPasswordAsync(user, password ?? ""))
        {
            if (completes) await SucceededAsync(user); else await ReleaseAsync(user);
            return SignInResult.Success;
        }
        return await FailedAsync(user) ? SignInResult.LockedOut : SignInResult.Failed;
    }

    /// <summary>
    /// Reserves one attempt before a password or code is checked: false when the account is locked out (or as many
    /// attempts as are left are already being checked). Follow with FailedAsync, ReleaseAsync or SucceededAsync.
    /// </summary>
    public async Task<bool> BeginAsync(User user)
    {
        var row = await db.Users.AsNoTracking().Where(u => u.Id == user.Id).Select(u => new { u.LockoutEnabled, u.LockoutEnd }).FirstOrDefaultAsync();
        if (row == null) return false;
        if (!row.LockoutEnabled) return true;
        if (row.LockoutEnd > DateTimeOffset.UtcNow) return false;
        var max = options.Value.Lockout.MaxFailedAccessAttempts;
        if (await db.Users.Where(u => u.Id == user.Id && u.AccessFailedCount < max)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.AccessFailedCount, u => u.AccessFailedCount + 1)) == 0)
            return false;
        // Locked by another attempt between the check above and the reservation: give it back.
        if (await IsLockedOutAsync(user)) { await ReleaseAsync(user); return false; }
        return true;
    }

    /// <summary>A reserved attempt that turned out right but doesn't finish the sign-in: it doesn't count as a wrong one.</summary>
    public async Task ReleaseAsync(User user)
    {
        await db.Users.Where(u => u.Id == user.Id && u.AccessFailedCount > 0)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.AccessFailedCount, u => u.AccessFailedCount - 1));
        Detach(user);
    }

    /// <summary>Locked out right now (read from the database, not the possibly stale loaded user).</summary>
    public async Task<bool> IsLockedOutAsync(User user)
    {
        var now = DateTimeOffset.UtcNow;
        var row = await db.Users.AsNoTracking().Where(u => u.Id == user.Id).Select(u => new { u.LockoutEnabled, u.LockoutEnd }).FirstOrDefaultAsync();
        return row != null && row.LockoutEnabled && row.LockoutEnd > now;
    }

    /// <summary>A reserved attempt (BeginAsync) was wrong: it stays counted. True when it locked the account.</summary>
    public async Task<bool> FailedAsync(User user)
    {
        var lockout = options.Value.Lockout;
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
