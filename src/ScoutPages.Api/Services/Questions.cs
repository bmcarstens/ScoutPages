using ScoutPages.Core.Enums;

namespace ScoutPages.Api.Services;

/// <summary>
/// Questions asked on event RSVPs and on posts (surveys): checking answers, and showing them as text (rosters, the
/// responses view, CSV downloads).
/// </summary>
public static class Questions
{
    public record AnswerDto(int QuestionId, bool? BoolValue, List<int>? OptionIds);

    /// <summary>Whether a question marked for some member types (None = everyone) is asked of this member.</summary>
    public static bool AppliesTo(UserType forTypes, UserType member) => forTypes == UserType.None || (forTypes & member) != 0;

    /// <summary>What validation needs to know about a question.</summary>
    public record Shape(int Id, string Text, QuestionType Type, bool IsRequired, int ChoiceCount, IReadOnlyList<int> OptionIds);

    /// <summary>
    /// Checks answers against the questions. Required questions only count when <paramref name="enforceRequired"/>
    /// (for events: when attending). OptionIds is ordered for rank-choice questions (first = top choice).
    /// </summary>
    public static List<string> Validate(IReadOnlyList<Shape> questions, IReadOnlyList<AnswerDto> answers, bool enforceRequired)
    {
        var errors = new List<string>();
        // One answer per question: every answer sent is stored (Flatten), so a second one would skip the checks below.
        if (answers.GroupBy(a => a.QuestionId).Any(g => g.Count() > 1)) return ["Each question can be answered only once."];
        foreach (var q in questions)
        {
            var a = answers.FirstOrDefault(x => x.QuestionId == q.Id);
            var opts = a?.OptionIds ?? [];
            var answered = q.Type == QuestionType.Boolean ? a?.BoolValue != null : opts.Count > 0;
            if (q.IsRequired && enforceRequired && !answered) { errors.Add($"\"{q.Text}\" is required."); continue; }
            if (!answered) continue;
            if (opts.Any(id => !q.OptionIds.Contains(id))) errors.Add($"\"{q.Text}\" has an invalid choice.");
            if (opts.Distinct().Count() != opts.Count) errors.Add($"\"{q.Text}\" has a duplicate choice.");
            switch (q.Type)
            {
                case QuestionType.SelectOne when opts.Count != 1:
                    errors.Add($"Choose one answer for \"{q.Text}\"."); break;
                case QuestionType.SelectMany when q.ChoiceCount > 0 && opts.Count > q.ChoiceCount:
                    errors.Add($"Choose at most {q.ChoiceCount} for \"{q.Text}\"."); break;
                case QuestionType.RankChoice when q.ChoiceCount > 0 && opts.Count != Math.Min(q.ChoiceCount, q.OptionIds.Count):
                    errors.Add($"Rank exactly {Math.Min(q.ChoiceCount, q.OptionIds.Count)} choices for \"{q.Text}\"."); break;
            }
        }
        if (answers.Any(a => questions.All(q => q.Id != a.QuestionId))) errors.Add("Unknown question.");
        return errors;
    }

    /// <summary>One stored row per Yes/No answer or chosen option (Rank is set for rank-choice questions, 1 = first).</summary>
    public static IEnumerable<(int QuestionId, bool? BoolValue, int? OptionId, int? Rank)> Flatten(IReadOnlyList<Shape> questions, IReadOnlyList<AnswerDto> answers)
    {
        foreach (var a in answers)
        {
            var q = questions.First(x => x.Id == a.QuestionId);
            if (q.Type == QuestionType.Boolean)
            {
                if (a.BoolValue != null) yield return (q.Id, a.BoolValue, null, null);
                continue;
            }
            var opts = a.OptionIds ?? [];
            for (var i = 0; i < opts.Count; i++) yield return (q.Id, null, opts[i], q.Type == QuestionType.RankChoice ? i + 1 : null);
        }
    }

    /// <summary>
    /// An answer as text: "Yes" / "No", the chosen options separated by commas, or ranked ("1. Hiking, 2. Biking").
    /// Rows are the stored answer rows for one question; optionText names the options (removed ones too).
    /// </summary>
    public static string Describe(QuestionType type, IEnumerable<(bool? BoolValue, int? OptionId, int? Rank)> rows, Func<int, string?> optionText)
    {
        var list = rows.ToList();
        if (type == QuestionType.Boolean)
            return list.Select(r => r.BoolValue).FirstOrDefault(b => b != null) switch { true => "Yes", false => "No", _ => "" };
        var chosen = list.Where(r => r.OptionId != null).OrderBy(r => r.Rank ?? 0)
            .Select(r => optionText(r.OptionId!.Value) ?? "?").ToList();
        return type == QuestionType.RankChoice
            ? string.Join(", ", chosen.Select((t, i) => $"{i + 1}. {t}"))
            : string.Join(", ", chosen);
    }

    /// <summary>A CSV field, quoted when needed, never run as a formula (see CsvCell).</summary>
    public static string Csv(string? v) => CsvCell.Of(v);
}
