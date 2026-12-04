using ScoutPages.Core.Entities;
using ScoutPages.Core.Enums;

namespace ScoutPages.Api.Services;

public static class EventLogic
{
    public static int? AgeOn(DateOnly? dob, DateTime at)
    {
        if (dob == null) return null;
        var d = DateOnly.FromDateTime(at);
        var age = d.Year - dob.Value.Year;
        if (d < dob.Value.AddYears(age)) age--;
        return age;
    }

    /// <summary>Blocking problems for a "Yes" RSVP (warnings are returned separately).</summary>
    public static (List<string> Errors, List<string> Warnings) CheckEligibility(Event ev, User u)
    {
        var errors = new List<string>();
        var warnings = new List<string>();
        if (ev.RsvpUserTypes != UserType.None && (ev.RsvpUserTypes & u.UserType) == 0)
            errors.Add("This event isn't asking for RSVPs from your member type.");

        if (u.UserType == UserType.Scout)
        {
            if (ev.MinAge is int minAge)
            {
                var age = AgeOn(u.DateOfBirth, ev.StartDateTime);
                if (age == null) errors.Add("A date of birth is needed to check the minimum age.");
                else if (age < minAge) errors.Add($"Minimum age is {minAge}.");
            }
            if (ev.MinRank != null)
            {
                if (u.Rank == null || u.Rank.OrgType != ev.MinRank.OrgType || u.Rank.Ordinal < ev.MinRank.Ordinal)
                    errors.Add($"Minimum rank is {ev.MinRank.Title}.");
            }
            if (ev.Units.Count > 0 && (u.UnitId == null || ev.Units.All(x => x.UnitId != u.UnitId)))
                errors.Add("This event is only for: " + string.Join(", ", ev.Units.Select(x => x.Unit?.Name)));
        }
        if (ev.SwimClassification != null &&
            (u.SwimClassification == null || u.SwimClassification.Ordinal < ev.SwimClassification.Ordinal))
            warnings.Add($"This event requires swim classification {ev.SwimClassification.Title}.");
        return (errors, warnings);
    }

    /// <summary>
    /// Total cost: the base price tier that applied on the date of the attendee's first "Yes", plus
    /// question costs (Yes on boolean questions, selected options, and the first choice of rank-choice questions).
    /// </summary>
    public static decimal CalculateCost(Event ev, User u, DateTime? firstYes, EventRsvp? current)
    {
        if (current == null || current.Status != RsvpStatus.Yes) return 0m;
        var date = firstYes ?? current.CreatedAt;
        var tiers = ev.Costs.Where(c => c.AppliesToUserTypes == UserType.None || (c.AppliesToUserTypes & u.UserType) != 0).ToList();
        var tier = tiers.Where(c => c.AppliesUntil != null && date <= c.AppliesUntil).OrderBy(c => c.AppliesUntil).FirstOrDefault()
                   ?? tiers.FirstOrDefault(c => c.AppliesUntil == null)
                   ?? tiers.OrderByDescending(c => c.AppliesUntil).FirstOrDefault();
        var total = tier?.Amount ?? 0m;

        foreach (var q in ev.Questions)
        {
            var answers = current.QuestionResponses.Where(r => r.QuestionId == q.Id).ToList();
            switch (q.Type)
            {
                case QuestionType.Boolean:
                    if (answers.Any(a => a.BoolValue == true)) total += q.YesCost;
                    break;
                case QuestionType.SelectOne:
                case QuestionType.SelectMany:
                    total += answers.Sum(a => q.Options.FirstOrDefault(o => o.Id == a.OptionId)?.AdditionalCost ?? 0m);
                    break;
                case QuestionType.RankChoice:
                    var first = answers.Where(a => a.Rank != null).OrderBy(a => a.Rank).FirstOrDefault();
                    if (first != null) total += q.Options.FirstOrDefault(o => o.Id == first.OptionId)?.AdditionalCost ?? 0m;
                    break;
            }
        }
        return total;
    }

    public record AnswerDto(int QuestionId, bool? BoolValue, List<int>? OptionIds);

    private static List<Questions.Shape> Shapes(Event ev, UserType? member = null) => ev.Questions
        .Where(q => member == null || Questions.AppliesTo(q.ForUserTypes, member.Value))
        .Select(q => new Questions.Shape(q.Id, q.Text, q.Type, q.IsRequired, q.ChoiceCount, q.Options.Select(o => o.Id).ToList())).ToList();

    private static List<Questions.AnswerDto> Convert(IReadOnlyList<AnswerDto> answers) =>
        answers.Select(a => new Questions.AnswerDto(a.QuestionId, a.BoolValue, a.OptionIds)).ToList();

    /// <summary>
    /// Validates a member's answers (see Questions.Validate) against the questions asked of their member type;
    /// required questions only count when attending.
    /// </summary>
    public static List<string> ValidateAnswers(Event ev, UserType member, IReadOnlyList<AnswerDto> answers, bool attending) =>
        Questions.Validate(Shapes(ev, member), Convert(answers), attending);

    public static IEnumerable<EventQuestionResponse> ToResponses(Event ev, IReadOnlyList<AnswerDto> answers) =>
        Questions.Flatten(Shapes(ev), Convert(answers))
            .Select(r => new EventQuestionResponse { QuestionId = r.QuestionId, BoolValue = r.BoolValue, OptionId = r.OptionId, Rank = r.Rank });
}
