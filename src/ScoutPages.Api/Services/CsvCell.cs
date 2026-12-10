namespace ScoutPages.Api.Services;

/// <summary>
/// One cell of a CSV export. Text a spreadsheet would run as a formula (starting with =, +, -, @, tab or carriage return)
/// gets an apostrophe in front, so a member's name or answer like =HYPERLINK(...) is shown as text when a leader opens
/// the file in Excel (CSV formula injection). Commas, quotes and line breaks are quoted.
/// </summary>
public static class CsvCell
{
    public static string Of(string? v)
    {
        if (string.IsNullOrEmpty(v)) return "";
        if (v[0] is '=' or '+' or '-' or '@' or '\t' or '\r') v = "'" + v;
        return v.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? $"\"{v.Replace("\"", "\"\"")}\"" : v;
    }
}
