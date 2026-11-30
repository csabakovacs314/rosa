using Rosa.Core.Text;
using System.Globalization;
using Rosa.Core.Export;
using Rosa.Core.Models;
using Rosa.Core.Similar;
using Rosa.Core.Util;
using Rosa.Desktop.ViewModels;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Rosa.Desktop.Services;

/// <summary>
/// A PDF with one section per photo: picture, error level image, identity (SHA-256), capture data, location,
/// all check results and similar files. Made with QuestPDF (Community licence).
/// </summary>
public static class PdfReport
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    static PdfReport()
    {
        QuestPDF.Settings.License = LicenseType.Community;
        // Fonts come from inside the exe (QuestPDF no longer uses system fonts by default)
        var asm = typeof(PdfReport).Assembly;
        foreach (var name in asm.GetManifestResourceNames().Where(n => n.StartsWith("Rosa.Fonts.", StringComparison.Ordinal) && n.EndsWith(".ttf", StringComparison.Ordinal)))
        {
            using var stream = asm.GetManifestResourceStream(name)!;
            QuestPDF.Drawing.FontManager.RegisterFont(stream);
        }
    }

    public static void Write(IReadOnlyList<PhotoItemViewModel> photos, IReadOnlyList<PhotoRecord> library, string path)
    {
        var made = DateTime.Now;
        var temp = Path.Combine(Path.GetTempPath(), "Rosa-report-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            Document.Create(doc =>
            {
                foreach (var p in photos)
                {
                    var images = Images(p, temp);
                    var similar = Similarity.FindFor(p.Record, library);
                    doc.Page(page =>
                    {
                        page.Size(PageSizes.A4);
                        page.Margin(18, Unit.Millimetre);
                        page.DefaultTextStyle(t => t.FontFamily("Lato").FontSize(9.5f).FontColor(Colors.Black));
                        page.Header().Column(h =>
                        {
                            h.Item().Text(L.X("Photo check report")).FontSize(9).FontColor(Colors.Grey.Darken2);
                            h.Item().Text(L.X(p.FileName)).FontSize(16).SemiBold();
                        });
                        page.Content().PaddingVertical(8).Column(col =>
                        {
                            col.Spacing(10);
                            col.Item().Background(VerdictColour(p.Record.Verdict)).Padding(8).Column(v =>
                            {
                                v.Item().Text(L.X(p.VerdictText)).SemiBold().FontSize(12);
                                v.Item().Text(L.X(p.VerdictSummary));
                            });

                            if (images.Preview != null || images.Ela != null)
                            {
                                col.Item().Row(row =>
                                {
                                    row.Spacing(10);
                                    if (images.Preview != null)
                                    {
                                        row.RelativeItem().Column(c =>
                                        {
                                            c.Item().Height(68, Unit.Millimetre).AlignCenter().Image(images.Preview).FitArea();
                                            c.Item().Text(L.X("The photo")).FontSize(8).FontColor(Colors.Grey.Darken2);
                                        });
                                    }

                                    if (images.Ela != null)
                                    {
                                        row.RelativeItem().Column(c =>
                                        {
                                            c.Item().Height(68, Unit.Millimetre).AlignCenter().Image(images.Ela).FitArea();
                                            c.Item().Text(L.X("Error level: areas saved differently look brighter")).FontSize(8).FontColor(Colors.Grey.Darken2);
                                        });
                                    }
                                });
                            }

                            col.Item().Element(c => Section(c, "File", new[]
                            {
                                ("Path", p.FilePath),
                                ("SHA-256", p.Sha256),
                                ("Type and size", $"{p.FileTypeText}, {p.SizeText}"),
                                ("Probable source", SourceClassifier.Text(p.Record.Source)),
                                ("Added to library", p.ImportedText),
                                ("Checked", p.Record.CheckedUtc is { } checkedAt ? $"{checkedAt.ToLocalTime().ToString("dd MMM yyyy, HH:mm", Rosa.Core.Text.L.ExportCulture)} (checks version {p.Record.EngineVersion})" : "Not checked"),
                            }));
                            col.Item().Element(c => Section(c, "Capture", new[]
                            {
                                ("Taken", p.TakenLongText),
                                ("Camera", p.CameraText),
                                ("Lens", p.LensText),
                                ("Software", p.SoftwareText),
                            }));
                            col.Item().Element(c => Section(c, "Location", p.HasLocation
                                ? new[]
                                {
                                    ("Coordinates", p.CoordinatesFull),
                                    ("Place", p.Record.Place ?? "Unknown"),
                                    ("Details", p.LocationDetailText),
                                    ("Map", Geo.OpenStreetMapUrl(p.Record.Latitude!.Value, p.Record.Longitude!.Value)),
                                }
                                : new[] { ("Coordinates", "The photo has no GPS position.") }));

                            col.Item().Text(L.X("Checks")).SemiBold().FontSize(11);
                            col.Item().Table(t =>
                            {
                                t.ColumnsDefinition(cd =>
                                {
                                    cd.ConstantColumn(30);
                                    cd.RelativeColumn(2.2f);
                                    cd.ConstantColumn(52);
                                    cd.RelativeColumn(5);
                                });
                                t.Header(hd =>
                                {
                                    foreach (var title in new[] { "ID", "Check", "Result", "What it found" })
                                    {
                                        hd.Cell().BorderBottom(1).BorderColor(Colors.Grey.Medium).PaddingVertical(3).Text(L.X(title)).SemiBold();
                                    }
                                });
                                foreach (var ch in p.Checks)
                                {
                                    t.Cell().Element(Row).Text(L.X(ch.Id));
                                    t.Cell().Element(Row).Text(L.X(ch.Name));
                                    t.Cell().Element(Row).Background(ResultColour(ch.Outcome.Result)).PaddingHorizontal(3).Text(L.X(ch.ResultText)).SemiBold();
                                    t.Cell().Element(Row).Text(L.X(ch.Detail));
                                }
                            });

                            if (similar.Count > 0)
                            {
                                col.Item().Text(L.X("Files in the library that show the same picture")).SemiBold().FontSize(11);
                                foreach (var s in similar.Take(10))
                                {
                                    col.Item().Text(L.X($"{s.Photo.FileName}: {s.Percent} % alike, {ExcelExporter.VerdictText(s.Photo.Verdict)}, {s.Photo.FilePath}"));
                                }
                            }
                        });
                        page.Footer().Column(f =>
                        {
                            f.Item().Text(L.X("Checks look for evidence of editing. They cannot prove a photo is original, and GPS positions can be faked without a trace."))
                                .FontSize(7.5f).FontColor(Colors.Grey.Darken2);
                            f.Item().Row(r =>
                            {
                                r.RelativeItem().Text(L.X($"ROSA {AppPaths.Version}, {made.ToString("dd MMM yyyy, HH:mm", Rosa.Core.Text.L.ExportCulture)}"))
                                    .FontSize(7.5f).FontColor(Colors.Grey.Darken2);
                                r.AutoItem().Text(x =>
                                {
                                    x.DefaultTextStyle(s => s.FontSize(7.5f).FontColor(Colors.Grey.Darken2));
                                    x.Span(L.X("Page "));
                                    x.CurrentPageNumber();
                                    x.Span(L.X(" of "));
                                    x.TotalPages();
                                });
                            });
                        });
                    });
                }
            }).GeneratePdf(path);
        }
        finally
        {
            try
            {
                Directory.Delete(temp, recursive: true);
            }
            catch (IOException)
            {
                // temp files are cleaned by Windows later
            }
        }
    }

    private static IContainer Row(IContainer c) => c.BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).PaddingVertical(3);

    private static void Section(IContainer container, string title, IEnumerable<(string Key, string Value)> rows)
    {
        container.Column(c =>
        {
            c.Item().Text(L.X(title)).SemiBold().FontSize(11);
            c.Item().Table(t =>
            {
                t.ColumnsDefinition(cd =>
                {
                    cd.ConstantColumn(95);
                    cd.RelativeColumn();
                });
                foreach (var (k, v) in rows)
                {
                    t.Cell().PaddingVertical(1.5f).Text(L.X(k)).FontColor(Colors.Grey.Darken2);
                    t.Cell().PaddingVertical(1.5f).Text(L.X(v));
                }
            });
        });
    }

    private static string VerdictColour(Verdict v) => v switch
    {
        Verdict.NoEditSigns => "#DFF6DD",
        Verdict.EditSigns => "#FFF4CE",
        _ => "#EDEBE9",
    };

    private static string ResultColour(CheckResult r) => r switch
    {
        CheckResult.Pass => "#DFF6DD",
        CheckResult.Warn => "#FFF4CE",
        CheckResult.Fail => "#FDE7E9",
        _ => "#FFFFFF",
    };

    private static (string? Preview, string? Ela) Images(PhotoItemViewModel p, string temp)
    {
        string? preview = Path.Combine(temp, p.Sha256 + "-p.jpg");
        if (!File.Exists(p.FilePath) || ThumbnailRenderer.Render(p.FilePath, preview, 900) != null)
        {
            preview = null;
        }

        string? ela = null;
        if (preview != null && p.IsJpeg)
        {
            ela = Path.Combine(temp, p.Sha256 + "-e.jpg");
            if (MagickPixelAnalyzer.RenderEla(p.FilePath, ela) != null || !File.Exists(ela))
            {
                ela = null;
            }
        }

        return (preview, ela);
    }
}
