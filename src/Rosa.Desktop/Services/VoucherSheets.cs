using Rosa.Core.Text;
using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Rosa.Core.Figures;
using Rosa.Core.Models;
using Rosa.Core.Places;
using Rosa.Core.Species;
using Rosa.Desktop.Figures;
using Rosa.Desktop.ViewModels;

namespace Rosa.Desktop.Services;

/// <summary>One record for a voucher sheet: the point as on the figure, its photo if it has one, and what ROSA knows about it.</summary>
public sealed class VoucherItem
{
    public required FigurePoint Point { get; init; }
    public PhotoItemViewModel? Photo { get; init; }
    public NameCheck? Check { get; init; }

    /// <summary>"Invasive (EU list, GRIIS)" for the place of the record; empty when not listed.</summary>
    public string Listed { get; init; } = "";

    /// <summary>"3.2 km", "none within 10 km" or empty when published records were not fetched.</summary>
    public string NearestKnown { get; init; } = "";

    public bool Italic { get; init; }
}

/// <summary>
/// 0.14.0: voucher sheets, one A4 page per record: the photo, where and when, who recorded and identified it, and for
/// photo records the file's fingerprint (SHA-256) and the result of the photo checks. A paper trail for a record,
/// like a herbarium label for a specimen.
/// </summary>
public static class VoucherSheets
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    static VoucherSheets()
    {
        // fonts and the licence are registered by the photo report
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(PdfReport).TypeHandle);
    }

    public static async Task WriteAsync(string path, string studyName, IReadOnlyList<VoucherItem> items, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var temp = Path.Combine(Path.GetTempPath(), "Rosa-vouchers-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            // pictures and maps first (map tiles may need the network), then the document in one go.
            // Street maps only for a modest number of sheets: OpenStreetMap's tile servers are for light use.
            var street = items.Count <= StreetMapLimit;
            var pictures = new List<(string? Photo, byte[] Map)>();
            for (var i = 0; i < items.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report($"Voucher sheet {i + 1} of {items.Count}");
                var it = items[i];
                string? photo = null;
                if (it.Photo is { } p && File.Exists(p.FilePath))
                {
                    photo = Path.Combine(temp, i.ToString(Inv) + ".jpg");
                    var file = photo;
                    if (await Task.Run(() => ThumbnailRenderer.Render(p.FilePath, file, 1400), ct).ConfigureAwait(false) != null)
                    {
                        photo = null;
                    }
                }

                pictures.Add((photo, await MapAsync(it.Point, street, ct).ConfigureAwait(false)));
            }

            var made = DateTime.Now;
            await Task.Run(() => Document.Create(doc =>
            {
                for (var i = 0; i < items.Count; i++)
                {
                    var it = items[i];
                    var (photo, map) = pictures[i];
                    doc.Page(page =>
                    {
                        page.Size(PageSizes.A4);
                        page.Margin(16, Unit.Millimetre);
                        page.DefaultTextStyle(t => t.FontFamily("Lato").FontSize(9.5f).FontColor(Colors.Black));
                        page.Header().Column(h =>
                        {
                            h.Item().Text(L.X($"Voucher sheet · {studyName} · record {it.Point.Number}")).FontSize(9).FontColor(Colors.Grey.Darken2);
                            h.Item().Text(t =>
                            {
                                var name = t.Span(L.X(it.Point.Group)).FontSize(18).SemiBold();
                                if (it.Italic)
                                {
                                    name.Italic();
                                }
                            });
                        });
                        page.Content().PaddingVertical(8).Column(col =>
                        {
                            col.Spacing(9);
                            col.Item().Row(row =>
                            {
                                row.Spacing(10);
                                row.RelativeItem(3).Column(c =>
                                {
                                    if (photo != null)
                                    {
                                        c.Item().Height(92, Unit.Millimetre).AlignCenter().AlignMiddle().Image(photo).FitArea();
                                        c.Item().Text(L.X(it.Photo!.FileName)).FontSize(8).FontColor(Colors.Grey.Darken2);
                                    }
                                    else
                                    {
                                        c.Item().Height(92, Unit.Millimetre).Background("#F3F2F1").AlignCenter().AlignMiddle().PaddingHorizontal(16)
                                            .Text(L.X(it.Photo != null ? "The photo file could not be opened." : "No photo: this record came from " + Came(it.Point) + "."))
                                            .FontColor(Colors.Grey.Darken3);
                                    }
                                });
                                row.RelativeItem(2).Column(c =>
                                {
                                    c.Item().Height(92, Unit.Millimetre).AlignCenter().AlignMiddle().Image(map).FitArea();
                                    c.Item().Text(L.X("Where the record is (red dot)")).FontSize(8).FontColor(Colors.Grey.Darken2);
                                });
                            });

                            var record = new List<(string, string)> { ("Recorded as", it.Point.Group) };
                            if (it.Check?.Accepted is { } acc)
                            {
                                record.Add(("Accepted name", acc.WithAuthor + (acc.Family != null ? $" ({acc.Family})" : "")));
                            }
                            else if (it.Check?.Match == NameMatch.NotFound)
                            {
                                record.Add(("Accepted name", "The name is not in the plant list (GBIF Backbone)."));
                            }

                            if (it.Listed.Length > 0)
                            {
                                record.Add(("Listed as", it.Listed));
                            }

                            record.Add(("Date", it.Point.Date?.ToString("d MMMM yyyy", Rosa.Core.Text.L.ExportCulture) ?? "Not recorded"));
                            record.Add(("Found", SiteStatusText.Name(it.Point.Status) + (it.Point.Visits > 1 ? $" (stand {it.Point.Site}, visit {it.Point.Visit} of {it.Point.Visits})" : "")));
                            Add(record, "Abundance", it.Point.Abundance);
                            Add(record, "Habitat", it.Point.Habitat);
                            Add(record, "Recorder", it.Point.Recorder);
                            Add(record, "Determiner", it.Point.Determiner);
                            if (it.Photo?.Record is { SpeciesSource: SpeciesSource.PlantNet } pr)
                            {
                                record.Add(("Identification", "Started from a Pl@ntNet suggestion" +
                                    (pr.SpeciesScore is { } sc ? string.Create(Inv, $" ({sc * 100:0} %)") : "") + ", accepted by the user."));
                            }

                            Add(record, "Note", it.Point.Note);
                            col.Item().Element(c => Section(c, "Record", record));

                            var where = new List<(string, string)>
                            {
                                ("Coordinates", string.Create(Inv, $"{it.Point.Latitude:0.000000}, {it.Point.Longitude:0.000000} (WGS84)")),
                            };
                            Add(where, "Grid reference", it.Point.OriginalPosition ?? GridRef.Format(it.Point.Latitude, it.Point.Longitude, 8));
                            Add(where, "Nearest place", PlaceIndex.Shared.Nearest(it.Point.Latitude, it.Point.Longitude)?.Display);
                            if (it.Point.UncertaintyM is { } u)
                            {
                                where.Add(("Uncertainty", string.Create(Inv, $"about {Math.Round(u):0} m")));
                            }

                            where.Add(("Position from", Came(it.Point)));
                            if (it.NearestKnown.Length > 0)
                            {
                                where.Add(("Nearest published record", it.NearestKnown + " (same species, GBIF)"));
                            }

                            col.Item().Element(c => Section(c, "Position", where));

                            if (it.Photo is { } ph)
                            {
                                col.Item().Element(c => Section(c, "Photo file", new[]
                                {
                                    ("File", ph.FileName),
                                    ("SHA-256", ph.Sha256),
                                    ("Taken", ph.TakenLongText),
                                    ("Camera", ph.CameraText),
                                    ("Photo checks", ph.VerdictText + ". " + ph.VerdictSummary),
                                }));
                            }
                        });
                        page.Footer().Column(f =>
                        {
                            f.Item().Text(L.X("The photo checks look for signs of editing. They cannot prove a photo is original, and GPS positions can be changed without a trace. " +
                                          "The SHA-256 value identifies this exact file: any change to the file gives another value."))
                                .FontSize(7.5f).FontColor(Colors.Grey.Darken2);
                            f.Item().Row(r =>
                            {
                                r.RelativeItem().Text(L.X($"ROSA {AppPaths.Version}, {made.ToString("dd MMM yyyy, HH:mm", Rosa.Core.Text.L.ExportCulture)}")).FontSize(7.5f).FontColor(Colors.Grey.Darken2);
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
            }).GeneratePdf(path + ".tmp"), ct).ConfigureAwait(false);
            File.Move(path + ".tmp", path, overwrite: true);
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

    private static void Add(List<(string, string)> rows, string key, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            rows.Add((key, value));
        }
    }

    private static string Came(FigurePoint p) =>
        p.Source.StartsWith("Photo", StringComparison.Ordinal) ? "the GPS position stored in the photo"
        : p.Source.StartsWith("Sent photo", StringComparison.Ordinal) ? "a photo sent by a colleague" + p.Source["Sent photo".Length..]
        : p.Source.StartsWith("Table", StringComparison.Ordinal) ? "a table (" + p.Source["Table:".Length..].Trim() + ")"
        : "a point placed on the map by hand";

    /// <summary>Up to this many sheets get a street map each; longer sets use the built-in map.</summary>
    public const int StreetMapLimit = 60;

    /// <summary>A street map 3 km across around the record; the plain offline map (200 km across) without internet or for long sets.</summary>
    private static async Task<byte[]> MapAsync(FigurePoint p, bool useStreet, CancellationToken ct)
    {
        FigureInput Input(BaseMapKind kind, double km) => new()
        {
            Spec = new FigureSpec
            {
                WidthCm = 7, HeightCm = 9.2, CentreLat = p.Latitude, CentreLon = p.Longitude, WidthKm = km, AutoArea = false, BaseMap = kind,
                Legend = false, ScaleBar = false, NorthArrow = false, Inset = false, Frame = true, PlaceLabels = kind == BaseMapKind.Plain, MarkerSizePt = 8, FontSizePt = 7,
            },
            Groups = Array.Empty<GroupStyle>(), Locator = true, LocatorAccuracyM = p.UncertaintyM,
            Points = new[] { new FigurePoint(1, "", p.Latitude, p.Longitude, null, null, "", null, null, p.RecordId) },
        };
        var street = Input(BaseMapKind.Street, 3);
        var missing = useStreet ? await PreviewEngine.EnsureTilesAsync(street, ct).ConfigureAwait(false) : 1;
        var input = missing > 0 ? Input(BaseMapKind.Plain, 200) : street;
        return await Task.Run(() =>
        {
            var (bmp, _) = FigureRenderer.Raster(input, 3f);
            using (bmp)
            using (var img = SkiaSharp.SKImage.FromBitmap(bmp))
            using (var data = img.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100))
            {
                return data.ToArray();
            }
        }, ct).ConfigureAwait(false);
    }

    private static void Section(IContainer container, string title, IEnumerable<(string Key, string Value)> rows)
    {
        container.Column(c =>
        {
            c.Item().Text(L.X(title)).SemiBold().FontSize(11);
            c.Item().Table(t =>
            {
                t.ColumnsDefinition(cd =>
                {
                    cd.ConstantColumn(118);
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
}
