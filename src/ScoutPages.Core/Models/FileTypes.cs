using ScoutPages.Core.Enums;

namespace ScoutPages.Core.Models;

/// <summary>
/// The file types members may upload, keyed by extension. The stored content type always comes from here,
/// never from what the browser claims, and the first bytes must match the format (so a renamed program is refused).
/// </summary>
public static class FileTypes
{
    private enum Sig { Pdf, Jpeg, Png, Gif, Webp, Heic, Zip, Ole, Rtf, Text }

    private static readonly Dictionary<string, (string Mime, Sig Sig)> Allowed = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = ("application/pdf", Sig.Pdf),
        [".jpg"] = ("image/jpeg", Sig.Jpeg),
        [".jpeg"] = ("image/jpeg", Sig.Jpeg),
        [".png"] = ("image/png", Sig.Png),
        [".gif"] = ("image/gif", Sig.Gif),
        [".webp"] = ("image/webp", Sig.Webp),
        [".heic"] = ("image/heic", Sig.Heic),
        [".doc"] = ("application/msword", Sig.Ole),
        [".docx"] = ("application/vnd.openxmlformats-officedocument.wordprocessingml.document", Sig.Zip),
        [".xls"] = ("application/vnd.ms-excel", Sig.Ole),
        [".xlsx"] = ("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", Sig.Zip),
        [".ppt"] = ("application/vnd.ms-powerpoint", Sig.Ole),
        [".pptx"] = ("application/vnd.openxmlformats-officedocument.presentationml.presentation", Sig.Zip),
        [".odt"] = ("application/vnd.oasis.opendocument.text", Sig.Zip),
        [".ods"] = ("application/vnd.oasis.opendocument.spreadsheet", Sig.Zip),
        [".odp"] = ("application/vnd.oasis.opendocument.presentation", Sig.Zip),
        [".rtf"] = ("application/rtf", Sig.Rtf),
        [".txt"] = ("text/plain", Sig.Text),
        [".csv"] = ("text/csv", Sig.Text),
    };

    /// <summary>For messages: ".pdf, .doc, …".</summary>
    public static string AllowedList => string.Join(", ", Allowed.Keys);

    /// <summary>Images every browser shows inline (HEIC is accepted but downloads).</summary>
    public static bool IsInlineImage(string? contentType) =>
        contentType is "image/jpeg" or "image/png" or "image/gif" or "image/webp";

    /// <summary>Any picture, HEIC included (for the Image document type).</summary>
    public static bool IsImage(string? contentType) => contentType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>
    /// The type a document is stored as: a picture asked to be General (the default) becomes Image, and an Image that
    /// isn't a picture (a replacement) becomes General. Forms, flyers and health files keep their type.
    /// </summary>
    public static DocumentType TypeFor(DocumentType requested, string? contentType) => requested switch
    {
        DocumentType.General when IsImage(contentType) => DocumentType.Image,
        DocumentType.Image when !IsImage(contentType) => DocumentType.General,
        _ => requested,
    };

    /// <summary>Opened in a popup instead of downloaded.</summary>
    public static bool IsPreviewable(string? contentType) => IsInlineImage(contentType) || contentType == "application/pdf";

    public static string ExtensionOf(string? fileName) => Path.GetExtension(fileName ?? "").ToLowerInvariant();

    /// <summary>Content type for a known extension (used to back-fill older documents).</summary>
    public static string? MimeFor(string extension) => Allowed.TryGetValue(extension, out var t) ? t.Mime : null;

    /// <summary>Checks the extension is allowed and the file's first bytes match it. Returns an error message or null.</summary>
    public static string? Check(string? fileName, ReadOnlySpan<byte> head, out string extension, out string contentType, bool imagesOnly = false)
    {
        extension = ExtensionOf(fileName);
        contentType = "application/octet-stream";
        if (!Allowed.TryGetValue(extension, out var t) || (imagesOnly && !IsInlineImage(t.Mime)))
            return imagesOnly ? "Use a JPEG, PNG, GIF or WebP image."
                : $"That file type isn't allowed. Upload one of: {AllowedList}.";
        if (!Matches(t.Sig, head)) return $"The file doesn't look like a {extension} file.";
        contentType = t.Mime;
        return null;
    }

    private static bool Matches(Sig sig, ReadOnlySpan<byte> b)
    {
        return sig switch
        {
            Sig.Pdf => b.StartsWith("%PDF"u8),
            Sig.Jpeg => b.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]),
            Sig.Png => b.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47]),
            Sig.Gif => b.StartsWith("GIF8"u8),
            Sig.Webp => b.StartsWith("RIFF"u8) && b.Length >= 12 && b[8..12].SequenceEqual("WEBP"u8),
            Sig.Heic => b.Length >= 12 && b[4..8].SequenceEqual("ftyp"u8),
            Sig.Zip => b.StartsWith((ReadOnlySpan<byte>)[0x50, 0x4B, 0x03, 0x04]),
            Sig.Ole => b.StartsWith((ReadOnlySpan<byte>)[0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1]),
            Sig.Rtf => b.StartsWith("{\\rtf"u8),
            Sig.Text => !b.Contains((byte)0), // plain text has no NUL bytes
            _ => false,
        };
    }
}
