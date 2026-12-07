using Microsoft.EntityFrameworkCore;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Services;

/// <summary>
/// Sends the members' email for events and posts when their show-on date arrives (it waits rather than going out at
/// publishing, which would reveal them early). Checks every unit once a minute. See Announcements.
/// </summary>
public class ScheduledAnnouncements(IServiceScopeFactory scopes, OrgDirectory orgs, ILogger<ScheduledAnnouncements> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            foreach (var org in orgs.All)
            {
                try { await SendDueAsync(org, ct); }
                catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "Scheduled announcements failed for {Unit}", org.Slug); }
            }
        } while (await timer.WaitForNextTickAsync(ct));
    }

    private async Task SendDueAsync(OrgInfo org, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(org);
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTime.UtcNow;
        var posts = await db.Posts.Where(p => p.NotifyPending && p.IsPublished && p.ShowOn <= now && (p.HideAfter == null || p.HideAfter > now)).ToListAsync(ct);
        var events = await db.Events.Where(e => e.NotifyPending && e.IsPublished && e.ShowOn <= now && e.EndDateTime > now).ToListAsync(ct);
        if (posts.Count == 0 && events.Count == 0) return;
        var announce = scope.ServiceProvider.GetRequiredService<Announcements>();
        foreach (var post in posts) await announce.SendPostAsync(post);
        foreach (var ev in events) await announce.SendEventAsync(ev);
        await db.SaveChangesAsync(ct);
        log.LogInformation("Sent the members' email for {Posts} post(s) and {Events} event(s) now showing in {Unit}", posts.Count, events.Count, org.Slug);
    }
}
