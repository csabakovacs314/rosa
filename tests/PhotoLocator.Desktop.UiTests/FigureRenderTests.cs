using PhotoLocator.Core.Figures;
using PhotoLocator.Desktop.Figures;

namespace PhotoLocator.Desktop.UiTests;

public class FigureRenderTests
{
    internal static List<StudyRecord> CorkRecords() => new()
    {
        new() { Id = 1, Group = "Reynoutria japonica", Latitude = 51.8510, Longitude = -8.2940, Date = new DateTime(2024, 6, 12), Source = "Photo: IMG_2041.jpg" },
        new() { Id = 2, Group = "Reynoutria japonica", Latitude = 51.8630, Longitude = -8.3110, Date = new DateTime(2025, 7, 3), Source = "Photo: IMG_2042.jpg" },
        new() { Id = 3, Group = "Reynoutria japonica", Latitude = 51.8960, Longitude = -8.4120, Date = new DateTime(2025, 8, 1), Source = "Table: knotweed.xlsx" },
        new() { Id = 4, Group = "Reynoutria japonica", Latitude = 51.7060, Longitude = -8.5220, Date = new DateTime(2026, 6, 14), Source = "Photo: IMG_2057.jpg" },
        new() { Id = 5, Group = "Impatiens glandulifera", Latitude = 51.9010, Longitude = -8.4700, Date = new DateTime(2024, 7, 20), Source = "Map" },
        new() { Id = 6, Group = "Impatiens glandulifera", Latitude = 51.9300, Longitude = -8.5600, Date = new DateTime(2025, 7, 22), Source = "Map" },
        new() { Id = 7, Group = "Impatiens glandulifera", Latitude = 51.9500, Longitude = -8.6500, Date = new DateTime(2026, 7, 2), Source = "Map" },
        new() { Id = 8, Group = "Heracleum mantegazzianum", Latitude = 51.8800, Longitude = -8.2000, Date = new DateTime(2025, 6, 1), Source = "Map" },
        new() { Id = 9, Group = "Heracleum mantegazzianum", Latitude = 51.9530, Longitude = -7.8500, Date = new DateTime(2026, 6, 5), Source = "Map" },
    };

    internal static List<GroupStyle> CorkGroups() => new()
    {
        GroupDefaults.For("Reynoutria japonica", 0),
        GroupDefaults.For("Impatiens glandulifera", 1),
        GroupDefaults.For("Heracleum mantegazzianum", 2),
    };

    internal static FigureInput Input(FigureSpec spec)
    {
        var pts = FigureData.Points(CorkRecords(), spec, CorkGroups());
        return new FigureInput { Spec = spec, Points = pts, Groups = CorkGroups() };
    }

    internal static FigureSpec CorkSpec()
    {
        var spec = new FigureSpec { AutoArea = false };
        var (lat, lon, w) = FigureData.FitArea(CorkRecords().Select(r => (r.Latitude, r.Longitude)).ToList(), 11 / 16.0);
        (spec.CentreLat, spec.CentreLon, spec.WidthKm) = (lat, lon, w);
        return spec;
    }

    [Fact]
    public void Png_pdf_and_svg_at_the_right_size()
    {
        TileFetcher.Shared.Offline = true;
        var spec = CorkSpec();
        spec.Numbers = true;
        spec.Grid = true;
        var png = FigureRenderer.Png(Input(spec), out var layout);
        File.WriteAllBytes(Path.Combine(Ui.OutDir, "70-figure-plain.png"), png);
        using (var bmp = SkiaSharp.SKBitmap.Decode(png))
        {
            Assert.Equal(1890, bmp.Width);  // 16 cm at 300 dpi
            Assert.Equal(1299, bmp.Height); // 11 cm
        }

        Assert.Contains("pHYs", System.Text.Encoding.ASCII.GetString(png, 0, 64));
        Assert.Equal(9, layout.Markers.Count);
        Assert.True(layout.Items.ContainsKey("legend") && layout.Items.ContainsKey("scale") && layout.Items.ContainsKey("inset"));

        using var pdf = new MemoryStream();
        FigureRenderer.Pdf(Input(spec), pdf, "Figure 1");
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf.ToArray(), 0, 4));
        File.WriteAllBytes(Path.Combine(Ui.OutDir, "70-figure-plain.pdf"), pdf.ToArray());
        using var svg = new MemoryStream();
        FigureRenderer.Svg(Input(spec), svg);
        var text = System.Text.Encoding.UTF8.GetString(svg.ToArray());
        Assert.Contains("<svg", text);

        // Ireland-wide, black and white, by year
        var all = CorkSpec();
        all.CentreLat = 53.4;
        all.CentreLon = -8.0;
        all.WidthKm = 420;
        all.HeightCm = 16;
        all.BlackAndWhite = true;
        File.WriteAllBytes(Path.Combine(Ui.OutDir, "71-figure-ireland-bw.png"), FigureRenderer.Png(Input(all), out _));
        var years = CorkSpec();
        years.Panels = SmallMultiples.ByYear;
        years.GridSquareKm = 10;
        File.WriteAllBytes(Path.Combine(Ui.OutDir, "72-figure-years.png"), FigureRenderer.Png(Input(years), out var yl));
        Assert.Equal(3, yl.Panels.Count);
    }
}
