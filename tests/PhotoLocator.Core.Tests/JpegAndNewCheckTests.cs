using PhotoLocator.Core.Checks;
using PhotoLocator.Core.Metadata;
using PhotoLocator.Core.Models;

namespace PhotoLocator.Core.Tests;

public class JpegInspectorTests
{
    [Fact]
    public void Phone_photo_structure()
    {
        var j = JpegInspector.Read(Samples.Path_("phone_dublin.jpg"))!;
        Assert.Equal(1600, j.Width);
        Assert.Equal(1200, j.Height);
        Assert.Equal(90, j.Quality);
        Assert.True(j.StandardTables);
        Assert.True(j.HasExif);
        Assert.False(j.Progressive);
        Assert.True(j.ThumbnailLength > 0);
        var thumb = JpegInspector.ReadThumbnail(Samples.Path_("phone_dublin.jpg"), j)!;
        Assert.Equal(0xFF, thumb[0]);
        Assert.Equal(0xD8, thumb[1]);
    }

    [Fact]
    public void Stripped_photo_has_no_exif_or_preview()
    {
        var j = JpegInspector.Read(Samples.Path_("whatsapp_stripped.jpg"))!;
        Assert.Equal(85, j.Quality);
        Assert.False(j.HasExif);
        Assert.True(j.ThumbnailOffset < 0);
    }

    [Fact]
    public void Photoshop_block_and_content_credentials_are_found()
    {
        Assert.True(JpegInspector.Read(Samples.Path_("photoshop_block.jpg"))!.HasPhotoshopBlock);
        var c = JpegInspector.Read(Samples.Path_("content_credentials.jpg"))!.ContentCredentials!;
        Assert.Equal("LEICA M11-P c2pa-rs/0.32", c.ClaimGenerator);
        Assert.Contains("c2pa.created", c.Actions);
    }

    [Fact]
    public void Non_jpeg_and_truncated_files_are_handled()
    {
        Assert.Null(JpegInspector.Read(Samples.Path_("screenshot.png")));
        var path = Samples.TempFile(".jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var bytes = File.ReadAllBytes(Samples.Path_("phone_dublin.jpg"));
        File.WriteAllBytes(path, bytes[..300]);
        var j = JpegInspector.Read(path); // must not throw
        Assert.NotNull(j);
    }

    [Fact]
    public void Ijg_tables_and_quality_estimate()
    {
        Assert.Equal(JpegInspector.StdLuma, JpegInspector.IjgTable(JpegInspector.StdLuma, 50));
        Assert.Equal((75, true), JpegInspector.EstimateQuality(
            JpegInspector.IjgTable(JpegInspector.StdLuma, 75), JpegInspector.IjgTable(JpegInspector.StdChroma, 75)));
        var custom = JpegInspector.IjgTable(JpegInspector.StdLuma, 92);
        custom[5] += 3;
        var (q, standard) = JpegInspector.EstimateQuality(custom, null);
        Assert.False(standard);
        Assert.InRange(q, 90, 94);
    }

    [Fact]
    public void Zigzag_is_a_permutation()
    {
        Assert.Equal(Enumerable.Range(0, 64), JpegInspector.ZigZag.Order());
    }
}

public class NewCheckTests
{
    private static PhotoRecord Sized(int? rw, int? rh, int w, int h) =>
        new() { RecordedWidth = rw, RecordedHeight = rh, Width = w, Height = h };

    [Theory]
    [InlineData(4000, 3000, 4000, 3000, CheckResult.Pass)]
    [InlineData(4000, 3000, 3000, 4000, CheckResult.Pass)] // rotated
    [InlineData(4000, 3000, 2000, 1500, CheckResult.Warn)] // resized
    [InlineData(4000, 3000, 3000, 1600, CheckResult.Fail)] // cropped
    public void Recorded_vs_actual_size(int rw, int rh, int w, int h, CheckResult expected) =>
        Assert.Equal(expected, AuthenticityEngine.RecordedSize(Sized(rw, rh, w, h)).Result);

    [Fact]
    public void No_recorded_size_is_no_data() =>
        Assert.Equal(CheckResult.NoData, AuthenticityEngine.RecordedSize(Sized(null, null, 10, 10)).Result);

    [Fact]
    public void Low_quality_warns_only_for_camera_photos()
    {
        var j = new JpegInfo { LumaTable = new int[64], Quality = 75, StandardTables = true };
        Assert.Equal(CheckResult.Warn, AuthenticityEngine.CompressionSignature(new PhotoRecord { Jpeg = j, CameraMake = "Google" }).Result);
        Assert.Equal(CheckResult.Pass, AuthenticityEngine.CompressionSignature(new PhotoRecord { Jpeg = j }).Result);
    }

    [Fact]
    public void Pixel_checks_say_why_they_did_not_run()
    {
        var p = new PhotoRecord { Jpeg = new JpegInfo { ThumbnailLength = 100 } };
        Assert.Contains("did not run", AuthenticityEngine.DoubleCompression(p).Detail);
        Assert.Contains("JPEG", AuthenticityEngine.ErrorLevel(new PhotoRecord()).Detail);
    }

    [Fact]
    public void Pixel_findings_map_to_results()
    {
        var p = new PhotoRecord { Jpeg = new JpegInfo { Quality = 95, ThumbnailLength = 100 }, Pixels = new PixelFindings
        {
            PreviewCompared = true, PreviewMaxAreaDifference = 60, PreviewArea = "upper left",
            GhostAnalyzed = true, EarlierQuality = 70, GhostDipStrength = 0.9,
            ElaAnalyzed = true, ElaOutlierShare = 0.05, ElaArea = "center",
        } };
        Assert.Equal(CheckResult.Fail, AuthenticityEngine.EmbeddedPreview(p).Result);
        Assert.Contains("upper left", AuthenticityEngine.EmbeddedPreview(p).Detail);
        Assert.Contains("quality 70", AuthenticityEngine.DoubleCompression(p).Detail);
        Assert.Equal(CheckResult.Warn, AuthenticityEngine.ErrorLevel(p).Result);
        p.Pixels.PreviewShapeDiffers = true;
        Assert.Contains("cropped", AuthenticityEngine.EmbeddedPreview(p).Detail);
    }

    [Theory]
    [InlineData(new[] { "A03" }, Verdict.NoEditSigns)]
    [InlineData(new[] { "A02", "A03" }, Verdict.Inconclusive)]
    [InlineData(new[] { "A05" }, Verdict.Inconclusive)]
    [InlineData(new[] { "A07" }, Verdict.Inconclusive)]
    public void Verdict_rule_for_warnings(string[] warned, Verdict expected)
    {
        var checks = new[] { "A01", "A02", "A03", "A05", "A07", "A09" }
            .Select(id => new CheckOutcome(id, id, warned.Contains(id) ? CheckResult.Warn : CheckResult.Pass, "")).ToList();
        Assert.Equal(expected, AuthenticityEngine.Decide(checks));
    }

    [Fact]
    public void Content_credentials_with_edits_warn()
    {
        var info = new C2paInfo { ClaimGenerator = "Editor 1.0" };
        info.Actions.AddRange(new[] { "c2pa.opened", "c2pa.cropped" });
        var r = AuthenticityEngine.ContentCredentials(new PhotoRecord { Jpeg = new JpegInfo { ContentCredentials = info } });
        Assert.Equal(CheckResult.Warn, r.Result);
        Assert.Contains("cropped", r.Detail);
        Assert.Contains("not verified", r.Detail);
    }

    [Fact]
    public void Area_names()
    {
        Assert.Equal("upper left", AreaNames.Describe(0.1, 0.1));
        Assert.Equal("center", AreaNames.Describe(0.5, 0.5));
        Assert.Equal("middle right", AreaNames.Describe(0.9, 0.5));
        Assert.Equal("lower center", AreaNames.Describe(0.5, 0.9));
    }
}
