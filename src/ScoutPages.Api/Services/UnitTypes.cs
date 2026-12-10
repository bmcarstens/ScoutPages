using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using ScoutPages.Core.Enums;
using ScoutPages.Core.Interfaces;

namespace ScoutPages.Api.Services;

/// <summary>
/// A unit type (troop, pack, district, custom, or one a site adds), read from a JSON file in storage: the words the
/// site uses for it, a new unit's defaults (colors, member ID label, link, Messaging) and its official ranks,
/// positions, awards and health forms. See UnitTypes for where the files live.
/// </summary>
public sealed class UnitTypeDef
{
    /// <summary>The number saved with the unit (and its ranks, positions and forms). 1-5 are built in; others use 100 and up.</summary>
    public int Id { get; set; }
    /// <summary>Lower-case letters, digits and dashes ("troop"): the file name, rank and position emblem prefix and email footer.</summary>
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Plural { get; set; }
    public string? Description { get; set; }
    /// <summary>Where it's listed among the types (smaller first).</summary>
    public int Order { get; set; } = 500;
    /// <summary>False: not offered for new units (units already of this type keep working).</summary>
    public bool Enabled { get; set; } = true;
    public UnitWords Words { get; set; } = new();
    /// <summary>What a member's ID is called until the unit changes it (null: "Member ID").</summary>
    public string? MemberIdLabel { get; set; }
    /// <summary>The link to another site in each member's menu until the unit changes it.</summary>
    public LinkDef? ExternalLink { get; set; }
    /// <summary>A new unit's colors (only those that differ from the site's).</summary>
    public Dictionary<string, string>? Colors { get; set; }
    /// <summary>False: youth members get no email themselves (their guardians do), as in a pack.</summary>
    public bool YouthEmail { get; set; } = true;
    /// <summary>False: Messaging starts off for youth members, as in a pack.</summary>
    public bool YouthMessaging { get; set; } = true;
    public UnitFeatures Features { get; set; } = new();
    /// <summary>
    /// For items without an "icon" (files from earlier versions): the start of the emblem file name looked for
    /// ("troop" → troop_eagle.*); the key when missing.
    /// </summary>
    public string? IconPrefix { get; set; }
    /// <summary>A new unit's logo: the file name of an image in the icons folder ("district.svg"; see UnitTypes).</summary>
    public string? Logo { get; set; }
    public RankSetDef? Ranks { get; set; }
    public PositionSetDef? Positions { get; set; }
    public AwardSetDef? Awards { get; set; }
    public HealthFormSetDef? HealthForms { get; set; }
    /// <summary>The email footer template (footer.{emailFooter}.html); the general footer when missing.</summary>
    public string? EmailFooter { get; set; }
    public SampleDef Sample { get; set; } = new();

    [JsonIgnore] public OrgType Type => (OrgType)Id;
    [JsonIgnore] public string PluralName => string.IsNullOrWhiteSpace(Plural) ? Name.ToLowerInvariant() + "s" : Plural;
    [JsonIgnore] public string Prefix => string.IsNullOrWhiteSpace(IconPrefix) ? Key : IconPrefix;
    /// <summary>Whether it came from a file in the active folder (false: built in, kept for units still of this type).</summary>
    [JsonIgnore] public bool Active { get; set; }
    /// <summary>Offered for new units: active and enabled (Custom always; Admin never).</summary>
    [JsonIgnore] public bool Offered => Type == OrgType.Custom || (Active && Enabled && Type != OrgType.Admin);
}

public sealed class UnitWords
{
    public string Youth { get; set; } = "youth member";
    public string Youths { get; set; } = "youth members";
    public string Group { get; set; } = "group";
    public string Groups { get; set; } = "groups";
    public string Program { get; set; } = "the program";
    public string TopLeader { get; set; } = "unit leader";
    public string Unit { get; set; } = "unit";
    public string? GroupExample { get; set; }
}

public sealed class UnitFeatures
{
    /// <summary>Admin > Scoutbook: syncing members' records (and youth ranks) from Scoutbook.</summary>
    public bool ScoutbookSync { get; set; }
}

public sealed record LinkDef(string Label, string Url);

public sealed class RankSetDef
{
    /// <summary>The name used by "Add … ranks" (?set=) on the Admin page: "scouts", "cub".</summary>
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public List<RankDef> Items { get; set; } = [];
    /// <summary>Files from earlier versions list just the titles (their emblems found by IconPrefix).</summary>
    public List<string>? Titles { get; set; }
    /// <summary>The ranks in order: the items, then any titles.</summary>
    [JsonIgnore] public IEnumerable<RankDef> All => Items.Concat((Titles ?? []).Select(t => new RankDef { Title = t }));
}

public sealed class RankDef
{
    public string Title { get; set; } = "";
    /// <summary>The emblem's file name in the icons folder ("troop_eagle.jpg"); "{prefix}_{title}" when missing.</summary>
    public string? Icon { get; set; }
}

public sealed class PositionSetDef
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public List<PositionDef> Items { get; set; } = [];
}

public sealed class PositionDef
{
    public string Title { get; set; } = "";
    /// <summary>"adult" (registered leaders) or "youth".</summary>
    public string For { get; set; } = "adult";
    /// <summary>The emblem's file name in the icons folder ("troop_scoutmaster.jpg"); "{prefix}_{title}" when missing.</summary>
    public string? Icon { get; set; }
    [JsonIgnore] public UserType UserType => string.Equals(For, "youth", StringComparison.OrdinalIgnoreCase) ? UserType.Scout : UserType.RegisteredLeader;
}

public sealed class AwardSetDef
{
    public string Name { get; set; } = "Common awards";
    public List<AwardDef> Items { get; set; } = [];
}

public sealed class AwardDef
{
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    /// <summary>The emblem's file name in the icons folder ("eagle-scout.jpg"); the title's file name when missing.</summary>
    public string? Icon { get; set; }
}

public sealed class HealthFormSetDef
{
    public string Name { get; set; } = "Health forms";
    public List<HealthFormDef> Items { get; set; } = [];
}

public sealed class HealthFormDef
{
    public string Title { get; set; } = "";
    public string? Short { get; set; }
    public string? Url { get; set; }
}

/// <summary>System > Test accounts: the sample groups, youth ages and youth awards.</summary>
public sealed class SampleDef
{
    public List<string> Groups { get; set; } = ["Red Group", "Blue Group", "Green Group"];
    public int YouthAgeFrom { get; set; } = 11;
    public int YouthAgeTo { get; set; } = 17;
    public List<string> YouthAwards { get; set; } = [];
}

/// <summary>
/// The unit types, read at startup from the storage location (stored unencrypted, like site images):
/// <list type="bullet">
/// <item>"config/unit-types/templates/": the types that come with ScoutPages (troop, pack, district, custom). Any that's
/// missing is written there at startup, so a new version's types appear; a template is never used as it is.</item>
/// <item>"config/unit-types/active/": the types the site uses. On a new install (nothing there yet) every template is
/// copied here. Add a type by copying a template here with a new id and key; change one by editing its file; stop
/// offering one with "enabled": false.</item>
/// <item>"config/unit-types/active/icons/": the images the types name by file name (a rank's, position's or award's
/// "icon", a type's "logo"). The emblems that come with ScoutPages (SeedData/unit-types/icons/) are copied here at
/// startup, each once: a file the site replaced is kept, and one it deleted doesn't come back. Put your own images here
/// too.</item>
/// </list>
/// Changes take effect when the site restarts. The custom type is always offered (built in when its file is missing or
/// off), and units of a type whose file was removed keep working with the built-in definition (or the custom one).
/// </summary>
public static partial class UnitTypes
{
    public const string Folder = "config/unit-types/";
    public const string TemplatesFolder = Folder + "templates/";
    public const string ActiveFolder = Folder + "active/";
    public const string IconsFolder = ActiveFolder + "icons/";
    /// <summary>Written once the templates were first copied to active/, so emptying active/ later doesn't bring them back.</summary>
    private const string Installed = Folder + "installed.txt";
    /// <summary>The bundled emblems already copied to icons/, one file name a line, so each is copied only once.</summary>
    private const string IconsInstalled = Folder + "icons-installed.txt";
    private const int MaxFileBytes = 1 << 20;

    /// <summary>The files an image in the icons folder can be.</summary>
    public static readonly IReadOnlySet<string> ImageExtensions =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".gif", ".webp", ".svg" };

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>The built-in types' fixed ids, whatever a file says.</summary>
    private static readonly Dictionary<string, int> BuiltInIds = new() { ["troop"] = 1, ["pack"] = 2, ["custom"] = 4, ["district"] = 5 };

    private sealed record State(IReadOnlyDictionary<int, UnitTypeDef> ById, IReadOnlyList<UnitTypeDef> Offered, IReadOnlySet<string> Icons);

    private static volatile State state = Build(Bundled(), [], new HashSet<string>());

    private static string BundledFolder => Path.Combine(AppContext.BaseDirectory, "SeedData", "unit-types");
    private static string BundledIconsFolder => Path.Combine(BundledFolder, "icons");

    /// <summary>The definition for a unit type: an unknown number gets the custom type's (with a placeholder name).</summary>
    public static UnitTypeDef Get(OrgType type)
    {
        var s = state;
        if (s.ById.TryGetValue((int)type, out var def)) return def;
        var custom = s.ById[(int)OrgType.Custom];
        return Clone(custom, d => { d.Id = (int)type; d.Key = $"type-{(int)type}"; d.Name = $"Unit type {(int)type}"; d.Plural = null; d.Active = false; });
    }

    /// <summary>Every known type (offered or not), in order.</summary>
    public static IReadOnlyList<UnitTypeDef> All => state.ById.Values.OrderBy(d => d.Order).ThenBy(d => d.Id).ToList();

    /// <summary>The types a new unit can be, in order.</summary>
    public static IReadOnlyList<UnitTypeDef> Offered => state.Offered;

    public static bool IsOffered(OrgType type) => state.Offered.Any(d => d.Type == type);

    public static UnitTypeDef? ByKey(string? key) =>
        string.IsNullOrWhiteSpace(key) ? null : state.ById.Values.FirstOrDefault(d => string.Equals(d.Key, key.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The type whose official ranks (or positions) are this set ("scouts", "cub", "district").</summary>
    public static UnitTypeDef? ByRankSet(string? set) => string.IsNullOrWhiteSpace(set) ? null
        : All.FirstOrDefault(d => d.Ranks != null && string.Equals(d.Ranks.Key, set.Trim(), StringComparison.OrdinalIgnoreCase));
    public static UnitTypeDef? ByPositionSet(string? set) => string.IsNullOrWhiteSpace(set) ? null
        : All.FirstOrDefault(d => d.Positions != null && string.Equals(d.Positions.Key, set.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>What the web app needs to know about a type (its words, colors, features and what it has official sets of).</summary>
    public static object Describe(UnitTypeDef d) => new
    {
        id = d.Id, key = d.Key, name = d.Name, plural = d.PluralName, description = d.Description, offered = d.Offered,
        words = d.Words, colors = d.Colors ?? [], youthEmail = d.YouthEmail, youthMessaging = d.YouthMessaging,
        features = d.Features, memberIdLabel = d.MemberIdLabel,
        ranks = d.Ranks == null ? null : new { d.Ranks.Key, d.Ranks.Name, count = d.Ranks.All.Count() },
        positions = d.Positions == null ? null : new { d.Positions.Key, d.Positions.Name, count = d.Positions.Items.Count },
        awards = d.Awards == null ? null : new { d.Awards.Name, count = d.Awards.Items.Count },
        healthForms = d.HealthForms == null ? null : new { d.HealthForms.Name, count = d.HealthForms.Items.Count },
    };

    /// <summary>
    /// The path in storage of an image in the icons folder: "troop_eagle.jpg" is that file; a name without an extension
    /// ("troop_eagle", from files of earlier versions) is any image of that name. Null when there's none.
    /// </summary>
    public static string? StoredIcon(string name) => state.Icons.Order(StringComparer.Ordinal).FirstOrDefault(p => IsIcon(p, name));

    private static bool IsIcon(string path, string name) =>
        ImageExtensions.Contains(Path.GetExtension(path)) && string.Equals(
            ImageExtensions.Contains(Path.GetExtension(name)) ? Path.GetFileName(path) : Path.GetFileNameWithoutExtension(path),
            name, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Startup: writes missing templates, copies them all to active/ on a new install, then reads active/. A file that
    /// can't be read is skipped (and logged); the built-in types stand in for it.
    /// </summary>
    public static async Task LoadAsync(IBlobStore blobs, ILogger log, CancellationToken ct = default)
    {
        var bundled = BundledFiles();
        var templates = (await blobs.ListAsync(TemplatesFolder, ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, bytes) in bundled)
            if (!templates.Contains(TemplatesFolder + name)) await SaveQuietlyAsync(blobs, TemplatesFolder + name, bytes, log, ct);

        var active = await blobs.ListAsync(ActiveFolder, ct);
        if (active.Count == 0 && !await blobs.ExistsAsync(Installed, ct))
        {
            foreach (var (name, bytes) in bundled) await SaveQuietlyAsync(blobs, ActiveFolder + name, bytes, log, ct);
            await SaveQuietlyAsync(blobs, Installed, Encoding.UTF8.GetBytes(
                $"The unit type templates were copied to active/ on {DateTime.UtcNow:yyyy-MM-dd}. Delete this file to copy them again on an empty active/ folder.\n"), log, ct);
            active = await blobs.ListAsync(ActiveFolder, ct);
            log.LogInformation("Unit types: copied {Count} templates to {Folder}", bundled.Count, ActiveFolder);
        }
        if (await CopyIconsAsync(blobs, active, log, ct)) active = await blobs.ListAsync(ActiveFolder, ct);

        var loaded = new List<UnitTypeDef>();
        foreach (var path in active.Where(p => p.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && !p[ActiveFolder.Length..].Contains('/')))
        {
            try
            {
                await using var stream = await blobs.OpenReadAsync(path, ct);
                using var ms = new MemoryStream();
                await stream.CopyToAsync(ms, ct);
                if (ms.Length > MaxFileBytes) { log.LogWarning("Unit types: {Path} is over 1 MB; skipped", path); continue; }
                var def = JsonSerializer.Deserialize<UnitTypeDef>(ms.ToArray(), Json);
                if (Problem(def) is { } problem) { log.LogWarning("Unit types: {Path} skipped: {Problem}", path, problem); continue; }
                if (BuiltInIds.TryGetValue(def!.Key, out var fixedId) && def.Id != fixedId)
                {
                    log.LogWarning("Unit types: {Path} gives {Key} id {Id}; it keeps its built-in id {Fixed}", path, def.Key, def.Id, fixedId);
                    def.Id = fixedId;
                }
                else if (!BuiltInIds.ContainsKey(def.Key) && (BuiltInIds.ContainsValue(def.Id) || def.Id == (int)OrgType.Admin))
                {
                    log.LogWarning("Unit types: {Path} uses id {Id}, which is a built-in type's; skipped (use 100 and up)", path, def.Id);
                    continue;
                }
                if (loaded.FirstOrDefault(d => d.Id == def.Id || d.Key == def.Key) is { } clash)
                {
                    log.LogWarning("Unit types: {Path} has the same id or key as {Other}; skipped", path, clash.Key);
                    continue;
                }
                def.Active = true;
                loaded.Add(def);
            }
            catch (Exception ex) when (ex is JsonException or IOException or InvalidOperationException)
            {
                log.LogWarning("Unit types: couldn't read {Path}: {Error}", path, ex.Message);
            }
        }
        var icons = active.Where(p => p.StartsWith(IconsFolder, StringComparison.OrdinalIgnoreCase)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        state = Build(Bundled(), loaded, icons);
        log.LogInformation("Unit types: {Types}", string.Join(", ", state.Offered.Select(d => $"{d.Key} ({d.Id})")));
    }

    /// <summary>Why a type file can't be used, or null.</summary>
    private static string? Problem(UnitTypeDef? d)
    {
        if (d == null) return "it's empty";
        d.Key = d.Key?.Trim().ToLowerInvariant() ?? "";
        d.Name = d.Name?.Trim() ?? "";
        if (!KeyShape().IsMatch(d.Key)) return "its key must be 1-30 lower-case letters, digits and dashes";
        if (d.Key == "admin") return "admin is reserved";
        if (d.Name.Length is 0 or > 40) return "its name must be 1-40 characters";
        if (d.Id is < 1 or > 100000) return "its id must be a number from 1 (100 and up for your own types)";
        d.Words ??= new(); d.Features ??= new(); d.Sample ??= new();
        if (d.Ranks != null)
        {
            d.Ranks.Items ??= [];
            if (!KeyShape().IsMatch(d.Ranks.Key ?? "") || !d.Ranks.All.Any()) return "ranks need a key and items";
        }
        if (d.Positions != null && (d.Positions.Items == null || !KeyShape().IsMatch(d.Positions.Key ?? ""))) return "positions need a key and items";
        if (d.Awards is { Items: null } || d.HealthForms is { Items: null }) return "awards and healthForms need items";
        if (d.Colors?.Values.Any(v => !ColorShape().IsMatch(v ?? "")) == true) return "colors must be #rrggbb";
        if (d.ExternalLink is { } link && !(Uri.TryCreate(link.Url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps)) return "externalLink.url must be an https link";
        if (d.HealthForms?.Items.Any(h => h.Url is { Length: > 0 } url && !(Uri.TryCreate(url, UriKind.Absolute, out var hu) && hu.Scheme is "https" or "http")) == true)
            return "health form urls must be web links";
        if (d.EmailFooter != null && !KeyShape().IsMatch(d.EmailFooter)) return "emailFooter must be lower-case letters, digits and dashes";
        if (d.Logo != null && !NameShape().IsMatch(d.Logo)) return "logo must be a file name without extension";
        return null;
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,29}$")] private static partial Regex KeyShape();
    [GeneratedRegex("^#[0-9a-fA-F]{6}$")] private static partial Regex ColorShape();
    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9_.-]{0,80}$")] private static partial Regex NameShape();

    /// <summary>
    /// Copies the bundled emblems not copied before to icons/ (one already there, replaced by the site, is kept), and
    /// notes them in icons-installed.txt so one the site deletes isn't copied again. True when it copied any.
    /// </summary>
    private static async Task<bool> CopyIconsAsync(IBlobStore blobs, IReadOnlyList<string> active, ILogger log, CancellationToken ct)
    {
        if (!Directory.Exists(BundledIconsFolder)) return false;
        var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (await blobs.ExistsAsync(IconsInstalled, ct))
            {
                await using var s = await blobs.OpenReadAsync(IconsInstalled, ct);
                using var reader = new StreamReader(s);
                while (await reader.ReadLineAsync(ct) is { } line) if (line.Trim() is { Length: > 0 } n && !n.StartsWith('#')) done.Add(n);
            }
        }
        catch (IOException ex) { log.LogWarning("Unit types: couldn't read {Path} ({Error}); icons not copied this time", IconsInstalled, ex.Message); return false; }

        var stored = active.Where(p => p.StartsWith(IconsFolder, StringComparison.OrdinalIgnoreCase)).Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var copied = 0;
        var noted = false;
        foreach (var file in Directory.GetFiles(BundledIconsFolder).Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileName(file);
            if (!ImageExtensions.Contains(Path.GetExtension(name)) || done.Contains(name)) continue;
            if (!stored.Contains(name))
            {
                if (!await SaveQuietlyAsync(blobs, IconsFolder + name, await File.ReadAllBytesAsync(file, ct), log, ct)) continue;
                copied++;
            }
            done.Add(name);
            noted = true;
        }
        if (noted)
            await SaveQuietlyAsync(blobs, IconsInstalled, Encoding.UTF8.GetBytes(
                "# The emblems that came with ScoutPages, copied to active/icons/ once each. Remove a line to copy that one again.\n"
                + string.Join("\n", done.Order(StringComparer.OrdinalIgnoreCase)) + "\n"), log, ct);
        if (copied > 0) log.LogInformation("Unit types: copied {Count} emblems to {Folder}", copied, IconsFolder);
        return copied > 0;
    }

    private static async Task<bool> SaveQuietlyAsync(IBlobStore blobs, string path, byte[] bytes, ILogger log, CancellationToken ct)
    {
        try
        {
            await using var ms = new MemoryStream(bytes);
            await blobs.SaveAsync(path, ms, ContentType(path), ct);
            return true;
        }
        catch (IOException ex)
        {
            log.LogInformation("Unit types: {Path} not written ({Error}); another instance may have just written it", path, ex.Message);
            return false;
        }
    }

    private static string ContentType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".json" => "application/json", ".png" => "image/png", ".jpg" or ".jpeg" => "image/jpeg", ".gif" => "image/gif",
        ".webp" => "image/webp", ".svg" => "image/svg+xml", _ => "text/plain",
    };

    /// <summary>The type files that come with ScoutPages (SeedData/unit-types/*.json), by file name.</summary>
    private static List<(string Name, byte[] Bytes)> BundledFiles() => Directory.Exists(BundledFolder)
        ? Directory.GetFiles(BundledFolder, "*.json").Order(StringComparer.Ordinal).Select(f => (Path.GetFileName(f), File.ReadAllBytes(f))).ToList()
        : [];

    private static List<UnitTypeDef> Bundled()
    {
        var list = new List<UnitTypeDef>();
        foreach (var (_, bytes) in BundledFiles())
            if (JsonSerializer.Deserialize<UnitTypeDef>(bytes, Json) is { } d && Problem(d) == null) list.Add(d);
        if (list.All(d => d.Key != "custom")) list.Add(new UnitTypeDef { Id = (int)OrgType.Custom, Key = "custom", Name = "Custom", Plural = "custom units", Order = 1000 });
        return list;
    }

    private static State Build(List<UnitTypeDef> bundled, List<UnitTypeDef> active, IReadOnlySet<string> icons)
    {
        var byId = new Dictionary<int, UnitTypeDef>();
        foreach (var d in bundled) byId[d.Id] = d;           // built in: for units of a type no longer active
        foreach (var d in active) byId[d.Id] = d;            // the site's own files win
        // Custom is always offered: the built-in one when its file is missing or turned off.
        if (!byId.TryGetValue((int)OrgType.Custom, out var custom) || !custom.Enabled)
            byId[(int)OrgType.Custom] = bundled.First(d => d.Key == "custom");
        byId[(int)OrgType.Admin] = new UnitTypeDef { Id = (int)OrgType.Admin, Key = "admin", Name = "Admin", Plural = "admin units", Order = 2000, Enabled = false };
        var offered = byId.Values.Where(d => d.Offered).OrderBy(d => d.Order).ThenBy(d => d.Id).ToList();
        return new State(byId, offered, icons);
    }

    private static UnitTypeDef Clone(UnitTypeDef d, Action<UnitTypeDef> change)
    {
        var copy = JsonSerializer.Deserialize<UnitTypeDef>(JsonSerializer.SerializeToUtf8Bytes(d, Json), Json)!;
        change(copy);
        return copy;
    }
}
