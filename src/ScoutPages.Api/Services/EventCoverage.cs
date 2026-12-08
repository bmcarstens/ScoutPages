using Microsoft.EntityFrameworkCore;
using ScoutPages.Core.Enums;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Services;

/// <summary>
/// Leadership and transport coverage of an event's attendees (current "Yes" RSVPs):
/// <list type="bullet">
/// <item>a female youth attending needs at least one female registered leader attending; the same for male youth;</item>
/// <item>at least two registered leaders attend (two-deep leadership);</item>
/// <item>when drivers are needed, the leaders driving have enough seats (theirs plus their passenger seats) for everyone.</item>
/// </list>
/// Registered leaders are Registered Leaders and External Registered Leaders whose Youth Protection Training is current.
/// Only counts and shortfalls are shown, never anyone's gender.
/// </summary>
public static class EventCoverage
{
    public record Person(int EventId, UserType UserType, DateOnly? YptExpiresOn, string? Gender, bool? AvailableToDrive, int? VehicleSeats);

    public record Result(bool Ok, bool MissingFemaleLeader, bool MissingMaleLeader, bool NotTwoDeep, bool NotEnoughDrivers,
        int Attendees, int Leaders, int FemaleYouth, int MaleYouth, int FemaleLeaders, int MaleLeaders, bool DriversNeeded, int Drivers, int Seats);

    private const UserType LeaderTypes = UserType.RegisteredLeader | UserType.ExternalRegisteredLeader;

    public static Result Check(bool driversNeeded, IEnumerable<Person> attendees)
    {
        var list = attendees.ToList();
        bool IsLeader(Person p) => (YouthProtection.EffectiveType(p.UserType, p.YptExpiresOn) & LeaderTypes) != 0;
        static bool Is(Person p, string gender) => string.Equals(p.Gender?.Trim(), gender, StringComparison.OrdinalIgnoreCase);
        var leaders = list.Where(IsLeader).ToList();
        var youth = list.Where(p => p.UserType == UserType.Scout).ToList();
        int femaleYouth = youth.Count(p => Is(p, "Female")), maleYouth = youth.Count(p => Is(p, "Male"));
        int femaleLeaders = leaders.Count(p => Is(p, "Female")), maleLeaders = leaders.Count(p => Is(p, "Male"));
        var drivers = leaders.Where(p => p.AvailableToDrive == true).ToList();
        var seats = drivers.Sum(p => 1 + Math.Max(0, p.VehicleSeats ?? 0));

        var missingFemale = femaleYouth > 0 && femaleLeaders == 0;
        var missingMale = maleYouth > 0 && maleLeaders == 0;
        var notTwoDeep = leaders.Count < 2;
        var notEnoughDrivers = driversNeeded && seats < list.Count;
        return new(!(missingFemale || missingMale || notTwoDeep || notEnoughDrivers), missingFemale, missingMale, notTwoDeep, notEnoughDrivers,
            list.Count, leaders.Count, femaleYouth, maleYouth, femaleLeaders, maleLeaders, driversNeeded, drivers.Count, seats);
    }

    /// <summary>Coverage of each event (only events with someone attending).</summary>
    public static async Task<Dictionary<int, Result>> ForEventsAsync(AppDbContext db, IReadOnlyCollection<int> eventIds, Func<int, bool> driversNeeded)
    {
        var people = await db.EventRsvps.AsNoTracking()
            .Where(r => eventIds.Contains(r.EventId) && r.IsCurrent && r.Status == RsvpStatus.Yes && !r.User.IsDeleted)
            .Select(r => new Person(r.EventId, r.User.UserType, r.User.YptExpiresOn, r.User.Gender, r.AvailableToDrive, r.VehicleSeats))
            .ToListAsync();
        return people.GroupBy(p => p.EventId).ToDictionary(g => g.Key, g => Check(driversNeeded(g.Key), g));
    }
}
