using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ScoutPages.Api.Services;

/// <summary>
/// A member's record from a remote system, everything in one place (stored as JSON in User.MemberRecord): only what's
/// complete. Ranks, merit badges and awards appear once earned (a completion date, or a status saying so); positions
/// once they have a name. Nothing private: no contact, family, health or birth details.
/// </summary>
public record MemberRecord(
    string Source, DateTime SyncedAt, string? MemberType, string? Rank,
    List<MemberRecord.Entry> Ranks, List<MemberRecord.Entry> MeritBadges, List<MemberRecord.Entry> Awards, List<MemberRecord.Position> Positions,
    DateOnly? YptExpiresOn = null)
{
    /// <summary>Something earned: its name, when (if known), and its picture (a merit badge's emblem).</summary>
    public record Entry(string Name, DateOnly? Date, string? Program, string? ImageUrl);
    /// <summary>A position held: current when it has no end date; its picture when Scoutbook gives one.</summary>
    public record Position(string Name, DateOnly? Start, DateOnly? End, bool Current, string? ImageUrl = null);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>The stored record, or null if there's none (or it can't be read).</summary>
    public static MemberRecord? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<MemberRecord>(json, Json); } catch (JsonException) { return null; }
    }

    // "Leader approved" isn't finished yet: a rank or badge counts once it's completed or awarded.
    private static readonly Regex Done = new(@"award|complet|earn", RegexOptions.IgnoreCase);
    private static readonly Regex NotDone = new(@"\bnot\b|progress|start|pending|open", RegexOptions.IgnoreCase);

    private static DateOnly? Date(string? s) => DateTime.TryParse(s, System.Globalization.CultureInfo.InvariantCulture,
        System.Globalization.DateTimeStyles.AdjustToUniversal, out var d) ? DateOnly.FromDateTime(d) : null;

    /// <summary>Earned: a completion date, an "awarded: true", or a status that says completed or awarded.</summary>
    private static bool Earned(ScoutbookClient.Item i) =>
        Date(i.Date) != null || string.Equals(i.Date, "true", StringComparison.OrdinalIgnoreCase)
        || (i.Status != null && Done.IsMatch(i.Status) && !NotDone.IsMatch(i.Status));

    private static List<Entry> EarnedOnly(IEnumerable<ScoutbookClient.Item> items) =>
        items.Where(i => !string.IsNullOrWhiteSpace(i.Name) && Earned(i))
            .Select(i => new Entry(i.Name.Trim(), Date(i.Date), string.IsNullOrWhiteSpace(i.Program) ? null : i.Program, i.ImageUrl))
            .DistinctBy(e => e.Name.ToLowerInvariant())
            .OrderBy(e => e.Date ?? DateOnly.MaxValue).ThenBy(e => e.Name).ToList();

    /// <summary>The unified record from what was read from Scoutbook.</summary>
    public static MemberRecord FromScoutbook(bool isYouth, string? rank, IEnumerable<ScoutbookClient.Item> ranks,
        IEnumerable<ScoutbookClient.Item> meritBadges, IEnumerable<ScoutbookClient.Item> awards, IEnumerable<ScoutbookClient.Item> positions,
        DateOnly? yptExpiresOn = null)
    {
        var earnedRanks = EarnedOnly(ranks);
        return new MemberRecord("Scoutbook", DateTime.UtcNow, isYouth ? "Youth" : "Adult",
            // The current rank only if it's one they've earned (or Scoutbook named it with no list to check against).
            earnedRanks.LastOrDefault(r => r.Date != null)?.Name ?? (earnedRanks.Count == 0 && isYouth ? rank : null),
            earnedRanks, EarnedOnly(meritBadges), EarnedOnly(awards),
            positions.Where(p => !string.IsNullOrWhiteSpace(p.Name))
                .Select(p => new Position(p.Name.Trim(), Date(p.StartDate), Date(p.EndDate), Date(p.EndDate) == null, p.ImageUrl))
                .DistinctBy(p => (p.Name.ToLowerInvariant(), p.Start))
                .OrderByDescending(p => p.Current).ThenByDescending(p => p.Start ?? DateOnly.MinValue).ToList(),
            yptExpiresOn);
    }
}
