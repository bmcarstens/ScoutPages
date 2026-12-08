using System.Text;

namespace ScoutPages.Api.Services;

public static class ImageSniffer
{
    /// <summary>
    /// The image type from the file's first bytes (not the browser's claim): PNG, JPEG, GIF, WebP, or an SVG
    /// without scripts. Null for anything else. Used for the site logo and rank/award/position icons.
    /// </summary>
    public static string? Detect(byte[] b)
    {
        bool Starts(params byte[] sig) => b.Length >= sig.Length && b.AsSpan(0, sig.Length).SequenceEqual(sig);
        if (Starts(0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A)) return "image/png";
        if (Starts(0xFF, 0xD8, 0xFF)) return "image/jpeg";
        if (Starts("GIF87a"u8.ToArray()) || Starts("GIF89a"u8.ToArray())) return "image/gif";
        if (Starts("RIFF"u8.ToArray()) && b.Length >= 12 && b.AsSpan(8, 4).SequenceEqual("WEBP"u8)) return "image/webp";
        var head = Encoding.UTF8.GetString(b, 0, Math.Min(b.Length, 4096)).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
        if ((head.StartsWith("<svg") || head.StartsWith("<?xml")) && head.Contains("<svg")
            && !Encoding.UTF8.GetString(b).Contains("<script", StringComparison.OrdinalIgnoreCase))
            return "image/svg+xml";
        return null;
    }

    /// <summary>Public, cacheable URL of a rank/award/position icon, or null when there is none.</summary>
    public static string? IconUrl(string kind, int id, string? version) => version == null ? null : $"/api/lookups/{kind}/{id}/icon?v={version}";

    /// <summary>
    /// A member's picture when they have no photo: the icon of their highest position (lowest ordinal) that has one.
    /// </summary>
    public static async Task<string?> PositionPictureAsync(ScoutPages.Infrastructure.Data.AppDbContext db, int userId)
    {
        var top = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.FirstOrDefaultAsync(
            db.UserPositions.Where(p => p.UserId == userId && p.Position.IconVersion != null)
                .OrderBy(p => p.Position.Ordinal).ThenBy(p => p.Position.Title)
                .Select(p => new { p.PositionId, p.Position.IconVersion }));
        return top == null ? null : IconUrl("positions", top.PositionId, top.IconVersion);
    }
}
