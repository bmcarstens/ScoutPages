using Microsoft.EntityFrameworkCore;
using ScoutPages.Core.Entities;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Services;

/// <summary>
/// A unit's automatic email (Admin > Email > Email notifications): announcements when events and posts go live, equipment
/// receipts, and reminders every few days. Kept in SiteSettings; missing values are the defaults below.
/// </summary>
/// <param name="AnnounceEvents">Email members when an event goes live.</param>
/// <param name="AnnouncePosts">Email a post's audience when it goes live (pages only when "email" is ticked on them).</param>
/// <param name="EquipmentReceipts">Email a receipt when equipment is checked out and checked in.</param>
/// <param name="ReminderDays">Days between reminder emails; 0 turns reminders off.</param>
/// <param name="RemindEvents">Remind members (and Scouts' guardians) to RSVP to upcoming events.</param>
/// <param name="RemindPosts">Remind members to read and confirm posts that require it.</param>
/// <param name="RemindEquipment">Remind borrowers to return equipment.</param>
/// <param name="TimeZone">The unit's time zone (IANA id) for dates in email, and for sending reminders in the morning.</param>
/// <param name="RemindMessages">List the Messaging messages members haven't seen yet.</param>
public record NotificationSettings(bool AnnounceEvents = true, bool AnnouncePosts = true, bool EquipmentReceipts = true,
    int ReminderDays = 3, bool RemindEvents = true, bool RemindPosts = true, bool RemindEquipment = true, string? TimeZone = null,
    bool RemindMessages = true)
{
    /// <summary>Reminders go out at all: an interval and at least one thing to remind about.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool RemindersOn => ReminderDays > 0 && (RemindEvents || RemindPosts || RemindEquipment || RemindMessages);

    public const int MaxReminderDays = 60;

    /// <summary>The unit's time zone, else UTC.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public TimeZoneInfo Zone => !string.IsNullOrWhiteSpace(TimeZone) && TimeZoneInfo.TryFindSystemTimeZoneById(TimeZone, out var z) ? z : TimeZoneInfo.Utc;

    /// <summary>"Sat, Mar 4, 9:00 AM" in the unit's time zone.</summary>
    public string Format(DateTime utc, bool withZone = false)
    {
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone);
        var text = local.ToString("ddd, MMM d, h:mm tt", System.Globalization.CultureInfo.InvariantCulture);
        return withZone ? $"{text} ({(Zone.IsDaylightSavingTime(local) ? Zone.DaylightName : Zone.StandardName)})" : text;
    }

    private const string Prefix = "Notifications.";
    public const string LastReminderKey = Prefix + "LastReminderRun";

    public static async Task<NotificationSettings> LoadAsync(AppDbContext db, CancellationToken ct = default)
    {
        var rows = await db.SiteSettings.AsNoTracking().Where(s => s.Key.StartsWith(Prefix)).ToDictionaryAsync(s => s.Key, s => s.Value, ct);
        bool Flag(string key) => rows.GetValueOrDefault(Prefix + key) != "false";
        var d = new NotificationSettings();
        return new NotificationSettings(Flag(nameof(AnnounceEvents)), Flag(nameof(AnnouncePosts)), Flag(nameof(EquipmentReceipts)),
            int.TryParse(rows.GetValueOrDefault(Prefix + nameof(ReminderDays)), out var days) ? Math.Clamp(days, 0, MaxReminderDays) : d.ReminderDays,
            Flag(nameof(RemindEvents)), Flag(nameof(RemindPosts)), Flag(nameof(RemindEquipment)),
            rows.GetValueOrDefault(Prefix + nameof(TimeZone)), Flag(nameof(RemindMessages)));
    }

    /// <summary>Saves every setting (the caller saves changes).</summary>
    public async Task StoreAsync(AppDbContext db)
    {
        static string B(bool v) => v ? "true" : "false";
        await BrandingStore.SetAsync(db, Prefix + nameof(AnnounceEvents), B(AnnounceEvents));
        await BrandingStore.SetAsync(db, Prefix + nameof(AnnouncePosts), B(AnnouncePosts));
        await BrandingStore.SetAsync(db, Prefix + nameof(EquipmentReceipts), B(EquipmentReceipts));
        await BrandingStore.SetAsync(db, Prefix + nameof(ReminderDays), Math.Clamp(ReminderDays, 0, MaxReminderDays).ToString());
        await BrandingStore.SetAsync(db, Prefix + nameof(RemindEvents), B(RemindEvents));
        await BrandingStore.SetAsync(db, Prefix + nameof(RemindPosts), B(RemindPosts));
        await BrandingStore.SetAsync(db, Prefix + nameof(RemindEquipment), B(RemindEquipment));
        await BrandingStore.SetAsync(db, Prefix + nameof(RemindMessages), B(RemindMessages));
        await BrandingStore.SetAsync(db, Prefix + nameof(TimeZone), string.IsNullOrWhiteSpace(TimeZone) ? null : TimeZone.Trim());
    }

    /// <summary>When reminders last went out (UTC), if ever.</summary>
    public static async Task<DateTime?> LastReminderRunAsync(AppDbContext db, CancellationToken ct = default) =>
        DateTime.TryParse(await db.SiteSettings.AsNoTracking().Where(s => s.Key == LastReminderKey).Select(s => s.Value).FirstOrDefaultAsync(ct),
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var at)
            ? at : null;
}
