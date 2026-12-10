using Microsoft.EntityFrameworkCore;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Interfaces;
using ScoutPages.Infrastructure.Data;
using ScoutPages.Infrastructure.Storage;

namespace ScoutPages.Api.Services;

/// <summary>
/// Site images, kept in the unit's folder of the configured storage location ("{organization id}/"): the logo in
/// "logo/" and rank, award, position, den/patrol and list item icons in "icons/{ranks|awards|positions|units|listitems}/".
/// They are public, so they are stored without the document encryption. A site reset keeps them (documents are under
/// "yyyy/MM/").
/// </summary>
public class SiteAssets(IBlobStore blobs, TenantContext tenant, ILogger<SiteAssets> log)
{
    public async Task<string> SaveAsync(string folder, byte[] data, string contentType, CancellationToken ct = default)
    {
        var path = $"{DocumentStorage.UnitFolder(tenant.Require.Id)}{folder}/{Guid.NewGuid():N}{Extension(contentType)}";
        await using var ms = new MemoryStream(data);
        await blobs.SaveAsync(path, ms, contentType, ct);
        return path;
    }

    public Task<Stream> OpenAsync(string path, CancellationToken ct = default) => blobs.OpenReadAsync(path, ct);

    /// <summary>Removes a replaced or deleted image. A failure only leaves an unused file behind.</summary>
    public async Task DeleteQuietlyAsync(string? path)
    {
        if (string.IsNullOrEmpty(path)) return;
        try { await blobs.DeleteAsync(path); }
        catch (Exception ex) { log.LogWarning(ex, "Couldn't delete site image {Path}", path); }
    }

    private static string Extension(string contentType) => contentType switch
    {
        "image/png" => ".png", "image/jpeg" => ".jpg", "image/gif" => ".gif", "image/webp" => ".webp", "image/svg+xml" => ".svg",
        _ => "",
    };

    /// <summary>Stores an item's icon, with a solid background around the emblem made transparent (see IconImage).</summary>
    public async Task SaveIconAsync(AppDbContext db, string kind, int id, IHasIcon owner, byte[] bytes, string type)
    {
        (bytes, type) = IconImage.Clean(bytes, type);
        var icon = await db.Icons.FirstOrDefaultAsync(i => i.Kind == kind && i.ItemId == id);
        if (icon == null) db.Icons.Add(icon = new Icon { Kind = kind, ItemId = id });
        var oldPath = icon.StoragePath;
        icon.StoragePath = await SaveAsync($"icons/{kind}", bytes, type);
        icon.Data = null; icon.ContentType = type;
        owner.IconVersion = Guid.NewGuid().ToString("N")[..12];
        await db.SaveChangesAsync();
        await DeleteQuietlyAsync(oldPath);
    }

    /// <summary>The file name (without extension) of a bundled emblem: "Firem'n Chit" → "firemn-chit".</summary>
    public static string SeedName(string title) =>
        new string(title.ToLowerInvariant().Replace(' ', '-').Where(c => char.IsLetterOrDigit(c) || c == '-').ToArray());

    /// <summary>
    /// Sets an emblem from the unit types' icons folder (see UnitTypes; "troop_eagle.jpg") on an item that has no icon
    /// yet. False when the item already has an icon or there's no such image.
    /// </summary>
    public async Task<bool> SetSeedIconAsync(AppDbContext db, string kind, int id, IHasIcon owner, string name)
    {
        if (owner.IconVersion != null) return false;
        if (await IconFileAsync(name) is not { } bytes || ImageSniffer.Detect(bytes) is not { } type) return false;
        await SaveIconAsync(db, kind, id, owner, bytes, type);
        return true;
    }

    /// <summary>
    /// Replaces an item's icon with an emblem from the unit types' icons folder, whatever it had. False when there's no
    /// such image or the item already shows the same picture.
    /// </summary>
    public async Task<bool> ReplaceSeedIconAsync(AppDbContext db, string kind, int id, IHasIcon owner, string name)
    {
        if (await IconFileAsync(name) is not { } bytes || ImageSniffer.Detect(bytes) is not { } type) return false;
        var (clean, _) = IconImage.Clean(bytes, type);
        if (owner.IconVersion != null && await db.Icons.FirstOrDefaultAsync(i => i.Kind == kind && i.ItemId == id) is { StoragePath: { } path })
        {
            try
            {
                await using var s = await blobs.OpenReadAsync(path);
                using var ms = new MemoryStream();
                await s.CopyToAsync(ms);
                if (ms.ToArray().AsSpan().SequenceEqual(clean)) return false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FileNotFoundException) { }
        }
        await SaveIconAsync(db, kind, id, owner, bytes, type);
        return true;
    }

    /// <summary>
    /// An image from the unit types' icons folder in storage ("config/unit-types/active/icons/", where the emblems that
    /// come with ScoutPages are copied at startup; see UnitTypes). Null when there's none (or it's over 2 MB).
    /// </summary>
    public async Task<byte[]?> IconFileAsync(string name)
    {
        if (UnitTypes.StoredIcon(name) is { } stored)
        {
            try
            {
                await using var s = await blobs.OpenReadAsync(stored);
                using var ms = new MemoryStream();
                await s.CopyToAsync(ms);
                if (ms.Length <= 2 << 20) return ms.ToArray();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { log.LogWarning("Couldn't read {Path}: {Error}", stored, ex.Message); }
        }
        return null;
    }

    /// <summary>A new unit's logo from its unit type (see UnitTypeDef.Logo), unless it already has one.</summary>
    public async Task SetSeedLogoAsync(AppDbContext db, string name, CancellationToken ct = default)
    {
        if (await db.SiteSettings.AnyAsync(s => s.Key == BrandingStore.LogoPathKey && s.Value != "", ct)) return;
        if (await IconFileAsync(name) is not { } bytes || ImageSniffer.Detect(bytes) is not { } type) return;
        await BrandingStore.SetAsync(db, BrandingStore.LogoPathKey, await SaveAsync("logo", bytes, type, ct));
        await BrandingStore.SetAsync(db, BrandingStore.LogoTypeKey, type);
        await BrandingStore.SetAsync(db, BrandingStore.LogoVersionKey, Guid.NewGuid().ToString("N")[..12]);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Cleans up icons saved before backgrounds were removed automatically (see IconImage). Runs once at startup;
    /// a changed icon gets a new file and version, so browsers fetch it again.
    /// </summary>
    public async Task CleanExistingIconsAsync(AppDbContext db, CancellationToken ct = default)
    {
        const string flag = "Icons.BackgroundsCleaned";
        if (await db.SiteSettings.AnyAsync(s => s.Key == flag, ct)) return;
        var cleaned = 0;
        foreach (var icon in await db.Icons.Where(i => i.StoragePath != null).ToListAsync(ct))
        {
            try
            {
                byte[] data;
                await using (var s = await OpenAsync(icon.StoragePath!, ct))
                using (var ms = new MemoryStream()) { await s.CopyToAsync(ms, ct); data = ms.ToArray(); }
                var (clean, type) = IconImage.Clean(data, icon.ContentType);
                if (ReferenceEquals(clean, data)) continue;
                IHasIcon? owner = icon.Kind switch
                {
                    "ranks" => await db.Ranks.IgnoreQueryFilters(QueryFilters.AllButTenant).FirstOrDefaultAsync(x => x.Id == icon.ItemId, ct),
                    "awards" => await db.Awards.IgnoreQueryFilters(QueryFilters.AllButTenant).FirstOrDefaultAsync(x => x.Id == icon.ItemId, ct),
                    "positions" => await db.Positions.IgnoreQueryFilters(QueryFilters.AllButTenant).FirstOrDefaultAsync(x => x.Id == icon.ItemId, ct),
                    "units" => await db.Units.IgnoreQueryFilters(QueryFilters.AllButTenant).FirstOrDefaultAsync(x => x.Id == icon.ItemId, ct),
                    "listitems" => await db.ItemListItems.IgnoreQueryFilters(QueryFilters.AllButTenant).FirstOrDefaultAsync(x => x.Id == icon.ItemId, ct),
                    _ => null,
                };
                if (owner == null) continue;
                var old = icon.StoragePath;
                icon.StoragePath = await SaveAsync($"icons/{icon.Kind}", clean, type, ct);
                icon.ContentType = type;
                owner.IconVersion = Guid.NewGuid().ToString("N")[..12];
                await db.SaveChangesAsync(ct);
                await DeleteQuietlyAsync(old);
                cleaned++;
            }
            catch (Exception ex) { log.LogWarning(ex, "Couldn't clean up icon {Kind}/{Id}", icon.Kind, icon.ItemId); }
        }
        db.SiteSettings.Add(new SiteSetting { Key = flag, Value = DateTime.UtcNow.ToString("O") });
        await db.SaveChangesAsync(ct);
        if (cleaned > 0) log.LogInformation("Removed the background from {Count} icon(s)", cleaned);
    }

    /// <summary>
    /// Moves the unit's files stored before each unit had its own folder (documents, icons, the logo) into its folder
    /// ("2026/12/abc" → "12/2026/12/abc"). Runs at startup; does nothing once everything has moved. Files are copied
    /// as stored (still encrypted), and the old copy is removed only after the database points at the new one.
    /// </summary>
    public async Task MoveIntoUnitFolderAsync(AppDbContext db, CancellationToken ct = default)
    {
        var folder = DocumentStorage.UnitFolder(tenant.Require.Id);
        var docs = await db.Documents.IgnoreQueryFilters(QueryFilters.AllButTenant)
            .Where(d => d.StoragePath != "" && !d.StoragePath.StartsWith(folder)).ToListAsync(ct);
        var icons = await db.Icons.Where(i => i.StoragePath != null && !i.StoragePath.StartsWith(folder)).ToListAsync(ct);
        var logo = await db.SiteSettings.FirstOrDefaultAsync(s => s.Key == BrandingStore.LogoPathKey && s.Value != "" && !s.Value.StartsWith(folder), ct);
        var paths = docs.Select(d => d.StoragePath).Concat(icons.Select(i => i.StoragePath!)).Append(logo?.Value).OfType<string>().Distinct().ToList();
        if (paths.Count == 0) return;

        // Missing files get the new path too, so they aren't looked for again; a file that fails to copy keeps its old path.
        var rewrite = new HashSet<string>();
        var copied = new List<string>();
        foreach (var old in paths)
        {
            try
            {
                if (await blobs.ExistsAsync(old, ct))
                {
                    // A copy left by an earlier, interrupted move may be incomplete: copy again.
                    if (await blobs.ExistsAsync(folder + old, ct)) await blobs.DeleteAsync(folder + old, ct);
                    await using var src = await blobs.OpenReadAsync(old, ct);
                    await using var copy = new MemoryStream();
                    await src.CopyToAsync(copy, ct);
                    copy.Position = 0;
                    await blobs.SaveAsync(folder + old, copy, "application/octet-stream", ct);
                    copied.Add(old);
                }
                rewrite.Add(old);
            }
            catch (Exception ex) { log.LogWarning(ex, "Couldn't move {Path} into the unit's folder; it stays where it is for now", old); }
        }
        foreach (var d in docs) if (rewrite.Contains(d.StoragePath)) d.StoragePath = folder + d.StoragePath;
        foreach (var i in icons) if (rewrite.Contains(i.StoragePath!)) i.StoragePath = folder + i.StoragePath;
        if (logo != null && rewrite.Contains(logo.Value)) logo.Value = folder + logo.Value;
        await db.SaveChangesAsync(ct);
        foreach (var old in copied) await DeleteQuietlyAsync(old);
        log.LogInformation("Moved {Count} file(s) into the unit's storage folder {Folder}", copied.Count, folder);
    }

    /// <summary>
    /// Moves images that earlier versions kept in the database (the logo in SiteSettings, icons in the Icons table)
    /// into storage. Runs at startup; does nothing once everything has moved.
    /// </summary>
    public async Task MoveLegacyAsync(AppDbContext db, CancellationToken ct = default)
    {
        var logo = await db.SiteSettings.FirstOrDefaultAsync(s => s.Key == BrandingStore.LegacyLogoKey, ct);
        if (logo != null)
        {
            var type = (await db.SiteSettings.FirstOrDefaultAsync(s => s.Key == BrandingStore.LogoTypeKey, ct))?.Value ?? "image/png";
            var path = await SaveAsync("logo", Convert.FromBase64String(logo.Value), type, ct);
            await BrandingStore.SetAsync(db, BrandingStore.LogoPathKey, path);
            db.SiteSettings.Remove(logo);
            await db.SaveChangesAsync(ct);
            log.LogInformation("Moved the site logo to storage ({Path})", path);
        }
        var icons = await db.Icons.Where(i => i.Data != null).ToListAsync(ct);
        foreach (var icon in icons)
        {
            icon.StoragePath = await SaveAsync($"icons/{icon.Kind}", icon.Data!, icon.ContentType, ct);
            icon.Data = null;
        }
        if (icons.Count > 0)
        {
            await db.SaveChangesAsync(ct);
            log.LogInformation("Moved {Count} icon(s) to storage", icons.Count);
        }
    }
}
