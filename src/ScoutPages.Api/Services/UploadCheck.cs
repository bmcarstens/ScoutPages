using ScoutPages.Core.Models;

namespace ScoutPages.Api.Services;

public static class UploadCheck
{
    /// <summary>
    /// Validates an upload against <see cref="FileTypes"/> by name and first bytes.
    /// Returns an error message, or null with the normalized extension and content type.
    /// </summary>
    public static async Task<(string? Error, string Extension, string ContentType)> CheckAsync(IFormFile? file, bool imagesOnly = false)
    {
        if (file == null || file.Length == 0) return ("Choose a file to upload.", "", "");
        var head = new byte[64];
        int read;
        await using (var s = file.OpenReadStream()) read = await s.ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false);
        var error = FileTypes.Check(file.FileName, head.AsSpan(0, read), out var ext, out var type, imagesOnly);
        return (error, ext, type);
    }
}
