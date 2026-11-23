using System.Diagnostics;
using System.Text;
using ClosedXML.Excel;
using PhotoLocator.Core.Export;
using PhotoLocator.Core.Import;
using PhotoLocator.Core.Storage;
using PhotoLocator.Desktop.Services;

namespace PhotoLocator.Desktop;

/// <summary>
/// PhotoLocator.exe --self-test [samples folder] [report file]
/// Imports the samples into a throwaway library, renders every preview and exports Excel.
/// Writes a report and exits 0 when everything worked. Touches nothing outside %TEMP%.
/// </summary>
public static class SelfTest
{
    public static int Run(string[] args)
    {
        var samples = args.Length > 1 ? args[1] : Path.Combine(AppContext.BaseDirectory, "samples");
        var report = args.Length > 2 ? args[2] : Path.Combine(Path.GetTempPath(), "PhotoLocator-selftest.txt");
        var work = Path.Combine(Path.GetTempPath(), "PhotoLocator-selftest-" + Guid.NewGuid().ToString("N")[..8]);
        var sb = new StringBuilder();
        var ok = true;
        void Line(string s) => sb.AppendLine(s);
        void Check(bool pass, string what)
        {
            ok &= pass;
            Line($"{(pass ? "PASS" : "FAIL")}  {what}");
        }

        var sw = Stopwatch.StartNew();
        Line($"PhotoLocator {AppPaths.Version} self-test, {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        Line($"Samples: {samples}");
        try
        {
            Directory.CreateDirectory(work);
            var repo = new PhotoRepository(Path.Combine(work, "library.db"));
            var s = new ImportService(repo, new MagickPixelAnalyzer(), hasher: new MagickImageHasher()).ImportAsync(new[] { samples }).GetAwaiter().GetResult();
            Check(s.Found > 0, $"import found {s.Found} photos");
            Check(s.Added == s.Found && s.Failed == 0, $"import added {s.Added}, failed {s.Failed}");

            var photos = repo.GetAll();
            Check(photos.Any(p => p.HasLocation), $"{photos.Count(p => p.HasLocation)} photos have a location");
            Check(photos.Any(p => p.FileName.EndsWith(".heic", StringComparison.OrdinalIgnoreCase) && p.HasLocation),
                "HEIC location read");

            var pixelChecks = photos.Count(p => p.Checks.Any(c => c.CheckId == "A06" && c.Result != Core.Models.CheckResult.NoData));
            Check(pixelChecks > 0, $"pixel checks ran on {pixelChecks} photos");
            if (photos.FirstOrDefault(p => p.FileName == "spliced_patch.jpg") is { } spliced)
            {
                Check(spliced.Checks.Any(c => c.CheckId == "A07" && c.Result == Core.Models.CheckResult.Warn), "pasted-in area found in spliced_patch.jpg");
            }

            if (photos.FirstOrDefault(p => p.FileName == "double_saved.jpg") is { } twice)
            {
                Check(twice.Checks.Any(c => c.CheckId == "A06" && c.Result == Core.Models.CheckResult.Warn), "double save found in double_saved.jpg");
            }

            // 0.5.0: offline place names, source labels, perceptual hashes, privacy copies, PDF
            Check(photos.FirstOrDefault(p => p.FileName == "phone_dublin.jpg")?.Place == "Dublin, Ireland", "offline place name: Dublin, Ireland");
            Check(photos.FirstOrDefault(p => p.FileName == "whatsapp_stripped.jpg")?.Source == Core.Models.SourceKind.MessengerCopy, "messenger copy recognised");
            var hashed = photos.Count(p => p.PerceptualHash != null);
            Check(hashed >= photos.Count - 2, $"perceptual hash made for {hashed} of {photos.Count} photos");
            if (photos.FirstOrDefault(p => p.FileName == "phone_dublin.jpg") is { } dublin)
            {
                var copy = PrivacyCopy.Make(dublin, Path.Combine(work, "copies"));
                var reread = copy.Copy != null ? new Core.Metadata.PhotoMetadataReader().Read(copy.Copy) : null;
                Check(reread is { HasLocation: false, CameraModel: not null }, "copy without location keeps the camera data and drops the GPS position");
                var pdf = Path.Combine(work, "report.pdf");
                PdfReport.Write(new[] { new ViewModels.PhotoItemViewModel(dublin) }, photos, pdf);
                Check(File.Exists(pdf) && new FileInfo(pdf).Length > 10_000, "PDF report written (QuestPDF native library loaded)");
            }

            var rendered = 0;
            foreach (var p in photos)
            {
                var dest = Path.Combine(work, "thumbs", p.Sha256 + ".jpg");
                var err = ThumbnailRenderer.Render(p.FilePath, dest, ThumbnailService.ThumbSize);
                if (err == null && File.Exists(dest))
                {
                    rendered++;
                }
                else
                {
                    Line($"      no preview for {p.FileName}: {err}");
                }
            }

            Check(rendered == photos.Count, $"previews rendered {rendered} of {photos.Count} (Magick.NET native library loaded)");

            var xlsx = Path.Combine(work, "export.xlsx");
            new ExcelExporter().Export(photos, xlsx);
            using (var wb = new XLWorkbook(xlsx))
            {
                var rows = wb.Worksheet("Photos").LastRowUsed()!.RowNumber() - 1;
                Check(rows == photos.Count, $"Excel export has {rows} photo rows");
            }
        }
        catch (Exception ex)
        {
            Check(false, "unexpected error: " + ex);
        }
        finally
        {
            try
            {
                Directory.Delete(work, recursive: true);
            }
            catch (Exception)
            {
                // SQLite may still hold the file for a moment; it is in %TEMP% anyway.
            }
        }

        Line($"{(ok ? "RESULT: PASS" : "RESULT: FAIL")} in {sw.Elapsed.TotalSeconds:0.0} s");
        File.WriteAllText(report, sb.ToString());
        return ok ? 0 : 1;
    }
}
