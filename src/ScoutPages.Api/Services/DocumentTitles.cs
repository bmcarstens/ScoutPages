using System.Text;
using System.Text.RegularExpressions;

namespace ScoutPages.Api.Services;

/// <summary>
/// A readable title from an uploaded file's name: "permission_slip-WINTER2026.pdf" becomes "Permission Slip Winter 2026".
/// The extension is dropped, snake_case, kebab-case, dotted and camelCase names are split into words, and words are
/// capitalized as a title (short words such as "to", "the" and "of" stay lowercase, except first and last; acronyms such
/// as "BSA" are kept unless the whole name is in capitals). The web app does the same (core/files.ts titleFromFileName).
/// </summary>
public static partial class DocumentTitles
{
    /// <summary>The longest title kept.</summary>
    public const int MaxLength = 200;

    private static readonly HashSet<string> SmallWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "an", "the", "and", "but", "or", "nor", "for", "so", "yet", "as", "at", "by", "in", "of", "off", "on", "per",
        "to", "up", "via", "vs", "with", "from", "into", "onto", "over", "than",
    };

    /// <summary>The title for an upload: the one given, unless it's empty or just the file's name (then one made from it).</summary>
    public static string ForUpload(string? title, string fileName)
    {
        var t = title?.Trim();
        var name = Path.GetFileName(fileName);
        if (string.IsNullOrEmpty(t) || string.Equals(t, name, StringComparison.OrdinalIgnoreCase)) t = FromFileName(name);
        return Clip(t);
    }

    /// <summary>A trimmed title no longer than <see cref="MaxLength"/>.</summary>
    public static string Clip(string title)
    {
        title = title.Trim();
        return title.Length <= MaxLength ? title : title[..MaxLength].TrimEnd();
    }

    public static string FromFileName(string fileName)
    {
        var name = Path.GetFileNameWithoutExtension(Path.GetFileName(fileName ?? "")).Trim();
        if (name.Length == 0) return "Document";
        try { if (name.Contains('%')) name = Uri.UnescapeDataString(name); } catch (UriFormatException) { }

        // Separators: underscores, dots and plus signs always; hyphens only in names without spaces ("permission-slip",
        // but "Year-end report" keeps its hyphen).
        if (!name.Contains(' ')) name = name.Replace('-', ' ');
        name = name.Replace('_', ' ').Replace('.', ' ').Replace('+', ' ');
        // camelCase and PascalCase: "permissionSlip" → "permission Slip", "PDFForm" → "PDF Form".
        name = LowerUpper().Replace(name, "$1 $2");
        name = AcronymWord().Replace(name, "$1 $2");
        // Letters and numbers: "Winter2026" → "Winter 2026" (only 2+ letters and 2+ digits, so "Q4" and "mp3" stay).
        name = LettersDigits().Replace(name, "$1 $2");
        name = DigitsLetters().Replace(name, "$1 $2");
        var words = Spaces().Split(name.Trim()).Where(w => w.Length > 0).ToList();
        if (words.Count == 0) return "Document";

        // A name in capitals throughout ("PERMISSION_SLIP") is treated as lowercase; otherwise acronyms stay.
        var shouting = !name.Any(char.IsLower) && words.Count > 1;
        var sb = new StringBuilder();
        for (var i = 0; i < words.Count; i++)
        {
            var w = shouting ? words[i].ToLowerInvariant() : words[i];
            var edge = i == 0 || i == words.Count - 1;
            if (sb.Length > 0) sb.Append(' ');
            // Short words lowercase in the middle; every other word starts with a capital and keeps the rest (BSA, McDonald).
            if (!edge && SmallWords.Contains(w)) sb.Append(w.ToLowerInvariant());
            else sb.Append(char.ToUpperInvariant(w[0])).Append(w[1..]);
        }
        return Clip(sb.ToString());
    }

    [GeneratedRegex(@"(\p{Ll})(\p{Lu})")] private static partial Regex LowerUpper();
    [GeneratedRegex(@"(\p{Lu})(\p{Lu}\p{Ll})")] private static partial Regex AcronymWord();
    [GeneratedRegex(@"(\p{L}{2,})(\d{2,})")] private static partial Regex LettersDigits();
    [GeneratedRegex(@"(\d{2,})(\p{L}{2,})")] private static partial Regex DigitsLetters();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
}
