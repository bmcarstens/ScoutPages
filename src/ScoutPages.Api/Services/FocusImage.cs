using Microsoft.EntityFrameworkCore;
using ScoutPages.Core.Models;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Services;

/// <summary>The focus image of a post or event: one of its attached images, shown as a header or beside the text.</summary>
public static class FocusImage
{
    /// <summary>Returns an error message, or null when the focus image is empty or valid.</summary>
    public static async Task<string?> ValidateAsync(AppDbContext db, int? focusId, IEnumerable<int>? attachedIds)
    {
        if (focusId is not int id) return null;
        if (attachedIds?.Contains(id) != true) return "The focus image must be one of the attached documents.";
        var type = await db.Documents.Where(d => d.Id == id).Select(d => d.ContentType).FirstOrDefaultAsync();
        return FileTypes.IsInlineImage(type) ? null : "The focus image must be a JPEG, PNG, GIF or WebP image.";
    }
}
