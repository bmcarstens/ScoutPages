using Microsoft.EntityFrameworkCore;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Enums;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Services;

/// <summary>
/// Emails a receipt when equipment is checked out or checked in: to the borrower (and, for a Scout, their guardians,
/// under MemberEmails' Youth Protection rules). Off with Admin > Email > Email notifications > Equipment receipts.
/// </summary>
public class EquipmentReceipts(AppDbContext db, Notifier notifier, MemberEmails memberEmails)
{
    public async Task CheckedOutAsync(int checkoutId) => await SendAsync(checkoutId, checkin: false);
    public async Task CheckedInAsync(int checkoutId) => await SendAsync(checkoutId, checkin: true);

    private async Task SendAsync(int checkoutId, bool checkin)
    {
        var s = await NotificationSettings.LoadAsync(db);
        if (!s.EquipmentReceipts) return;
        var c = await db.EquipmentCheckouts.AsNoTracking().Where(c => c.Id == checkoutId).Select(c => new
        {
            c.Equipment.Title, c.Equipment.AssetTag, c.CheckoutDate, c.CheckoutCondition, c.CheckinDate, c.CheckinCondition, c.CheckinNotes,
            eventTitle = c.Event != null ? c.Event.Title : null, c.EventId,
            borrower = new MemberEmails.Member(c.User.Id, c.User.Email, c.User.DisplayName, c.User.UserType),
            outBy = db.Users.Where(u => u.Id == c.CheckedOutByUserId).Select(u => u.DisplayName).FirstOrDefault(),
            inBy = db.Users.Where(u => u.Id == c.CheckedInByUserId).Select(u => u.DisplayName).FirstOrDefault(),
        }).FirstOrDefaultAsync();
        if (c == null) return;
        var to = await memberEmails.WantingAsync(await memberEmails.ForAsync([c.borrower]), EmailTopic.Equipment);
        var item = Announcements.Escape(c.Title) + (string.IsNullOrWhiteSpace(c.AssetTag) ? "" : $" (#{Announcements.Escape(c.AssetTag)})");
        var lines = new List<string>
        {
            checkin ? $"**{item}** has been checked back in. Thank you!" : $"**{item}** is checked out to **{Announcements.Escape(c.borrower.DisplayName)}**.",
            "",
            $"**Item:** {item}",
            $"**Borrower:** {Announcements.Escape(c.borrower.DisplayName)}",
        };
        if (c.eventTitle != null) lines.Add($"**For event:** {Announcements.Escape(c.eventTitle)}");
        lines.Add($"**Checked out:** {s.Format(c.CheckoutDate, withZone: true)}{(c.outBy != null && c.outBy != c.borrower.DisplayName ? $" by {Announcements.Escape(c.outBy)}" : "")}");
        lines.Add($"**Condition when checked out:** {c.CheckoutCondition}");
        if (checkin && c.CheckinDate is { } at)
        {
            lines.Add($"**Checked in:** {s.Format(at, withZone: true)}{(c.inBy != null && c.inBy != c.borrower.DisplayName ? $" by {Announcements.Escape(c.inBy)}" : "")}");
            if (c.CheckinCondition is { } cond) lines.Add($"**Condition when returned:** {cond}");
            if (!string.IsNullOrWhiteSpace(c.CheckinNotes)) lines.Add($"**Notes:** {Announcements.Escape(c.CheckinNotes)}");
        }
        else lines.AddRange(["", "Please take good care of it and return it in the same condition. Keep this email as your receipt."]);
        notifier.Send(to.Select(a => a.Email), $"{(checkin ? "Check-in" : "Checkout")} receipt: {c.Title}", string.Join("\n", lines),
            "/equipment", markdown: true, actionLabel: "View equipment");
    }
}
