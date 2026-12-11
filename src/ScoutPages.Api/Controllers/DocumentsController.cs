using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ScoutPages.Api.Services;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Enums;
using ScoutPages.Core.Interfaces;
using ScoutPages.Core.Models;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Controllers;

[Route("api/documents")]
public class DocumentsController(AppDbContext db, AccessService access, IDocumentStorage storage, Audit audit) : ApiControllerBase
{
    private static object Map(Document d) => new
    {
        d.Id, d.Title, d.FileName, d.ContentType, d.Extension, d.FileSizeBytes, d.Visibility, d.DocumentType, d.IsPublic,
        d.UserId, d.UploadedByUserId, dateCreated = d.CreatedAt, d.ReplacesDocumentId, isRemoved = d.IsDeleted
    };

    /// <summary>
    /// Library: non-health, current (not replaced) documents the user can see, excluding attachments. Content Writers
    /// and Event Managers see every type; other members see forms and flyers only. Removing a document only marks it
    /// removed: whoever can edit it (Content Writers, and the member who uploaded it) still sees it (isRemoved), to restore it.
    /// </summary>
    [Authorize, HttpGet]
    public async Task<IActionResult> List([FromQuery] DocumentType? type)
    {
        var mine = AccessService.VisibilityFor(Me.Type);
        var isWriter = Me.Has(SystemRoles.ContentWriter);
        var me = Me.Id;
        var q = db.Documents.IgnoreQueryFilters([QueryFilters.SoftDelete]).AsNoTracking()
            .Where(d => !d.IsDeleted || isWriter || d.UploadedByUserId == me).Where(d => (d.DocumentType & DocumentType.Health) == 0 && d.ReplacedByDocumentId == null
            && (d.IsPublic || d.Visibility != DocumentVisibility.Private || d.UserId == me
                || d.SharedWith.Any(s => s.UserId == me)));
        if (!isWriter)
            q = q.Where(d => d.IsPublic || (d.Visibility & DocumentVisibility.Public) != 0 || (d.Visibility & mine) != 0
                             || d.UserId == me || d.SharedWith.Any(s => s.UserId == me));
        if (type != null) q = q.Where(d => (d.DocumentType & type.Value) != 0);
        if (!isWriter && !Me.Has(SystemRoles.EventManager))
            q = q.Where(d => (d.DocumentType & (DocumentType.Form | DocumentType.Flyer)) != 0);
        // Hide profile photos and private attachments from the library list.
        q = q.Where(d => !db.Users.Any(u => u.PhotoDocumentId == d.Id));
        var docs = await q.OrderByDescending(d => d.CreatedAt).Take(500).ToListAsync();
        return Ok(docs.Select(Map));
    }

    /// <summary>
    /// Upload. Content Writers may publish documents, forms and flyers with any visibility; Event Managers may publish
    /// plain attachments. Any member may
    /// upload a private attachment (for channel messages, RSVPs, event photos). Health forms use the
    /// user health-document endpoint.
    /// </summary>
    [Authorize, HttpPost, RequestSizeLimit(100 * 1024 * 1024)]
    public async Task<IActionResult> Upload(IFormFile file, [FromForm] string? title, [FromForm] DocumentType documentType = DocumentType.General,
        [FromForm] DocumentVisibility visibility = DocumentVisibility.Private, [FromForm] bool isPublic = false)
    {
        if (documentType.HasFlag(DocumentType.Health)) return Problem400("Upload health forms from the member's profile.");
        // Content Writers publish anything. Event Managers may also publish plain attachments (uploads on an event
        // default to public); forms and flyers stay with Content Writers.
        // General files and pictures are plain attachments; forms and flyers are published.
        var publishesType = documentType is not (DocumentType.General or DocumentType.Image);
        var publishesVisibility = isPublic || visibility != DocumentVisibility.Private;
        if ((publishesType || publishesVisibility) && !Me.Has(SystemRoles.ContentWriter) && !(Me.Has(SystemRoles.EventManager) && !publishesType))
            return Forbidden("Only Content Writers can publish documents, forms and flyers.");
        var (error, ext, type) = await UploadCheck.CheckAsync(file);
        if (error != null) return Problem400(error);
        documentType = FileTypes.TypeFor(documentType, type);
        await using var s = file.OpenReadStream();
        var (path, enc) = await storage.StoreAsync(s, file.FileName, type);
        var doc = new Document
        {
            UserId = Me.Id, UploadedByUserId = Me.Id, StoragePath = path, IsEncrypted = enc, Title = DocumentTitles.ForUpload(title, file.FileName),
            FileName = Path.GetFileName(file.FileName), ContentType = type, Extension = ext,
            FileSizeBytes = file.Length, Visibility = isPublic ? visibility | DocumentVisibility.Public : visibility,
            DocumentType = documentType, IsPublic = isPublic
        };
        db.Documents.Add(doc);
        await db.SaveChangesAsync();
        return Ok(Map(doc));
    }

    /// <summary>Downloads a document. With inline=true, images and PDFs are shown in the browser; other types always download. Health forms follow the HIPAA rules and are audited.</summary>
    [HttpGet("{id:int}")]
    public async Task<IActionResult> Download(int id, [FromServices] Reauth reauth, [FromQuery] bool inline = false)
    {
        var doc = await db.Documents.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id);
        // Whoever can edit a removed document still opens it (the library shows it, grayed out, to restore).
        if (doc == null && Me.IsAuthenticated)
        {
            var me = Me.Id; var isWriter = Me.Has(SystemRoles.ContentWriter);
            doc = await db.Documents.IgnoreQueryFilters([QueryFilters.SoftDelete]).AsNoTracking()
                .FirstOrDefaultAsync(d => d.Id == id && d.IsDeleted && (d.DocumentType & DocumentType.Health) == 0 && (isWriter || d.UploadedByUserId == me));
        }
        if (doc == null) return NotFound();
        if (!await access.CanViewDocumentAsync(doc))
        {
            if (doc.IsHealth) await audit.LogAsync("HealthDocumentDenied", "Document", id);
            return Me.IsAuthenticated ? Forbidden() : Unauthorized();
        }
        if (doc.IsHealth)
        {
            if (reauth.Check(Request) is { } refused) return refused;
            await audit.LogAsync("HealthDocumentViewed", "Document", id, $"subject={doc.UserId}");
            Response.Headers.CacheControl = "no-store";
        }
        var stream = await storage.OpenAsync(doc.StoragePath, doc.IsEncrypted);
        Response.Headers.XContentTypeOptions = "nosniff";
        // Only images and PDFs are shown in the browser; everything else is always a download.
        return inline && FileTypes.IsPreviewable(doc.ContentType) ? File(stream, doc.ContentType) : File(stream, doc.ContentType, doc.FileName);
    }

    public record DocumentUpdate(string? Title, DocumentVisibility Visibility, DocumentType DocumentType, bool IsPublic);

    /// <summary>
    /// Changes a document's title, type and who can see it (the file itself never changes: replace it instead). Content
    /// Writers change any document; the member who uploaded one may rename it, and change its type and visibility as far
    /// as they may publish (the same rules as uploading). A blank title is made from the file's name.
    /// </summary>
    [Authorize, HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, [FromBody] DocumentUpdate req)
    {
        var doc = await db.Documents.FirstOrDefaultAsync(d => d.Id == id);
        if (doc == null) return NotFound();
        if (doc.IsHealth || req.DocumentType.HasFlag(DocumentType.Health)) return Problem400("Health forms can't be changed here.");
        var isWriter = Me.Has(SystemRoles.ContentWriter);
        var isUploader = doc.UploadedByUserId == Me.Id;
        if (!isWriter && !isUploader) return Forbidden();
        if (!isUploader && await access.IsPersonalAsync(doc)) return Forbidden(PersonalFile);
        var visibility = req.IsPublic ? req.Visibility | DocumentVisibility.Public : req.Visibility;
        var isPublic = req.IsPublic || visibility.HasFlag(DocumentVisibility.Public);
        if (!isWriter && (req.DocumentType != doc.DocumentType || visibility != doc.Visibility || isPublic != doc.IsPublic))
        {
            // The same rule as uploading: Event Managers may publish plain attachments; forms, flyers and anything else
            // published stay with Content Writers.
            var publishesType = req.DocumentType is not (DocumentType.General or DocumentType.Image);
            var publishesVisibility = isPublic || visibility != DocumentVisibility.Private;
            if ((publishesType || publishesVisibility) && !(Me.Has(SystemRoles.EventManager) && !publishesType))
                return Forbidden("Only Content Writers can publish documents, forms and flyers.");
            if (await access.IsPrivateAttachmentAsync(doc.Id) || await db.Users.AnyAsync(u => u.PhotoDocumentId == doc.Id)) return Forbidden("A file sent in a message or with an RSVP, or a profile photo, can only be renamed.");
        }
        doc.Title = string.IsNullOrWhiteSpace(req.Title) ? DocumentTitles.FromFileName(doc.FileName) : DocumentTitles.Clip(req.Title);
        doc.Visibility = visibility; doc.DocumentType = FileTypes.TypeFor(req.DocumentType, doc.ContentType); doc.IsPublic = isPublic;
        await db.SaveChangesAsync();
        await audit.LogAsync("DocumentEdited", "Document", id);
        return Ok(Map(doc));
    }

    /// <summary>
    /// Documents are immutable: replacing uploads a new copy, links the two, and moves every reference
    /// (posts, events, RSVPs, channel messages, photos) to the new copy.
    /// </summary>
    [Authorize, HttpPost("{id:int}/replace"), RequestSizeLimit(100 * 1024 * 1024)]
    public async Task<IActionResult> Replace(int id, IFormFile file)
    {
        var old = await db.Documents.Include(d => d.SharedWith).FirstOrDefaultAsync(d => d.Id == id);
        if (old == null) return NotFound();
        if (old.ReplacedByDocumentId != null) return Problem400("This document was already replaced.");
        if (old.IsHealth) return Problem400("Replace health forms from the member's profile.");
        if (old.UploadedByUserId != Me.Id && !Me.Has(SystemRoles.ContentWriter)) return Forbidden();
        if (await access.IsPersonalAsync(old)) return Forbidden(PersonalFile);
        // Messages and RSVPs keep the file they were sent with (a Youth Protection Officer reviewing a message sees what
        // was actually sent): send or attach a new file instead.
        if (await SentInMessageAsync(old.Id))
            return Problem400("This file was sent in a message or with an RSVP, so it can't be replaced. Send or attach a new file instead.");
        if (!Me.Has(SystemRoles.ContentWriter) && await PublishedElsewhereAsync(old))
            return Forbidden("This document is public, or attached to a post or event you can't edit: ask a Content Writer to replace it.");
        var (error, ext, type) = await UploadCheck.CheckAsync(file);
        if (error != null) return Problem400(error);

        await using var s = file.OpenReadStream();
        var (path, enc) = await storage.StoreAsync(s, file.FileName, type);
        var doc = new Document
        {
            UserId = old.UserId, UploadedByUserId = Me.Id, StoragePath = path, IsEncrypted = enc, Title = old.Title,
            FileName = Path.GetFileName(file.FileName), ContentType = type, Extension = ext, FileSizeBytes = file.Length,
            Visibility = old.Visibility, DocumentType = FileTypes.TypeFor(old.DocumentType, type), IsPublic = old.IsPublic, ReplacesDocumentId = old.Id
        };
        db.Documents.Add(doc);
        await db.SaveChangesAsync();
        old.ReplacedByDocumentId = doc.Id;
        foreach (var sw in old.SharedWith) db.DocumentSharedWith.Add(new DocumentSharedWith { DocumentId = doc.Id, UserId = sw.UserId });
        await db.PostDocuments.Where(x => x.DocumentId == id).ExecuteUpdateAsync(x => x.SetProperty(p => p.DocumentId, doc.Id));
        await db.EventDocuments.Where(x => x.DocumentId == id).ExecuteUpdateAsync(x => x.SetProperty(p => p.DocumentId, doc.Id));
        await db.EventRsvpDocuments.Where(x => x.DocumentId == id).ExecuteUpdateAsync(x => x.SetProperty(p => p.DocumentId, doc.Id));
        await db.EventMessagePhotos.Where(x => x.DocumentId == id).ExecuteUpdateAsync(x => x.SetProperty(p => p.DocumentId, doc.Id));
        await db.ChannelMessageDocuments.Where(x => x.DocumentId == id).ExecuteUpdateAsync(x => x.SetProperty(p => p.DocumentId, doc.Id));
        await db.ChannelMessagePhotos.Where(x => x.DocumentId == id).ExecuteUpdateAsync(x => x.SetProperty(p => p.DocumentId, doc.Id));
        await db.Users.Where(x => x.PhotoDocumentId == id).ExecuteUpdateAsync(x => x.SetProperty(p => p.PhotoDocumentId, doc.Id));
        // A replacement that is no longer a displayable image stops being the focus image.
        int? focus = FileTypes.IsInlineImage(doc.ContentType) ? doc.Id : null;
        await db.Posts.Where(x => x.FocusDocumentId == id).ExecuteUpdateAsync(x => x.SetProperty(p => p.FocusDocumentId, focus));
        await db.Events.Where(x => x.FocusDocumentId == id).ExecuteUpdateAsync(x => x.SetProperty(p => p.FocusDocumentId, focus));
        await db.SaveChangesAsync();
        await audit.LogAsync("DocumentReplaced", "Document", id, $"new={doc.Id}");
        return Ok(Map(doc));
    }

    private const string PersonalFile = "This file belongs to someone else's message, RSVP or profile photo: only the person who uploaded it can change it.";

    private async Task<bool> SentInMessageAsync(int docId) =>
        await access.IsPrivateAttachmentAsync(docId) || await db.EventMessagePhotos.AnyAsync(p => p.DocumentId == docId);

    /// <summary>
    /// The uploader may replace their own document only while it's theirs alone: not once it's public, or attached to a
    /// post or event they can't edit (the replacement takes over every reference, so it would change what others published).
    /// </summary>
    private async Task<bool> PublishedElsewhereAsync(Document doc)
    {
        if (doc.IsPublic || doc.Visibility.HasFlag(DocumentVisibility.Public)) return true;
        foreach (var postId in await db.PostDocuments.Where(x => x.DocumentId == doc.Id).Select(x => x.PostId).Distinct().ToListAsync())
            if (!await access.CanEditPostAsync(postId)) return true;
        foreach (var eventId in await db.EventDocuments.Where(x => x.DocumentId == doc.Id).Select(x => x.EventId).Distinct().ToListAsync())
            if (!await access.CanEditEventAsync(eventId)) return true;
        return false;
    }

    /// <summary>Every version of a document, newest first.</summary>
    [Authorize, HttpGet("{id:int}/history")]
    public async Task<IActionResult> History(int id)
    {
        var chain = new List<Document>();
        var cur = await db.Documents.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id);
        if (cur == null || !await access.CanViewDocumentAsync(cur)) return NotFound();
        while (cur != null && chain.Count < 100)
        {
            chain.Add(cur);
            cur = cur.ReplacesDocumentId == null ? null : await db.Documents.AsNoTracking().FirstOrDefaultAsync(d => d.Id == cur.ReplacesDocumentId);
        }
        return Ok(chain.Select(Map));
    }

    private const int MaxShare = 500;

    /// <summary>Shares a document with specific members (uploader or Content Writer). Health forms can't be shared.</summary>
    [Authorize, HttpPost("{id:int}/share")]
    public async Task<IActionResult> Share(int id, [FromBody] List<int> userIds)
    {
        var doc = await db.Documents.FirstOrDefaultAsync(d => d.Id == id);
        if (doc == null) return NotFound();
        if (doc.IsHealth) return Problem400("Health forms can't be shared.");
        if (doc.UploadedByUserId != Me.Id && !Me.Has(SystemRoles.ContentWriter)) return Forbidden();
        if (await access.IsPersonalAsync(doc)) return Forbidden(PersonalFile);
        var wanted = (userIds ?? []).Distinct().ToList();
        if (wanted.Count > MaxShare) return Problem400($"Share it with at most {MaxShare} members at a time.");
        // Members of this unit only (the unit filter applies).
        wanted = await db.Users.Where(u => wanted.Contains(u.Id) && !u.IsDeleted).Select(u => u.Id).ToListAsync();
        var existing = await db.DocumentSharedWith.Where(s => s.DocumentId == id).Select(s => s.UserId).ToListAsync();
        foreach (var uid in wanted.Except(existing))
            db.DocumentSharedWith.Add(new DocumentSharedWith { DocumentId = id, UserId = uid });
        await db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>No deletion: flags the document deleted so it disappears from lists.</summary>
    [Authorize, HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        var doc = await db.Documents.FirstOrDefaultAsync(d => d.Id == id);
        if (doc == null) return NotFound();
        if (doc.IsHealth) return Problem400("Health forms are kept as records.");
        if (doc.UploadedByUserId != Me.Id && !Me.Has(SystemRoles.ContentWriter)) return Forbidden();
        if (await access.IsPersonalAsync(doc)) return Forbidden(PersonalFile);
        db.Documents.Remove(doc); // soft delete
        await db.SaveChangesAsync();
        await audit.LogAsync("DocumentRemoved", "Document", id);
        return NoContent();
    }

    /// <summary>Content Writer, or the member who uploaded it: brings back a removed document (it shows in the library again).</summary>
    [Authorize, HttpPost("{id:int}/restore")]
    public async Task<IActionResult> Restore(int id)
    {
        var doc = await db.Documents.IgnoreQueryFilters([QueryFilters.SoftDelete]).FirstOrDefaultAsync(d => d.Id == id);
        if (doc == null || doc.IsHealth) return NotFound();
        if (doc.UploadedByUserId != Me.Id && !Me.Has(SystemRoles.ContentWriter)) return Forbidden();
        if (doc.IsDeleted)
        {
            doc.IsDeleted = false; doc.DeletedAt = null;
            await db.SaveChangesAsync();
            await audit.LogAsync("DocumentRestored", "Document", id);
        }
        return Ok(Map(doc));
    }
}
