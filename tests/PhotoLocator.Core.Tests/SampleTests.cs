using ClosedXML.Excel;
using PhotoLocator.Core.Checks;
using PhotoLocator.Core.Export;
using PhotoLocator.Core.Import;
using PhotoLocator.Core.Metadata;
using PhotoLocator.Core.Models;
using PhotoLocator.Core.Storage;
using PhotoLocator.Core.Util;

namespace PhotoLocator.Core.Tests;

internal static class Samples
{
    /// <summary>Photos in samples/ (the .txt file is not one).</summary>
    public const int PhotoCount = 20;
    public const int CheckCount = 12;

    public static string Dir => Path.Combine(AppContext.BaseDirectory, "samples");
    public static string Path_(string name) => Path.Combine(Dir, name);

    public static PhotoRecord ReadChecked(string name)
    {
        var rec = new PhotoMetadataReader().Read(Path_(name));
        new AuthenticityEngine().Apply(rec);
        return rec;
    }

    public static string TempFile(string ext) =>
        Path.Combine(Path.GetTempPath(), "photolocator-tests", Guid.NewGuid().ToString("N") + ext);
}

public class MetadataTests
{
    [Fact]
    public void Phone_photo_has_full_location_and_camera_data()
    {
        var p = new PhotoMetadataReader().Read(Samples.Path_("phone_dublin.jpg"));
        Assert.Null(p.ReadError);
        Assert.Equal("Google", p.CameraMake);
        Assert.Equal("Pixel 8", p.CameraModel);
        Assert.Equal(new DateTime(2026, 10, 14, 10, 12, 0), p.TakenLocal);
        Assert.Equal("+01:00", p.TimeZoneOffset);
        Assert.Equal(new DateTime(2026, 10, 14, 9, 12, 0, DateTimeKind.Utc), p.TakenUtc);
        Assert.Equal(53.34981, p.Latitude!.Value, 5);
        Assert.Equal(-6.26031, p.Longitude!.Value, 5);
        Assert.Equal(12.4, p.AltitudeM!.Value, 1);
        Assert.Equal(245.0, p.DirectionDeg!.Value, 1);
        Assert.Equal(8.0, p.AccuracyM!.Value, 1);
        Assert.Equal(new DateTime(2026, 10, 14, 9, 12, 3, DateTimeKind.Utc), p.GpsTimeUtc);
        Assert.Equal(LocationSource.Exif, p.LocationSource);
        Assert.Equal(1600, p.Width);
        Assert.Equal(1200, p.Height);
        Assert.True(p.HasExifThumbnail);
        Assert.Contains(p.RawTags, t => t.Group == "GPS");
    }

    [Fact]
    public void Southern_and_western_hemisphere_signs_are_negative()
    {
        var p = new PhotoMetadataReader().Read(Samples.Path_("southern_rio.jpg"));
        Assert.Equal(-22.90680, p.Latitude!.Value, 5);
        Assert.Equal(-43.17290, p.Longitude!.Value, 5);
    }

    [Theory]
    [InlineData("phone_dublin_2.heic", 53.34410, -6.26750)]
    [InlineData("trip/nested_kinsale.webp", 51.70590, -8.52220)]
    public void Heic_and_webp_locations_are_read(string file, double lat, double lon)
    {
        var p = new PhotoMetadataReader().Read(Samples.Path_(file));
        Assert.Null(p.ReadError);
        Assert.Equal(lat, p.Latitude!.Value, 5);
        Assert.Equal(lon, p.Longitude!.Value, 5);
        Assert.NotNull(p.CameraMake);
    }

    [Theory]
    [InlineData("whatsapp_stripped.jpg")]
    [InlineData("screenshot.png")]
    public void Stripped_files_have_no_location_or_camera(string file)
    {
        var p = new PhotoMetadataReader().Read(Samples.Path_(file));
        Assert.False(p.HasLocation);
        Assert.False(p.HasCameraData);
        Assert.Equal(LocationSource.None, p.LocationSource);
    }

    [Fact]
    public void Xmp_creator_tool_history_and_ai_marker_are_read()
    {
        var edited = new PhotoMetadataReader().Read(Samples.Path_("edited_photoshop_vienna.jpg"));
        Assert.Equal("Adobe Photoshop 26.1 (Windows)", edited.CreatorTool);
        Assert.Contains("Adobe Photoshop 26.1 (Windows)", edited.XmpHistoryAgents);

        var ai = new PhotoMetadataReader().Read(Samples.Path_("ai_marker.jpg"));
        Assert.EndsWith("trainedAlgorithmicMedia", ai.DigitalSourceType);
    }

    [Fact]
    public void Unreadable_file_reports_error_without_throwing()
    {
        var path = Samples.TempFile(".jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "not really a jpeg");
        var p = new PhotoMetadataReader().Read(path);
        Assert.NotNull(p.ReadError);
    }

    [Theory]
    [InlineData("53,20.9886N", 53.34981)]
    [InlineData("6,15.6186W", -6.26031)]
    [InlineData("22,54,24.48S", -22.9068)]
    public void Xmp_coordinates_parse(string text, double expected)
    {
        Assert.True(PhotoMetadataReader.TryParseXmpCoordinate(text, out var v));
        Assert.Equal(expected, v, 4);
    }
}

public class CheckTests
{
    [Theory]
    [InlineData("phone_dublin.jpg", Verdict.NoEditSigns)]
    [InlineData("phone_dublin_2.heic", Verdict.NoEditSigns)]
    [InlineData("edited_photoshop_vienna.jpg", Verdict.EditSigns)]
    [InlineData("snapseed_porto.jpg", Verdict.EditSigns)]
    [InlineData("whatsapp_stripped.jpg", Verdict.MetadataRemoved)]
    [InlineData("gps_time_mismatch_lisbon.jpg", Verdict.EditSigns)]
    [InlineData("tz_no_offset_galway.jpg", Verdict.NoEditSigns)]
    [InlineData("camera_no_gps.jpg", Verdict.NoEditSigns)]
    [InlineData("southern_rio.jpg", Verdict.NoEditSigns)]
    [InlineData("ai_marker.jpg", Verdict.EditSigns)]
    [InlineData("screenshot.png", Verdict.ScreenshotOrGraphic)]
    [InlineData("trip/nested_kinsale.webp", Verdict.NoEditSigns)]
    [InlineData("rotated_portrait.jpg", Verdict.NoEditSigns)]
    [InlineData("phone_dublin_burst.jpg", Verdict.NoEditSigns)]
    [InlineData("camera_original_noisy.jpg", Verdict.NoEditSigns)]
    [InlineData("cropped_stale_exif.jpg", Verdict.EditSigns)]
    [InlineData("photoshop_block.jpg", Verdict.Inconclusive)]
    [InlineData("content_credentials.jpg", Verdict.NoEditSigns)]
    public void Sample_verdicts(string file, Verdict expected)
    {
        var p = Samples.ReadChecked(file);
        Assert.True(expected == p.Verdict,
            $"{file}: expected {expected}, got {p.Verdict}. " +
            string.Join(" | ", p.Checks.Select(c => $"{c.CheckId} {c.Result}: {c.Detail}")));
    }

    [Fact]
    public void Dates_in_check_texts_do_not_depend_on_regional_settings()
    {
        var old = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("en-IE");
            var t = new DateTime(2020, 9, 12, 11, 45, 0);
            var d = AuthenticityEngine.DatesAgree(new PhotoRecord { TakenLocal = t, ModifiedLocal = t.AddDays(18) }).Detail;
            Assert.Contains("12 Sep 2020", d);
            Assert.DoesNotContain("Sept", d);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = old;
        }
    }

    [Theory]
    [InlineData("IMG_0001.png", true)]
    [InlineData("Screenshot_20260101-101010.jpg", true)]
    [InlineData("Képernyőkép 2026-01-01.jpg", true)]
    [InlineData("whatsapp_stripped.jpg", false)]
    public void Screenshot_or_graphic_by_type_or_name(string name, bool expected) =>
        Assert.Equal(expected, new PhotoRecord { FileName = name }.LooksLikeScreenshotOrGraphic);

    [Fact]
    public void Photoshop_sample_fails_three_checks()
    {
        var p = Samples.ReadChecked("edited_photoshop_vienna.jpg");
        Assert.Equal(3, p.FailCount);
        Assert.Equal(CheckResult.Fail, p.Checks.Single(c => c.CheckId == "A01").Result);
        Assert.Equal(CheckResult.Fail, p.Checks.Single(c => c.CheckId == "A02").Result);
        Assert.Equal(CheckResult.Fail, p.Checks.Single(c => c.CheckId == "A10").Result);
        Assert.Equal(CheckResult.Pass, p.Checks.Single(c => c.CheckId == "A03").Result);
        Assert.Contains("3 days", p.Checks.Single(c => c.CheckId == "A02").Detail);
    }

    [Fact]
    public void Gps_mismatch_names_the_difference()
    {
        var p = Samples.ReadChecked("gps_time_mismatch_lisbon.jpg");
        var a03 = p.Checks.Single(c => c.CheckId == "A03");
        Assert.Equal(CheckResult.Fail, a03.Result);
        Assert.Contains("1 h 17 min", a03.Detail); // 3 h 17 min minus the nearest plausible zone (+02:00)
        Assert.Contains("3 h 17 min ahead of GPS time", a03.Detail);
    }

    [Fact]
    public void Missing_offset_uses_time_zone_step()
    {
        var a03 = Samples.ReadChecked("tz_no_offset_galway.jpg").Checks.Single(c => c.CheckId == "A03");
        Assert.Equal(CheckResult.Pass, a03.Result);
        Assert.Contains("+01:00", a03.Detail);
    }

    [Theory]
    [InlineData(0, CheckResult.Pass)]
    [InlineData(90, CheckResult.Pass)]
    [InlineData(600, CheckResult.Warn)]
    [InlineData(4000, CheckResult.Fail)]
    [InlineData(-3600, CheckResult.Warn)]
    public void Dates_agree_thresholds(int seconds, CheckResult expected)
    {
        var t = new DateTime(2026, 1, 1, 12, 0, 0);
        var p = new PhotoRecord { TakenLocal = t, ModifiedLocal = t.AddSeconds(seconds) };
        Assert.Equal(expected, AuthenticityEngine.DatesAgree(p).Result);
    }

    [Theory]
    [InlineData("Adobe Photoshop Lightroom Classic 14.0 (Windows)", CheckResult.Fail)] // contains "photoshop"
    [InlineData("Lightroom Mobile", CheckResult.Warn)]
    [InlineData("HDR+ 1.0.641377693d", CheckResult.Pass)]
    [InlineData("GIMP 2.10.36", CheckResult.Fail)]
    public void Editing_software_classification(string software, CheckResult expected)
    {
        var p = new PhotoRecord { Software = software };
        Assert.Equal(expected, AuthenticityEngine.EditingSoftware(p).Result);
    }

    [Fact]
    public void Plausible_offsets_wrap_across_date_line()
    {
        var kiribati = AuthenticityEngine.PlausibleOffsets(-157.4);
        Assert.Contains(TimeSpan.FromHours(14), kiribati);
        Assert.Contains(TimeSpan.FromHours(-10), kiribati);
        Assert.DoesNotContain(TimeSpan.FromHours(1), kiribati);
    }

    [Theory]
    [InlineData("+01:00", 60)]
    [InlineData("-03:30", -210)]
    [InlineData("+0545", 345)]
    [InlineData("Z", 0)]
    public void Offsets_parse(string text, int minutes)
    {
        Assert.True(TimeZoneOffsets.TryParse(text, out var ts));
        Assert.Equal(TimeSpan.FromMinutes(minutes), ts);
    }

    [Theory]
    [InlineData("")]
    [InlineData("01:00")]
    [InlineData("+25:00")]
    [InlineData("abc")]
    public void Bad_offsets_are_rejected(string text) => Assert.False(TimeZoneOffsets.TryParse(text, out _));
}

public class LibraryTests
{
    [Fact]
    public async Task Import_adds_every_photo_once_and_skips_non_photos()
    {
        var repo = new PhotoRepository(Samples.TempFile(".db"));
        var import = new ImportService(repo);

        var first = await import.ImportAsync(new[] { Samples.Dir });
        Assert.Equal(Samples.PhotoCount, first.Found);
        Assert.Equal(Samples.PhotoCount, first.Added);
        Assert.Equal(0, first.Failed);
        Assert.False(first.Cancelled);

        var second = await import.ImportAsync(new[] { Samples.Dir });
        Assert.Equal(0, second.Added);
        Assert.Equal(Samples.PhotoCount, second.Duplicates);
        Assert.Equal(Samples.PhotoCount, repo.Count());
    }

    [Fact]
    public async Task Import_can_be_cancelled()
    {
        var repo = new PhotoRepository(Samples.TempFile(".db"));
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var s = await new ImportService(repo).ImportAsync(new[] { Samples.Dir }, null, cts.Token);
        Assert.True(s.Cancelled);
        Assert.Equal(0, s.Added);
    }

    [Fact]
    public async Task Stored_record_round_trips()
    {
        var repo = new PhotoRepository(Samples.TempFile(".db"));
        await new ImportService(repo).ImportAsync(new[] { Samples.Path_("phone_dublin.jpg") });
        var p = Assert.Single(repo.GetAll());
        Assert.Equal(53.34981, p.Latitude!.Value, 5);
        Assert.Equal(new DateTime(2026, 10, 14, 10, 12, 0), p.TakenLocal);
        Assert.Equal(DateTimeKind.Utc, p.GpsTimeUtc!.Value.Kind);
        Assert.Equal(Verdict.NoEditSigns, p.Verdict);
        Assert.Equal(Samples.CheckCount, p.Checks.Count);
        Assert.Equal(64, p.Sha256.Length);
        Assert.NotEmpty(repo.GetRawTags(p.Id));

        repo.SetReviewed(p.Id, true);
        Assert.True(repo.GetAll()[0].Reviewed);

        Assert.Equal(1, repo.Remove(new[] { p.Id }));
        Assert.Empty(repo.GetAll());
        Assert.Empty(repo.GetRawTags(p.Id));
        Assert.True(File.Exists(Samples.Path_("phone_dublin.jpg"))); // the original is never touched
    }

    [Fact]
    public async Task Excel_export_has_photos_checks_and_summary()
    {
        var repo = new PhotoRepository(Samples.TempFile(".db"));
        await new ImportService(repo).ImportAsync(new[] { Samples.Dir });
        var photos = repo.GetAll();
        var path = Samples.TempFile(".xlsx");
        new ExcelExporter().Export(photos, path);

        using var wb = new XLWorkbook(path);
        var ws = wb.Worksheet("Photos");
        Assert.Equal("File name", ws.Cell(1, 1).GetString());
        Assert.Equal(Samples.PhotoCount + 1, ws.LastRowUsed()!.RowNumber()); // header + photos
        var latCol = ws.Row(1).CellsUsed().First(c => c.GetString() == "Latitude").Address.ColumnNumber;
        var dublin = ws.RowsUsed().First(r => r.Cell(1).GetString() == "phone_dublin.jpg");
        Assert.Equal(53.34981, dublin.Cell(latCol).GetDouble(), 5);
        Assert.True(dublin.Cell(ws.Row(1).CellsUsed().First(c => c.GetString() == "Map link").Address.ColumnNumber).HasHyperlink);
        Assert.Equal("Dublin, Ireland", dublin.Cell(ws.Row(1).CellsUsed().First(c => c.GetString() == "Place (nearest town)").Address.ColumnNumber).GetString());
        Assert.Equal(Samples.PhotoCount * Samples.CheckCount + 1, wb.Worksheet("Checks").LastRowUsed()!.RowNumber());
        Assert.True(wb.TryGetWorksheet("Summary", out _));
    }

    [Fact]
    public async Task Excel_export_can_leave_out_location()
    {
        var repo = new PhotoRepository(Samples.TempFile(".db"));
        await new ImportService(repo).ImportAsync(new[] { Samples.Path_("phone_dublin.jpg") });
        var path = Samples.TempFile(".xlsx");
        new ExcelExporter().Export(repo.GetAll(), path, new ExcelExportOptions(IncludeLocation: false));
        using var wb = new XLWorkbook(path);
        var headers = wb.Worksheet("Photos").Row(1).CellsUsed().Select(c => c.GetString()).ToList();
        Assert.DoesNotContain("Latitude", headers);
        Assert.DoesNotContain("Map link", headers);
    }
}
