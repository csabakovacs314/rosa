using System.Globalization;
using System.Text;
using PhotoLocator.Core.Checks;
using PhotoLocator.Core.Models;
using PhotoLocator.Desktop.Services;

namespace PhotoLocator.Desktop;

/// <summary>
/// PhotoLocator.exe --evaluate &lt;folder&gt; [report.md]
/// Runs every check on a labelled folder (file names "group_nn.jpg", e.g. orig_01.jpg, edit-crop_01.jpg)
/// and reports, per group, how often each check warned or failed. Originals measure false alarms;
/// edits measure detection. Also writes evaluate.csv with the raw measurements.
/// </summary>
public static class Evaluate
{
    public static int Run(string[] args)
    {
        if (args.Length < 2 || !Directory.Exists(args[1]))
        {
            return 2;
        }

        var folder = args[1];
        var report = args.Length > 2 ? args[2] : Path.Combine(folder, "evaluate.md");
        var pipeline = new PhotoLocator.Core.Import.ImportService(
            new PhotoLocator.Core.Storage.PhotoRepository(Path.Combine(Path.GetTempPath(), $"pl-eval-{Guid.NewGuid():N}.db")),
            new MagickPixelAnalyzer());
        var rows = new List<(string Group, PhotoRecord P)>();
        var csv = new StringBuilder("file,group,verdict,checks,quality,standard,preview_mean,preview_max,ghost_q,ghost_dip,ela_share,ela_score,seconds\n");
        var inv = CultureInfo.InvariantCulture;

        foreach (var file in Directory.EnumerateFiles(folder, "*.jpg").Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            var group = name.Contains('_') ? name[..name.LastIndexOf('_')] : name;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var p = pipeline.Analyze(file, name);
            rows.Add((group, p));
            var px = p.Pixels ?? new PixelFindings();
            var flagged = string.Join(" ", p.Checks.Where(c => c.Result is CheckResult.Warn or CheckResult.Fail)
                .Select(c => c.CheckId + (c.Result == CheckResult.Fail ? "!" : "?")));
            csv.AppendLine(string.Create(inv,
                $"{name},{group},{p.Verdict},{flagged},{p.Jpeg?.Quality},{p.Jpeg?.StandardTables},{px.PreviewMeanDifference:0.0},{px.PreviewMaxAreaDifference:0.0},{px.EarlierQuality},{px.GhostDipStrength:0.000},{px.ElaOutlierShare:0.0000},{px.ElaScore:0.0000},{sw.Elapsed.TotalSeconds:0.00}"));
        }

        var ids = new[] { "A04", "A05", "A06", "A07", "A08" };
        var md = new StringBuilder();
        md.AppendLine($"# Check evaluation, engine {AuthenticityEngine.Version}, {rows.Count} files");
        md.AppendLine();
        md.AppendLine("Share of files where each check warned or failed. For `orig` this is the false alarm rate, for edits the detection rate.");
        md.AppendLine();
        md.AppendLine("| Group | Files | " + string.Join(" | ", ids) + " | Any of these | Verdict: edit signs or inconclusive |");
        md.AppendLine("|---|---|" + string.Concat(Enumerable.Repeat("---|", ids.Length)) + "---|---|");
        foreach (var g in rows.GroupBy(r => r.Group).OrderBy(g => g.Key == "orig" ? "" : g.Key))
        {
            var n = g.Count();
            string Pct(Func<PhotoRecord, bool> f) => $"{100.0 * g.Count(r => f(r.P)) / n:0} %";
            bool Hit(PhotoRecord p, string id) => p.Checks.Any(c => c.CheckId == id && c.Result is CheckResult.Warn or CheckResult.Fail);
            md.AppendLine($"| {g.Key} | {n} | " + string.Join(" | ", ids.Select(id => Pct(p => Hit(p, id)))) +
                          $" | {Pct(p => ids.Any(id => Hit(p, id)))} | {Pct(p => p.Verdict is Verdict.EditSigns or Verdict.Inconclusive)} |");
        }

        File.WriteAllText(report, md.ToString());
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(report))!, "evaluate.csv"), csv.ToString());
        Console.WriteLine(md.ToString());
        return 0;
    }
}
