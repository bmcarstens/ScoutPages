using SkiaSharp;

namespace ScoutPages.Api.Services;

/// <summary>
/// Cleans up icon images (ranks, awards, positions, dens/patrols, list items) when they're saved: a solid background
/// around the emblem (usually white or black, as on store photos) becomes transparent, the empty margin is trimmed,
/// and large images are scaled down. Images that already have a transparent surround, and SVGs, are left alone.
/// </summary>
public static class IconImage
{
    private const int MaxSide = 256;
    /// <summary>How close (RGB distance) a pixel must be to the background color to be removed.</summary>
    private const double Remove = 42;
    /// <summary>Near-white and near-black backdrops (store photos) carry JPEG noise and lighting gradients, so allow more.</summary>
    private const double RemoveNeutral = 72;
    /// <summary>Edge pixels up to this much further than the removal distance are made partly transparent (smooth outline).</summary>
    private const double Blend = 48;

    private static double Tolerance(SKColor bg)
    {
        int max = Math.Max(bg.Red, Math.Max(bg.Green, bg.Blue)), min = Math.Min(bg.Red, Math.Min(bg.Green, bg.Blue));
        return (max < 80 || min > 200) && max - min < 30 ? RemoveNeutral : Remove;
    }

    /// <summary>
    /// The cleaned image as PNG, or the original bytes when there's nothing to change or the image can't be read
    /// (it was already checked to be an image; an icon is never refused because the clean-up didn't work).
    /// </summary>
    public static (byte[] Data, string ContentType) Clean(byte[] data, string contentType)
    {
        if (contentType == "image/svg+xml") return (data, contentType);
        try { return CleanBitmap(data, contentType); }
        catch (Exception) { return (data, contentType); }
    }

    private static (byte[] Data, string ContentType) CleanBitmap(byte[] data, string contentType)
    {
        using var codec = SKCodec.Create(new SKMemoryStream(data));
        if (codec == null) return (data, contentType);
        // A small file can claim a huge picture (a "decompression bomb": a few hundred bytes of WebP can decode to 16383 x
        // 16383, a gigabyte of memory, twice over with ToRgba). Read the size first and leave such images alone.
        if (TooLarge(codec.Info.Width, codec.Info.Height)) return (data, contentType);
        // Large photos: decode at a reduced size where the format supports it (JPEG, WebP); the icon is at most MaxSide.
        var info = codec.Info;
        var shrink = (float)Math.Min(1.0, 4.0 * MaxSide / Math.Max(info.Width, info.Height));
        if (shrink < 1)
        {
            var scaled = codec.GetScaledDimensions(shrink);
            if (scaled.Width > 0 && scaled.Height > 0) info = info.WithSize(scaled.Width, scaled.Height);
        }
        using var decoded = info.Width == codec.Info.Width ? SKBitmap.Decode(codec) : SKBitmap.Decode(codec, info);
        if (decoded == null || decoded.Width < 4 || decoded.Height < 4) return (data, contentType);

        // Work at icon size: the result is no bigger anyway, and the texture test (EdgeRoughness) is measured at this
        // scale (a 2000-pixel photo of fabric changes too gradually from pixel to pixel to look textured).
        using var full = ToRgba(decoded);
        var fit = Math.Min(1.0, (double)MaxSide / Math.Max(full.Width, full.Height));
        using var bmp = fit < 1
            ? full.Resize(new SKImageInfo(Math.Max(1, (int)Math.Round(full.Width * fit)), Math.Max(1, (int)Math.Round(full.Height * fit)),
                SKColorType.Rgba8888, SKAlphaType.Unpremul), new SKSamplingOptions(SKCubicResampler.Mitchell))
            : full.Copy();
        var w = bmp.Width; var h = bmp.Height;
        var px = bmp.Pixels; // RGBA, unpremultiplied
        var changed = fit < 1;

        // Up to two layers: e.g. a white margin around a dark rectangular photo backdrop. After the first is removed and
        // the image trimmed, a second is only found if the new edge is still mostly opaque and one color (a rectangle);
        // a round or shaped patch then has a mostly transparent edge, so its own rim is never taken for background.
        for (var pass = 0; pass < 2; pass++)
        {
            if (BackgroundColor(px, w, h, inner: pass > 0) is not { } bg) break;
            RemoveBackground(px, w, h, bg.Color, bg.Tolerance);
            changed = true;
            if (Trim(px, w, h) is not { } cut) break;
            (px, w, h) = (Crop(px, w, cut), cut.Width, cut.Height);
        }
        if (Trim(px, w, h) is { } box && (box.Width < w || box.Height < h)) { (px, w, h) = (Crop(px, w, box), box.Width, box.Height); changed = true; }
        var scale = Math.Min(1.0, (double)MaxSide / Math.Max(w, h));
        if (scale < 1) changed = true;
        if (!changed) return (data, contentType);

        using var trimmed = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul)) { Pixels = px };
        var outW = Math.Max(1, (int)Math.Round(w * scale)); var outH = Math.Max(1, (int)Math.Round(h * scale));
        using var result = scale < 1
            ? trimmed.Resize(new SKImageInfo(outW, outH, SKColorType.Rgba8888, SKAlphaType.Unpremul), new SKSamplingOptions(SKCubicResampler.Mitchell))
            : trimmed.Copy();
        using var image = SKImage.FromBitmap(result);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return (png.ToArray(), "image/png");
    }

    /// <summary>Most pixels (and the widest side) an uploaded image may have before it is decoded.</summary>
    public const long MaxPixels = 25_000_000;
    public const int MaxImageSide = 10_000;

    /// <summary>Too big to decode safely (see CleanBitmap).</summary>
    public static bool TooLarge(int width, int height) =>
        width <= 0 || height <= 0 || width > MaxImageSide || height > MaxImageSide || (long)width * height > MaxPixels;

    private static SKColor[] Crop(SKColor[] px, int w, SKRectI box)
    {
        var o = new SKColor[box.Width * box.Height];
        for (var y = 0; y < box.Height; y++) Array.Copy(px, (box.Top + y) * w + box.Left, o, y * box.Width, box.Width);
        return o;
    }

    private static SKBitmap ToRgba(SKBitmap src)
    {
        var dst = new SKBitmap(new SKImageInfo(src.Width, src.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        using var canvas = new SKCanvas(dst);
        canvas.Clear(SKColors.Transparent);
        using var image = SKImage.FromBitmap(src);
        canvas.DrawImage(image, 0, 0);
        return dst;
    }

    private static IEnumerable<int> Border(int w, int h)
    {
        for (var x = 0; x < w; x++) { yield return x; yield return (h - 1) * w + x; }
        for (var y = 1; y < h - 1; y++) { yield return y * w; yield return y * w + w - 1; }
    }

    private static double Distance(SKColor a, SKColor b)
    {
        int dr = a.Red - b.Red, dg = a.Green - b.Green, db = a.Blue - b.Blue;
        return Math.Sqrt(dr * dr + dg * dg + db * db);
    }

    /// <summary>
    /// The solid color around the emblem, or null: most of the border must be opaque and close to one color.
    /// A border that's already mostly transparent means there's nothing to remove.
    /// </summary>
    /// <remarks>
    /// For an inner layer (after a first background was removed), only the opaque part of the edge is looked at, and
    /// only a near-white or near-black color covering almost all of it counts: a photo backdrop, never a patch's rim.
    /// </remarks>
    private static (SKColor Color, double Tolerance)? BackgroundColor(SKColor[] px, int w, int h, bool inner)
    {
        var border = Border(w, h).Select(i => px[i]).ToList();
        var opaque = border.Where(p => p.Alpha >= 200).ToList();
        if (inner ? opaque.Count < border.Count * 0.3 : opaque.Count < border.Count / 2) return null;
        // A photo backdrop is smooth; embroidery is textured (a patch photographed edge to edge, or a black or white
        // patch left after its surround was removed). Real backdrops measure 0-2 here and embroidery over 20, so
        // anything rougher than 10 is left alone.
        if (EdgeRoughness(px, w, h) > 10) return null;
        // The most common color, roughly: average the largest group of similar border pixels (from a sample).
        var step = Math.Max(1, opaque.Count / 300);
        var sample = opaque.Where((_, i) => i % step == 0).ToList();
        var best = sample.OrderByDescending(c => sample.Count(o => Distance(o, c) < Remove / 2)).First();
        var tolerance = Tolerance(best);
        var group = opaque.Where(o => Distance(o, best) < tolerance).ToList();
        if (inner ? tolerance != RemoveNeutral || group.Count < opaque.Count * 0.85
                  : group.Count < border.Count * 0.5) return null; // not a solid background (a photo or a full-bleed patch)
        return (new SKColor((byte)group.Average(c => c.Red), (byte)group.Average(c => c.Green), (byte)group.Average(c => c.Blue)), tolerance);
    }

    /// <summary>The median color difference between neighbouring opaque pixels along the image's edge.</summary>
    private static double EdgeRoughness(SKColor[] px, int w, int h)
    {
        var diffs = new List<double>(2 * (w + h));
        void Pair(int a, int b) { if (px[a].Alpha >= 200 && px[b].Alpha >= 200) diffs.Add(Distance(px[a], px[b])); }
        for (var x = 0; x < w - 1; x++) { Pair(x, x + 1); Pair((h - 1) * w + x, (h - 1) * w + x + 1); }
        for (var y = 0; y < h - 1; y++) { Pair(y * w, (y + 1) * w); Pair(y * w + w - 1, (y + 1) * w + w - 1); }
        diffs.Sort();
        return diffs.Count == 0 ? 0 : diffs[diffs.Count / 2];
    }

    /// <summary>Clears background-colored pixels connected to the edge, then softens the pixels along the cut.</summary>
    private static void RemoveBackground(SKColor[] px, int w, int h, SKColor bg, double tolerance)
    {
        var removed = new bool[px.Length];
        var queue = new Queue<int>();
        foreach (var i in Border(w, h))
            if (!removed[i] && px[i].Alpha > 0 && Distance(px[i], bg) <= tolerance) { removed[i] = true; queue.Enqueue(i); }
            else if (px[i].Alpha == 0 && !removed[i]) { removed[i] = true; queue.Enqueue(i); }
        while (queue.Count > 0)
        {
            var i = queue.Dequeue(); int x = i % w, y = i / w;
            void Visit(int j) { if (!removed[j] && (px[j].Alpha == 0 || Distance(px[j], bg) <= tolerance)) { removed[j] = true; queue.Enqueue(j); } }
            if (x > 0) Visit(i - 1);
            if (x < w - 1) Visit(i + 1);
            if (y > 0) Visit(i - w);
            if (y < h - 1) Visit(i + w);
        }
        var edge = new List<int>();
        for (var i = 0; i < px.Length; i++)
        {
            if (removed[i]) continue;
            int x = i % w, y = i / w;
            if ((x > 0 && removed[i - 1]) || (x < w - 1 && removed[i + 1]) || (y > 0 && removed[i - w]) || (y < h - 1 && removed[i + w])) edge.Add(i);
        }
        for (var i = 0; i < px.Length; i++) if (removed[i]) px[i] = SKColors.Transparent;
        foreach (var i in edge)
        {
            var d = Distance(px[i], bg);
            if (d >= tolerance + Blend) continue;
            var a = Math.Clamp((d - tolerance) / Blend, 0.15, 1.0);
            // Take the background's tint back out of the partly transparent pixel (no white or black halo).
            byte Un(byte c, byte b) => (byte)Math.Clamp((c - b * (1 - a)) / a, 0, 255);
            var p = px[i];
            px[i] = new SKColor(Un(p.Red, bg.Red), Un(p.Green, bg.Green), Un(p.Blue, bg.Blue), (byte)(p.Alpha * a));
        }
    }

    /// <summary>The smallest box around the visible pixels, with a 2-pixel margin; null if nothing is visible.</summary>
    private static SKRectI? Trim(SKColor[] px, int w, int h)
    {
        int x0 = w, y0 = h, x1 = -1, y1 = -1;
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
                if (px[y * w + x].Alpha > 8) { x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y); }
        if (x1 < 0) return null;
        return new SKRectI(Math.Max(0, x0 - 2), Math.Max(0, y0 - 2), Math.Min(w, x1 + 3), Math.Min(h, y1 + 3));
    }
}
