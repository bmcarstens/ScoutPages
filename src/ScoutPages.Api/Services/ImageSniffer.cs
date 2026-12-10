using System.Text;
using System.Text.RegularExpressions;

namespace ScoutPages.Api.Services;

public static partial class ImageSniffer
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
        if ((head.StartsWith("<svg") || head.StartsWith("<?xml")) && head.Contains("<svg") && SafeSvg(Encoding.UTF8.GetString(b)))
            return "image/svg+xml";
        return null;
    }

    /// <summary>
    /// Elements, attributes and values that let an SVG run script, load other content or define entities. An SVG opened
    /// on its own (not in an img tag) is a document of this site, so anything of the kind refuses the file.
    /// </summary>
    [GeneratedRegex(@"<\s*([a-z0-9_-]+:)?script\b|<\s*([a-z0-9_-]+:)?(foreignobject|iframe|embed|object|handler|listener)\b|<!entity|<!doctype[^>]*\[" +
                    @"|\son[a-z]+\s*=|javascript\s*:|vbscript\s*:|data\s*:\s*text/html|data\s*:\s*image/svg|@import",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Dangerous();

    /// <summary>A link (href or xlink:href) in an SVG: only to a part of the same file (#id) or an embedded picture.</summary>
    [GeneratedRegex(@"\b(?:[a-z0-9_-]+:)?href\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Href();

    /// <summary>Whether an SVG is free of script and outside content (see Dangerous and Href).</summary>
    public static bool SafeSvg(string svg)
    {
        try
        {
            if (Dangerous().IsMatch(svg)) return false;
            foreach (Match m in Href().Matches(svg))
            {
                var v = (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value).Trim();
                // Character references could spell out "javascript:" past the check above.
                if (v.Contains("&#")) return false;
                if (v.StartsWith('#')) continue;
                if (v.StartsWith("data:image/png", StringComparison.OrdinalIgnoreCase) || v.StartsWith("data:image/jpeg", StringComparison.OrdinalIgnoreCase)
                    || v.StartsWith("data:image/gif", StringComparison.OrdinalIgnoreCase) || v.StartsWith("data:image/webp", StringComparison.OrdinalIgnoreCase))
                    continue;
                return false;
            }
            return true;
        }
        catch (RegexMatchTimeoutException) { return false; }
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
