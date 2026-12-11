using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace ScoutPages.Api.Services;

/// <summary>
/// Markdown to HTML for email. Mail apps ignore style sheets, so every element gets inline styles in the unit's colors.
/// Matches the web app's Markdown (GitHub flavored, a single newline is a line break); raw HTML in the text is shown as
/// text, and links and images keep only http(s) addresses (links also mailto: and tel:).
/// </summary>
public static class EmailMarkdown
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .DisableHtml()
        .UseEmphasisExtras()
        .UsePipeTables()
        .UseAutoLinks()
        .UseSoftlineBreakAsHardlineBreak()
        .Build();

    public static string ToHtml(string markdown, IReadOnlyDictionary<string, string> theme)
    {
        var doc = Markdig.Markdown.Parse(markdown.Replace("\r\n", "\n"), Pipeline);
        // Images of the site's documents need a sign-in to open, so mail apps can't show them: the caption stays instead.
        foreach (var img in doc.Descendants<LinkInline>().Where(l => l.IsImage && IsDocumentImage(l.Url)).ToList())
        {
            var alt = string.Concat(img.Descendants<LiteralInline>().Select(t => t.Content.ToString())).Trim();
            img.ReplaceBy(new EmphasisInline { DelimiterChar = '*', DelimiterCount = 1 }.AppendChild(new LiteralInline($"[Image{(alt.Length > 0 ? ": " + alt : "")}]")));
        }
        string text = theme["text"], muted = theme["mutedText"], link = theme["link"], border = theme["border"];
        foreach (var node in doc.Descendants())
        {
            var style = node switch
            {
                HeadingBlock h => $"margin:18px 0 8px;color:{text};line-height:1.25;font-size:{h.Level switch { 1 => 24, 2 => 20, 3 => 17, _ => 15 }}px;",
                ParagraphBlock p when p.Parent is ListItemBlock => "margin:0 0 4px;",
                ParagraphBlock => "margin:0 0 12px;",
                QuoteBlock => $"margin:0 0 12px;padding:2px 0 2px 12px;border-left:3px solid {border};color:{muted};",
                ListBlock => "margin:0 0 12px;padding-left:24px;",
                ListItemBlock => "margin:0 0 4px;",
                ThematicBreakBlock => $"border:0;border-top:1px solid {border};margin:18px 0;",
                CodeBlock => $"margin:0 0 12px;padding:10px 12px;background:#f5f5f5;border:1px solid {border};border-radius:4px;font-family:Consolas,Menlo,monospace;font-size:13px;white-space:pre-wrap;",
                Table => $"border-collapse:collapse;margin:0 0 12px;border:1px solid {border};",
                TableCell => $"border:1px solid {border};padding:6px 10px;text-align:left;vertical-align:top;",
                CodeInline => "background:#f5f5f5;padding:1px 4px;border-radius:3px;font-family:Consolas,Menlo,monospace;font-size:13px;",
                LinkInline { IsImage: true } => "max-width:100%;height:auto;border:0;",
                LinkInline or AutolinkInline => $"color:{link};",
                _ => null,
            };
            if (style != null) node.GetAttributes().AddPropertyIfNotExist("style", style);

            if (node is LinkInline l && !Safe(l.Url, l.IsImage)) l.Url = "#";
            else if (node is AutolinkInline a && !Safe(a.IsEmail ? "mailto:" + a.Url : a.Url, false)) a.Url = "#";
        }
        return Markdig.Markdown.ToHtml(doc, Pipeline);
    }

    /// <summary>
    /// Plain HTML with no styles (calendar apps drop them), with the same rules: raw HTML shown as text, only safe links.
    /// Images are left out (calendar apps don't show them).
    /// </summary>
    public static string ToBasicHtml(string markdown)
    {
        var doc = Markdig.Markdown.Parse(markdown.Replace("\r\n", "\n"), Pipeline);
        foreach (var node in doc.Descendants().ToList())
        {
            if (node is LinkInline { IsImage: true } img) { img.Remove(); continue; }
            if (node is LinkInline l && !Safe(l.Url, false)) l.Url = "#";
            else if (node is AutolinkInline a && !Safe(a.IsEmail ? "mailto:" + a.Url : a.Url, false)) a.Url = "#";
        }
        // No line breaks between tags: Google Calendar shows each as an extra blank line.
        return System.Text.RegularExpressions.Regex.Replace(Markdig.Markdown.ToHtml(doc, Pipeline), @">\s*\n\s*<", "><").Trim();
    }

    /// <summary>An image of one of the site's documents (put in a post or event with the image button).</summary>
    private static bool IsDocumentImage(string? url) => url != null && url.StartsWith("/api/documents/", StringComparison.OrdinalIgnoreCase);

    /// <summary>Readable text without Markdown marks (links keep their address after the text).</summary>
    public static string ToPlainText(string markdown)
    {
        var doc = Markdig.Markdown.Parse(markdown.Replace("\r\n", "\n"), Pipeline);
        foreach (var l in doc.Descendants<LinkInline>().ToList())
            if (!l.IsImage && Safe(l.Url, false) && l.FirstChild is LiteralInline lit && lit.Content.ToString() != l.Url)
                l.InsertAfter(new LiteralInline($" ({l.Url})"));
        // What Markdown.ToPlainText does, for a document already parsed: HTML rendering with the tags turned off.
        var writer = new StringWriter();
        var renderer = new Markdig.Renderers.HtmlRenderer(writer) { EnableHtmlForBlock = false, EnableHtmlForInline = false, EnableHtmlEscape = false };
        Pipeline.Setup(renderer);
        renderer.Render(doc);
        writer.Flush();
        return writer.ToString().Trim();
    }

    private static bool Safe(string? url, bool image)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u)) return false;
        return u.Scheme is "http" or "https" || (!image && u.Scheme is "mailto" or "tel");
    }
}
