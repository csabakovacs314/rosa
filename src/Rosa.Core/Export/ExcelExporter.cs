using ClosedXML.Excel;
using Rosa.Core.Models;
using Rosa.Core.Util;

namespace Rosa.Core.Export;

public sealed record ExcelExportOptions(bool IncludeLocation = true, bool IncludeChecks = true);

/// <summary>Writes photos to an .xlsx file with Photos, Checks and Summary sheets.</summary>
public sealed class ExcelExporter
{
    private const string DateFormat = "yyyy-mm-dd hh:mm:ss";

    public static string VerdictText(Verdict v) => v switch
    {
        Verdict.NoEditSigns => "No edit signs",
        Verdict.EditSigns => "Edit signs found",
        Verdict.Inconclusive => "Inconclusive",
        Verdict.MetadataRemoved => "Metadata removed",
        Verdict.ScreenshotOrGraphic => "Screenshot or graphic",
        _ => "Not checked",
    };

    public static string ResultText(CheckResult r) => r switch
    {
        CheckResult.Pass => "Passed",
        CheckResult.Warn => "Warning",
        CheckResult.Fail => "Failed",
        _ => "No data",
    };

    public static string SourceText(LocationSource s) => s switch
    {
        LocationSource.Exif => "GPS in photo (EXIF)",
        LocationSource.Xmp => "GPS in photo (XMP)",
        LocationSource.Gpx => "Matched from location history",
        LocationSource.Manual => "Placed by hand",
        LocationSource.NearbyPhoto => "From a photo taken at about the same time",
        LocationSource.Estimated => "Estimated from the picture (rough area)",
        _ => "No location",
    };

    public void Export(IReadOnlyList<PhotoRecord> photos, string path, ExcelExportOptions? options = null)
    {
        options ??= new ExcelExportOptions();
        using var wb = new XLWorkbook();
        WritePhotos(wb, photos, options);
        if (options.IncludeChecks)
        {
            WriteChecks(wb, photos);
        }

        WriteSummary(wb, photos, options);
        Rosa.Core.Export.ExcelText.Translate(wb);
        wb.SaveAs(path);
    }

    private static void WritePhotos(XLWorkbook wb, IReadOnlyList<PhotoRecord> photos, ExcelExportOptions o)
    {
        var ws = wb.Worksheets.Add("Photos");
        var headers = new List<string>
        {
            "File name", "Species", "Species set by", "Folder", "Taken (camera time)", "Time zone", "Camera make", "Camera model", "Lens",
            "Software",
        };
        if (o.IncludeLocation)
        {
            headers.AddRange(new[]
            {
                "Latitude", "Longitude", "Altitude (m)", "Accuracy (m)", "Direction (deg)", "GPS time (UTC)",
                "Location source", "Place (nearest town)", "Country", "Map link",
            });
        }

        headers.AddRange(new[]
        {
            "Check result", "Failed checks", "Warnings", "Reviewed", "Probable source", "Width", "Height", "File size (bytes)",
            "SHA-256", "Imported (UTC)",
        });

        for (var i = 0; i < headers.Count; i++)
        {
            ws.Cell(1, i + 1).Value = headers[i];
        }

        var row = 2;
        foreach (var p in photos)
        {
            var c = 1;
            ws.Cell(row, c++).Value = p.FileName;
            ws.Cell(row, c++).Value = p.Species ?? "";
            ws.Cell(row, c++).Value = SpeciesSourceText(p);
            ws.Cell(row, c++).Value = Path.GetDirectoryName(p.FilePath) ?? "";
            SetDate(ws.Cell(row, c++), p.TakenLocal);
            ws.Cell(row, c++).Value = p.TimeZoneOffset ?? "";
            ws.Cell(row, c++).Value = p.CameraMake ?? "";
            ws.Cell(row, c++).Value = p.CameraModel ?? "";
            ws.Cell(row, c++).Value = p.LensModel ?? "";
            ws.Cell(row, c++).Value = p.Software ?? "";
            if (o.IncludeLocation)
            {
                SetNumber(ws.Cell(row, c++), p.Latitude, "0.000000");
                SetNumber(ws.Cell(row, c++), p.Longitude, "0.000000");
                SetNumber(ws.Cell(row, c++), p.AltitudeM, "0.0");
                SetNumber(ws.Cell(row, c++), p.AccuracyM, "0.0");
                SetNumber(ws.Cell(row, c++), p.DirectionDeg, "0.0");
                SetDate(ws.Cell(row, c++), p.GpsTimeUtc);
                ws.Cell(row, c++).Value = SourceText(p.LocationSource);
                ws.Cell(row, c++).Value = p.Place ?? "";
                ws.Cell(row, c++).Value = p.CountryCode ?? "";
                var link = ws.Cell(row, c++);
                if (p.Latitude is { } lat && p.Longitude is { } lon)
                {
                    link.Value = "Open map";
                    link.SetHyperlink(new XLHyperlink(Geo.OpenStreetMapUrl(lat, lon)));
                }
            }

            ws.Cell(row, c++).Value = VerdictText(p.Verdict);
            ws.Cell(row, c++).Value = p.FailCount;
            ws.Cell(row, c++).Value = p.WarnCount;
            ws.Cell(row, c++).Value = p.Reviewed ? "Yes" : "No";
            ws.Cell(row, c++).Value = SourceClassifier.Text(p.Source);
            SetNumber(ws.Cell(row, c++), p.Width, "0");
            SetNumber(ws.Cell(row, c++), p.Height, "0");
            ws.Cell(row, c++).Value = p.FileSize;
            ws.Cell(row, c++).Value = p.Sha256;
            SetDate(ws.Cell(row, c), p.ImportedUtc);
            row++;
        }

        FinishSheet(ws, headers.Count, row - 1);
    }

    /// <summary>"You", "Pl@ntNet 87 %, accepted by you", "From a tag".</summary>
    public static string SpeciesSourceText(PhotoRecord p) => string.IsNullOrWhiteSpace(p.Species) ? "" : p.SpeciesSource switch
    {
        SpeciesSource.PlantNet => p.SpeciesScore is { } s
            ? $"Pl@ntNet {Math.Round(s * 100, MidpointRounding.AwayFromZero).ToString("0", System.Globalization.CultureInfo.InvariantCulture)} %, accepted by you"
            : "Pl@ntNet, accepted by you",
        SpeciesSource.Tag => "From a tag",
        _ => "You",
    };

    private static void WriteChecks(XLWorkbook wb, IReadOnlyList<PhotoRecord> photos)
    {
        var ws = wb.Worksheets.Add("Checks");
        string[] headers = { "File name", "Check ID", "Check", "Result", "Detail", "SHA-256" };
        for (var i = 0; i < headers.Length; i++)
        {
            ws.Cell(1, i + 1).Value = headers[i];
        }

        var row = 2;
        foreach (var p in photos)
        {
            foreach (var ch in p.Checks)
            {
                ws.Cell(row, 1).Value = p.FileName;
                ws.Cell(row, 2).Value = ch.CheckId;
                ws.Cell(row, 3).Value = ch.Name;
                ws.Cell(row, 4).Value = ResultText(ch.Result);
                ws.Cell(row, 5).Value = ch.Detail;
                ws.Cell(row, 6).Value = p.Sha256;
                row++;
            }
        }

        FinishSheet(ws, headers.Length, row - 1);
        ws.Column(5).Width = 90;
        ws.Column(5).Style.Alignment.WrapText = true;
    }

    private static void WriteSummary(XLWorkbook wb, IReadOnlyList<PhotoRecord> photos, ExcelExportOptions o)
    {
        var ws = wb.Worksheets.Add("Summary");
        var r = 1;
        ws.Cell(r, 1).Value = "ROSA export";
        ws.Cell(r, 1).Style.Font.Bold = true;
        ws.Cell(r, 1).Style.Font.FontSize = 14;
        r += 2;
        void Line(string label, XLCellValue value)
        {
            ws.Cell(r, 1).Value = label;
            ws.Cell(r, 2).Value = value;
            r++;
        }

        Line("Exported (UTC)", DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture));
        Line("Photos", photos.Count);
        Line("With location", photos.Count(p => p.HasLocation));
        Line("Without location", photos.Count(p => !p.HasLocation));
        Line("Location columns included", o.IncludeLocation ? "Yes" : "No (left out for privacy)");
        r++;
        ws.Cell(r, 1).Value = "Check result";
        ws.Cell(r, 2).Value = "Photos";
        ws.Range(r, 1, r, 2).Style.Font.Bold = true;
        r++;
        foreach (var v in new[] { Verdict.NoEditSigns, Verdict.EditSigns, Verdict.Inconclusive, Verdict.MetadataRemoved, Verdict.ScreenshotOrGraphic, Verdict.NotChecked })
        {
            Line(VerdictText(v), photos.Count(p => p.Verdict == v));
        }

        r++;
        ws.Cell(r, 1).Value = "Check results are evidence, not proof. No edit signs does not prove a photo is original.";
        ws.Cell(r, 1).Style.Font.Italic = true;
        ws.Column(1).Width = 34;
        ws.Column(2).Width = 28;
    }

    private static void FinishSheet(IXLWorksheet ws, int columns, int lastRow)
    {
        var header = ws.Range(1, 1, 1, columns);
        header.Style.Font.Bold = true;
        header.Style.Fill.BackgroundColor = XLColor.FromHtml("#E5EEF8");
        ws.SheetView.FreezeRows(1);
        ws.Range(1, 1, Math.Max(lastRow, 1), columns).SetAutoFilter();
        for (var i = 1; i <= columns; i++)
        {
            var col = ws.Column(i);
            col.AdjustToContents(1, Math.Min(Math.Max(lastRow, 1), 500));
            if (col.Width > 60)
            {
                col.Width = 60;
            }
        }
    }

    private static void SetDate(IXLCell cell, DateTime? value)
    {
        if (value is { } v)
        {
            cell.Value = DateTime.SpecifyKind(v, DateTimeKind.Unspecified);
            cell.Style.DateFormat.Format = DateFormat;
        }
    }

    private static void SetNumber(IXLCell cell, double? value, string format)
    {
        if (value is { } v)
        {
            cell.Value = v;
            cell.Style.NumberFormat.Format = format;
        }
    }

    private static void SetNumber(IXLCell cell, int? value, string format)
    {
        if (value is { } v)
        {
            cell.Value = v;
            cell.Style.NumberFormat.Format = format;
        }
    }
}
