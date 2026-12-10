using System.Globalization;
using Microsoft.EntityFrameworkCore;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Interfaces;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Services;

/// <summary>Loads list items from CSV (the Lists tab's upload and the default lists) and saves list item icons.</summary>
public class ListImport(AppDbContext db, SiteAssets assets, IBlobStore blobs)
{
    public const string IconKind = "listitems";
    public const int MaxItems = 2000;
    public const int MaxIconBytes = 256 * 1024;

    /// <summary>
    /// One CSV row. IconUrl is set when the icon column held a web address (downloaded by FetchIconsAsync), IconFile
    /// when it held the file name of an image in the icons folder (read by ReadIconFilesAsync).
    /// </summary>
    public record Row(int Line, string Name, string? Description, decimal? Cost, byte[]? Icon, string? IconType, Uri? IconUrl = null, string? IconFile = null);

    /// <summary>
    /// Reads a CSV whose first row names the columns, in any order: name (required), description, cost, and icon (the
    /// image file as base64, a data: URL, an http(s) address to download it from, or the file name of an image in the
    /// unit types' icons folder, "merit-badge_camping.png"; PNG, JPEG, GIF, WebP or SVG up to 256 KB). Returns every
    /// problem found. Icons given by address are downloaded by FetchIconsAsync, and by file name read by ReadIconFilesAsync.
    /// </summary>
    public static (List<Row> Rows, List<string> Errors) Parse(string text)
    {
        var rows = CsvReader.Parse(text);
        if (rows.Count < 2) return ([], ["The CSV needs a header row (name, description, cost, icon) and at least one item."]);
        var header = rows[0].Select(h => h.Trim().TrimStart('\uFEFF').ToLowerInvariant()).ToArray();
        int Col(params string[] names) => Array.FindIndex(header, h => names.Contains(h));
        int name = Col("name", "item", "item name", "title"), desc = Col("description", "desc"), cost = Col("cost", "price", "amount"),
            icon = Col("icon", "icon binary", "image", "icon base64");
        if (name < 0) return ([], ["The CSV's first row must name the columns, including a \"name\" column (also: description, cost, icon)."]);
        if (rows.Count - 1 > MaxItems) return ([], [$"A list can have up to {MaxItems} items."]);

        var errors = new List<string>();
        var parsed = new List<Row>();
        for (var r = 1; r < rows.Count; r++)
        {
            var row = rows[r];
            string Cell(int c) => c >= 0 && c < row.Length ? row[c].Trim() : "";
            var line = $"Row {r + 1}";
            var n = Cell(name);
            if (n.Length == 0) { errors.Add($"{line}: the name is empty."); continue; }
            if (n.Length > 200) errors.Add($"{line}: the name is longer than 200 characters.");
            var d = Cell(desc);
            if (d.Length > 1000) errors.Add($"{line}: the description is longer than 1000 characters.");
            decimal? price = null;
            var cs = Cell(cost).Replace("$", "").Replace(",", "").Trim();
            if (cs.Length > 0)
            {
                if (!decimal.TryParse(cs, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) || v < 0) errors.Add($"{line}: \"{Cell(cost)}\" isn't a cost.");
                else price = Math.Round(v, 2);
            }
            byte[]? bytes = null; string? type = null; Uri? url = null; string? iconFile = null;
            var ic = Cell(icon);
            if (ic.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || ic.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                if (!Uri.TryCreate(ic, UriKind.Absolute, out url)) errors.Add($"{line}: \"{ic}\" isn't a valid web address.");
            }
            // A file name (base64 never has a dot in it).
            else if (UnitTypes.ImageExtensions.Contains(Path.GetExtension(ic)) && ic.Length <= 100 && !ic.Contains('/') && !ic.Contains('\\'))
                iconFile = ic;
            else if (ic.Length > 0)
            {
                var comma = ic.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ? ic.IndexOf(',') : -1;
                try { bytes = Convert.FromBase64String(comma >= 0 ? ic[(comma + 1)..] : ic); }
                catch (FormatException) { errors.Add($"{line}: the icon isn't base64."); }
                if (bytes != null)
                {
                    type = ImageSniffer.Detect(bytes);
                    if (type == null) errors.Add($"{line}: the icon must be a PNG, JPEG, GIF, WebP or SVG image.");
                    else if (bytes.Length > MaxIconBytes) errors.Add($"{line}: the icon is larger than 256 KB.");
                }
            }
            parsed.Add(new Row(r + 1, n, d.Length == 0 ? null : d, price, bytes, type, url, iconFile));
        }
        return (parsed, errors);
    }

    /// <summary>
    /// Reads the icons given by file name from the unit types' icons folder ("config/unit-types/active/icons/"; see
    /// UnitTypes). Returns the rows with their icons filled in, and a problem for each that isn't there.
    /// </summary>
    public async Task<(List<Row> Rows, List<string> Errors)> ReadIconFilesAsync(List<Row> rows)
    {
        var result = rows.ToArray();
        var errors = new List<string>();
        var read = new Dictionary<string, byte[]?>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < result.Length; i++)
        {
            var row = result[i];
            if (row.IconFile == null) continue;
            if (!read.TryGetValue(row.IconFile, out var data)) read[row.IconFile] = data = await assets.IconFileAsync(row.IconFile);
            var type = data == null ? null : ImageSniffer.Detect(data);
            if (data == null) errors.Add($"Row {row.Line}: there's no image named \"{row.IconFile}\" in {UnitTypes.IconsFolder}.");
            else if (type == null) errors.Add($"Row {row.Line}: \"{row.IconFile}\" isn't a PNG, JPEG, GIF, WebP or SVG image.");
            else if (data.Length > MaxIconBytes) errors.Add($"Row {row.Line}: \"{row.IconFile}\" is larger than 256 KB.");
            else result[i] = row with { Icon = data, IconType = type };
        }
        return (result.ToList(), errors);
    }

    /// <summary>
    /// Downloads the icons given by web address (a few at a time). Returns the rows with their icons filled in, and a
    /// problem for each icon that couldn't be downloaded.
    /// </summary>
    public static async Task<(List<Row> Rows, List<string> Errors)> FetchIconsAsync(List<Row> rows, IconFetcher fetcher, CancellationToken ct = default)
    {
        // Each address is downloaded once, and an import names at most MaxRemoteIcons of them (the server doesn't make
        // thousands of requests to other sites for one upload).
        var urls = rows.Where(r => r.IconUrl != null).Select(r => r.IconUrl!).Distinct().ToList();
        if (urls.Count > MaxRemoteIcons)
            return (rows, [$"Icons can be downloaded from at most {MaxRemoteIcons} web addresses per file; put the other icons in the file itself (base64 or data: URLs)."]);
        var fetched = new System.Collections.Concurrent.ConcurrentDictionary<Uri, (byte[]? Data, string? Type, string? Error)>();
        using var gate = new SemaphoreSlim(6);
        await Task.WhenAll(urls.Select(async url =>
        {
            await gate.WaitAsync(ct);
            try { fetched[url] = await fetcher.GetAsync(url, MaxIconBytes, ct); }
            finally { gate.Release(); }
        }));
        var result = rows.ToArray();
        var errors = new List<string>();
        for (var i = 0; i < result.Length; i++)
        {
            var row = result[i];
            if (row.IconUrl == null) continue;
            var (data, type, error) = fetched[row.IconUrl];
            if (error != null) errors.Add($"Row {row.Line}: couldn't download the icon from {row.IconUrl.Host} ({error}).");
            else result[i] = row with { Icon = data, IconType = type };
        }
        return (result.ToList(), errors);
    }

    /// <summary>Different icon web addresses one CSV file may name.</summary>
    public const int MaxRemoteIcons = 100;

    /// <summary>Adds rows at the end of a list (or in place of its items with replace), with their icons. Returns the new items.</summary>
    public async Task<List<ItemListItem>> AddAsync(int listId, List<Row> rows, bool replace)
    {
        var existing = await db.ItemListItems.Where(i => i.ListId == listId).ToListAsync();
        if (replace)
        {
            foreach (var old in existing) db.ItemListItems.Remove(old);
            await RemoveIconsAsync(existing.Select(i => i.Id).ToList());
            existing.Clear();
        }
        var order = existing.Count == 0 ? 0 : existing.Max(i => i.SortOrder) + 1;
        var added = rows.Select(p => new ItemListItem { ListId = listId, Name = p.Name, Description = p.Description, Cost = p.Cost, SortOrder = order++ }).ToList();
        db.ItemListItems.AddRange(added);
        await db.SaveChangesAsync();
        for (var i = 0; i < added.Count; i++)
            if (rows[i].Icon is { } data) await SetIconAsync(added[i], data, rows[i].IconType!);
        await db.SaveChangesAsync();
        return added;
    }

    /// <summary>Stores an item's icon (replacing any earlier one) with its background cleaned up (IconImage); the caller saves changes.</summary>
    public async Task SetIconAsync(ItemListItem item, byte[] data, string type)
    {
        (data, type) = IconImage.Clean(data, type);
        var icon = await db.Icons.FirstOrDefaultAsync(i => i.Kind == IconKind && i.ItemId == item.Id);
        if (icon == null) db.Icons.Add(icon = new Icon { Kind = IconKind, ItemId = item.Id });
        var oldPath = icon.StoragePath;
        icon.StoragePath = await assets.SaveAsync($"icons/{IconKind}", data, type);
        icon.Data = null; icon.ContentType = type;
        item.IconVersion = Guid.NewGuid().ToString("N")[..12];
        await assets.DeleteQuietlyAsync(oldPath);
    }

    public async Task RemoveIconsAsync(List<int> itemIds)
    {
        if (itemIds.Count == 0) return;
        var icons = await db.Icons.Where(i => i.Kind == IconKind && itemIds.Contains(i.ItemId)).ToListAsync();
        db.Icons.RemoveRange(icons);
        await db.SaveChangesAsync();
        foreach (var i in icons) await assets.DeleteQuietlyAsync(i.StoragePath);
    }

    /// <summary>
    /// A new unit's lists from its unit type ("lists": T-shirt sizes, merit badges with their icons…), each loaded from
    /// its CSV in the unit types' lists folder (see UnitTypes), with icons named by file from the icons folder. Added
    /// once: a list someone deletes isn't added again, and a list with the same name as an existing one is skipped.
    /// </summary>
    public async Task SeedDefaultsAsync(UnitTypeDef type, ILogger log, CancellationToken ct = default)
    {
        const string flag = "Lists.DefaultsAdded";
        if (await db.SiteSettings.AnyAsync(s => s.Key == flag, ct)) return;
        var creator = await db.Users.OrderBy(u => u.Id).Select(u => u.Id).FirstOrDefaultAsync(ct); // 0 before anyone signs up
        var names = (await db.ItemLists.Select(l => l.Name).ToListAsync(ct)).Select(n => n.Trim().ToLowerInvariant()).ToHashSet();
        foreach (var def in type.Lists ?? [])
        {
            var title = def.Name.Trim();
            if (names.Contains(title.ToLowerInvariant())) continue; // someone already made one by that name
            if (UnitTypes.StoredList(def.File) is not { } path) { log.LogWarning("Default list {Name} skipped: {File} isn't in {Folder}", title, def.File, UnitTypes.ListsFolder); continue; }
            string text;
            try
            {
                await using var s = await blobs.OpenReadAsync(path, ct);
                using var reader = new StreamReader(s, detectEncodingFromByteOrderMarks: true);
                text = await reader.ReadToEndAsync(ct);
            }
            catch (IOException ex) { log.LogWarning("Default list {Name} skipped: couldn't read {Path} ({Error})", title, path, ex.Message); continue; }
            var (rows, errors) = Parse(text);
            if (errors.Count == 0) (rows, errors) = await ReadIconFilesAsync(rows);
            if (errors.Count > 0) { log.LogWarning("Default list {File} skipped: {Errors}", def.File, string.Join(" ", errors)); continue; }
            var list = new ItemList { Name = title, Description = def.Description?.Trim(), CreatedByUserId = creator };
            db.ItemLists.Add(list);
            await db.SaveChangesAsync(ct);
            await AddAsync(list.Id, rows, replace: false);
            names.Add(title.ToLowerInvariant());
            log.LogInformation("Added the default list {Name} ({Count} items)", title, rows.Count);
        }
        db.SiteSettings.Add(new SiteSetting { Key = flag, Value = DateTime.UtcNow.ToString("O") });
        await db.SaveChangesAsync(ct);
    }
}
