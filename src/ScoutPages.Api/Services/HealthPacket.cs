using System.Security.Cryptography;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using SkiaSharp;

namespace ScoutPages.Api.Services;

/// <summary>
/// One PDF of an event's health records: each member's health form and insurance card, one member after another. Photos
/// become pages; PDFs keep their pages. Every page is stamped with the member and the event (top left) and with who
/// downloaded it and when (bottom right). The PDF is locked: it opens without a password, but editing, copying text and
/// changing pages need the owner password, which is random and never kept.
/// </summary>
public static class HealthPacket
{
    public record Item(string Label, string ContentType, Func<Task<Stream>> Open);
    public record Member(string Name, List<Item> Items);
    /// <summary>One attendee's line in the summary table on the first page(s).</summary>
    public record Summary(string Name, string? FormType, DateOnly? FormDate, bool HealthAttached, bool InsuranceAttached,
        string? Swim, DateOnly? SwimDate, string? Allergies);

    private const double Letter_W = 612, Letter_H = 792, Margin = 36, StampBand = 26;

    static HealthPacket()
    {
        if (GlobalFontSettings.FontResolver == null) GlobalFontSettings.FontResolver = new BundledFonts();
    }

    /// <param name="downloaded">Bottom-right stamp text: who downloaded it and when.</param>
    public static async Task<Stream> BuildAsync(string eventTitle, IReadOnlyList<Member> members, IReadOnlyList<Summary> summary,
        string downloaded, Action<string, string, Exception>? failed = null)
    {
        var pdf = new PdfDocument();
        pdf.Info.Title = $"{eventTitle}: health records";
        pdf.Info.Creator = "ScoutPages";
        var stamps = new List<(PdfPage Page, string Top)>();

        // Summary: every attendee, with what's on file (landscape, as many pages as it takes).
        foreach (var page in DrawSummary(pdf, eventTitle, summary)) stamps.Add((page, $"{eventTitle} · health records"));

        foreach (var m in members)
            foreach (var item in m.Items)
            {
                var top = $"{m.Name} · {item.Label} · {eventTitle}";
                try
                {
                    await using var src = await item.Open();
                    var buffered = new MemoryStream();
                    await src.CopyToAsync(buffered);
                    buffered.Position = 0;
                    if (item.ContentType == "application/pdf")
                    {
                        using var input = PdfReader.Open(buffered, PdfDocumentOpenMode.Import);
                        foreach (var page in input.Pages) stamps.Add((pdf.AddPage(page), top));
                    }
                    else if (item.ContentType.StartsWith("image/"))
                        stamps.Add((ImagePage(pdf, buffered.ToArray()), top));
                    else throw new NotSupportedException($"Can't put a {item.ContentType} file into a PDF.");
                }
                catch (Exception ex)
                {
                    failed?.Invoke(m.Name, item.Label, ex);
                    var page = pdf.AddPage();
                    using (var g = XGraphics.FromPdfPage(page))
                    {
                        g.DrawString($"{m.Name}: {item.Label}", Font(14, true), XBrushes.Black, new XPoint(Margin, Margin + StampBand + 30));
                        g.DrawString("This file couldn't be added here (for example a password-protected PDF).", Font(11), XBrushes.Black,
                            new XPoint(Margin, Margin + StampBand + 52));
                        g.DrawString("Open it from the member's profile.", Font(11), XBrushes.Black, new XPoint(Margin, Margin + StampBand + 68));
                    }
                    stamps.Add((page, top));
                }
            }

        var total = stamps.Count;
        for (var i = 0; i < total; i++) Stamp(stamps[i].Page, stamps[i].Top, $"{downloaded} · page {i + 1} of {total}");

        // Locked: no password to open; editing, copying and rearranging need the (random, discarded) owner password.
        var sec = pdf.SecuritySettings;
        sec.OwnerPassword = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24));
        sec.PermitPrint = true;
        sec.PermitFullQualityPrint = true;
        sec.PermitModifyDocument = false;
        sec.PermitAnnotations = false;
        sec.PermitFormsFill = false;
        sec.PermitAssembleDocument = false;
        sec.PermitExtractContent = false;

        var tmp = new FileStream(Path.GetTempFileName(), FileMode.Create, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose);
        pdf.Save(tmp, false);
        tmp.Position = 0;
        return tmp;
    }

    /// <summary>The summary table: name, form type and date, whether the form and insurance card are attached, swim
    /// classification and date, and allergies (wrapped). Landscape pages; the header row repeats on each.</summary>
    private static List<PdfPage> DrawSummary(PdfDocument pdf, string eventTitle, IReadOnlyList<Summary> rows)
    {
        string[] heads = ["Name", "Health form", "Completed", "Form attached", "Insurance attached", "Swim classification", "Swim test", "Allergies"];
        double[] widths = [130, 110, 62, 52, 58, 82, 62, 0];
        var pages = new List<PdfPage>();
        var font = Font(8.5); var bold = Font(8.5, true);
        const double pad = 3, lineH = 11;
        PdfPage? page = null; XGraphics? g = null; double y = 0, bottom = 0;
        double[] xs = [];

        List<string> Wrap(string? text, double width, XFont f)
        {
            var lines = new List<string>();
            foreach (var para in (text ?? "").Replace("\r", "").Split('\n'))
            {
                var line = "";
                foreach (var word in para.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    var next = line.Length == 0 ? word : line + " " + word;
                    if (line.Length > 0 && g!.MeasureString(next, f).Width > width) { lines.Add(line); line = word; }
                    else line = next;
                    while (g!.MeasureString(line, f).Width > width && line.Length > 1)
                    {
                        var cut = line.Length - 1;
                        while (cut > 1 && g.MeasureString(line[..cut], f).Width > width) cut--;
                        lines.Add(line[..cut]); line = line[cut..];
                    }
                }
                lines.Add(line);
            }
            return lines.Count == 0 ? [""] : lines;
        }

        void Row(string?[] cells, XFont f, bool header)
        {
            if (page == null) NewPage(); // measuring needs the page's graphics and column widths
            var wrapped = cells.Select((c, i) => Wrap(c, widths[i] - 2 * pad, f)).ToList();
            var h = wrapped.Max(w => w.Count) * lineH + 2 * pad;
            if (y + h > bottom) NewPage();
            if (header) g!.DrawRectangle(new XSolidBrush(XColor.FromArgb(235, 235, 235)), xs[0], y, xs[^1] + widths[^1] - xs[0], h);
            for (var i = 0; i < cells.Length; i++)
                for (var l = 0; l < wrapped[i].Count; l++)
                    g!.DrawString(wrapped[i][l], f, XBrushes.Black, new XRect(xs[i] + pad, y + pad + l * lineH, widths[i] - 2 * pad, lineH), XStringFormats.TopLeft);
            y += h;
            g!.DrawLine(new XPen(XColor.FromArgb(200, 200, 200), 0.5), xs[0], y, xs[^1] + widths[^1], y);
        }

        void NewPage()
        {
            g?.Dispose();
            page = pdf.AddPage();
            page.Width = XUnit.FromPoint(Letter_H); page.Height = XUnit.FromPoint(Letter_W);
            pages.Add(page);
            g = XGraphics.FromPdfPage(page);
            var usable = page.Width.Point - 2 * Margin;
            widths[^1] = usable - widths[..^1].Sum();
            xs = new double[widths.Length];
            for (var i = 1; i < widths.Length; i++) xs[i] = xs[i - 1] + widths[i - 1];
            for (var i = 0; i < xs.Length; i++) xs[i] += Margin;
            y = Margin + StampBand;
            bottom = page.Height.Point - Margin - StampBand;
            if (pages.Count == 1)
            {
                g.DrawString(eventTitle, Font(16, true), XBrushes.Black, new XRect(Margin, y, usable, 20), XStringFormats.TopLeft);
                y += 22;
                g.DrawString($"Attending: {rows.Count}. Health forms, insurance cards and allergies are confidential medical information. Destroy copies after the event.",
                    Font(8.5), XBrushes.Black, new XRect(Margin, y, usable, 12), XStringFormats.TopLeft);
                y += 18;
            }
            Row(heads, bold, true);
        }

        if (rows.Count == 0) { NewPage(); Row(["No one is attending.", null, null, null, null, null, null, null], font, false); }
        foreach (var r in rows)
            Row([r.Name, r.FormType ?? "—", r.FormDate?.ToString("yyyy-MM-dd") ?? "—", r.HealthAttached ? "Yes" : "No",
                r.InsuranceAttached ? "Yes" : "No", r.Swim ?? "—", r.SwimDate?.ToString("yyyy-MM-dd") ?? "—", r.Allergies ?? ""], font, false);
        g?.Dispose();
        return pages;
    }

    /// <summary>A page holding a photo (turned upright), fitted inside the margins; landscape for wide photos.</summary>
    private static PdfPage ImagePage(PdfDocument pdf, byte[] bytes)
    {
        using var jpeg = new MemoryStream(UprightJpeg(bytes));
        using var img = XImage.FromStream(jpeg);
        var page = pdf.AddPage();
        var landscape = img.PixelWidth > img.PixelHeight;
        page.Width = XUnit.FromPoint(landscape ? Letter_H : Letter_W);
        page.Height = XUnit.FromPoint(landscape ? Letter_W : Letter_H);
        double boxW = page.Width.Point - 2 * Margin, boxH = page.Height.Point - 2 * (Margin + StampBand);
        var scale = Math.Min(boxW / img.PixelWidth, boxH / img.PixelHeight);
        double w = img.PixelWidth * scale, h = img.PixelHeight * scale;
        using var g = XGraphics.FromPdfPage(page);
        g.DrawImage(img, (page.Width.Point - w) / 2, (page.Height.Point - h) / 2, w, h);
        return page;
    }

    /// <summary>Any photo SkiaSharp reads, as a JPEG turned the way the camera held it, at most 2400 px on a side.</summary>
    private static byte[] UprightJpeg(byte[] bytes)
    {
        using var codec = SKCodec.Create(new MemoryStream(bytes)) ?? throw new InvalidDataException("The photo couldn't be read.");
        // A small file can claim enormous dimensions (a decompression bomb): check before decoding it at full size.
        if (IconImage.TooLarge(codec.Info.Width, codec.Info.Height)) throw new InvalidDataException("The photo is too large to read.");
        using var decoded = SKBitmap.Decode(codec) ?? throw new InvalidDataException("The photo couldn't be read.");
        var origin = codec.EncodedOrigin;
        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        int w = swap ? decoded.Height : decoded.Width, h = swap ? decoded.Width : decoded.Height;
        var fit = Math.Min(1.0, 2400.0 / Math.Max(w, h));
        int ow = Math.Max(1, (int)(w * fit)), oh = Math.Max(1, (int)(h * fit));
        using var surface = SKSurface.Create(new SKImageInfo(ow, oh, SKColorType.Rgba8888, SKAlphaType.Premul));
        var c = surface.Canvas;
        c.Clear(SKColors.White);
        c.Scale((float)fit);
        switch (origin)
        {
            case SKEncodedOrigin.TopRight: c.Translate(w, 0); c.Scale(-1, 1); break;
            case SKEncodedOrigin.BottomRight: c.Translate(w, h); c.RotateDegrees(180); break;
            case SKEncodedOrigin.BottomLeft: c.Translate(0, h); c.Scale(1, -1); break;
            case SKEncodedOrigin.LeftTop: c.RotateDegrees(90); c.Scale(1, -1); break;
            case SKEncodedOrigin.RightTop: c.Translate(w, 0); c.RotateDegrees(90); break;
            case SKEncodedOrigin.RightBottom: c.Translate(w, h); c.Scale(1, -1); c.RotateDegrees(90); break;
            case SKEncodedOrigin.LeftBottom: c.Translate(0, h); c.RotateDegrees(-90); break;
        }
        using (var image = SKImage.FromBitmap(decoded))
            c.DrawImage(image, 0, 0, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        using var snap = surface.Snapshot();
        using var data = snap.Encode(SKEncodedImageFormat.Jpeg, 85);
        return data.ToArray();
    }

    /// <summary>Top left: member and event. Bottom right: who downloaded it, when, and the page number. On a white band so they read on any page.</summary>
    private static void Stamp(PdfPage page, string top, string bottom)
    {
        using var g = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
        var font = Font(8);
        double pw = page.Width.Point, ph = page.Height.Point;
        var bg = new XSolidBrush(XColor.FromArgb(225, 255, 255, 255));
        var pad = 3.0;

        var t = Fit(g, top, font, pw - 2 * 12);
        var ts = g.MeasureString(t, font);
        g.DrawRectangle(bg, 12 - pad, 10 - pad, ts.Width + 2 * pad, ts.Height + 2 * pad);
        g.DrawString(t, font, XBrushes.Black, new XRect(12, 10, ts.Width, ts.Height), XStringFormats.TopLeft);

        var b = Fit(g, bottom, font, pw - 2 * 12);
        var bs = g.MeasureString(b, font);
        double bx = pw - 12 - bs.Width, by = ph - 10 - bs.Height;
        g.DrawRectangle(bg, bx - pad, by - pad, bs.Width + 2 * pad, bs.Height + 2 * pad);
        g.DrawString(b, font, XBrushes.Black, new XRect(bx, by, bs.Width, bs.Height), XStringFormats.TopLeft);
    }

    private static string Fit(XGraphics g, string text, XFont font, double width)
    {
        if (g.MeasureString(text, font).Width <= width) return text;
        while (text.Length > 4 && g.MeasureString(text + "…", font).Width > width) text = text[..^1];
        return text + "…";
    }

    private static XFont Font(double size, bool bold = false) => new(BundledFonts.Family, size, bold ? XFontStyleEx.Bold : XFontStyleEx.Regular);

    /// <summary>The fonts that come with PDFsharp (Segoe WP), so the server needs no installed fonts.</summary>
    private class BundledFonts : IFontResolver
    {
        public const string Family = "Segoe WP";
        public FontResolverInfo ResolveTypeface(string familyName, bool isBold, bool isItalic) =>
            new(isBold ? "SegoeWP-Bold" : "SegoeWP", false, isItalic);
        public byte[] GetFont(string faceName) =>
            faceName == "SegoeWP-Bold" ? PdfSharp.WPFonts.FontDataHelper.SegoeWPBold : PdfSharp.WPFonts.FontDataHelper.SegoeWP;
    }
}
