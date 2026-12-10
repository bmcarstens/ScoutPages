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
    /// <summary>A new unit's lists (Lists tab), each loaded from a CSV file in the lists folder.</summary>
    public List<ListDef>? Lists { get; set; }
    /// <summary>The names of Event Master and Health Officer, and a new unit's other event positions.</summary>
    public EventPositionSetDef? EventPositions { get; set; }
    /// <summary>EventPositions, or for files from earlier versions without it the positions those versions had.</summary>
    [JsonIgnore] public EventPositionSetDef EventPositionSet => EventPositions ?? EventPositionSetDef.Legacy(Type);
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

public sealed class ListDef
{
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    /// <summary>The CSV's file name in the lists folder ("merit-badges.csv"; see ListImport.Parse for its columns).</summary>
    public string File { get; set; } = "";
}

public sealed class EventPositionSetDef
{
    /// <summary>What Event Master (runs the event: attendance, check-in) is called. Always there; not editable on the Admin page.</summary>
    public string EventMaster { get; set; } = "Event Master";
    /// <summary>What Health Officer (sees the event's health forms) is called. Always there; not editable on the Admin page.</summary>
    public string HealthOfficer { get; set; } = "Health Officer";
    /// <summary>A new unit's other event positions (it can rename or remove them, and add its own).</summary>
    public List<EventPositionDef> Items { get; set; } = [];

    /// <summary>The event positions of units before they came from the unit type: the troop's youth leaders only in troops.</summary>
    public static EventPositionSetDef Legacy(OrgType type) => new()
    {
        Items = Enum.GetValues<EventPosition>()
            .Where(p => !ScoutPages.Core.Enums.EventPositions.IsFixed(p) && (type == OrgType.Troop || !ScoutPages.Core.Enums.EventPositions.IsTroopOnly(p)))
            .Select(p => new EventPositionDef { Title = ScoutPages.Core.Enums.EventPositions.Title(p), Access = JsonNamingPolicy.CamelCase.ConvertName(p.ToString()) })
            .ToList(),
    };
}

public sealed class EventPositionDef
{
    public string Title { get; set; } = "";
    /// <summary>
    /// The permissions it carries, kept when the unit renames it: "quartermaster" and "seniorPatrolLeader" or
    /// "assistantSeniorPatrolLeader" (event equipment, rosters and health forms of those attending), "patrolLeader",
    /// "assistantPatrolLeader", "grubmaster". Null: a title only.
    /// </summary>
    public string? Access { get; set; }
    [JsonIgnore] public EventPosition? Builtin =>
        Enum.TryParse<EventPosition>(Access, ignoreCase: true, out var p) && Enum.IsDefined(p) && !ScoutPages.Core.Enums.EventPositions.IsFixed(p) ? p : null;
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
/// <item>"config/unit-types/active/lists/": the CSV files of the lists a type gives a new unit ("lists"), copied from
/// SeedData/unit-types/lists/ the same way.</item>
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
    public const string ListsFolder = ActiveFolder + "lists/";
    /// <summary>Written once the templates were first copied to active/, so emptying active/ later doesn't bring them back.</summary>
    private const string Installed = Folder + "installed.txt";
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

    /// <summary>Files: the paths under active/ (type files, icons/ and lists/).</summary>
    private sealed record State(IReadOnlyDictionary<int, UnitTypeDef> ById, IReadOnlyList<UnitTypeDef> Offered, IReadOnlySet<string> Files);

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
        lists = (d.Lists ?? []).Select(l => l.Name),
    };

    /// <summary>
    /// The path in storage of an image in the icons folder: "troop_eagle.jpg" is that file; a name without an extension
    /// ("troop_eagle", from files of earlier versions) is any image of that name. Null when there's none.
    /// </summary>
    public static string? StoredIcon(string name) => state.Files.Where(p => p.StartsWith(IconsFolder, StringComparison.OrdinalIgnoreCase))
        .Order(StringComparer.Ordinal).FirstOrDefault(p => IsIcon(p, name));

    /// <summary>The path in storage of a list's CSV file in the lists folder ("merit-badges.csv"), if it's there.</summary>
    public static string? StoredList(string file) => state.Files.FirstOrDefault(p => p.StartsWith(ListsFolder, StringComparison.OrdinalIgnoreCase)
        && string.Equals(p[ListsFolder.Length..], file, StringComparison.OrdinalIgnoreCase));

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
        var anyCopied = false;
        foreach (var (bundledDir, folder, extensions, what) in Copied)
            anyCopied |= await CopyBundledAsync(blobs, active, bundledDir, folder, extensions, what, log, ct);
        if (anyCopied) active = await blobs.ListAsync(ActiveFolder, ct);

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
        state = Build(Bundled(), loaded, active.ToHashSet(StringComparer.OrdinalIgnoreCase));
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
        if (d.Logo != null && !NameShape().IsMatch(d.Logo)) return "logo must be a file name";
        if (d.Lists?.Any(l => l == null || string.IsNullOrWhiteSpace(l.Name) || l.Name.Trim().Length > 200
                              || !NameShape().IsMatch(l.File ?? "") || !l.File!.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)) == true)
            return "lists need a name and a file (a .csv file name)";
        if (d.EventPositions is { } ep)
        {
            ep.Items ??= [];
            ep.EventMaster = ep.EventMaster?.Trim() ?? ""; ep.HealthOfficer = ep.HealthOfficer?.Trim() ?? "";
            if (ep.EventMaster.Length is 0 or > 100 || ep.HealthOfficer.Length is 0 or > 100) return "eventPositions needs eventMaster and healthOfficer names of up to 100 characters";
            if (ep.Items.Any(i => i == null || string.IsNullOrWhiteSpace(i.Title) || i.Title.Trim().Length > 100)) return "event positions need a title of up to 100 characters";
            if (ep.Items.FirstOrDefault(i => i.Access != null && i.Builtin == null) is { } bad)
                return $"event position {bad.Title}: access must be quartermaster, seniorPatrolLeader, assistantSeniorPatrolLeader, patrolLeader, assistantPatrolLeader or grubmaster";
        }
        return null;
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,29}$")] private static partial Regex KeyShape();
    [GeneratedRegex("^#[0-9a-fA-F]{6}$")] private static partial Regex ColorShape();
    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9_.-]{0,80}$")] private static partial Regex NameShape();

    /// <summary>The folders of files that come with ScoutPages copied to storage once each (see CopyBundledAsync).</summary>
    private static readonly (string Bundled, string Folder, IReadOnlySet<string> Extensions, string What)[] Copied =
    [
        ("icons", IconsFolder, ImageExtensions, "emblems"),
        ("lists", ListsFolder, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".csv" }, "list files"),
    ];

    /// <summary>
    /// Copies the files in SeedData/unit-types/{bundled}/ not copied before to {folder} in storage (one already there,
    /// replaced by the site, is kept), and notes them in "{bundled}-installed.txt" so one the site deletes isn't copied
    /// again. True when it copied any.
    /// </summary>
    private static async Task<bool> CopyBundledAsync(IBlobStore blobs, IReadOnlyList<string> active, string bundled, string folder,
        IReadOnlySet<string> extensions, string what, ILogger log, CancellationToken ct)
    {
        var source = Path.Combine(BundledFolder, bundled);
        var installed = $"{Folder}{bundled}-installed.txt";
        if (!Directory.Exists(source)) return false;
        var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (await blobs.ExistsAsync(installed, ct))
            {
                await using var s = await blobs.OpenReadAsync(installed, ct);
                using var reader = new StreamReader(s);
                while (await reader.ReadLineAsync(ct) is { } line) if (line.Trim() is { Length: > 0 } n && !n.StartsWith('#')) done.Add(n);
            }
        }
        catch (IOException ex) { log.LogWarning("Unit types: couldn't read {Path} ({Error}); {What} not copied this time", installed, ex.Message, what); return false; }

        var stored = active.Where(p => p.StartsWith(folder, StringComparison.OrdinalIgnoreCase)).Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var copied = 0;
        var noted = false;
        foreach (var file in Directory.GetFiles(source).Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileName(file);
            if (!extensions.Contains(Path.GetExtension(name)) || done.Contains(name)) continue;
            if (!stored.Contains(name))
            {
                if (!await SaveQuietlyAsync(blobs, folder + name, await File.ReadAllBytesAsync(file, ct), log, ct)) continue;
                copied++;
            }
            done.Add(name);
            noted = true;
        }
        if (noted)
            await ReplaceQuietlyAsync(blobs, installed, Encoding.UTF8.GetBytes(
                $"# The {what} that came with ScoutPages, copied to {folder[Folder.Length..]} once each. Remove a line to copy that one again.\n"
                + string.Join("\n", done.Order(StringComparer.OrdinalIgnoreCase)) + "\n"), log, ct);
        if (copied > 0) log.LogInformation("Unit types: copied {Count} {What} to {Folder}", copied, what, folder);
        return copied > 0;
    }

    /// <summary>Writes a file in place of the one there (the local store won't overwrite: it's removed first).</summary>
    private static async Task ReplaceAsync(IBlobStore blobs, string path, byte[] bytes, CancellationToken ct)
    {
        if (await blobs.ExistsAsync(path, ct)) await blobs.DeleteAsync(path, ct);
        await using var ms = new MemoryStream(bytes);
        await blobs.SaveAsync(path, ms, ContentType(path), ct);
    }

    private static async Task ReplaceQuietlyAsync(IBlobStore blobs, string path, byte[] bytes, ILogger log, CancellationToken ct)
    {
        try { await ReplaceAsync(blobs, path, bytes, ct); }
        catch (IOException ex) { log.LogInformation("Unit types: {Path} not written ({Error}); another instance may have just written it", path, ex.Message); }
    }

    private static async Task<byte[]?> ReadAsync(IBlobStore blobs, string path, CancellationToken ct)
    {
        await using var s = await blobs.OpenReadAsync(path, ct);
        using var ms = new MemoryStream();
        await s.CopyToAsync(ms, ct);
        return ms.ToArray();
    }

    /// <summary>What a refresh from the files that come with ScoutPages changed, and where the files it replaced were put.</summary>
    public record RefreshResult(int Types, int Icons, int Lists, int Unchanged, string? Backup);

    /// <summary>
    /// The root unit's System Managers (System > Tools): makes the type files (templates/ and active/), icons/ and lists/
    /// match the ones that come with ScoutPages, then reads the types again. Each file it changes or replaces is copied
    /// first to "config/unit-types/backup/{UTC time}/"; files the site added itself (its own types, images and lists) are
    /// left alone. Other server instances read the new files when they restart.
    /// </summary>
    public static async Task<RefreshResult> RefreshFromBundledAsync(IBlobStore blobs, ILogger log, CancellationToken ct = default)
    {
        var backup = $"{Folder}backup/{DateTime.UtcNow:yyyyMMdd-HHmmss}/";
        var existing = (await blobs.ListAsync(Folder, ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        int unchanged = 0, backedUp = 0;
        async Task<bool> Put(string path, byte[] bytes)
        {
            if (existing.Contains(path))
            {
                var old = await ReadAsync(blobs, path, ct);
                if (old != null && old.AsSpan().SequenceEqual(bytes)) { unchanged++; return false; }
                if (old != null)
                {
                    await using var ms = new MemoryStream(old);
                    await blobs.SaveAsync(backup + path[Folder.Length..], ms, ContentType(path), ct);
                    backedUp++;
                }
            }
            await ReplaceAsync(blobs, path, bytes, ct);
            return true;
        }

        var types = 0;
        foreach (var (name, bytes) in BundledFiles())
        {
            await Put(TemplatesFolder + name, bytes);
            if (await Put(ActiveFolder + name, bytes)) types++;
        }
        var counts = new Dictionary<string, int>();
        foreach (var (bundledDir, folder, extensions, _) in Copied)
        {
            var source = Path.Combine(BundledFolder, bundledDir);
            if (!Directory.Exists(source)) continue;
            var names = new List<string>();
            var changed = 0;
            foreach (var file in Directory.GetFiles(source).Order(StringComparer.Ordinal))
            {
                var name = Path.GetFileName(file);
                if (!extensions.Contains(Path.GetExtension(name))) continue;
                if (await Put(folder + name, await File.ReadAllBytesAsync(file, ct))) changed++;
                names.Add(name);
            }
            counts[bundledDir] = changed;
            // Every bundled file is in place again, so none is copied again at startup.
            var installed = $"{Folder}{bundledDir}-installed.txt";
            var noted = existing.Contains(installed) ? Encoding.UTF8.GetString(await ReadAsync(blobs, installed, ct) ?? [])
                .Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')) : [];
            await ReplaceAsync(blobs, installed, Encoding.UTF8.GetBytes(
                $"# The files that came with ScoutPages, copied to {folder[Folder.Length..]} once each. Remove a line to copy that one again.\n"
                + string.Join("\n", noted.Concat(names).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)) + "\n"), ct);
        }
        if (!existing.Contains(Installed))
            await ReplaceAsync(blobs, Installed, Encoding.UTF8.GetBytes($"The unit type files were refreshed on {DateTime.UtcNow:yyyy-MM-dd}.\n"), ct);
        await LoadAsync(blobs, log, ct);
        var result = new RefreshResult(types, counts.GetValueOrDefault("icons"), counts.GetValueOrDefault("lists"), unchanged, backedUp > 0 ? backup : null);
        log.LogInformation("Unit types: refreshed from the files that come with ScoutPages: {Types} type file(s), {Icons} icon(s), {Lists} list(s) changed; {Backup}",
            result.Types, result.Icons, result.Lists, result.Backup ?? "nothing replaced");
        return result;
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

    private static State Build(List<UnitTypeDef> bundled, List<UnitTypeDef> active, IReadOnlySet<string> files)
    {
        var byId = new Dictionary<int, UnitTypeDef>();
        foreach (var d in bundled) byId[d.Id] = d;           // built in: for units of a type no longer active
        foreach (var d in active) byId[d.Id] = d;            // the site's own files win
        // Custom is always offered: the built-in one when its file is missing or turned off.
        if (!byId.TryGetValue((int)OrgType.Custom, out var custom) || !custom.Enabled)
            byId[(int)OrgType.Custom] = bundled.First(d => d.Key == "custom");
        byId[(int)OrgType.Admin] = new UnitTypeDef { Id = (int)OrgType.Admin, Key = "admin", Name = "Admin", Plural = "admin units", Order = 2000, Enabled = false };
        var offered = byId.Values.Where(d => d.Offered).OrderBy(d => d.Order).ThenBy(d => d.Id).ToList();
        return new State(byId, offered, files);
    }

    private static UnitTypeDef Clone(UnitTypeDef d, Action<UnitTypeDef> change)
    {
        var copy = JsonSerializer.Deserialize<UnitTypeDef>(JsonSerializer.SerializeToUtf8Bytes(d, Json), Json)!;
        change(copy);
        return copy;
    }
}
