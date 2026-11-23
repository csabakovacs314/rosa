using System.Text;
using PhotoLocator.Core.Checks;
using PhotoLocator.Core.Import;
using PhotoLocator.Core.Models;
using PhotoLocator.Core.Storage;
using PhotoLocator.Desktop.Services;

namespace PhotoLocator.Desktop;

/// <summary>
/// PhotoLocator.exe --evaluate-library [library.db] [report.md]
/// Measures the pixel checks on real photos: camera JPEGs in the library whose metadata says they were edited
/// (an image editor saved them, A01 or A10 failed) against camera JPEGs whose metadata looks untouched.
/// The pixel checks (A04 to A08) do not read that metadata, so the metadata is a fair label for them.
/// The report holds counts and shares only: no file names, places or dates.
/// </summary>
public static class EvaluateLibrary
{
    private static readonly string[] PixelChecks = { "A04", "A05", "A06", "A07", "A08" };

    public static int Run(string[] args)
    {
        var db = args.Length > 1 && File.Exists(args[1]) ? args[1] : AppPaths.DatabasePath;
        var report = args.Length > 2 ? args[2] : Path.Combine(AppPaths.DataFolder, "evaluate-library.md");
        if (!File.Exists(db))
        {
            File.WriteAllText(report, "No library found.");
            return 2;
        }

        var library = new PhotoRepository(db).GetAll();
        var engine = new ImportService(new PhotoRepository(Path.Combine(Path.GetTempPath(), $"pl-evallib-{Guid.NewGuid():N}.db")),
            new MagickPixelAnalyzer());
        var edited = new List<PhotoRecord>();
        var untouched = new List<PhotoRecord>();
        var skipped = 0;
        foreach (var old in library)
        {
            var isJpeg = Path.GetExtension(old.FilePath).ToLowerInvariant() is ".jpg" or ".jpeg" or ".jpe";
            if (!isJpeg || !File.Exists(old.FilePath))
            {
                skipped++;
                continue;
            }

            PhotoRecord p;
            try
            {
                p = engine.Analyze(old.FilePath, old.Sha256);
            }
            catch (Exception)
            {
                skipped++;
                continue;
            }

            if (!p.HasCameraData)
            {
                skipped++;
                continue;
            }

            var editor = Result(p, "A01") == CheckResult.Fail || Result(p, "A10") == CheckResult.Fail;
            var clean = Result(p, "A01") == CheckResult.Pass && Result(p, "A10") != CheckResult.Fail &&
                        Result(p, "A02") == CheckResult.Pass && Result(p, "A12") != CheckResult.Fail;
            if (editor)
            {
                edited.Add(p);
            }
            else if (clean)
            {
                untouched.Add(p);
            }
            else
            {
                skipped++;
            }
        }

        var md = new StringBuilder();
        md.AppendLine($"# Pixel checks on the real library, checks version {AuthenticityEngine.Version}");
        md.AppendLine();
        md.AppendLine($"Library: {library.Count} files. Camera JPEGs saved by an image editor (metadata): {edited.Count}. " +
                      $"Camera JPEGs with untouched metadata: {untouched.Count}. Not used (other types, missing, no camera data, unclear): {skipped}.");
        md.AppendLine();
        md.AppendLine("Share of files where each pixel check warned or failed. Edited: detection rate. Untouched: false alarm rate (some \"untouched\" photos may still be edited in ways the metadata does not show).");
        md.AppendLine();
        md.AppendLine("| Group | Files | " + string.Join(" | ", PixelChecks) + " | Any pixel check |");
        md.AppendLine("|---|---|" + string.Concat(Enumerable.Repeat("---|", PixelChecks.Length)) + "---|");
        Row(md, "Edited (metadata)", edited);
        Row(md, "Untouched (metadata)", untouched);
        md.AppendLine();
        md.AppendLine("A small group gives a rough figure only: with 20 files, one file is 5 percentage points.");
        md.AppendLine();
        md.AppendLine("## Why untouched photos were flagged");
        md.AppendLine();
        md.AppendLine("The check texts only (sizes and qualities, no file names), with the camera make, so a pattern per phone shows.");
        md.AppendLine();
        foreach (var p in untouched)
        {
            foreach (var c in p.Checks.Where(c => PixelChecks.Contains(c.CheckId) && c.Result is CheckResult.Warn or CheckResult.Fail))
            {
                md.AppendLine($"- {c.CheckId} ({p.CameraMake ?? "unknown make"}, {p.Width}x{p.Height}, recorded {p.RecordedWidth}x{p.RecordedHeight}, quality {p.Jpeg?.Quality}): {c.Detail}");
            }
        }
        File.WriteAllText(report, md.ToString());
        Console.WriteLine(md.ToString());
        return 0;
    }

    private static CheckResult? Result(PhotoRecord p, string id) => p.Checks.FirstOrDefault(c => c.CheckId == id)?.Result;

    private static void Row(StringBuilder md, string name, List<PhotoRecord> group)
    {
        var n = group.Count;
        string Pct(Func<PhotoRecord, bool> f) => n == 0 ? "n/a" : $"{100.0 * group.Count(f) / n:0} % ({group.Count(f)})";
        bool Hit(PhotoRecord p, string id) => Result(p, id) is CheckResult.Warn or CheckResult.Fail;
        md.AppendLine($"| {name} | {n} | " + string.Join(" | ", PixelChecks.Select(id => Pct(p => Hit(p, id)))) +
                      $" | {Pct(p => PixelChecks.Any(id => Hit(p, id)))} |");
    }
}
