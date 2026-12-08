using System.Text;

namespace ScoutPages.Api.Services;

/// <summary>
/// Writes iCalendar (RFC 5545) feeds: the .ics format Outlook, Google Calendar, Apple Calendar and others subscribe to.
/// Times are written in UTC; text is escaped and long lines folded as the standard requires.
/// </summary>
public class Ical
{
    private readonly StringBuilder sb = new();

    public Ical(string calendarName, string productId = "-//ScoutPages//Calendar//EN")
    {
        Line("BEGIN:VCALENDAR");
        Line("VERSION:2.0");
        Line("PRODID:" + productId);
        Line("CALSCALE:GREGORIAN");
        Line("METHOD:PUBLISH");
        Line("X-WR-CALNAME:" + Escape(calendarName));
        // How often subscribers should check for changes (clients treat it as a hint).
        Line("REFRESH-INTERVAL;VALUE=DURATION:PT1H");
        Line("X-PUBLISHED-TTL:PT1H");
    }

    /// <param name="Description">Plain text.</param>
    /// <param name="HtmlDescription">The same as HTML: X-ALT-DESC (Outlook) and, when the feed asks for it, DESCRIPTION itself
    /// (Google Calendar shows HTML there; Apple Calendar shows it as text with the tags, so it gets the plain text).</param>
    public record Item(string Uid, DateTime Start, DateTime End, string Title, string? Location, string? Description, string? Url, DateTime Modified,
        string? HtmlDescription = null);

    /// <summary>DESCRIPTION holds the HTML version when there is one.</summary>
    public bool HtmlInDescription { get; init; }

    public Ical Add(Item e)
    {
        Line("BEGIN:VEVENT");
        Line("UID:" + Escape(e.Uid));
        Line("DTSTAMP:" + Utc(DateTime.UtcNow));
        Line("DTSTART:" + Utc(e.Start));
        Line("DTEND:" + Utc(e.End > e.Start ? e.End : e.Start.AddHours(1)));
        Line("LAST-MODIFIED:" + Utc(e.Modified));
        Line("SUMMARY:" + Escape(e.Title));
        if (!string.IsNullOrWhiteSpace(e.Location)) Line("LOCATION:" + Escape(e.Location));
        var description = HtmlInDescription && !string.IsNullOrWhiteSpace(e.HtmlDescription) ? e.HtmlDescription : e.Description;
        if (!string.IsNullOrWhiteSpace(description)) Line("DESCRIPTION:" + Escape(description));
        if (!string.IsNullOrWhiteSpace(e.HtmlDescription))
            Line("X-ALT-DESC;FMTTYPE=text/html:" + Escape($"<html><body>{e.HtmlDescription}</body></html>"));
        if (!string.IsNullOrWhiteSpace(e.Url)) Line("URL:" + e.Url);
        Line("STATUS:CONFIRMED");
        Line("END:VEVENT");
        return this;
    }

    public override string ToString() => sb.ToString() + "END:VCALENDAR\r\n";

    private static string Utc(DateTime t) =>
        DateTime.SpecifyKind(t, t.Kind == DateTimeKind.Local ? DateTimeKind.Local : DateTimeKind.Utc).ToUniversalTime().ToString("yyyyMMdd'T'HHmmss'Z'");

    /// <summary>Backslash, semicolon, comma and line breaks are escaped in text values.</summary>
    public static string Escape(string s) => s.Replace("\\", "\\\\").Replace(";", "\\;").Replace(",", "\\,")
        .Replace("\r\n", "\\n").Replace("\n", "\\n").Replace("\r", "\\n");

    /// <summary>Lines longer than 75 octets are folded: a line break followed by a space (never splitting a character).</summary>
    private void Line(string line)
    {
        var bytes = 0;
        var start = 0;
        for (var i = 0; i < line.Length; i++)
        {
            var len = char.IsHighSurrogate(line[i]) ? 4 : Encoding.UTF8.GetByteCount(line[i].ToString());
            if (bytes + len > (start == 0 ? 75 : 74))
            {
                sb.Append(line, start, i - start).Append("\r\n ");
                start = i; bytes = 0;
            }
            bytes += len;
            if (char.IsHighSurrogate(line[i])) i++;
        }
        sb.Append(line, start, line.Length - start).Append("\r\n");
    }
}
