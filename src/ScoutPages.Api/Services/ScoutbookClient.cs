using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ScoutPages.Api.Services;

/// <summary>
/// A read-only, experimental connection to Scoutbook (Admin > Scoutbook test). Scouting America publishes no Scoutbook
/// API: this uses the unofficial endpoints behind Scoutbook Plus (api.scouting.org, sign-in at auth.scouting.org), as
/// documented by the community (github.com/craighagan/scouting-america-mcp, github.com/scouting-commons/scouting-api).
/// They can change or stop working at any time, and their response fields aren't documented, so everything here reads
/// them loosely. It only reads: the only POSTs are the sign-in and the adult roster query (which takes an empty body).
/// </summary>
public class ScoutbookClient(IHttpClientFactory http)
{
    public const string HttpClientName = "scoutbook";
    public const string AuthBase = "https://auth.scouting.org";
    public const string ApiBase = "https://api.scouting.org";
    private const string Origin = "https://advancements.scouting.org";

    /// <summary>A Scoutbook sign-in: the bearer token (never the password) and who it is.</summary>
    public record Session(string Token, string? UserId, string? PersonGuid, DateTime ExpiresAt);

    /// <summary>A call that didn't work: the HTTP status (0 when Scoutbook couldn't be reached) and why.</summary>
    public class ScoutbookException(int status, string message) : Exception(message)
    {
        public int Status { get; } = status;
    }

    /// <summary>Signs in with the member's own Scoutbook username and password; only the token is kept.</summary>
    public async Task<Session> SignInAsync(string username, string password, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{AuthBase}/api/users/{Uri.EscapeDataString(username)}/authenticate")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { password }), Encoding.UTF8, "application/json"),
        };
        req.Headers.Accept.Add(MediaTypeWithQualityHeaderValue.Parse("application/json; version=2"));
        req.Headers.TryAddWithoutValidation("Origin", Origin);
        req.Headers.Referrer = new Uri(Origin + "/");
        var json = await SendAsync(req, ct);
        var token = Str(json?["token"]) ?? throw new ScoutbookException(502, "Scoutbook didn't return a sign-in token.");
        var expires = TokenExpiry(token) ?? DateTime.UtcNow.AddHours(1);
        return new Session(token, Str(json?["account"]?["userId"]) ?? Str(json?["userId"]), Str(json?["personGuid"]), expires);
    }

    public Task<JsonNode?> GetAsync(Session s, string path, CancellationToken ct) => CallAsync(s, HttpMethod.Get, path, null, ct);

    /// <summary>Scoutbook's adult roster is a POST query with an empty body; it changes nothing.</summary>
    public Task<JsonNode?> QueryAsync(Session s, string path, CancellationToken ct) => CallAsync(s, HttpMethod.Post, path, "{}", ct);

    private async Task<JsonNode?> CallAsync(Session s, HttpMethod method, string path, string? body, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(method, ApiBase + path);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", s.Token);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (body != null) req.Content = new StringContent(body, Encoding.UTF8, "application/json");
        return await SendAsync(req, ct);
    }

    private async Task<JsonNode?> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        HttpResponseMessage resp;
        try { resp = await http.CreateClient(HttpClientName).SendAsync(req, ct); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new ScoutbookException(0, "Couldn't reach Scoutbook: " + ex.Message);
        }
        using (resp)
        {
            var text = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
                throw new ScoutbookException((int)resp.StatusCode, resp.StatusCode switch
                {
                    HttpStatusCode.Unauthorized => "Scoutbook refused the sign-in (wrong username or password, or the session expired).",
                    HttpStatusCode.Forbidden => "Your Scoutbook account isn't allowed to see this.",
                    HttpStatusCode.NotFound => "Scoutbook has no such record (or this endpoint has changed).",
                    _ => $"Scoutbook answered {(int)resp.StatusCode} {resp.ReasonPhrase}.",
                });
            if (string.IsNullOrWhiteSpace(text)) return null;
            try { return JsonNode.Parse(text); }
            catch (JsonException) { throw new ScoutbookException(502, "Scoutbook's answer wasn't JSON (the endpoint may have changed)."); }
        }
    }

    /// <summary>The "exp" of a JWT, without checking its signature (only to know when to sign in again).</summary>
    private static DateTime? TokenExpiry(string token)
    {
        var parts = token.Split('.');
        if (parts.Length < 2) return null;
        try
        {
            var b64 = parts[1].Replace('-', '+').Replace('_', '/');
            b64 = b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '=');
            var exp = JsonNode.Parse(Convert.FromBase64String(b64))?["exp"]?.GetValue<long>();
            return exp == null ? null : DateTimeOffset.FromUnixTimeSeconds(exp.Value).UtcDateTime;
        }
        catch { return null; }
    }

    // ───────────── Reading Scoutbook's undocumented JSON loosely ─────────────

    /// <summary>A value as text (strings, numbers, booleans), or null.</summary>
    public static string? Str(JsonNode? n) => n is JsonValue v
        ? (v.TryGetValue<string>(out var s) ? (string.IsNullOrWhiteSpace(s) ? null : s.Trim()) : v.ToJsonString().Trim('"'))
        : null;

    /// <summary>The first of these keys (any case) an object has a value for.</summary>
    public static string? Pick(JsonObject o, params string[] keys)
    {
        foreach (var k in keys)
            foreach (var (key, value) in o)
                if (string.Equals(key, k, StringComparison.OrdinalIgnoreCase) && Str(value) is { } s) return s;
        return null;
    }

    /// <summary>Every object anywhere in the JSON (depth first).</summary>
    public static IEnumerable<JsonObject> Objects(JsonNode? n)
    {
        switch (n)
        {
            case JsonObject o:
                yield return o;
                foreach (var (_, v) in o) foreach (var x in Objects(v)) yield return x;
                break;
            case JsonArray a:
                foreach (var v in a) foreach (var x in Objects(v)) yield return x;
                break;
        }
    }

    private static readonly string[] NameKeys = ["name", "rankName", "meritBadgeName", "awardName", "positionName", "position", "title", "shortName"];
    private static readonly string[] StatusKeys = ["status", "rankStatus", "awardStatus", "meritBadgeStatus"];
    private static readonly string[] DateKeys = ["awardedDate", "dateAwarded", "dateEarned", "dateCompleted", "completedDate", "markedCompletedDate",
        "awarded"];

    /// <summary>One thing Scoutbook lists (a rank, badge, award or position) and its raw record's key fields.</summary>
    /// <param name="ImageUrl">Its picture (a merit badge's emblem), when Scoutbook gives an https link to one.</param>
    /// <param name="Date">When it was completed or awarded (a date, or "true" when Scoutbook only says it was).</param>
    public record Item(string Name, string? Status, string? Date, string? StartDate, string? EndDate, string? Program, string? ImageUrl = null);

    /// <summary>The first https link in a field whose name mentions an image or icon (imageUrl, imageUrl200, iconUrl…).</summary>
    public static string? ImageOf(JsonObject o) =>
        o.Where(kv => kv.Key.Contains("image", StringComparison.OrdinalIgnoreCase) || kv.Key.Contains("icon", StringComparison.OrdinalIgnoreCase))
            .Select(kv => Str(kv.Value))
            .FirstOrDefault(v => v != null && Uri.TryCreate(v, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps);

    /// <summary>
    /// A record with the plain values of the objects directly inside it ({ "meritBadge": { "name": … }, "status": … }), its
    /// own values first, so a name or picture one level down is found too.
    /// </summary>
    private static JsonObject Flat(JsonObject o)
    {
        var flat = new JsonObject();
        foreach (var (k, v) in o) if (v is JsonValue) flat[k] = v.DeepClone();
        foreach (var (_, v) in o)
            if (v is JsonObject child)
                foreach (var (k, cv) in child) if (cv is JsonValue && !flat.ContainsKey(k)) flat[k] = cv.DeepClone();
        return flat;
    }

    /// <summary>
    /// The named records in a response: objects inside arrays that have a name-like field. Records inside a matched one
    /// (a rank's requirements) aren't listed separately.
    /// </summary>
    public static List<Item> Items(JsonNode? n, string? program = null)
    {
        var list = new List<Item>();
        void Walk(JsonNode? node, bool inArray, string? prog)
        {
            switch (node)
            {
                case JsonObject o:
                    prog = Pick(o, "programName", "program") ?? prog;
                    if (inArray && Flat(o) is var f && Pick(f, NameKeys) is { } name)
                    {
                        list.Add(new Item(name, Pick(f, StatusKeys), Pick(f, DateKeys), Pick(f, "startDate", "dateStarted"), Pick(f, "endDate", "dateEnded"), prog, ImageOf(f)));
                        return;
                    }
                    foreach (var (_, v) in o) Walk(v, false, prog);
                    break;
                case JsonArray a:
                    foreach (var v in a) Walk(v, true, prog);
                    break;
            }
        }
        Walk(n, false, program);
        return list;
    }

    private static readonly Regex YptKey = new(@"ypt|youth_?protection|^yp", RegexOptions.IgnoreCase);
    private static readonly Regex YptName = new(@"\bypt\b|youth protection training|safeguarding youth|^\s*youth protection\s*$", RegexOptions.IgnoreCase);
    private static readonly Regex TrainingNameKey = new(@"name|title|course|training|code|description", RegexOptions.IgnoreCase);
    private static readonly Regex ExpiryKey = new(@"expir|valid_?(until|thru|through)|due_?date", RegexOptions.IgnoreCase);

    private static DateOnly? AsDate(JsonNode? n) => Str(n) is { } s && DateTime.TryParse(s, System.Globalization.CultureInfo.InvariantCulture,
        System.Globalization.DateTimeStyles.AdjustToUniversal, out var d) ? DateOnly.FromDateTime(d) : null;

    /// <summary>
    /// When an adult's Youth Protection Training expires, from their roster record, read loosely since Scoutbook's names
    /// aren't documented: a field like "yptExpirationDate"; an expiration inside an object kept under a YPT-like key
    /// ({ "ypt": { "expiryDate": … } }); or one in a training record named Youth Protection. The latest date found, or null.
    /// </summary>
    public static DateOnly? YptExpiration(JsonNode? entry)
    {
        var found = new List<DateOnly>();
        void Walk(JsonNode? node, bool yptContext, bool nested)
        {
            switch (node)
            {
                case JsonObject o:
                    // A training record (not the member's own record) named Youth Protection.
                    var named = yptContext || (nested && o.Any(kv => kv.Value is JsonValue && TrainingNameKey.IsMatch(kv.Key)
                        && !kv.Key.Contains("position", StringComparison.OrdinalIgnoreCase) && Str(kv.Value) is { } v && YptName.IsMatch(v)));
                    foreach (var (k, v) in o)
                    {
                        var keyIsYpt = YptKey.IsMatch(k);
                        if (v is JsonValue && ExpiryKey.IsMatch(k) && (named || keyIsYpt) && AsDate(v) is { } d) found.Add(d);
                        else if (v is JsonObject or JsonArray) Walk(v, named || keyIsYpt, true);
                    }
                    break;
                case JsonArray a:
                    foreach (var v in a) Walk(v, yptContext, true);
                    break;
            }
        }
        Walk(entry, false, false);
        return found.Count == 0 ? null : found.Max();
    }

    /// <summary>Contact, family, health and birth details, removed before anything is shown (youth protection).</summary>
    private static readonly Regex Private = new(
        "email|phone|address|street|city|zip|postal|birth|dob|age$|parent|guardian|contact|emergency|medical|health|allerg|ssn|gender|picture|photo|image|password|token",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>A copy with private fields hidden, for showing the raw record.</summary>
    public static JsonNode? Redact(JsonNode? n) => n switch
    {
        JsonObject o => new JsonObject(o.Select(kv => KeyValuePair.Create(kv.Key,
            Private.IsMatch(kv.Key) ? (kv.Value == null ? null : (JsonNode?)JsonValue.Create("[hidden]")) : Redact(kv.Value)))),
        JsonArray a => new JsonArray(a.Select(Redact).ToArray()),
        _ => n?.DeepClone(),
    };
}
