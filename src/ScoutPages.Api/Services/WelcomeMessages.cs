using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Enums;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Services;

/// <summary>
/// The unit's welcome email, one per member type (Admin > Email > Welcome emails): Markdown, sent in the unit's email template
/// as soon as someone finishes registering. {{name}} and {{unit}} are filled in. Until the unit saves its own, each
/// type gets a default written for the unit's type (WelcomeDefaults); saving a blank message sends nothing.
/// </summary>
public class WelcomeMessages(AppDbContext db, Notifier notifier, MemberEmails memberEmails, BrandingStore branding, TenantContext tenant,
    ILogger<WelcomeMessages> log)
{
    /// <summary>A welcome email. IsDefault: not saved by the unit, so the built-in message for its type.</summary>
    public record Message(string? Subject, string? Body, [property: JsonIgnore] bool IsDefault = false);

    /// <summary>The member types that can register, in the order they're shown.</summary>
    public static readonly UserType[] Types =
        [UserType.Scout, UserType.UnitAdult, UserType.RegisteredLeader, UserType.ExternalRegisteredLeader, UserType.ExternalAdult];
    public const int MaxBody = 20000, MaxSubject = 200;
    private static string Key(UserType t) => $"Welcome.{(int)t}";

    public async Task<Dictionary<UserType, Message>> LoadAsync()
    {
        var keys = Types.Select(Key).ToList();
        var rows = await db.SiteSettings.AsNoTracking().Where(s => keys.Contains(s.Key)).ToDictionaryAsync(s => s.Key, s => s.Value);
        var unitType = tenant.Org?.UnitType ?? OrgType.Troop;
        return Types.ToDictionary(t => t, t =>
        {
            if (!rows.TryGetValue(Key(t), out var json)) return WelcomeDefaults.For(unitType, t);
            try { return JsonSerializer.Deserialize<Message>(json) ?? new(null, null); }
            catch (JsonException) { return new(null, null); }
        });
    }

    /// <summary>
    /// Saves one type's message; a blank body is saved too and means "send none". reset removes the unit's own message
    /// so the default is used again. The caller saves changes.
    /// </summary>
    public async Task StoreAsync(UserType type, Message m, bool reset = false) =>
        await BrandingStore.SetAsync(db, Key(type), reset ? null
            : JsonSerializer.Serialize(new Message(string.IsNullOrWhiteSpace(m.Subject) ? null : m.Subject.Trim(), m.Body?.Trim() ?? "")));

    /// <summary>
    /// Sends a new member their type's welcome. A Scout's goes to their guardians as well (in a pack, only to them),
    /// as all email does, so a Cub Scout who has no guardian linked yet gets none.
    /// </summary>
    public async Task SendAsync(User user)
    {
        var m = (await LoadAsync()).GetValueOrDefault(user.UserType);
        if (m == null || string.IsNullOrWhiteSpace(m.Body)) return;
        var to = await memberEmails.ForAsync([new MemberEmails.Member(user.Id, user.Email, user.DisplayName, user.UserType)]);
        if (to.Count == 0) return;
        var (subject, body) = Fill(m, user.DisplayName);
        notifier.Send(to.Select(a => a.Email), subject, body, "/help", markdown: true, actionLabel: "Get started");
        log.LogInformation("Sent the {Type} welcome email for user {Id}", user.UserType, user.Id);
    }

    /// <summary>A System Manager's test: the type's welcome, sent only to them.</summary>
    public string? SendTest(UserType type, Message m, string email, string name)
    {
        if (string.IsNullOrWhiteSpace(m.Body)) return "Write the message first.";
        var (subject, body) = Fill(m, name);
        notifier.Send([email], "[Test] " + subject, body, "/help", markdown: true, actionLabel: "Get started");
        return null;
    }

    private (string Subject, string Body) Fill(Message m, string name)
    {
        var unit = branding.For(tenant.OrganizationId).SiteName;
        // Names are shown as typed, not read as Markdown.
        string Body(string text) => text.Replace("{{name}}", Announcements.Escape(name)).Replace("{{unit}}", Announcements.Escape(unit));
        var subject = string.IsNullOrWhiteSpace(m.Subject) ? $"Welcome to {unit}" : m.Subject.Replace("{{name}}", name).Replace("{{unit}}", unit);
        return (subject, Body(m.Body!));
    }
}
