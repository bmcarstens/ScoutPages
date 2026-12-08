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

    private const double Letter_W = 612, Letter_H = 792, Margin = 36, StampBand = 26;

    static HealthPacket()
    {
        if (GlobalFontSettings.FontResolver == null) GlobalFontSettings.FontResolver = new BundledFonts();
    }

    /// <param name="downloaded">Bottom-right stamp text: who downloaded it and when.</param>
    public static async Task<Stream> BuildAsync(string eventTitle, IReadOnlyList<Member> members, IReadOnlyList<string> missing,
        string downloaded, Action<string, string, Exception>? failed = null)
    {
        var pdf = new PdfDocument();
        pdf.Info.Title = $"{eventTitle}: health records";
        pdf.Info.Creator = "ScoutPages";
        var stamps = new List<(PdfPage Page, string Top)>();

        // Contents: who's in it, in order, and who has nothing on file.
        var contents = pdf.AddPage();
        stamps.Add((contents, $"{eventTitle} · health records"));
        DrawContents(contents, eventTitle, members, missing);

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

    private static void DrawContents(PdfPage page, string eventTitle, IReadOnlyList<Member> members, IReadOnlyList<string> missing)
    {
        using var g = XGraphics.FromPdfPage(page);
        var y = Margin + StampBand + 24;
        void Line(string text, XFont font, double after = 16)
        {
            if (y > page.Height.Point - Margin - StampBand - 10) return;
            g.DrawString(text, font, XBrushes.Black, new XPoint(Margin, y));
            y += after;
        }
        Line(eventTitle, Font(18, true), 22);
        Line("Health forms and insurance cards: confidential medical information. Destroy copies after the event.", Font(9), 22);
        Line($"Included ({members.Count})", Font(12, true), 18);
        foreach (var m in members) Line($"{m.Name}: {string.Join(", ", m.Items.Select(i => i.Label))}", Font(10), 14);
        if (missing.Count > 0)
        {
            y += 8;
            Line($"Nothing on file ({missing.Count})", Font(12, true), 18);
            foreach (var name in missing) Line(name, Font(10), 14);
        }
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
