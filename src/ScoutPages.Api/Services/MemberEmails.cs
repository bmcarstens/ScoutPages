using Microsoft.EntityFrameworkCore;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Enums;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Services;

/// <summary>One address an email goes to, and the person's name.</summary>
public record Addressee(string Email, string Name);

/// <summary>
/// Who actually gets email meant for members, under Youth Protection: a Scout's confirmed guardians are always copied,
/// and in a pack a Cub Scout isn't emailed at all (their parents and guardians are). Used by every email to members.
/// </summary>
public class MemberEmails(AppDbContext db, TenantContext tenant)
{
    /// <summary>A member to send to.</summary>
    public record Member(int Id, string? Email, string DisplayName, UserType UserType);

    /// <summary>Youth members of this unit's type get no email themselves (their guardians do), as in a pack.</summary>
    private bool Pack => tenant.Org is { } org && !UnitTypes.Get(org.UnitType).YouthEmail;

    /// <summary>For each member, the addresses that get their email: their own (except Cub Scouts) and, for Scouts, their guardians'.</summary>
    public async Task<Dictionary<int, List<Addressee>>> ByMemberAsync(IReadOnlyCollection<Member> members, CancellationToken ct = default)
    {
        var scoutIds = members.Where(m => m.UserType == UserType.Scout).Select(m => m.Id).ToList();
        var guardians = scoutIds.Count == 0 ? [] : await db.UserRelationships.AsNoTracking()
            .Where(r => r.Type == RelationshipType.Guardian && scoutIds.Contains(r.UserId)
                        && r.RelatedUser.IsActive && !r.RelatedUser.IsDeleted && r.RelatedUser.ApprovedAt != null && r.RelatedUser.Email != null
                        && r.RelatedUser.EmailConfirmed)
            .Select(r => new { r.UserId, Email = r.RelatedUser.Email!, r.RelatedUser.DisplayName }).ToListAsync(ct);
        var byScout = guardians.ToLookup(g => g.UserId);
        var pack = Pack;
        var result = new Dictionary<int, List<Addressee>>();
        foreach (var m in members)
        {
            var list = new List<Addressee>();
            if (!(pack && m.UserType == UserType.Scout) && !string.IsNullOrWhiteSpace(m.Email)) list.Add(new(m.Email.Trim(), m.DisplayName));
            if (m.UserType == UserType.Scout) list.AddRange(byScout[m.Id].Select(g => new Addressee(g.Email.Trim(), g.DisplayName)));
            result[m.Id] = list.DistinctBy(a => a.Email, StringComparer.OrdinalIgnoreCase).ToList();
        }
        return result;
    }

    /// <summary>Everyone who gets an email sent to these members, once each.</summary>
    public async Task<List<Addressee>> ForAsync(IReadOnlyCollection<Member> members, CancellationToken ct = default) =>
        (await ByMemberAsync(members, ct)).Values.SelectMany(a => a).DistinctBy(a => a.Email, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Each address's turned-off topics (members of this unit who opted out of some automatic email).</summary>
    public async Task<Dictionary<string, EmailTopic>> OptOutsAsync(CancellationToken ct = default)
    {
        var rows = await db.Users.AsNoTracking().Where(u => u.EmailOptOut != EmailTopic.None && u.Email != null)
            .Select(u => new { Email = u.Email!, u.EmailOptOut }).ToListAsync(ct);
        var result = new Dictionary<string, EmailTopic>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in rows) result[r.Email.Trim()] = result.GetValueOrDefault(r.Email.Trim()) | r.EmailOptOut;
        return result;
    }

    /// <summary>The addresses that haven't turned this topic off (each person's own choice, guardians included).</summary>
    public async Task<List<Addressee>> WantingAsync(IEnumerable<Addressee> addressees, EmailTopic topic, CancellationToken ct = default)
    {
        var optOuts = await OptOutsAsync(ct);
        return addressees.Where(a => (optOuts.GetValueOrDefault(a.Email) & topic) == 0).ToList();
    }

    /// <summary>
    /// The members in a query (approved and active only). A member whose email isn't confirmed yet has none here: they get
    /// no notifications until they confirm it (their guardians still do).
    /// </summary>
    public static Task<List<Member>> MembersAsync(IQueryable<User> users, CancellationToken ct = default) =>
        users.Where(u => u.IsActive && u.ApprovedAt != null)
            .Select(u => new Member(u.Id, u.EmailConfirmed ? u.Email : null, u.DisplayName, u.UserType)).ToListAsync(ct);
}
