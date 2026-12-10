using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ScoutPages.Api.Services;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Enums;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Controllers;

/// <summary>
/// Managed lists (Lists tab): named lists of items with a description, cost and icon, loaded by hand or from a CSV.
/// Event questions can take their options from a list. Event Managers only.
/// </summary>
[Authorize, Route("api/lists")]
public class ListsController(AppDbContext db, Audit audit, ListImport import, IconFetcher fetcher) : ApiControllerBase
{
    public const string IconKind = ListImport.IconKind;
    private const int MaxItems = ListImport.MaxItems;
    private bool IsManager => Me.Has(SystemRoles.EventManager);

    /// <summary>Every list with its item count and how many event questions use it.</summary>
    [HttpGet]
    public async Task<IActionResult> All()
    {
        if (!IsManager) return Forbidden();
        return Ok(await db.ItemLists.AsNoTracking().OrderBy(l => l.Name).Select(l => new
        {
            l.Id, l.Name, l.Description, l.CreatedAt, l.UpdatedAt,
            itemCount = l.Items.Count(i => !i.IsDeleted),
            questionCount = db.EventQuestions.Count(q => q.ListId == l.Id) + db.PostQuestions.Count(q => q.ListId == l.Id),
        }).ToListAsync());
    }

    /// <summary>A list with its items, in order.</summary>
    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id)
    {
        if (!IsManager) return Forbidden();
        var list = await db.ItemLists.AsNoTracking().FirstOrDefaultAsync(l => l.Id == id);
        if (list == null) return NotFound();
        var items = await db.ItemListItems.AsNoTracking().Where(i => i.ListId == id).OrderBy(i => i.SortOrder).ThenBy(i => i.Id)
            .Select(i => new { i.Id, i.Name, i.Description, i.Cost, i.IconVersion }).ToListAsync();
        return Ok(new
        {
            list.Id, list.Name, list.Description,
            items = items.Select(i => new { i.Id, i.Name, i.Description, i.Cost, iconUrl = ImageSniffer.IconUrl(IconKind, i.Id, i.IconVersion) }),
        });
    }

    public record ItemDto(int? Id, string Name, string? Description, decimal? Cost);
    public record ListRequest(string Name, string? Description, List<ItemDto>? Items);

    /// <summary>Creates a list, optionally with its items.</summary>
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] ListRequest req)
    {
        if (!IsManager) return Forbidden();
        if (Validate(req) is { } err) return err;
        var list = new ItemList { Name = req.Name.Trim(), Description = Blank(req.Description), CreatedByUserId = Me.Id };
        db.ItemLists.Add(list);
        await db.SaveChangesAsync();
        if (req.Items != null) await SaveItemsAsync(list.Id, req.Items);
        await audit.LogAsync("ListCreated", "ItemList", list.Id, list.Name);
        return Ok(new { list.Id });
    }

    /// <summary>
    /// Renames a list and, when Items is given, saves its items: items with an id are updated, new ones added, and
    /// missing ones removed. Questions on events that haven't ended pick up the changes.
    /// </summary>
    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, [FromBody] ListRequest req)
    {
        if (!IsManager) return Forbidden();
        var list = await db.ItemLists.FirstOrDefaultAsync(l => l.Id == id);
        if (list == null) return NotFound();
        if (Validate(req) is { } err) return err;
        list.Name = req.Name.Trim(); list.Description = Blank(req.Description); list.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        if (req.Items != null)
        {
            await SaveItemsAsync(id, req.Items);
            await ListOptions.RefreshQuestionsAsync(db, id);
        }
        await audit.LogAsync("ListUpdated", "ItemList", id, list.Name);
        return NoContent();
    }

    /// <summary>Removes a list. Questions that used it keep their current options.</summary>
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        if (!IsManager) return Forbidden();
        var list = await db.ItemLists.FirstOrDefaultAsync(l => l.Id == id);
        if (list == null) return NotFound();
        await db.EventQuestions.Where(q => q.ListId == id).ExecuteUpdateAsync(s => s.SetProperty(q => q.ListId, (int?)null));
        await db.PostQuestions.Where(q => q.ListId == id).ExecuteUpdateAsync(s => s.SetProperty(q => q.ListId, (int?)null));
        db.ItemLists.Remove(list);
        await db.SaveChangesAsync();
        await audit.LogAsync("ListDeleted", "ItemList", id, list.Name);
        return NoContent();
    }

    /// <summary>
    /// Loads items from a CSV file. The first row names the columns, in any order: name (required), description,
    /// cost, and icon (the image file as base64, a data: URL, an http(s) address the server downloads it from, or the
    /// file name of an image in the unit types' icons folder; PNG, JPEG, GIF, WebP or SVG up to 256 KB; only public
    /// internet addresses). With
    /// replace=true the list's current items are removed first; otherwise the rows are added at the end. Nothing is
    /// saved if any row has a problem: every problem is returned.
    /// </summary>
    [HttpPost("{id:int}/csv"), RequestSizeLimit(64 * 1024 * 1024)]
    public async Task<IActionResult> UploadCsv(int id, IFormFile file, [FromForm] bool replace = false)
    {
        if (!IsManager) return Forbidden();
        if (!await db.ItemLists.AnyAsync(l => l.Id == id)) return NotFound();
        string text;
        using (var reader = new StreamReader(file.OpenReadStream(), Encoding.UTF8, detectEncodingFromByteOrderMarks: true)) text = await reader.ReadToEndAsync();
        var (rows, errors) = ListImport.Parse(text);
        if (errors.Count == 0) (rows, errors) = await ListImport.FetchIconsAsync(rows, fetcher, HttpContext.RequestAborted);
        if (errors.Count == 0) (rows, errors) = await import.ReadIconFilesAsync(rows);
        if (errors.Count > 0)
            return BadRequest(new { error = errors[0].StartsWith("Row ") ? $"Nothing was saved: {errors.Count} problem(s) in the CSV." : errors[0], errors });
        var added = await import.AddAsync(id, rows, replace);
        await ListOptions.RefreshQuestionsAsync(db, id);
        await audit.LogAsync("ListCsvUploaded", "ItemList", id, $"added={added.Count} replace={replace}");
        return Ok(new { added = added.Count, icons = rows.Count(r => r.Icon != null) });
    }

    /// <summary>Sets one item's icon (PNG, JPEG, GIF, WebP or SVG, up to 256 KB).</summary>
    [HttpPut("{id:int}/items/{itemId:int}/icon"), RequestSizeLimit(ListImport.MaxIconBytes + 64 * 1024)]
    public async Task<IActionResult> SetItemIcon(int id, int itemId, IFormFile file)
    {
        if (!IsManager) return Forbidden();
        var item = await db.ItemListItems.FirstOrDefaultAsync(i => i.Id == itemId && i.ListId == id);
        if (item == null) return NotFound();
        if (file.Length == 0 || file.Length > ListImport.MaxIconBytes) return Problem400("Icons must be images of 256 KB or less.");
        using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        var bytes = ms.ToArray();
        var type = ImageSniffer.Detect(bytes);
        if (type == null) return Problem400("Icons must be PNG, JPEG, GIF, WebP or SVG images.");
        await import.SetIconAsync(item, bytes, type);
        await db.SaveChangesAsync();
        return Ok(new { iconUrl = ImageSniffer.IconUrl(IconKind, item.Id, item.IconVersion) });
    }

    /// <summary>Removes one item's icon.</summary>
    [HttpDelete("{id:int}/items/{itemId:int}/icon")]
    public async Task<IActionResult> RemoveItemIcon(int id, int itemId)
    {
        if (!IsManager) return Forbidden();
        var item = await db.ItemListItems.FirstOrDefaultAsync(i => i.Id == itemId && i.ListId == id);
        if (item == null) return NotFound();
        await import.RemoveIconsAsync([itemId]);
        item.IconVersion = null;
        await db.SaveChangesAsync();
        return NoContent();
    }

    private BadRequestObjectResult? Validate(ListRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Name) || req.Name.Trim().Length > 200) return Problem400("Give the list a name of up to 200 characters.");
        if (req.Description?.Length > 1000) return Problem400("The description can be up to 1000 characters.");
        if (req.Items == null) return null;
        if (req.Items.Count > MaxItems) return Problem400($"A list can have up to {MaxItems} items.");
        if (req.Items.Any(i => i == null)) return Problem400("An item is missing.");
        var errors = new List<string>();
        for (var i = 0; i < req.Items.Count; i++)
        {
            var it = req.Items[i];
            if (string.IsNullOrWhiteSpace(it.Name)) errors.Add($"Item {i + 1} needs a name.");
            else if (it.Name.Trim().Length > 200) errors.Add($"Item {i + 1}: the name is longer than 200 characters.");
            if (it.Description?.Length > 1000) errors.Add($"Item {i + 1}: the description is longer than 1000 characters.");
            if (it.Cost < 0) errors.Add($"Item {i + 1}: the cost can't be negative.");
        }
        return errors.Count > 0 ? Problem400(errors.ToArray()) : null;
    }

    private async Task SaveItemsAsync(int listId, List<ItemDto> dtos)
    {
        var existing = await db.ItemListItems.Where(i => i.ListId == listId).ToListAsync();
        var removed = existing.Where(e => dtos.All(d => d.Id != e.Id)).ToList();
        foreach (var r in removed) db.ItemListItems.Remove(r);
        await import.RemoveIconsAsync(removed.Select(r => r.Id).ToList());
        for (var i = 0; i < dtos.Count; i++)
        {
            var d = dtos[i];
            var item = d.Id == null ? null : existing.FirstOrDefault(e => e.Id == d.Id);
            if (item == null) { item = new ItemListItem { ListId = listId }; db.ItemListItems.Add(item); }
            item.Name = d.Name.Trim(); item.Description = Blank(d.Description); item.Cost = d.Cost == null ? null : Math.Round(d.Cost.Value, 2);
            item.SortOrder = i;
        }
        await db.SaveChangesAsync();
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
