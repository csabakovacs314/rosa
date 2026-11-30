using System.Globalization;
using System.Runtime.InteropServices;
using ClosedXML.Excel;
using Rosa.Core.Figures;
using Rosa.Core.Places;
using Rosa.Core.Species;

namespace Rosa.Desktop.Figures;

/// <summary>Saving a figure (PNG, PDF, SVG), the table that goes with it, and copying the picture for pasting.</summary>
public static class FigureExport
{
    public static async Task SaveAsync(FigureInput input, string path, string title)
    {
        await PreviewEngine.EnsureTilesAsync(input).ConfigureAwait(false);
        await Task.Run(() =>
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            using var fs = File.Create(path + ".tmp");
            switch (ext)
            {
                case ".pdf":
                    FigureRenderer.Pdf(input, fs, title);
                    break;
                case ".svg":
                    FigureRenderer.Svg(input, fs);
                    break;
                default:
                    fs.Write(FigureRenderer.Png(input, out _));
                    break;
            }
        }).ConfigureAwait(false);
        File.Move(path + ".tmp", path, overwrite: true);
    }

    /// <summary>The numbered records as an Excel table: the numbers match the ones on the map.</summary>
    public static void SaveTable(IReadOnlyList<FigurePoint> points, string path, string caption, Func<FigurePoint, string>? nearestKnown = null)
    {
        if (Path.GetExtension(path).Equals(".csv", StringComparison.OrdinalIgnoreCase))
        {
            File.WriteAllText(path, DarwinCore.Csv(points, Path.GetFileNameWithoutExtension(path), SpeciesIndex.Shared), new System.Text.UTF8Encoding(true));
            return;
        }

        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Records");
        var headers = new[]
        {
            "No.", "Species or group", "Date", "Latitude", "Longitude", "Grid reference", "Nearest place", "Note", "Came from",
            "Recorder", "Determiner", "Abundance", "Habitat", "Accepted name", "Family", "Listed as introduced or invasive (for the record's country)",
        };
        var species = SpeciesIndex.Shared is { IsReady: true } ix ? ix : null;
        var checks = new Dictionary<string, NameCheck>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < headers.Length; i++)
        {
            ws.Cell(1, i + 1).Value = headers[i];
        }

        var row = 2;
        foreach (var p in points)
        {
            ws.Cell(row, 1).Value = p.Number;
            ws.Cell(row, 2).Value = p.Group;
            if (p.Date is { } d)
            {
                ws.Cell(row, 3).Value = d.Date;
                ws.Cell(row, 3).Style.DateFormat.Format = "yyyy-mm-dd";
            }

            ws.Cell(row, 4).Value = Math.Round(p.Latitude, 6);
            ws.Cell(row, 5).Value = Math.Round(p.Longitude, 6);
            ws.Cell(row, 6).Value = p.OriginalPosition ?? GridRef.Format(p.Latitude, p.Longitude, 8) ?? "";
            ws.Cell(row, 7).Value = PlaceIndex.Shared.Nearest(p.Latitude, p.Longitude)?.Display ?? "";
            ws.Cell(row, 8).Value = p.Note ?? "";
            ws.Cell(row, 9).Value = p.Source;
            ws.Cell(row, 10).Value = p.Recorder ?? "";
            ws.Cell(row, 11).Value = p.Determiner ?? "";
            ws.Cell(row, 12).Value = p.Abundance ?? "";
            ws.Cell(row, 13).Value = p.Habitat ?? "";
            if (species != null)
            {
                if (!checks.TryGetValue(p.Group, out var check))
                {
                    checks[p.Group] = check = species.Check(p.Group);
                }

                ws.Cell(row, 14).Value = check.Accepted?.WithAuthor ?? "";
                ws.Cell(row, 15).Value = check.Accepted?.Family ?? "";
                var status = species.StatusAt(p.Group, p.Latitude, p.Longitude);
                ws.Cell(row, 16).Value = string.Join("; ", status.Select(st => st.Text(PlaceIndex.Shared.CountryName)));
            }

            row++;
        }

        // 0.14.0: monitoring and published records, only when the study uses them (the table stays short otherwise)
        var extra = headers.Length;
        if (points.Any(p => p.Status != SiteStatus.Present || p.Visits > 1))
        {
            ws.Cell(1, extra + 1).Value = "Status";
            ws.Cell(1, extra + 2).Value = "Stand";
            ws.Cell(1, extra + 3).Value = "Visit";
            for (var i = 0; i < points.Count; i++)
            {
                ws.Cell(i + 2, extra + 1).Value = SiteStatusText.Name(points[i].Status);
                ws.Cell(i + 2, extra + 2).Value = points[i].Site;
                ws.Cell(i + 2, extra + 3).Value = string.Create(CultureInfo.InvariantCulture, $"{points[i].Visit} of {points[i].Visits}");
            }

            extra += 3;
        }

        // 0.15.0: names from field days can be a best guess (cf.) and say how they were found
        if (points.Any(p => !string.IsNullOrEmpty(p.Qualifier) || !string.IsNullOrEmpty(p.IdRemarks)))
        {
            ws.Cell(1, extra + 1).Value = "Qualifier";
            ws.Cell(1, extra + 2).Value = "How the name was found";
            for (var i = 0; i < points.Count; i++)
            {
                ws.Cell(i + 2, extra + 1).Value = points[i].Qualifier ?? "";
                ws.Cell(i + 2, extra + 2).Value = points[i].IdRemarks ?? "";
            }

            extra += 2;
        }

        if (nearestKnown != null)
        {
            ws.Cell(1, extra + 1).Value = "Nearest published record of the species (GBIF)";
            for (var i = 0; i < points.Count; i++)
            {
                ws.Cell(i + 2, extra + 1).Value = nearestKnown(points[i]);
            }

            extra += 1;
        }

        var header = ws.Range(1, 1, 1, extra);
        header.Style.Font.Bold = true;
        ws.SheetView.FreezeRows(1);
        ws.Columns().AdjustToContents(1, Math.Min(row, 200));
        ws.Cell(row + 1, 1).Value = caption;
        ws.Cell(row + 1, 1).Style.Font.Italic = true;
        if (species != null)
        {
            ws.Cell(row + 2, 1).Value = "Names and lists: " + SpeciesIndex.Credits + " A species missing from a list is not listed there; it is not proven non-invasive.";
            ws.Cell(row + 2, 1).Style.Font.FontSize = 9;
        }

        Rosa.Core.Export.ExcelText.Translate(wb);
        wb.SaveAs(path);
    }

    // ----- Spread over time: an animated GIF, one frame per year -----

    /// <summary>
    /// Renders the frames (about 1,200 pixels wide) and writes an animated GIF that loops: each year about a second,
    /// the last one longer. PowerPoint, Google Slides and browsers play it.
    /// </summary>
    public static async Task SaveAnimationAsync(IReadOnlyList<FigureInput> frames, string path, int widthPx = 1200, CancellationToken ct = default)
    {
        if (frames.Count == 0)
        {
            throw new ArgumentException("No frames.", nameof(frames));
        }

        // map tiles of every frame are the same area: fetch once
        await PreviewEngine.EnsureTilesAsync(frames[^1], ct).ConfigureAwait(false);
        await Task.Run(() =>
        {
            var (w, _) = FigureRenderer.PageSize(frames[0].Spec);
            var scale = Math.Min(widthPx / w, frames[0].Spec.Dpi / 72f);
            using var gif = new ImageMagick.MagickImageCollection();
            for (var i = 0; i < frames.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var (bmp, _) = FigureRenderer.Raster(frames[i], scale);
                using (bmp)
                using (var img = SkiaSharp.SKImage.FromBitmap(bmp))
                using (var data = img.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100))
                {
                    var frame = new ImageMagick.MagickImage(data.ToArray())
                    {
                        AnimationDelay = i == frames.Count - 1 ? 300u : 100u, // hundredths of a second
                        AnimationIterations = 0,
                        GifDisposeMethod = ImageMagick.GifDisposeMethod.None,
                    };
                    gif.Add(frame);
                }
            }

            // one palette for all frames, without dithering: flat map colours stay flat and nothing flickers
            gif.Quantize(new ImageMagick.QuantizeSettings { Colors = 256, DitherMethod = ImageMagick.DitherMethod.No });
            gif.Write(path + ".tmp", ImageMagick.MagickFormat.Gif);
        }, ct).ConfigureAwait(false);
        File.Move(path + ".tmp", path, overwrite: true);
    }

    // ----- Video (0.14.1): MP4 with the H.264 encoder that is part of Windows 10 and 11, so nothing is bundled -----

#if WINDOWS
    public static bool CanSaveVideo => true;

    /// <summary>
    /// The spread over time as an MP4 (H.264, 30 frames a second): each year a second, the last one three.
    /// Windows writes it (Media Foundation through MediaComposition); Windows N editions need the Media Feature Pack.
    /// </summary>
    public static async Task SaveVideoAsync(IReadOnlyList<FigureInput> frames, string path, int widthPx = 1920, CancellationToken ct = default)
    {
        if (frames.Count == 0)
        {
            throw new ArgumentException("No frames.", nameof(frames));
        }

        await PreviewEngine.EnsureTilesAsync(frames[^1], ct).ConfigureAwait(false);
        var temp = Path.Combine(Path.GetTempPath(), "rosa-video-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            // on the thread pool: no window thread is held while Windows encodes
            await Task.Run(async () =>
            {
                var (pageW, _) = FigureRenderer.PageSize(frames[0].Spec);
                var scale = widthPx / pageW;
                int w = 0, h = 0;
                var files = new List<string>();
                for (var i = 0; i < frames.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var (bmp, _) = FigureRenderer.Raster(frames[i], scale);
                    using (bmp)
                    {
                        // H.264 wants even sizes
                        (w, h) = (bmp.Width & ~1, bmp.Height & ~1);
                        using var even = new SkiaSharp.SKBitmap();
                        bmp.ExtractSubset(even, new SkiaSharp.SKRectI(0, 0, w, h));
                        using var img = SkiaSharp.SKImage.FromBitmap(even);
                        using var data = img.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
                        var file = Path.Combine(temp, $"frame-{i:000}.png");
                        File.WriteAllBytes(file, data.ToArray());
                        files.Add(file);
                    }
                }

                var composition = new global::Windows.Media.Editing.MediaComposition();
                for (var i = 0; i < files.Count; i++)
                {
                    var file = await global::Windows.Storage.StorageFile.GetFileFromPathAsync(files[i]);
                    composition.Clips.Add(await global::Windows.Media.Editing.MediaClip.CreateFromImageFileAsync(file, TimeSpan.FromSeconds(i == files.Count - 1 ? 3 : 1)));
                }

                var profile = global::Windows.Media.MediaProperties.MediaEncodingProfile.CreateMp4(global::Windows.Media.MediaProperties.VideoEncodingQuality.HD1080p);
                profile.Audio = null;
                profile.Video.Width = (uint)w;
                profile.Video.Height = (uint)h;
                profile.Video.FrameRate.Numerator = 30;
                profile.Video.FrameRate.Denominator = 1;
                profile.Video.PixelAspectRatio.Numerator = 1;
                profile.Video.PixelAspectRatio.Denominator = 1;
                profile.Video.Bitrate = 6_000_000;
                var folder = await global::Windows.Storage.StorageFolder.GetFolderFromPathAsync(temp);
                var output = await folder.CreateFileAsync("spread.mp4", global::Windows.Storage.CreationCollisionOption.ReplaceExisting);
                var result = await composition.RenderToFileAsync(output, global::Windows.Media.Editing.MediaTrimmingPreference.Precise, profile);
                if (result != global::Windows.Media.Transcoding.TranscodeFailureReason.None)
                {
                    throw new IOException($"Windows could not write the video ({result}).");
                }

                File.Move(Path.Combine(temp, "spread.mp4"), path, overwrite: true);
            }, ct).ConfigureAwait(false);
        }
        finally
        {
            try
            {
                Directory.Delete(temp, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // a leftover folder in the temp directory is harmless
            }
        }
    }
#else
    public static bool CanSaveVideo => false;

    public static Task SaveVideoAsync(IReadOnlyList<FigureInput> frames, string path, int widthPx = 1920, CancellationToken ct = default) =>
        throw new PlatformNotSupportedException("The MP4 video is written by the Windows video encoder. The animated GIF works everywhere.");
#endif

    // ----- Clipboard (Windows): the picture as PNG and as a bitmap, so Word, Google Docs and others accept it -----

    public static bool CanCopyPicture => OperatingSystem.IsWindows();

    public static async Task<bool> CopyPictureAsync(FigureInput input)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        await PreviewEngine.EnsureTilesAsync(input).ConfigureAwait(false);
        var png = await Task.Run(() => FigureRenderer.Png(input, out _)).ConfigureAwait(false);
        return await Task.Run(() => SetClipboard(png)).ConfigureAwait(false);
    }

    private static bool SetClipboard(byte[] png)
    {
        using var bmp = SkiaSharp.SKBitmap.Decode(png);
        var dib = Dib(bmp, png);
        for (var attempt = 0; attempt < 10; attempt++)
        {
            if (OpenClipboard(IntPtr.Zero))
            {
                try
                {
                    EmptyClipboard();
                    var pngFormat = RegisterClipboardFormat("PNG");
                    Put(pngFormat, png);
                    Put(8 /* CF_DIB */, dib);
                    return true;
                }
                finally
                {
                    CloseClipboard();
                }
            }

            Thread.Sleep(50);
        }

        return false;
    }

    /// <summary>A bottom-up 32-bit DIB with the dpi set, from a decoded PNG.</summary>
    private static byte[] Dib(SkiaSharp.SKBitmap bmp, byte[] png)
    {
        var w = bmp.Width;
        var h = bmp.Height;
        var ppm = 11811; // 300 dpi
        // read the dpi back from the pHYs chunk we wrote
        var idx = png.AsSpan(0, Math.Min(png.Length, 100)).IndexOf("pHYs"u8);
        if (idx > 0)
        {
            ppm = (png[idx + 4] << 24) | (png[idx + 5] << 16) | (png[idx + 6] << 8) | png[idx + 7];
        }

        var data = new byte[40 + w * h * 4];
        BitConverter.GetBytes(40).CopyTo(data, 0);
        BitConverter.GetBytes(w).CopyTo(data, 4);
        BitConverter.GetBytes(h).CopyTo(data, 8);
        BitConverter.GetBytes((short)1).CopyTo(data, 12);
        BitConverter.GetBytes((short)32).CopyTo(data, 14);
        BitConverter.GetBytes(w * h * 4).CopyTo(data, 20);
        BitConverter.GetBytes(ppm).CopyTo(data, 24);
        BitConverter.GetBytes(ppm).CopyTo(data, 28);
        using var bgra = bmp.Copy(SkiaSharp.SKColorType.Bgra8888);
        var src = bgra.Bytes;
        for (var y = 0; y < h; y++)
        {
            Buffer.BlockCopy(src, (h - 1 - y) * w * 4, data, 40 + y * w * 4, w * 4);
        }

        return data;
    }

    private static void Put(uint format, byte[] bytes)
    {
        var mem = GlobalAlloc(0x0002 /* GMEM_MOVEABLE */, (UIntPtr)bytes.Length);
        var ptr = GlobalLock(mem);
        Marshal.Copy(bytes, 0, ptr, bytes.Length);
        GlobalUnlock(mem);
        if (SetClipboardData(format, mem) == IntPtr.Zero)
        {
            GlobalFree(mem);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool OpenClipboard(IntPtr owner);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool EmptyClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetClipboardData(uint format, IntPtr mem);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern uint RegisterClipboardFormat(string name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalLock(IntPtr mem);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalUnlock(IntPtr mem);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalFree(IntPtr mem);

    /// <summary>"16 × 11 cm, 300 dpi (1890 × 1299 pixels)".</summary>
    public static string SizeText(FigureSpec s) => string.Create(CultureInfo.InvariantCulture,
        $"{s.WidthCm:0.#} × {s.HeightCm:0.#} cm, {s.Dpi} dpi ({Math.Round(s.WidthCm / 2.54 * s.Dpi)} × {Math.Round(s.HeightCm / 2.54 * s.Dpi)} pixels)");
}
