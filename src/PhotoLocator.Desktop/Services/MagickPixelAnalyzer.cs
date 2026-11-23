using ImageMagick.Drawing;
using ImageMagick;
using PhotoLocator.Core.Checks;
using PhotoLocator.Core.Metadata;
using PhotoLocator.Core.Models;

namespace PhotoLocator.Desktop.Services;

/// <summary>
/// Pixel checks for JPEG photos with Magick.NET:
/// A04 embedded preview vs photo, A06 double compression (JPEG ghosts), A07 error level analysis.
/// Optionally writes the error level image for the inspector.
/// </summary>
public sealed class MagickPixelAnalyzer : IPixelAnalyzer
{
    private const int ElaQuality = 90;
    private const int GhostMaxW = 1024;
    private const int GhostMaxH = 768;

    /// <summary>8 x 8 blocks flatter than this (standard deviation of brightness) are left out of A06.</summary>
    internal const double GhostMinBlockStd = 3.0;

    private readonly Func<string, string?>? _elaImagePath;

    /// <param name="elaImagePath">Given a SHA-256, where to save the error level image; null to skip.</param>
    public MagickPixelAnalyzer(Func<string, string?>? elaImagePath = null)
    {
        _elaImagePath = elaImagePath;
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(ThumbnailRenderer).TypeHandle);
    }

    /// <summary>
    /// Copies the pixels out and releases the pixel view at once. An undisposed view keeps ImageMagick's
    /// pixel cache alive; once its memory budget is used up it falls back to temporary files that stay behind.
    /// </summary>
    internal static byte[] Rgb(MagickImage image)
    {
        using var px = image.GetPixels();
        return px.ToByteArray(PixelMapping.RGB)!;
    }

    internal static byte[] Gray(MagickImage image)
    {
        using var px = image.GetPixels();
        return px.ToByteArray(0, 0, image.Width, image.Height, "R")!;
    }

    public PixelFindings Analyze(PhotoRecord photo)
    {
        var f = new PixelFindings();
        try
        {
            var settings = new MagickReadSettings { Format = MagickFormat.Jpeg };
            using var image = new MagickImage(photo.FilePath, settings);
            var w = (int)image.Width;
            var h = (int)image.Height;
            var rgb = Rgb(image);
            var luma = Luma(rgb, w, h);

            ComparePreview(photo, image, f);
            Ghost(luma, w, h, photo.Jpeg?.Quality ?? 100, f);
            Ela(image, luma, w, h, f, _elaImagePath?.Invoke(photo.Sha256));
            CopyMoveAndNoise(image, f);
        }
        catch (Exception ex) when (ex is MagickException or IOException or UnauthorizedAccessException or OutOfMemoryException)
        {
            f.Error = ex.Message;
        }

        return f;
    }

    /// <summary>Size of the reduced grey copy the copy-move and noise analysis use (speed; a clone stamp survives it).</summary>
    public const int ForensicSize = 640;

    internal static (byte[] Gray, int W, int H) Reduced(MagickImage image, int size = ForensicSize)
    {
        using var g = (MagickImage)image.Clone();
        if (Math.Max(g.Width, g.Height) > size)
        {
            g.Resize(new MagickGeometry((uint)size, (uint)size));
        }

        g.Grayscale(PixelIntensityMethod.Rec709Luma);
        return (Gray(g), (int)g.Width, (int)g.Height);
    }

    // ----- A13 and the noise level -----

    private static void CopyMoveAndNoise(MagickImage image, PixelFindings f)
    {
        var (gray, w, h) = Reduced(image);
        f.CopyMove = Forensics.FindCopyMove(gray, w, h);
        f.CopyMoveAnalyzed = true;
        f.AnalysisWidth = w;
        f.AnalysisHeight = h;
        f.NoiseOutlierShare = Forensics.NoiseOutlierShare(Forensics.NoiseMap(gray, w, h).Map);
    }

    /// <summary>
    /// Inspector pictures (Sherloq style): "noise" (noise level per 8 x 8 block), "resample" (periodic interpolation
    /// traces per 64 x 64 block, laid over the photo) and "clone" (the two copies of a copied area, marked on the photo).
    /// Returns an error text or null.
    /// </summary>
    public static string? RenderMap(string sourcePath, string kind, string target)
    {
        try
        {
            using var image = ThumbnailRenderer.Open(sourcePath, 2048) ?? throw new InvalidOperationException("This file type cannot be analysed.");
            image.ColorSpace = ColorSpace.sRGB;
            var size = kind == "resample" ? 1024 : ForensicSize;
            var (gray, w, h) = Reduced(image, size);
            MagickImage output;
            switch (kind)
            {
                case "noise":
                {
                    var (map, mw, mh) = Forensics.NoiseMap(gray, w, h);
                    output = FromGray(Forensics.ToImage(map), mw, mh);
                    output.FilterType = FilterType.Point;
                    output.Resize(new MagickGeometry((uint)(mw * 8), (uint)(mh * 8)) { IgnoreAspectRatio = true });
                    break;
                }

                case "resample":
                {
                    var (map, mw, mh) = Forensics.ResamplingMap(gray, w, h);
                    using var heat = FromGray(Forensics.ToImage(map), Math.Max(1, mw), Math.Max(1, mh));
                    heat.FilterType = FilterType.Point;
                    heat.Resize(new MagickGeometry((uint)w, (uint)h) { IgnoreAspectRatio = true });
                    output = FromGray(gray, w, h);
                    output.ColorSpace = ColorSpace.sRGB;
                    heat.ColorSpace = ColorSpace.sRGB;
                    heat.Colorize(new MagickColor("#FF2020"), new Percentage(100));
                    output.Composite(heat, CompositeOperator.Screen);
                    break;
                }

                case "clone":
                {
                    var r = Forensics.FindCopyMove(gray, w, h);
                    output = FromGray(gray, w, h);
                    output.ColorSpace = ColorSpace.sRGB;
                    if (r.MatchedBlocks > 0)
                    {
                        var draw = new Drawables().FillColor(new MagickColor(0, 95, 184, 110)).StrokeColor(new MagickColor("#005FB8")).StrokeWidth(0);
                        var copy = new Drawables().FillColor(new MagickColor(255, 140, 0, 130)).StrokeWidth(0);
                        foreach (var (x, y) in r.Blocks)
                        {
                            draw.Rectangle(x, y, x + Forensics.Block, y + Forensics.Block);
                            copy.Rectangle(x + r.ShiftX, y + r.ShiftY, x + r.ShiftX + Forensics.Block, y + r.ShiftY + Forensics.Block);
                        }

                        draw.Draw(output);
                        copy.Draw(output);
                    }

                    break;
                }

                default:
                    return "Unknown view.";
            }

            using (output)
            {
                output.Quality = 90;
                output.Write(target, MagickFormat.Jpeg);
            }

            return null;
        }
        catch (Exception ex) when (ex is MagickException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return ex.Message;
        }
    }

    private static MagickImage FromGray(byte[] gray, int w, int h)
    {
        var img = new MagickImage(MagickColors.Black, (uint)w, (uint)h);
        using var px = img.GetPixels();
        px.SetArea(0, 0, (uint)w, (uint)h, gray.SelectMany(g => new[] { g, g, g }).ToArray());
        return img;
    }

    private static float[] Luma(byte[] rgb, int w, int h)
    {
        var y = new float[w * h];
        for (int i = 0, p = 0; i < y.Length; i++, p += 3)
        {
            y[i] = 0.299f * rgb[p] + 0.587f * rgb[p + 1] + 0.114f * rgb[p + 2];
        }

        return y;
    }

    // ----- A04 -----

    private static void ComparePreview(PhotoRecord photo, MagickImage main, PixelFindings f)
    {
        if (photo.Jpeg is not { } j || JpegInspector.ReadThumbnail(photo.FilePath, j) is not { } bytes)
        {
            return;
        }

        using var thumb = new MagickImage(bytes, new MagickReadSettings { Format = MagickFormat.Jpeg });
        // Some cameras pad the preview with black bars to a fixed 160 x 120: cut only such bars.
        var (bx, by, bw, bh) = ContentBox(thumb);
        using var t = (MagickImage)thumb.Clone();
        if (bw < thumb.Width || bh < thumb.Height)
        {
            t.Crop(new MagickGeometry(bx, by, (uint)bw, (uint)bh));
            t.ResetPage();
        }

        var mainAspect = (double)main.Width / main.Height;
        var thumbAspect = (double)t.Width / t.Height;
        f.PreviewCompared = true;
        if (Math.Abs(mainAspect - thumbAspect) / mainAspect > 0.04)
        {
            f.PreviewShapeDiffers = true;
            return;
        }

        using var small = (MagickImage)main.Clone();
        small.Resize(new MagickGeometry(t.Width, t.Height) { IgnoreAspectRatio = true });
        using var tt = (MagickImage)t.Clone();
        // Smooth both a little: resampling and JPEG noise differ between camera and analyser
        small.GaussianBlur(0, 1.0);
        tt.GaussianBlur(0, 1.0);

        var a = Rgb(small);
        var b = Rgb(tt);
        int tw = (int)t.Width, th = (int)t.Height;
        double total = 0;
        for (var i = 0; i < a.Length; i++)
        {
            total += Math.Abs(a[i] - b[i]);
        }

        f.PreviewMeanDifference = total / a.Length;

        // Largest mean difference over any 8 x 8 area of the preview
        const int cell = 8;
        double worst = 0;
        int wx = 0, wy = 0;
        for (var cy = 0; cy + cell <= th; cy += cell / 2)
        {
            for (var cx = 0; cx + cell <= tw; cx += cell / 2)
            {
                double s = 0;
                for (var y = cy; y < cy + cell; y++)
                {
                    var row = (y * tw + cx) * 3;
                    for (var k = 0; k < cell * 3; k++)
                    {
                        s += Math.Abs(a[row + k] - b[row + k]);
                    }
                }

                s /= cell * cell * 3;
                if (s > worst)
                {
                    worst = s;
                    wx = cx;
                    wy = cy;
                }
            }
        }

        f.PreviewMaxAreaDifference = worst;
        f.PreviewArea = AreaNames.Describe((wx + cell / 2.0) / tw, (wy + cell / 2.0) / th);
    }

    /// <summary>The preview without black bars: rows/columns at the edges that are almost black.</summary>
    internal static (int X, int Y, int W, int H) ContentBox(MagickImage img)
    {
        int w = (int)img.Width, h = (int)img.Height;
        var px = Rgb(img);
        bool DarkRow(int y)
        {
            for (var x = 0; x < w; x++)
            {
                var i = (y * w + x) * 3;
                if (px[i] + px[i + 1] + px[i + 2] > 3 * 24)
                {
                    return false;
                }
            }

            return true;
        }

        bool DarkCol(int x, int y0, int y1)
        {
            for (var y = y0; y < y1; y++)
            {
                var i = (y * w + x) * 3;
                if (px[i] + px[i + 1] + px[i + 2] > 3 * 24)
                {
                    return false;
                }
            }

            return true;
        }

        int top = 0, bottom = h, left = 0, right = w;
        while (top < h / 3 && DarkRow(top)) top++;
        while (bottom > h - h / 3 && DarkRow(bottom - 1)) bottom--;
        while (left < w / 3 && DarkCol(left, top, bottom)) left++;
        while (right > w - w / 3 && DarkCol(right - 1, top, bottom)) right--;
        // A dark photo is not a bar: only cut when at least 2 rows or columns are black
        if (top + (h - bottom) < 2) { top = 0; bottom = h; }
        if (left + (w - right) < 2) { left = 0; right = w; }
        return (left, top, right - left, bottom - top);
    }

    // ----- A06 -----

    /// <summary>Recompresses a block-aligned crop at many qualities. A dip below the file's own quality marks an earlier save.</summary>
    internal static void Ghost(float[] luma, int w, int h, int fileQuality, PixelFindings f)
    {
        var cw = Math.Min(GhostMaxW, w) / 8 * 8;
        var ch = Math.Min(GhostMaxH, h) / 8 * 8;
        if (cw < 256 || ch < 256 || fileQuality < 40)
        {
            return;
        }

        var x0 = (w - cw) / 2 / 8 * 8;
        var y0 = (h - ch) / 2 / 8 * 8;
        var crop = new byte[cw * ch];
        for (var y = 0; y < ch; y++)
        {
            for (var x = 0; x < cw; x++)
            {
                crop[y * cw + x] = (byte)Math.Clamp((int)MathF.Round(luma[(y0 + y) * w + x0 + x]), 0, 255);
            }
        }

        // Only textured 8 x 8 blocks tell anything: flat areas make the curve jumpy.
        var mask = new bool[crop.Length];
        var textured = 0;
        for (var by = 0; by < ch; by += 8)
        {
            for (var bx = 0; bx < cw; bx += 8)
            {
                double sum = 0, sq = 0;
                for (var y = by; y < by + 8; y++)
                {
                    for (var x = bx; x < bx + 8; x++)
                    {
                        double v = crop[y * cw + x];
                        sum += v;
                        sq += v * v;
                    }
                }

                var sd = Math.Sqrt(Math.Max(0, sq / 64 - (sum / 64) * (sum / 64)));
                if (sd >= GhostMinBlockStd)
                {
                    textured++;
                    for (var y = by; y < by + 8; y++)
                    {
                        for (var x = bx; x < bx + 8; x++)
                        {
                            mask[y * cw + x] = true;
                        }
                    }
                }
            }
        }

        if (textured < (cw / 8) * (ch / 8) * 0.25)
        {
            return; // too little detail to judge
        }

        using var gray = new MagickImage();
        gray.ReadPixels(crop, new PixelReadSettings((uint)cw, (uint)ch, StorageType.Char, "R"));
        gray.ColorType = ColorType.Grayscale;

        var qualities = new List<int>();
        for (var q = 30; q <= Math.Min(98, fileQuality + 2); q += 2)
        {
            qualities.Add(q);
        }

        var curve = new double[qualities.Count];
        for (var i = 0; i < qualities.Count; i++)
        {
            using var c = (MagickImage)gray.Clone();
            c.Quality = (uint)qualities[i];
            var jpg = c.ToByteArray(MagickFormat.Jpeg);
            using var back = new MagickImage(jpg, new MagickReadSettings { Format = MagickFormat.Jpeg });
            var px = Gray(back);
            double s = 0;
            long n = 0;
            for (var k = 0; k < px.Length; k++)
            {
                if (!mask[k])
                {
                    continue;
                }

                double d = px[k] - crop[k];
                s += d * d;
                n++;
            }

            curve[i] = s / Math.Max(1, n);
        }

        f.GhostAnalyzed = true;
        // A dip at quality q: lower than both neighbours two steps away (q - 4 and q + 4).
        double best = 0;
        int? bestQ = null;
        for (var i = 2; i < curve.Length - 2; i++)
        {
            if (qualities[i] > fileQuality - 6)
            {
                break;
            }

            if (curve[i] < curve[i - 1] && curve[i] < curve[i + 1])
            {
                var neighbours = (curve[i - 2] + curve[i + 2]) / 2;
                var strength = neighbours <= 0 ? 0 : 1 - curve[i] / neighbours;
                if (strength > best)
                {
                    best = strength;
                    bestQ = qualities[i];
                }
            }
        }

        f.GhostDipStrength = best;
        f.EarlierQuality = bestQ;
    }

    // ----- A07 -----

    /// <summary>
    /// A07. Every JPEG leaves an 8 x 8 block grid. For each 32 x 32 window we find where its grid lines are
    /// and how strong they are. A patch cut from another JPEG usually brings a grid that is shifted against
    /// the photo's own grid. The largest connected area of such windows is reported.
    /// Also saves the error level image (difference after one more save at quality 90) for the inspector.
    /// </summary>
    internal static void Ela(MagickImage image, float[] luma, int w, int h, PixelFindings f, string? saveTo)
    {
        const int win = 32;
        var bw = w / win;
        var bh = h / win;
        if (bw < 8 || bh < 8)
        {
            return;
        }

        var strength = new double[bw * bh];
        var phase = new int[bw * bh];
        var col = new double[8];
        var row = new double[8];
        var cnt = new int[8];
        for (var by = 0; by < bh; by++)
        {
            for (var bx = 0; bx < bw; bx++)
            {
                int x0 = bx * win, y0 = by * win;
                Array.Clear(col);
                Array.Clear(cnt);
                for (var y = y0; y < y0 + win; y++)
                {
                    for (var x = x0; x < x0 + win && x + 1 < w; x++)
                    {
                        col[x & 7] += Math.Abs(luma[y * w + x + 1] - luma[y * w + x]);
                        cnt[x & 7]++;
                    }
                }

                for (var k = 0; k < 8; k++)
                {
                    col[k] = cnt[k] > 0 ? col[k] / cnt[k] : 0;
                }

                Array.Clear(row);
                Array.Clear(cnt);
                for (var y = y0; y < y0 + win && y + 1 < h; y++)
                {
                    for (var x = x0; x < x0 + win; x++)
                    {
                        row[y & 7] += Math.Abs(luma[(y + 1) * w + x] - luma[y * w + x]);
                        cnt[y & 7]++;
                    }
                }

                for (var k = 0; k < 8; k++)
                {
                    row[k] = cnt[k] > 0 ? row[k] / cnt[k] : 0;
                }

                var (cMax, cArg) = MaxArg(col);
                var (rMax, rArg) = MaxArg(row);
                var i = by * bw + bx;
                strength[i] = Math.Min(cMax / (Median8(col) + 1e-3), rMax / (Median8(row) + 1e-3));
                phase[i] = cArg * 8 + rArg;
            }
        }

        // The photo's own grid: the most common phase among windows with a clear grid
        var votes = new int[64];
        for (var i = 0; i < strength.Length; i++)
        {
            if (strength[i] > GridStrength)
            {
                votes[phase[i]]++;
            }
        }

        f.ElaAnalyzed = true;
        var own = Array.IndexOf(votes, votes.Max());
        var odd = new bool[strength.Length];
        for (var i = 0; i < odd.Length; i++)
        {
            odd[i] = votes[own] > 0 && strength[i] > GridStrength && phase[i] != own;
        }

        // Keep windows with at least 2 odd neighbours (3 x 3 including itself), against single-window noise
        var kept = new bool[odd.Length];
        for (var by = 0; by < bh; by++)
        {
            for (var bx = 0; bx < bw; bx++)
            {
                if (!odd[by * bw + bx])
                {
                    continue;
                }

                var n = 0;
                for (var dy = -1; dy <= 1; dy++)
                {
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        int x = bx + dx, y = by + dy;
                        if (x >= 0 && y >= 0 && x < bw && y < bh && odd[y * bw + x])
                        {
                            n++;
                        }
                    }
                }

                kept[by * bw + bx] = n >= 3;
            }
        }

        var (size, cx, cy) = LargestGroup(kept, bw, bh);
        f.ElaOutlierShare = (double)size / (bw * bh);
        f.ElaScore = odd.Count(o => o) / (double)odd.Length;
        f.ElaArea = size > 0 ? AreaNames.Describe((cx + 0.5) / bw, (cy + 0.5) / bh) : null;

        if (saveTo != null)
        {
            SaveElaImage(image, luma, w, h, saveTo);
        }
    }

    /// <summary>Grid strength (strongest grid line vs typical line) a window needs to count. Calibrated on the corpus.</summary>
    internal const double GridStrength = 1.3;

    private static (double Max, int Arg) MaxArg(double[] v)
    {
        var arg = 0;
        for (var k = 1; k < v.Length; k++)
        {
            if (v[k] > v[arg])
            {
                arg = k;
            }
        }

        return (v[arg], arg);
    }

    private static double Median8(double[] v)
    {
        var c = (double[])v.Clone();
        Array.Sort(c);
        return (c[3] + c[4]) / 2;
    }

    private static (int Size, double Cx, double Cy) LargestGroup(bool[] cells, int bw, int bh)
    {
        var seen = new bool[cells.Length];
        var best = (0, 0.0, 0.0);
        var stack = new Stack<int>();
        for (var start = 0; start < cells.Length; start++)
        {
            if (!cells[start] || seen[start])
            {
                continue;
            }

            int count = 0;
            double sx = 0, sy = 0;
            stack.Push(start);
            seen[start] = true;
            while (stack.Count > 0)
            {
                var c = stack.Pop();
                int x = c % bw, y = c / bw;
                count++;
                sx += x;
                sy += y;
                for (var dy = -1; dy <= 1; dy++)
                {
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx, ny = y + dy;
                        if (nx < 0 || ny < 0 || nx >= bw || ny >= bh)
                        {
                            continue;
                        }

                        var n = ny * bw + nx;
                        if (cells[n] && !seen[n])
                        {
                            seen[n] = true;
                            stack.Push(n);
                        }
                    }
                }
            }

            if (count > best.Item1)
            {
                best = (count, sx / count, sy / count);
            }
        }

        return best;
    }

    /// <summary>Error level image: brightness = how much each pixel changes when saved once more at quality 90 (contrast stretched).</summary>
    public static void SaveElaImage(MagickImage image, float[] luma, int w, int h, string path)
    {
        using var re = (MagickImage)image.Clone();
        re.Quality = ElaQuality;
        var jpg = re.ToByteArray(MagickFormat.Jpeg);
        using var back = new MagickImage(jpg, new MagickReadSettings { Format = MagickFormat.Jpeg });
        var b = Luma(Rgb(back), w, h);
        // Automatic contrast: the 99th percentile of the change becomes near white
        var diff = new float[w * h];
        var hist = new int[256];
        for (var i = 0; i < diff.Length; i++)
        {
            diff[i] = Math.Abs(luma[i] - b[i]);
            hist[Math.Min(255, (int)(diff[i] * 4))]++;
        }

        var target = diff.Length * 0.99;
        var acc = 0;
        var bin = 0;
        for (; bin < 255 && acc + hist[bin] < target; bin++)
        {
            acc += hist[bin];
        }

        var p99 = Math.Max(0.5f, (bin + 1) / 4f);
        var gain = 230f / p99;
        var px = new byte[w * h];
        for (var i = 0; i < px.Length; i++)
        {
            px[i] = (byte)Math.Clamp((int)(diff[i] * gain), 0, 255);
        }

        using var img = new MagickImage();
        img.ReadPixels(px, new PixelReadSettings((uint)w, (uint)h, StorageType.Char, "R"));
        img.ColorType = ColorType.Grayscale;
        img.AutoOrient();
        img.Thumbnail(new MagickGeometry(ThumbnailService.PreviewSize, ThumbnailService.PreviewSize));
        img.Quality = 85;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        img.Write(tmp, MagickFormat.Jpeg);
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Makes the error level image for a photo on demand (the inspector calls this).</summary>
    public static string? RenderEla(string sourcePath, string path)
    {
        try
        {
            using var image = new MagickImage(sourcePath, new MagickReadSettings { Format = MagickFormat.Jpeg });
            var w = (int)image.Width;
            var h = (int)image.Height;
            var luma = Luma(Rgb(image), w, h);
            SaveElaImage(image, luma, w, h, path);
            return null;
        }
        catch (Exception ex) when (ex is MagickException or IOException or UnauthorizedAccessException)
        {
            return ex.Message;
        }
    }

    /// <summary>Writes the embedded EXIF preview to a file, for the inspector. Returns false if there is none.</summary>
    public static bool ExtractPreview(PhotoRecord photo, string path)
    {
        var j = photo.Jpeg ?? JpegInspector.Read(photo.FilePath);
        if (j == null || JpegInspector.ReadThumbnail(photo.FilePath, j) is not { } bytes)
        {
            return false;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return true;
    }
}
