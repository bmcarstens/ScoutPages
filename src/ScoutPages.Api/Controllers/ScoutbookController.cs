using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using ScoutPages.Api.Services;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Enums;
using ScoutPages.Infrastructure.Data;
using static ScoutPages.Api.Services.ScoutbookClient;

namespace ScoutPages.Api.Controllers;

/// <summary>
/// Admin > Scoutbook (User Managers and System Managers, in units whose type has the scoutbookSync feature: packs and
/// troops): reads a member from Scoutbook by BSA member ID and compares it with the ScoutPages member who has the same
/// member ID. It changes nothing in Scoutbook. Looking up writes nothing to ScoutPages either; Sync saves the member's
/// Member Record (User.MemberRecord), a youth member's current rank and an adult's Youth Protection Training date, and
/// audits it, with how the two records were matched. The manager signs in with their own Scoutbook account; the password
/// is used once and never kept, and the token stays in this server's memory for their session only. See ScoutbookClient
/// for the (unofficial) endpoints.
/// </summary>
[Authorize, Route("api/scoutbook")]
public class ScoutbookController(ScoutbookClient scoutbook, IMemoryCache cache, AppDbContext db, TenantContext tenant, Audit audit,
    ILogger<ScoutbookController> log) : ApiControllerBase
{
    /// <summary>
    /// Why this request can't use Scoutbook sync, or null: a User Manager or System Manager's own session (not someone
    /// being emulated), in a unit whose type has the feature.
    /// </summary>
    private IActionResult? Denied()
    {
        if (!(Me.Has(SystemRoles.UserManager) || Me.Has(SystemRoles.SystemManager)) || Me.EmulatedBy != null)
            return Forbidden("Only User Managers and System Managers can sync from Scoutbook.");
        if (!UnitTypes.Get(UnitType).Features.ScoutbookSync)
            return Forbidden($"Scoutbook sync isn't available for a {UnitTypes.Get(UnitType).Name.ToLowerInvariant()}.");
        return null;
    }
    private string Key => $"scoutbook:{tenant.OrganizationId}:{Me.Id}";
    /// <summary>The longest a Scoutbook session is kept here, whatever the token allows.</summary>
    private static readonly TimeSpan MaxSession = TimeSpan.FromHours(2);

    private Session? Current => cache.TryGetValue(Key, out Session? s) && s!.ExpiresAt > DateTime.UtcNow.AddMinutes(1) ? s : null;

    /// <summary>Whether you're signed in to Scoutbook here, and until when.</summary>
    [HttpGet("session")]
    public IActionResult GetSession()
    {
        if (Denied() is { } denied) return denied;
        var s = Current;
        return Ok(new { signedIn = s != null, s?.UserId, expiresAt = s?.ExpiresAt });
    }

    public record SignInRequest(string? Username, string? Password);

    /// <summary>
    /// Signs in to Scoutbook with your own account. Returns the units Scoutbook lists for you (best effort: their
    /// organization GUIDs are needed to look members up).
    /// </summary>
    [HttpPost("sign-in")]
    public async Task<IActionResult> SignIn([FromBody] SignInRequest req, CancellationToken ct)
    {
        if (Denied() is { } denied) return denied;
        if (string.IsNullOrWhiteSpace(req.Username) || string.IsNullOrEmpty(req.Password)) return Problem400("Enter your Scoutbook username and password.");
        try
        {
            var s = await scoutbook.SignInAsync(req.Username.Trim(), req.Password, ct);
            var until = s.ExpiresAt < DateTime.UtcNow + MaxSession ? s.ExpiresAt : DateTime.UtcNow + MaxSession;
            cache.Set(Key, s with { ExpiresAt = until }, until);
            log.LogInformation("Scoutbook: member {UserId} signed in to Scoutbook", Me.Id);
            return Ok(new { signedIn = true, s.UserId, expiresAt = until, units = await UnitsAsync(s, ct) });
        }
        catch (ScoutbookException ex) { return Problem400(ex.Message); }
    }

    /// <summary>Forgets the Scoutbook session.</summary>
    [HttpPost("sign-out")]
    public IActionResult SignOut()
    {
        if (Denied() is { } denied) return denied;
        cache.Remove(Key);
        return NoContent();
    }

    /// <summary>Your units in Scoutbook (from your profile's positions), best effort.</summary>
    [HttpGet("units")]
    public async Task<IActionResult> Units(CancellationToken ct)
    {
        if (Denied() is { } denied) return denied;
        if (Current is not { } s) return Problem400("Sign in to Scoutbook first.");
        return Ok(await UnitsAsync(s, ct));
    }

    private async Task<object> UnitsAsync(Session s, CancellationToken ct)
    {
        if (s.UserId == null) return new { units = Array.Empty<object>(), error = "Scoutbook didn't say who you are, so your units can't be listed." };
        try
        {
            var profile = await scoutbook.GetAsync(s, $"/persons/v2/{Uri.EscapeDataString(s.UserId)}/personprofile", ct);
            var units = Objects(profile)
                .Select(o => new
                {
                    guid = Pick(o, "organizationGuid", "orgGuid", "unitGuid"),
                    name = Pick(o, "organizationName", "unitName", "orgName", "name"),
                    position = Pick(o, "positionName", "position"),
                })
                .Where(u => u.guid != null)
                .GroupBy(u => u.guid!, StringComparer.OrdinalIgnoreCase)
                .Select(g => new { guid = g.Key, name = g.Select(u => u.name).FirstOrDefault(n => n != null), positions = g.Select(u => u.position).Where(p => p != null).Distinct() })
                .ToList();
            return new { units, error = units.Count == 0 ? "No units were found in your Scoutbook profile. Enter your unit's organization GUID instead." : null };
        }
        catch (ScoutbookException ex) { return new { units = Array.Empty<object>(), error = ex.Message }; }
    }

    public record LookupRequest(string? MemberId, string? OrganizationGuid);

    /// <summary>
    /// Finds a member by BSA member ID in the unit's Scoutbook rosters (youth, then adults) and reads their ranks,
    /// merit badges, awards and positions. Alongside: the ScoutPages member with the same member ID, how the two
    /// compare, and the Member Record a sync would save. Each Scoutbook section reports its own error, so one failing
    /// call doesn't hide the rest. Reads only.
    /// </summary>
    [HttpPost("lookup")]
    public async Task<IActionResult> Lookup([FromBody] LookupRequest req, CancellationToken ct)
    {
        if (Denied() is { } denied) return denied;
        if (Check(req) is { } problem) return problem;
        var memberId = req.MemberId!.Trim();
        Fetched f;
        try { f = await FetchAsync(Current!, memberId, req.OrganizationGuid!.Trim(), ct); }
        catch (ExpiredException) { return Expired(); }
        var local = await LocalAsync(memberId, ct);
        if (!f.Found) return Ok(new { found = false, memberId, f.Errors, local, comparison = (object?)null, canSync = false });
        var record = f.ToRecord();
        return Ok(new
        {
            found = true, memberId, f.Errors, local, canSync = local != null,
            scoutbook = new
            {
                name = f.Name, memberId = f.MemberId ?? memberId, userId = f.UserId, isYouth = f.IsYouth, rank = f.Rank,
                yptExpiresOn = f.YptExpiresOn, yptStatus = f.IsYouth ? null : YouthProtection.Status(f.YptExpiresOn),
                ranks = f.Ranks, meritBadges = f.MeritBadges, awards = f.Awards, positions = f.Positions, raw = f.Raw,
            },
            // What a sync would save: only what's complete.
            memberRecord = record,
            comparison = local == null ? null : Compare(f.Name ?? "", f.Rank, f.Awards, f.Positions, f.MeritBadges, f.IsYouth, local),
        });
    }

    /// <summary>
    /// Saves the member's Scoutbook record to the ScoutPages member with the same member ID (their Member Record,
    /// replacing any earlier one). Reads only from Scoutbook; the only change is that field in ScoutPages (audited).
    /// </summary>
    [HttpPost("sync")]
    public async Task<IActionResult> Sync([FromBody] LookupRequest req, CancellationToken ct)
    {
        if (Denied() is { } denied) return denied;
        if (Check(req) is { } problem) return problem;
        var memberId = req.MemberId!.Trim();
        var matches = await db.Users.Where(x => !x.IsDeleted && x.ScoutAccountId != null && x.ScoutAccountId.Trim() == memberId).Take(2).ToListAsync(ct);
        if (matches.Count == 0) return Problem400($"No ScoutPages member has member ID {memberId}.");
        if (matches.Count > 1) return Problem400($"More than one ScoutPages member has member ID {memberId}. Correct it on their profiles first.");
        var user = matches[0];
        Fetched f;
        try { f = await FetchAsync(Current!, memberId, req.OrganizationGuid!.Trim(), ct); }
        catch (ExpiredException) { return Expired(); }
        if (!f.Found) return Problem400($"Member ID {memberId} isn't on this unit's Scoutbook rosters, so there's nothing to sync.");
        var nameNote = NameNote(user, f, memberId);
        var record = f.ToRecord();
        user.MemberRecord = record.ToJson();
        var ypt = ApplyYpt(user, f);
        var rank = ApplyRank(user, f, await UnitRanksAsync(ct));
        await db.SaveChangesAsync(ct);
        await audit.LogAsync("MemberRecordSynced", "User", user.Id,
            $"source=Scoutbook; memberId={memberId}; ranks={record.Ranks.Count}; meritBadges={record.MeritBadges.Count}; awards={record.Awards.Count}; positions={record.Positions.Count}; ypt={ypt}; rank={rank.Audit}{(nameNote == null ? "" : $"; scoutbookName={f.Name}")}");
        return Ok(new { userId = user.Id, user.DisplayName, memberRecord = record, f.Errors, nameNote, yptUpdated = ypt != "unchanged",
            rank = rank.Result, rankUpdated = rank.Result.Status == "updated", match = Match(user, f, memberId) });
    }

    public record SyncAllRequest(string? OrganizationGuid);

    /// <summary>Pause between members when syncing everyone, to go easy on Scoutbook.</summary>
    private static readonly TimeSpan SyncAllPause = TimeSpan.FromMilliseconds(300);

    /// <summary>
    /// Syncs every ScoutPages member with a member ID who's on the unit's Scoutbook rosters (read once), one at a time:
    /// each gets their Member Record saved (audited), replacing any earlier one. Members not on the rosters are left as
    /// they are. Reads only from Scoutbook. Returns what happened to each member.
    /// </summary>
    [HttpPost("sync-all")]
    public async Task<IActionResult> SyncAll([FromBody] SyncAllRequest req, CancellationToken ct)
    {
        if (Denied() is { } denied) return denied;
        var org = req.OrganizationGuid?.Trim();
        if (string.IsNullOrEmpty(org) || !Guid.TryParse(org, out _)) return Problem400("Choose your unit (or enter its Scoutbook organization GUID).");
        if (Current is not { } s) return Problem400("Your Scoutbook sign-in has expired. Sign in again.");
        var members = await db.Users.Where(x => !x.IsDeleted && x.ScoutAccountId != null && x.ScoutAccountId.Trim() != "")
            .OrderBy(x => x.DisplayName).ToListAsync(ct);
        if (members.Count == 0) return Problem400("No ScoutPages member has a member ID yet, so there's nobody to match in Scoutbook.");

        Rosters rosters;
        try { rosters = await RostersAsync(s, org, ct); }
        catch (ExpiredException) { return Expired(); }
        if (rosters.Youth == null && rosters.Adults == null)
            return Problem400("Couldn't read this unit's Scoutbook rosters. " + string.Join(" ", rosters.Errors));

        var results = new List<object>();
        int synced = 0, notFound = 0, failed = 0, ranksUpdated = 0;
        var unitRanks = await UnitRanksAsync(ct);
        var shared = members.GroupBy(x => x.ScoutAccountId!.Trim()).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        foreach (var u in members)
        {
            var memberId = u.ScoutAccountId!.Trim();
            if (shared.Contains(memberId))
            {
                failed++;
                results.Add(new { userId = u.Id, u.DisplayName, memberId, status = "failed", errors = new[] { "Another member has the same member ID." },
                    match = new { memberId = new { scoutPages = memberId, matches = false, note = "More than one ScoutPages member has this member ID." } } });
                continue;
            }
            if (FindMember(rosters.Youth, memberId) == null && FindMember(rosters.Adults, memberId) == null)
            {
                notFound++;
                results.Add(new { userId = u.Id, u.DisplayName, memberId, status = "notFound",
                    match = new { memberId = new { scoutPages = memberId, scoutbook = (string?)null, matches = false, note = "Not on this unit's Scoutbook rosters." } } });
                continue;
            }
            try
            {
                var f = await FetchAsync(s, memberId, org, ct, rosters);
                var nameNote = NameNote(u, f, memberId);
                var record = f.ToRecord();
                u.MemberRecord = record.ToJson();
                var ypt = ApplyYpt(u, f);
                var rank = ApplyRank(u, f, unitRanks);
                await db.SaveChangesAsync(ct);
                await audit.LogAsync("MemberRecordSynced", "User", u.Id,
                    $"source=Scoutbook; memberId={memberId}; ranks={record.Ranks.Count}; meritBadges={record.MeritBadges.Count}; awards={record.Awards.Count}; positions={record.Positions.Count}; ypt={ypt}; rank={rank.Audit}{(nameNote == null ? "" : $"; scoutbookName={f.Name}")}; all=true");
                synced++;
                if (rank.Result.Status == "updated") ranksUpdated++;
                results.Add(new { userId = u.Id, u.DisplayName, memberId, status = "synced", f.Errors, nameNote, scoutbookName = f.Name,
                    counts = new { ranks = record.Ranks.Count, meritBadges = record.MeritBadges.Count, awards = record.Awards.Count, positions = record.Positions.Count },
                    yptExpiresOn = record.YptExpiresOn, yptUpdated = ypt != "unchanged", rank = rank.Result, match = Match(u, f, memberId) });
            }
            catch (ExpiredException)
            {
                // The sign-in ran out partway: keep what's done and say where it stopped.
                cache.Remove(Key);
                return Ok(new { synced, notFound, failed, ranksUpdated, stopped = $"Your Scoutbook sign-in expired at {u.DisplayName}. Sign in again and sync the rest.", rosterErrors = rosters.Errors, results });
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failed++;
                log.LogWarning(ex, "Scoutbook: syncing member {UserId} failed", u.Id);
                results.Add(new { userId = u.Id, u.DisplayName, memberId, status = "failed", errors = new[] { ex.Message } });
            }
            await Task.Delay(SyncAllPause, ct);
        }
        await audit.LogAsync("MemberRecordsSyncedAll", detail: $"source=Scoutbook; synced={synced}; notFound={notFound}; failed={failed}; ranksUpdated={ranksUpdated}");
        return Ok(new { synced, notFound, failed, ranksUpdated, stopped = (string?)null, rosterErrors = rosters.Errors, results });
    }

    /// <summary>Whether Scoutbook's name for a member ID has the same last name as the ScoutPages member (shown in the match details).</summary>
    /// <summary>A note when Scoutbook's name for the member ID isn't the ScoutPages member's name (synced anyway); else null.</summary>
    private static string? NameNote(User u, Fetched f, string memberId) =>
        SameName(u.DisplayName, f.Name) ? null
        : SameSurname(u.DisplayName, f.Name) ? $"Scoutbook calls member {memberId} {f.Name ?? "(no name)"}, not {u.DisplayName}."
        : $"Scoutbook's member {memberId} is {f.Name ?? "unnamed"}, a different last name from {u.DisplayName}. Check the member ID on their profile.";

    private static bool SameSurname(string? ours, string? theirs)
    {
        static string? Last(string? name) => name?.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries)
            .Select(w => new string(w.Where(char.IsLetter).ToArray())).LastOrDefault(w => w.Length > 1 && !Suffixes.Contains(w));
        var a = Last(ours); var b = Last(theirs);
        return a != null && b != null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }
    private static readonly HashSet<string> Suffixes = new(StringComparer.OrdinalIgnoreCase) { "Jr", "Sr", "II", "III", "IV" };

    /// <summary>Whether the whole names match: the same once tidied, or at least two words in common.</summary>
    private static bool SameName(string? ours, string? theirs)
    {
        if (ours == null || theirs == null) return false;
        return Norm(ours) == Norm(theirs) || Norm(ours).Split(' ').Intersect(Norm(theirs).Split(' ')).Count() >= 2;
    }

    /// <summary>
    /// How a ScoutPages member and a Scoutbook record were matched: the member ID they share, which roster the record
    /// is on, and how the names and member types compare.
    /// </summary>
    private static object Match(User u, Fetched f, string memberId) => new
    {
        memberId = new { scoutPages = u.ScoutAccountId?.Trim(), scoutbook = f.MemberId ?? memberId,
            matches = string.Equals(u.ScoutAccountId?.Trim(), f.MemberId ?? memberId, StringComparison.OrdinalIgnoreCase) },
        roster = f.IsYouth ? "youth" : "adult",
        name = new { scoutPages = u.DisplayName, scoutbook = f.Name, surnameMatches = SameSurname(u.DisplayName, f.Name), fullNameMatches = SameName(u.DisplayName, f.Name) },
        memberType = new { scoutPages = u.UserType == UserType.Scout ? "Youth" : "Adult", scoutbook = f.IsYouth ? "Youth" : "Adult",
            matches = f.IsYouth == (u.UserType == UserType.Scout) },
    };

    /// <summary>The unit's ranks (its type's), to match Scoutbook's by name.</summary>
    private Task<List<Rank>> UnitRanksAsync(CancellationToken ct) => db.Ranks.Where(r => r.OrgType == UnitType).ToListAsync(ct);

    /// <summary>What happened to a member's rank in a sync.</summary>
    public record RankResult(string Status, string? Scoutbook, string? Before, string? After, string? Note = null);

    /// <summary>
    /// A youth member's rank from Scoutbook: the most recently awarded rank this unit has (by name, loosely: "Life
    /// Scout" is Life), else Scoutbook's current rank. Changed only when it's a rank of this unit; adults and youth with
    /// no rank in Scoutbook are left as they are.
    /// </summary>
    private static (RankResult Result, string Audit) ApplyRank(User u, Fetched f, List<Rank> ranks)
    {
        var before = ranks.FirstOrDefault(r => r.Id == u.RankId)?.Title;
        if (!f.IsYouth || u.UserType != UserType.Scout)
            return (new RankResult("notYouth", null, before, before, "Rank is only for youth members."), "n/a");
        Rank? Find(string? name) => name == null ? null : ranks.FirstOrDefault(r => Norm(r.Title) == Norm(name));
        string? scoutbookRank = null; Rank? match = null;
        foreach (var r in f.Ranks.Where(r => r.Date != null && DateTime.TryParse(r.Date, out _)).OrderByDescending(r => DateTime.Parse(r.Date!)))
            if (Find(r.Name) is { } m) { scoutbookRank = r.Name; match = m; break; }
        if (match == null && f.Rank != null) { scoutbookRank = f.Rank; match = Find(f.Rank); }
        if (scoutbookRank == null) return (new RankResult("none", null, before, before, "Scoutbook has no rank for them yet."), "none");
        if (match == null)
            return (new RankResult("noMatch", scoutbookRank, before, before, $"This unit has no rank called {scoutbookRank}; add it on Admin > Ranks & awards."), $"nomatch:{scoutbookRank}");
        if (match.Id == u.RankId) return (new RankResult("unchanged", scoutbookRank, before, before), "unchanged");
        u.RankId = match.Id;
        return (new RankResult("updated", scoutbookRank, before, match.Title), $"{before ?? "none"}->{match.Title}");
    }

    /// <summary>
    /// Saves the Youth Protection Training expiration Scoutbook gave for an adult (none given: left as it is). Returns
    /// what happened, for the audit log.
    /// </summary>
    private static string ApplyYpt(User user, Fetched f)
    {
        if (f.IsYouth || user.UserType == UserType.Scout || f.YptExpiresOn is not { } d) return "unchanged";
        if (user.YptExpiresOn == d && user.YptSource == "Scoutbook") return "unchanged";
        user.YptExpiresOn = d; user.YptSource = "Scoutbook"; user.YptUpdatedAt = DateTime.UtcNow;
        return $"{d:yyyy-MM-dd}";
    }

    private IActionResult? Check(LookupRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.MemberId)) return Problem400("Enter a member ID.");
        var org = req.OrganizationGuid?.Trim();
        if (string.IsNullOrEmpty(org) || !Guid.TryParse(org, out _)) return Problem400("Choose your unit (or enter its Scoutbook organization GUID).");
        if (Current == null) return Problem400("Your Scoutbook sign-in has expired. Sign in again.");
        return null;
    }

    /// <summary>Scoutbook said the sign-in is no longer good.</summary>
    private class ExpiredException : Exception;

    /// <summary>What Scoutbook has for a member (read loosely), and what couldn't be read.</summary>
    private record Fetched(bool Found, List<string> Errors, string? Name = null, string? MemberId = null, string? UserId = null, bool IsYouth = false,
        string? Rank = null, List<Item>? RankList = null, List<Item>? BadgeList = null, List<Item>? AwardList = null, List<Item>? PositionList = null, object? Raw = null,
        DateOnly? YptExpiresOn = null)
    {
        public List<Item> Ranks => RankList ?? [];
        public List<Item> MeritBadges => BadgeList ?? [];
        public List<Item> Awards => AwardList ?? [];
        public List<Item> Positions => PositionList ?? [];
        public MemberRecord ToRecord() => MemberRecord.FromScoutbook(IsYouth, Rank, Ranks, MeritBadges, Awards, Positions, YptExpiresOn);
    }

    /// <summary>A unit's Scoutbook rosters, read once for syncing everyone (null when one couldn't be read).</summary>
    private record Rosters(JsonNode? Youth, JsonNode? Adults, List<string> Errors);

    private async Task<Rosters> RostersAsync(Session s, string org, CancellationToken ct)
    {
        var errors = new List<string>();
        JsonNode? youth = null, adults = null;
        try { youth = await scoutbook.GetAsync(s, $"/organizations/v2/units/{org}/youths", ct); }
        catch (ScoutbookException ex) { if (ex.Status == 401) throw new ExpiredException(); errors.Add("Youth roster: " + ex.Message); }
        try { adults = await scoutbook.QueryAsync(s, $"/organizations/v2/{org}/adults", ct); }
        catch (ScoutbookException ex) { if (ex.Status == 401) throw new ExpiredException(); errors.Add("Adult roster: " + ex.Message); }
        return new Rosters(youth, adults, errors);
    }

    /// <summary>
    /// Reads the member from Scoutbook: the rosters (or the ones already read), then (youth) their advancement and
    /// leadership. Reads only.
    /// </summary>
    private async Task<Fetched> FetchAsync(Session s, string memberId, string org, CancellationToken ct, Rosters? rosters = null)
    {
        var errors = new List<string>();
        // 1. The member in the unit's rosters: youth first, then adults.
        JsonObject? entry = null; var isYouth = false;
        if (rosters != null)
        {
            entry = FindMember(rosters.Youth, memberId);
            isYouth = entry != null;
            entry ??= FindMember(rosters.Adults, memberId);
        }
        else
        {
            try
            {
                entry = FindMember(await scoutbook.GetAsync(s, $"/organizations/v2/units/{org}/youths", ct), memberId);
                isYouth = entry != null;
            }
            catch (ScoutbookException ex) { if (ex.Status == 401) throw new ExpiredException(); errors.Add("Youth roster: " + ex.Message); }
            if (entry == null)
                try { entry = FindMember(await scoutbook.QueryAsync(s, $"/organizations/v2/{org}/adults", ct), memberId); }
                catch (ScoutbookException ex) { if (ex.Status == 401) throw new ExpiredException(); errors.Add("Adult roster: " + ex.Message); }
        }
        if (entry == null) return new Fetched(false, errors);

        var userId = Pick(entry, "userId", "userID", "personId");
        var first = Pick(entry, "nickName", "nickname", "firstName");
        var name = string.Join(" ", new[] { first, Pick(entry, "lastName") }.Where(x => x != null));
        if (name.Length == 0) name = Pick(entry, "name", "fullName", "displayName") ?? "(no name)";

        // 2. Advancement (youth) and positions. Each part on its own, so one failure doesn't hide the rest.
        async Task<(List<Item> Items, JsonNode? Raw, string? Error)> Section(string label, string path)
        {
            try { var json = await scoutbook.GetAsync(s, path, ct); return (Items(json), Redact(json), null); }
            catch (ScoutbookException ex) { return ([], null, $"{label}: {ex.Message}"); }
        }
        (List<Item> Items, JsonNode? Raw, string? Error) ranks = ([], null, null), badges = ([], null, null), awards = ([], null, null), leadership = ([], null, null);
        if (isYouth && userId != null)
        {
            var id = Uri.EscapeDataString(userId);
            ranks = await Section("Ranks", $"/advancements/v2/youth/{id}/ranks");
            badges = await Section("Merit badges", $"/advancements/v2/youth/{id}/meritBadges");
            awards = await Section("Awards", $"/advancements/v2/youth/{id}/awards");
            leadership = await Section("Leadership positions", $"/advancements/youth/{id}/leadershipPositionHistory?summary");
        }
        else if (isYouth) errors.Add("Scoutbook's roster gave no user ID for this youth member, so their advancement can't be read.");
        errors.AddRange(new[] { ranks.Error, badges.Error, awards.Error, leadership.Error }.OfType<string>());
        // Badges without a picture in the youth's record get it from Scoutbook's merit badge list, by name.
        if (badges.Items.Any(b => b.ImageUrl == null) && await BadgeImagesAsync(s, ct) is { } images)
            badges.Items = badges.Items.Select(b => b.ImageUrl == null && images.TryGetValue(Norm(b.Name), out var url) ? b with { ImageUrl = url } : b).ToList();

        // Positions: a youth member's leadership history, plus whatever the roster lists (an adult's registered positions).
        var rosterPositions = Items(new JsonArray(entry.Where(kv => kv.Value is JsonArray && kv.Key.Contains("position", StringComparison.OrdinalIgnoreCase))
            .Select(kv => kv.Value!.DeepClone()).ToArray()));
        var positions = leadership.Items.Concat(rosterPositions).DistinctBy(p => (p.Name, p.StartDate)).ToList();
        var rank = LatestRank(ranks.Items) ?? Pick(entry, "currentRank", "rankName", "highestRanksAwarded", "rank");

        // Youth Protection Training (adults): the later of the roster's date and the one in their training record.
        DateOnly? ypt = null; JsonNode? trainingRaw = null;
        if (!isYouth)
        {
            ypt = YptExpiration(entry);
            if (userId != null)
            {
                var (date, raw, error) = await TrainingYptAsync(s, userId, ct);
                trainingRaw = raw;
                if (date is { } d && (ypt == null || d > ypt)) ypt = d;
                if (error != null && ypt == null) errors.Add(error);
            }
        }
        return new Fetched(true, errors, name, Pick(entry, "memberId", "memberID", "bsaMemberId"), userId, isYouth, rank,
            ranks.Items, badges.Items, awards.Items, positions,
            new { roster = Redact(entry), ranks = ranks.Raw, meritBadges = badges.Raw, awards = awards.Raw, leadership = leadership.Raw, training = trainingRaw },
            ypt);
    }

    /// <summary>
    /// Scoutbook paths for an adult's training record, tried in order until one gives a Youth Protection Training
    /// expiration (Scoutbook's API is undocumented, so more than one is tried).
    /// </summary>
    private static readonly string[] TrainingPaths = ["/advancements/v2/{0}/trainings/ypt", "/advancements/v2/users/{0}/trainings"];

    /// <summary>
    /// When an adult's Youth Protection Training expires, from their Scoutbook training record. An error only when no
    /// path could be read. Reads only.
    /// </summary>
    private async Task<(DateOnly? Date, JsonNode? Raw, string? Error)> TrainingYptAsync(Session s, string userId, CancellationToken ct)
    {
        string? error = null; JsonNode? firstRaw = null;
        foreach (var path in TrainingPaths)
        {
            try
            {
                var json = await scoutbook.GetAsync(s, string.Format(path, Uri.EscapeDataString(userId)), ct);
                firstRaw ??= Redact(json);
                // The YPT path's whole answer is about Youth Protection, so its dates count wherever they're kept.
                var dates = path.EndsWith("/ypt") ? new JsonObject { ["ypt"] = json?.DeepClone() } : json;
                if (YptExpiration(dates) is { } d) return (d, Redact(json), null);
                error = null;
            }
            catch (ScoutbookException ex)
            {
                if (ex.Status == 401) throw new ExpiredException();
                if (firstRaw == null) error = "Training record: " + ex.Message;
            }
        }
        return (null, firstRaw, error);
    }

    private const string BadgeCatalogKey = "scoutbook:merit-badge-images";

    /// <summary>
    /// Merit badge emblems by name, from Scoutbook's merit badge list (the same for everyone; kept for a day). Null when
    /// it can't be read: the badges are then shown without pictures.
    /// </summary>
    private async Task<Dictionary<string, string>?> BadgeImagesAsync(Session s, CancellationToken ct)
    {
        if (cache.TryGetValue(BadgeCatalogKey, out Dictionary<string, string>? cached)) return cached;
        try
        {
            var catalog = await scoutbook.GetAsync(s, "/advancements/v2/meritBadges", ct);
            var images = new Dictionary<string, string>();
            foreach (var b in Items(catalog))
                if (b.ImageUrl != null) images.TryAdd(Norm(b.Name), b.ImageUrl);
            cache.Set(BadgeCatalogKey, images, TimeSpan.FromDays(1));
            return images;
        }
        catch (ScoutbookException ex)
        {
            log.LogInformation("Scoutbook: merit badge list unavailable: {Error}", ex.Message);
            return null;
        }
    }

    private IActionResult Expired() { cache.Remove(Key); return Problem400("Your Scoutbook sign-in has expired. Sign in again."); }

    /// <summary>The roster record whose member ID matches.</summary>
    private static JsonObject? FindMember(JsonNode? roster, string memberId) =>
        Objects(roster).FirstOrDefault(o => string.Equals(Pick(o, "memberId", "memberID", "bsaMemberId", "memberNumber"), memberId, StringComparison.OrdinalIgnoreCase));

    /// <summary>The most recently awarded rank (a rank with an award date), if Scoutbook gave dates.</summary>
    private static string? LatestRank(List<Item> ranks) =>
        ranks.Where(r => r.Date != null && DateTime.TryParse(r.Date, out _)).OrderBy(r => DateTime.Parse(r.Date!)).LastOrDefault()?.Name;

    public record LocalMember(int Id, string DisplayName, UserType UserType, string? Rank, List<string> Awards, List<string> Positions, bool IsActive);

    /// <summary>The ScoutPages member in this unit with this member ID (read only).</summary>
    private async Task<LocalMember?> LocalAsync(string memberId, CancellationToken ct)
    {
        var u = await db.Users.AsNoTracking().Where(x => !x.IsDeleted && x.ScoutAccountId != null && x.ScoutAccountId.Trim() == memberId)
            .Select(x => new
            {
                x.Id, x.DisplayName, x.UserType, x.IsActive, rank = x.UserType == UserType.Scout ? x.Rank!.Title : null,
                awards = x.Awards.OrderByDescending(a => a.DateEarned).Select(a => a.Award.Title).ToList(),
                positions = x.Positions.OrderBy(p => p.Position.Ordinal).Select(p => p.Position.Title).ToList(),
            }).FirstOrDefaultAsync(ct);
        return u == null ? null : new LocalMember(u.Id, u.DisplayName, u.UserType, u.rank, u.awards, u.positions, u.IsActive);
    }

    /// <summary>"Life Scout" ~ "life", "Den Chief" ~ "den chief": compares names loosely.</summary>
    private static string Norm(string s) =>
        System.Text.RegularExpressions.Regex.Replace(s.ToLowerInvariant().Replace(" scout", "").Replace(" rank", ""), "[^a-z0-9]+", " ").Trim();

    private static object Compare(string name, string? rank, List<Item> awards, List<Item> positions, List<Item> badges, bool isYouth, LocalMember local)
    {
        static object Sets(IEnumerable<string> scoutbook, IEnumerable<string> scoutPages)
        {
            var sb = scoutbook.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var sp = scoutPages.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var spNorm = sp.Select(Norm).ToHashSet(); var sbNorm = sb.Select(Norm).ToHashSet();
            return new
            {
                both = sb.Where(x => spNorm.Contains(Norm(x))).ToList(),
                onlyScoutbook = sb.Where(x => !spNorm.Contains(Norm(x))).ToList(),
                onlyScoutPages = sp.Where(x => !sbNorm.Contains(Norm(x))).ToList(),
            };
        }
        var nameMatch = SameName(local.DisplayName, name);
        return new
        {
            name = new { scoutbook = name, scoutPages = local.DisplayName, matches = nameMatch },
            memberType = new { scoutbook = isYouth ? "Youth" : "Adult", scoutPages = local.UserType == UserType.Scout ? "Youth" : "Adult",
                matches = isYouth == (local.UserType == UserType.Scout) },
            rank = new { scoutbook = rank, scoutPages = local.Rank, matches = rank != null && local.Rank != null && Norm(rank) == Norm(local.Rank) },
            awards = Sets(awards.Select(a => a.Name), local.Awards),
            positions = Sets(positions.Where(p => p.EndDate == null).Select(p => p.Name), local.Positions),
            meritBadges = new { scoutbook = badges.Count, note = "ScoutPages doesn't track merit badges, so they'd be new information." },
        };
    }
}
