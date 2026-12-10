using System.Collections.Concurrent;
using System.Net;
using System.Text.RegularExpressions;
using ScoutPages.Core.Enums;
using ScoutPages.Core.Models;

namespace ScoutPages.Api.Services;

/// <summary>
/// Wraps an email's content in the unit's header (logo and name) and footer (Youth Protection / safe-communication text
/// for its unit type), in the unit's theme colors. Templates are the files in EmailTemplates/ (HTML and plain text):
/// layout.*, header.*, and footer.&lt;unit type&gt;.* (footer.pack, footer.troop) falling back to footer.*.
/// <para>
/// Markup, Mustache style: <c>{{name}}</c> is the value (HTML-escaped in .html templates), <c>{{{name}}}</c> the value
/// as is, <c>{{#name}}…{{/name}}</c> shows its contents only when the value is set, <c>{{^name}}…{{/name}}</c> only when
/// it isn't. HTML comments in templates are removed before rendering.
/// </para>
/// <para>
/// Values: unitName, unitType (pack, troop, admin, custom), siteUrl, logoUrl, subject, content, actionUrl, actionLabel,
/// header, footer, and theme.&lt;color&gt; for each Appearance color (headerBackground, headerText, background, card,
/// text, mutedText, link, button, buttonText, border).
/// </para>
/// </summary>
public partial class EmailTemplates(AppSettings settings, BrandingStore branding)
{
    /// <summary>The web app's default colors (web/src/app/core/branding.ts), for colors a unit hasn't set.</summary>
    public static readonly IReadOnlyDictionary<string, string> DefaultColors = new Dictionary<string, string>
    {
        ["headerBackground"] = "#2f5d3a", ["headerText"] = "#ffffff", ["button"] = "#2f5d3a", ["buttonText"] = "#ffffff",
        ["background"] = "#f4efe4", ["card"] = "#ffffff", ["text"] = "#1f2a22", ["mutedText"] = "#66706a",
        ["link"] = "#3f7a4d", ["border"] = "#d9d4c7",
    };

    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "EmailTemplates");
    private static readonly ConcurrentDictionary<string, string?> Files = new();

    /// <summary>Renders the HTML and plain-text bodies of an email for a unit (null: no unit, the site's defaults).</summary>
    /// <param name="contentHtml">The message, as HTML, placed between header and footer.</param>
    /// <param name="contentText">The message as plain text.</param>
    /// <param name="actionUrl">A link shown as a button under the message (optional).</param>
    public (string Html, string Text) Render(OrgInfo? org, string subject, string contentHtml, string contentText,
        string? actionUrl = null, string? actionLabel = null)
    {
        var b = branding.For(org?.Id);
        // The footer for the unit's type (footer.{emailFooter}.html), else the general one.
        var type = org == null ? "custom" : org.UnitType == OrgType.Admin ? "admin" : UnitTypes.Get(org.UnitType).EmailFooter ?? UnitTypes.Get(org.UnitType).Key;
        var values = new Dictionary<string, string?>
        {
            ["unitName"] = b.SiteName,
            ["unitType"] = type,
            ["siteUrl"] = OrgDirectory.Link(settings, org, "/"),
            ["logoUrl"] = LogoUrl(org, b),
            ["subject"] = subject,
            ["actionUrl"] = actionUrl,
            ["actionLabel"] = string.IsNullOrWhiteSpace(actionLabel) ? $"Open in {b.SiteName}" : actionLabel,
        };
        foreach (var (key, color) in Theme(b)) values[$"theme.{key}"] = color;

        string Build(string ext, string content)
        {
            var v = new Dictionary<string, string?>(values) { ["content"] = content };
            v["header"] = Fill(Template("header", type, ext), v, ext);
            v["footer"] = Fill(Template("footer", type, ext), v, ext);
            return Fill(Template("layout", type, ext), v, ext).Trim() + "\n";
        }
        return (Build("html", contentHtml), Build("txt", contentText));
    }

    /// <summary>A unit's email colors: its Appearance colors, with the site defaults for any it hasn't set.</summary>
    public IReadOnlyDictionary<string, string> Theme(OrgInfo? org) => Theme(branding.For(org?.Id));

    private static Dictionary<string, string> Theme(Branding b) => DefaultColors.ToDictionary(d => d.Key,
        d => b.Colors.TryGetValue(d.Key, out var c) && HexColor().IsMatch(c) ? c : d.Value);

    /// <summary>Markdown as email HTML in the unit's colors (see EmailMarkdown).</summary>
    public string Markdown(OrgInfo? org, string markdown) => EmailMarkdown.ToHtml(markdown, Theme(org));

    /// <summary>Plain text as HTML paragraphs: escaped, blank lines between paragraphs, single newlines as &lt;br&gt;.</summary>
    public static string TextToHtml(string text) =>
        string.Concat(Regex.Split(text.Replace("\r\n", "\n").Trim(), @"\n\s*\n")
            .Select(p => $"<p style=\"margin:0 0 12px;\">{WebUtility.HtmlEncode(p.Trim()).Replace("\n", "<br>")}</p>"));

    /// <summary>
    /// The logo's full address, on the unit's own domain or PUBLIC_URL. Null without a logo, and for an SVG, which
    /// Gmail and Outlook don't show.
    /// </summary>
    private string? LogoUrl(OrgInfo? org, Branding b)
    {
        if (org == null || b.LogoVersion == null || b.LogoContentType?.Contains("svg", StringComparison.OrdinalIgnoreCase) == true) return null;
        var root = OrgDirectory.Link(settings, org, "/");
        // The API is served at the site root, not under /slug: ?org= picks the unit.
        if (settings.MultiUnit && org.CustomDomain is not { Length: > 0 }) root = settings.PublicUrl.TrimEnd('/') + "/";
        return $"{root}api/branding/logo?v={Uri.EscapeDataString(b.LogoVersion)}&org={Uri.EscapeDataString(org.Slug)}";
    }

    /// <summary>EmailTemplates/{name}.{type}.{ext}, else {name}.{ext}; empty if neither exists.</summary>
    private static string Template(string name, string type, string ext) =>
        Read($"{name}.{type}.{ext}") ?? Read($"{name}.{ext}") ?? "";

    private static string? Read(string file) => Files.GetOrAdd(file, f =>
    {
        var path = Path.Combine(Folder, f);
        if (!File.Exists(path)) return null;
        var text = File.ReadAllText(path);
        return f.EndsWith(".html") ? Comment().Replace(text, "") : text;
    });

    /// <summary>Fills in one template: sections first (innermost out), then values.</summary>
    public static string Fill(string template, IReadOnlyDictionary<string, string?> values, string ext)
    {
        bool IsSet(string key) => !string.IsNullOrWhiteSpace(values.GetValueOrDefault(key));
        var s = template;
        string previous;
        do
        {
            previous = s;
            s = Section().Replace(s, m => (m.Groups[1].Value == "#") == IsSet(m.Groups[2].Value) ? m.Groups[3].Value : "");
        } while (s != previous);
        // One pass, so markup inside a value (a post titled "{{unitName}}") is left as typed.
        return Value().Replace(s, m =>
        {
            if (m.Groups[1].Success) return values.GetValueOrDefault(m.Groups[1].Value) ?? "";
            var value = values.GetValueOrDefault(m.Groups[2].Value) ?? "";
            return ext == "html" ? WebUtility.HtmlEncode(value) : value;
        });
    }

    [GeneratedRegex(@"\{\{([#^])\s*([\w.]+)\s*\}\}((?:(?!\{\{[#^]).)*?)\{\{/\s*\2\s*\}\}", RegexOptions.Singleline)]
    private static partial Regex Section();
    [GeneratedRegex(@"\{\{\{\s*([\w.]+)\s*\}\}\}|\{\{\s*([\w.]+)\s*\}\}")]
    private static partial Regex Value();
    [GeneratedRegex(@"<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex Comment();
    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial Regex HexColor();
}
