using System.Globalization;
using PhotoLocator.Core.Models;
using PhotoLocator.Core.Util;

namespace PhotoLocator.Core.Checks;

/// <summary>
/// Runs the authenticity checks on a photo's metadata and decides an overall verdict.
/// The checks look for evidence of editing. They cannot prove a photo is original,
/// and someone who rewrites metadata on purpose will not be caught by them.
/// </summary>
public sealed class AuthenticityEngine
{
    /// <summary>Bump when check logic changes, so stored results can be re-run.</summary>
    public const string Version = "0.4";

    public static readonly TimeSpan SameMomentTolerance = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan GpsStaleTolerance = TimeSpan.FromMinutes(30);

    // Retouching and image editors: a file saved by these was edited.
    private static readonly string[] Editors =
    {
        "photoshop", "gimp", "snapseed", "affinity", "paint.net", "pixelmator", "picsart", "facetune",
        "canva", "luminar", "photopea", "fotor", "polarr", "vsco", "meitu", "airbrush", "photoscape",
        "faceapp", "remini", "picasa", "photo editor", "photodirector", "inshot", "lensa", "krita",
        "corel", "paintshop", "pixlr",
    };

    // Raw developers and organisers: processing is normal for raw photos, retouching is possible.
    private static readonly string[] Developers =
    {
        "lightroom", "capture one", "darktable", "rawtherapee", "dxo", "on1", "acdsee", "camera raw",
        "digital photo professional", "nx studio", "imaging edge", "silkypix", "apple photos",
    };

    private static readonly string[] AiSourceTypes =
    {
        "trainedalgorithmicmedia", "compositewithtrainedalgorithmicmedia", "algorithmicmedia",
    };

    // A04 thresholds on a 0..255 scale, measured on the evaluation corpus (see README).
    public const double PreviewAreaWarn = 28;
    public const double PreviewAreaFail = 45;

    // A06: how much deeper than its neighbours a dip in the ghost curve must be.
    public const double GhostDipWarn = 0.60;

    // A07: share of the image whose JPEG block grid is shifted against the rest.
    public const double GridShareWarn = 0.03;

    public IReadOnlyList<CheckOutcome> Run(PhotoRecord p) => new[]
    {
        EditingSoftware(p),
        DatesAgree(p),
        GpsTimeVsCameraTime(p),
        EmbeddedPreview(p),
        CompressionSignature(p),
        DoubleCompression(p),
        ErrorLevel(p),
        RecordedSize(p),
        CameraData(p),
        XmpHistory(p),
        ContentCredentials(p),
        AiMarker(p),
        CopyMove(p),
        Profiles?.Check(p) ?? new CheckOutcome("A14", "Fits its camera", CheckResult.NoData, "Not compared."),
    };

    /// <summary>Camera fingerprints learned from the library, for A14. Set by the import before a batch.</summary>
    public CameraProfiles? Profiles { get; set; }

    // A13
    internal static CheckOutcome CopyMove(PhotoRecord p)
    {
        const string id = "A13", name = "Copied area (clone stamp)";
        if (p.Pixels is not { CopyMoveAnalyzed: true } px)
        {
            return new(id, name, CheckResult.NoData, p.Pixels?.Error ?? "The picture could not be analysed.");
        }

        if (px.CopyMove is { Found: true } cm)
        {
            var scale = px.AnalysisWidth > 0 && p.Width is { } w ? (double)w / px.AnalysisWidth : 1;
            var fx = (cm.Target.X + cm.Target.W / 2.0) / Math.Max(1, px.AnalysisWidth);
            var fy = (cm.Target.Y + cm.Target.H / 2.0) / Math.Max(1, px.AnalysisHeight);
            return new(id, name, CheckResult.Warn,
                $"An area of about {cm.Source.W * scale:0} × {cm.Source.H * scale:0} pixels appears twice, {Math.Sqrt(cm.ShiftX * cm.ShiftX + cm.ShiftY * cm.ShiftY) * scale:0} pixels apart " +
                $"(copy in the {AreaNames.Describe(fx, fy)}). That is how a clone stamp or copy and paste looks. " +
                "Repeating things (windows, tiles, a fence) can match too: look at the Clone view.");
        }

        return new(id, name, CheckResult.Pass, "No area of the picture appears twice.");
    }

    /// <summary>Runs every check and stores outcome, counts and verdict on the record.</summary>
    public void Apply(PhotoRecord p)
    {
        p.Checks = Run(p).ToList();
        p.FailCount = p.Checks.Count(c => c.Result == CheckResult.Fail);
        p.WarnCount = p.Checks.Count(c => c.Result == CheckResult.Warn);
        p.Verdict = Decide(p.Checks, p.LooksLikeScreenshotOrGraphic);
        p.EngineVersion = Version;
        p.CheckedUtc = DateTime.UtcNow;
    }

    /// <summary>Warnings that are common on untouched phone photos (clock and GPS-fix timing). Two are needed.</summary>
    private static readonly HashSet<string> SoftWarnings = new() { "A02", "A03", "A11" };

    public static Verdict Decide(IReadOnlyCollection<CheckOutcome> checks, bool screenshotOrGraphic = false)
    {
        var fails = checks.Count(c => c.Result == CheckResult.Fail);
        var warns = checks.Where(c => c.Result == CheckResult.Warn).ToList();
        var noCamera = checks.Any(c => c.CheckId == "A09" && c.Result == CheckResult.Warn);

        if (fails > 0)
        {
            return Verdict.EditSigns;
        }

        if (noCamera)
        {
            return screenshotOrGraphic ? Verdict.ScreenshotOrGraphic : Verdict.MetadataRemoved;
        }

        var strongWarns = warns.Count(w => !SoftWarnings.Contains(w.CheckId));
        return strongWarns >= 1 || warns.Count >= 2 ? Verdict.Inconclusive : Verdict.NoEditSigns;
    }

    // A01
    internal static CheckOutcome EditingSoftware(PhotoRecord p)
    {
        const string id = "A01", name = "Editing software";
        var names = new[] { p.Software, p.CreatorTool }
            .Concat(p.XmpHistoryAgents)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (names.Count == 0)
        {
            return new(id, name, CheckResult.NoData, "The file does not name any software.");
        }

        var editor = names.FirstOrDefault(n => Editors.Any(e => n.Contains(e, StringComparison.OrdinalIgnoreCase)));
        if (editor != null)
        {
            return new(id, name, CheckResult.Fail, $"The file was saved by an image editor: {editor}.");
        }

        var developer = names.FirstOrDefault(n => Developers.Any(e => n.Contains(e, StringComparison.OrdinalIgnoreCase)));
        if (developer != null)
        {
            return new(id, name, CheckResult.Warn,
                $"Processed in {developer}. Normal for raw photos, but retouching is possible.");
        }

        return new(id, name, CheckResult.Pass, $"Software named in the file: {string.Join(", ", names)}. Not a known editor.");
    }

    // A02
    internal static CheckOutcome DatesAgree(PhotoRecord p)
    {
        const string id = "A02", name = "Dates agree";
        if (p.TakenLocal is not { } taken || p.ModifiedLocal is not { } modified)
        {
            return new(id, name, CheckResult.NoData, "The capture date or the change date is missing.");
        }

        var diff = modified - taken;
        if (diff.Duration() <= SameMomentTolerance)
        {
            return new(id, name, CheckResult.Pass, "The file was not changed after it was taken.");
        }

        if (diff < TimeSpan.Zero)
        {
            return new(id, name, CheckResult.Warn,
                $"The change date is {Humanize.Duration(diff)} before the capture date. Usually a wrong camera clock.");
        }

        if (diff <= TimeSpan.FromHours(1))
        {
            return new(id, name, CheckResult.Warn, $"The file was changed {Humanize.Duration(diff)} after it was taken.");
        }

        return new(id, name, CheckResult.Fail,
            string.Create(CultureInfo.InvariantCulture,
                $"Taken {taken:dd MMM yyyy HH:mm}, changed {modified:dd MMM yyyy HH:mm} ({Humanize.Duration(diff)} later)."));
    }

    // A03
    internal static CheckOutcome GpsTimeVsCameraTime(PhotoRecord p)
    {
        const string id = "A03", name = "GPS time vs camera time";
        if (p.TakenLocal is not { } local || p.GpsTimeUtc is not { } gpsUtc)
        {
            return new(id, name, CheckResult.NoData, "The GPS time or the capture time is missing.");
        }

        TimeSpan residual;
        string how;
        if (p.ParsedOffset is { } offset)
        {
            residual = (local - offset - gpsUtc).Duration();
            how = $"after applying the camera's time zone {TimeZoneOffsets.Format(offset)}";
        }
        else
        {
            var diff = local - gpsUtc;
            var candidates = PlausibleOffsets(p.Longitude);
            var best = candidates.MinBy(o => (diff - o).Duration());
            residual = (diff - best).Duration();
            var ahead = diff >= TimeSpan.Zero ? "ahead of" : "behind";
            how = $"(camera time is {Humanize.Duration(diff)} {ahead} GPS time; the camera wrote no time zone, " +
                  $"closest time zone for this place is {TimeZoneOffsets.Format(best)})";
        }

        if (residual <= SameMomentTolerance)
        {
            return new(id, name, CheckResult.Pass, $"Difference {Humanize.Duration(residual)} {how}.");
        }

        if (residual <= GpsStaleTolerance)
        {
            return new(id, name, CheckResult.Warn,
                $"Difference {Humanize.Duration(residual)} {how}. The GPS fix may be older than the photo.");
        }

        return new(id, name, CheckResult.Fail,
            $"GPS time and camera time differ by {Humanize.Duration(residual)} {how}, which is not a time zone step. " +
            "The location may have been added or changed later.");
    }

    /// <summary>Real UTC offsets that fit the longitude (within 3.5 hours of solar time), or all of them.</summary>
    internal static IReadOnlyList<TimeSpan> PlausibleOffsets(double? longitude)
    {
        if (longitude is not { } lon)
        {
            return TimeZoneOffsets.RealOffsets;
        }

        var solar = TimeSpan.FromHours(lon / 15.0);
        var list = TimeZoneOffsets.RealOffsets.Where(o =>
        {
            var d = (o - solar).TotalHours;
            d = ((d % 24) + 36) % 24 - 12; // wrap across the date line
            return Math.Abs(d) <= 3.5;
        }).ToList();
        return list.Count > 0 ? list : TimeZoneOffsets.RealOffsets;
    }

    private const string OnlyJpeg = "Only checked for JPEG files.";

    private static string? PixelProblem(PhotoRecord p) =>
        p.Jpeg == null ? OnlyJpeg
        : p.Pixels == null ? "Pixel checks did not run for this photo. Use Check again."
        : p.Pixels.Error is { } e ? $"The image could not be analysed: {e}"
        : null;

    // A04
    internal static CheckOutcome EmbeddedPreview(PhotoRecord p)
    {
        const string id = "A04", name = "Embedded preview vs photo";
        if (p.Jpeg is { } j && j.ThumbnailLength <= 0)
        {
            return new(id, name, CheckResult.NoData, "The file has no embedded preview to compare with.");
        }

        if (PixelProblem(p) is { } why)
        {
            return new(id, name, CheckResult.NoData, why);
        }

        var px = p.Pixels!;
        if (!px.PreviewCompared)
        {
            return new(id, name, CheckResult.NoData, "The embedded preview could not be read.");
        }

        if (px.PreviewShapeDiffers)
        {
            return new(id, name, CheckResult.Fail,
                "The small preview inside the file has a different shape than the photo: the photo was cropped after the preview was made.");
        }

        var where = px.PreviewArea != null ? $" ({px.PreviewArea})" : "";
        if (px.PreviewMaxAreaDifference >= PreviewAreaFail)
        {
            return new(id, name, CheckResult.Fail,
                $"The small preview inside the file shows different content{where}: the photo was changed after the preview was made.");
        }

        if (px.PreviewMaxAreaDifference >= PreviewAreaWarn)
        {
            return new(id, name, CheckResult.Warn,
                $"The preview and the photo differ somewhat{where}. Some phones make slightly different previews.");
        }

        return new(id, name, CheckResult.Pass, "The embedded preview matches the photo.");
    }

    // A05
    internal static CheckOutcome CompressionSignature(PhotoRecord p)
    {
        const string id = "A05", name = "Compression signature";
        if (p.Jpeg is not { } j || j.LumaTable == null)
        {
            return new(id, name, CheckResult.NoData, OnlyJpeg);
        }

        var q = j.Quality ?? 0;
        if (j.HasPhotoshopBlock)
        {
            return new(id, name, CheckResult.Warn,
                "The file has a Photoshop resource block. It was saved or captioned by software such as Photoshop or Photo Mechanic, not straight from a camera.");
        }

        if (j.HasAdobeMarker && !j.StandardTables)
        {
            return new(id, name, CheckResult.Warn, $"Adobe-style compression (about quality {q}). Cameras and phones do not write this marker.");
        }

        if (j.StandardTables && q < 88 && p.HasCameraData)
        {
            return new(id, name, CheckResult.Warn,
                $"Saved at quality {q}. Cameras and phones normally save at 90 or higher; lower quality usually means an app or a messaging service saved it again.");
        }

        return j.StandardTables
            ? new(id, name, CheckResult.Pass, $"Standard JPEG compression at quality {q}.")
            : new(id, name, CheckResult.Pass, $"Custom compression tables (about quality {q}), as camera firmware often uses.");
    }

    // A06
    internal static CheckOutcome DoubleCompression(PhotoRecord p)
    {
        const string id = "A06", name = "Double compression";
        if (PixelProblem(p) is { } why)
        {
            return new(id, name, CheckResult.NoData, why);
        }

        var px = p.Pixels!;
        if (!px.GhostAnalyzed)
        {
            return new(id, name, CheckResult.NoData, "The image is too small or has too little detail to test.");
        }

        if (px.EarlierQuality is { } q0 && px.GhostDipStrength >= GhostDipWarn)
        {
            return new(id, name, CheckResult.Warn,
                $"Signs of an earlier save at about quality {q0}, before the current save at {p.Jpeg!.Quality}. " +
                "The photo was probably saved twice, for example after editing or after passing through an app.");
        }

        return new(id, name, CheckResult.Pass, "No sign of an earlier, lower-quality save.");
    }

    // A07
    internal static CheckOutcome ErrorLevel(PhotoRecord p)
    {
        const string id = "A07", name = "Pasted-in area (block grid)";
        if (PixelProblem(p) is { } why)
        {
            return new(id, name, CheckResult.NoData, why);
        }

        var px = p.Pixels!;
        if (!px.ElaAnalyzed)
        {
            return new(id, name, CheckResult.NoData, "The image is too small to test.");
        }

        if (px.ElaOutlierShare >= GridShareWarn)
        {
            return new(id, name, CheckResult.Warn,
                $"An area ({px.ElaArea}, about {(px.ElaOutlierShare * 100).ToString("0", CultureInfo.InvariantCulture)} % of the photo) carries a JPEG block grid that is shifted against the rest. " +
                "That is typical of a part pasted in from another photo. Regular patterns such as tiles or fences can cause it too: compare with the error level view.");
        }

        return new(id, name, CheckResult.Pass, "The JPEG block grid is the same across the photo.");
    }

    // A08
    internal static CheckOutcome RecordedSize(PhotoRecord p)
    {
        const string id = "A08", name = "Recorded size vs actual size";
        if (p is not { RecordedWidth: { } rw, RecordedHeight: { } rh, Width: { } w, Height: { } h })
        {
            return new(id, name, CheckResult.NoData, "The camera did not record the image size.");
        }

        if ((rw == w && rh == h) || (rw == h && rh == w))
        {
            return new(id, name, CheckResult.Pass, $"The image is {w} × {h}, as the camera recorded.");
        }

        var recordedAspect = (double)Math.Max(rw, rh) / Math.Min(rw, rh);
        var actualAspect = (double)Math.Max(w, h) / Math.Min(w, h);
        if (Math.Abs(recordedAspect - actualAspect) / recordedAspect > 0.02)
        {
            return new(id, name, CheckResult.Fail,
                $"The camera recorded {rw} × {rh}, but the image is {w} × {h} with a different shape: it was cropped after it was taken.");
        }

        return new(id, name, CheckResult.Warn,
            $"The camera recorded {rw} × {rh}, but the image is {w} × {h}: it was resized after it was taken (apps and online services often do this).");
    }

    // A11
    internal static CheckOutcome ContentCredentials(PhotoRecord p)
    {
        const string id = "A11", name = "Content Credentials (C2PA)";
        if (p.Provenance is { } v)
        {
            var who = v.Signer != null ? $" signed by {v.Signer}{(v.Issuer != null && v.Issuer != v.Signer ? $" ({v.Issuer})" : "")}" : "";
            var when = v.SignedUtc is { } t ? $" on {t.ToLocalTime().ToString("dd MMM yyyy", System.Globalization.CultureInfo.InvariantCulture)}" : "";
            var acts = v.Actions.Count > 0 ? $" Recorded steps: {string.Join(", ", v.Actions)}." : "";
            if (v.State == "Invalid")
            {
                return new(id, name, CheckResult.Fail,
                    $"Content Credentials{who} do not match this file: {string.Join("; ", v.Failures.Take(3))}. The picture or its record was changed after signing.");
            }

            if (v.Trusted)
            {
                return new(id, name, CheckResult.Pass,
                    $"Verified: Content Credentials{who}{when}, and the signer is on the official C2PA trust list. The file has not changed since.{acts}");
            }

            return new(id, name, CheckResult.Warn,
                $"The Content Credentials{who}{when} match the file, but the signer is not on the C2PA trust list, so anyone could have made them.{acts}");
        }

        if (p.Jpeg == null)
        {
            return new(id, name, CheckResult.NoData, "No Content Credentials found.");
        }

        if (p.Jpeg.ContentCredentials is not { } c)
        {
            return new(id, name, CheckResult.NoData, "No Content Credentials in the file. Most photos do not have them yet.");
        }

        var by = c.ClaimGenerator is { Length: > 0 } g ? $" by {g}" : "";
        var steps = c.Actions.Where(a => a.StartsWith("c2pa.", StringComparison.Ordinal)).Select(a => a[5..]).ToList();
        return new(id, name, CheckResult.Warn,
            $"Content Credentials{by} are in the file{(steps.Count > 0 ? $" and list: {string.Join(", ", steps)}" : "")}, but they were not verified on this computer, so treat them as a claim.");
    }

    // A09
    internal static CheckOutcome CameraData(PhotoRecord p)
    {
        const string id = "A09", name = "Camera data present";
        if (p.HasCameraData)
        {
            var who = string.Join(" ", new[] { p.CameraMake, p.CameraModel }.Where(s => !string.IsNullOrWhiteSpace(s)));
            return new(id, name, CheckResult.Pass, who.Length > 0 ? $"Camera: {who}." : "Capture date present.");
        }

        if (p.LooksLikeScreenshotOrGraphic)
        {
            return new(id, name, CheckResult.Warn,
                "No camera data. By its file type or name this is a screenshot or a graphic, not a camera photo.");
        }

        return new(id, name, CheckResult.Warn,
            "No camera make, model or capture date. Typical for messaging apps, social media downloads and screenshots. " +
            "The photo cannot be judged from its metadata.");
    }

    // A10
    internal static CheckOutcome XmpHistory(PhotoRecord p)
    {
        const string id = "A10", name = "Edit history (XMP)";
        if (p.XmpHistoryAgents.Count == 0)
        {
            return new(id, name, CheckResult.NoData, "No edit history in the file. That proves nothing either way.");
        }

        var agents = string.Join(", ", p.XmpHistoryAgents);
        var editor = p.XmpHistoryAgents.Any(a => Editors.Any(e => a.Contains(e, StringComparison.OrdinalIgnoreCase)));
        return editor
            ? new(id, name, CheckResult.Fail, $"The edit history lists: {agents}.")
            : new(id, name, CheckResult.Warn, $"The edit history lists: {agents}.");
    }

    // A12
    internal static CheckOutcome AiMarker(PhotoRecord p)
    {
        const string id = "A12", name = "AI generation marker";
        if (p.Jpeg?.ContentCredentials?.DigitalSourceTypes.FirstOrDefault(t => AiSourceTypes.Contains(t.ToLowerInvariant())) is { } c2paAi)
        {
            return new(id, name, CheckResult.Fail, $"The Content Credentials say it was made or changed by AI ({c2paAi}).");
        }

        if (string.IsNullOrWhiteSpace(p.DigitalSourceType))
        {
            return new(id, name, CheckResult.NoData, "No AI marker in the file. That proves nothing either way.");
        }

        var dst = p.DigitalSourceType.ToLowerInvariant();
        var last = dst.Split('/').Last();
        if (AiSourceTypes.Contains(last))
        {
            return new(id, name, CheckResult.Fail, $"The file says it was made or changed by AI ({last}).");
        }

        return new(id, name, CheckResult.Pass, $"The file declares its source as: {last}.");
    }
}
