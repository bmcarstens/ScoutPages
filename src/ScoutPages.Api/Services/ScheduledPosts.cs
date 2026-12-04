using Microsoft.EntityFrameworkCore;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Enums;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Services;

/// <summary>
/// Sends a post's audience email when its show-on date arrives (it waits rather than going out at publishing, which
/// would reveal the post early). Checks every unit once a minute.
/// </summary>
public class ScheduledPosts(IServiceScopeFactory scopes, OrgDirectory orgs, ILogger<ScheduledPosts> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            foreach (var org in orgs.All)
            {
                try { await SendDueAsync(org, ct); }
                catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "Scheduled post emails failed for {Unit}", org.Slug); }
            }
        } while (await timer.WaitForNextTickAsync(ct));
    }

    private async Task SendDueAsync(OrgInfo org, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(org);
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTime.UtcNow;
        var due = await db.Posts.Where(p => p.NotifyPending && p.IsPublished && p.ShowOn <= now && (p.HideAfter == null || p.HideAfter > now)).ToListAsync(ct);
        if (due.Count == 0) return;
        var notifier = scope.ServiceProvider.GetRequiredService<Notifier>();
        foreach (var post in due)
        {
            post.NotifyPending = false;
            await NotifyAudienceAsync(db, notifier, post);
        }
        log.LogInformation("Sent the audience email for {Count} post(s) now showing in {Unit}", due.Count, org.Slug);
    }

    /// <summary>Emails the post's audience (approved, active members) with a link to it, then saves.</summary>
    public static async Task NotifyAudienceAsync(AppDbContext db, Notifier notifier, Post post)
    {
        var emails = await db.Users.Where(u => u.IsActive && !u.IsDeleted && u.ApprovedAt != null
                && (post.Audience == UserType.None || (u.UserType & post.Audience) != 0))
            .Select(u => u.Email).ToListAsync();
        notifier.Send(emails, post.Title, (post.ReadRsvpRequired ? "Please read and confirm: " : "") + post.Title,
            post.IsPage ? (post.PageSlug != null ? $"/pages/{post.PageSlug}" : "/") : $"/posts/{post.Id}");
        await db.SaveChangesAsync();
    }
}
