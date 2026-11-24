using System.Globalization;
using ClosedXML.Excel;
using Rosa.Core.Figures;
using Rosa.Core.Storage;

namespace Rosa.Core.Tests;

public class GridTests
{
    [Fact]
    public void Ordnance_Survey_worked_example_without_the_datum_shift()
    {
        // OS "A guide to coordinate systems in Great Britain", annex C: E 651409.903, N 313177.270 = 52°39'27.2531"N 1°43'4.5177"E (OSGB36)
        var airy = GridSystem.British with { Shift = null };
        var (lat, lon) = airy.ToWgs84(651409.903, 313177.270);
        Assert.Equal(52 + 39 / 60.0 + 27.2531 / 3600, lat, 6);
        Assert.Equal(1 + 43 / 60.0 + 4.5177 / 3600, lon, 6);
        var (e, n) = airy.FromWgs84(lat, lon);
        Assert.Equal(651409.903, e, 1);
        Assert.Equal(313177.270, n, 1);
    }

    [Fact]
    public void Grid_references_land_in_the_right_place()
    {
        var dublin = GridRef.Parse("O 15 34")!;
        Assert.InRange(dublin.Latitude, 53.33, 53.37);
        Assert.InRange(dublin.Longitude, -6.29, -6.23);
        Assert.Equal(1000, dublin.SquareM);
        Assert.Same(GridSystem.Irish, dublin.System);

        var london = GridRef.Parse("TQ 30 80")!; // Trafalgar Square is in this square
        Assert.InRange(london.Latitude, 51.50, 51.52);
        Assert.InRange(london.Longitude, -0.14, -0.11);

        var cork10 = GridRef.Parse("W67")!;
        Assert.Equal(10000, cork10.SquareM);
        var tetrad = GridRef.Parse("W76K")!;
        Assert.Equal(2000, tetrad.SquareM);
        Assert.Equal(175000, tetrad.Easting);
        Assert.Equal(61000, tetrad.Northing);

        Assert.NotNull(GridRef.Parse("w 7570 6870"));
        Assert.NotNull(GridRef.Parse("W75706870"));
        Assert.Null(GridRef.Parse("W 757 68"));
        Assert.Null(GridRef.Parse("Cork harbour"));
        Assert.Null(GridRef.Parse("I 12 34"));
    }

    [Theory]
    [InlineData(51.8985, -8.4756, "W")]   // Cork
    [InlineData(53.3498, -6.2603, "O")]   // Dublin
    [InlineData(53.2707, -9.0568, "M")]   // Galway
    [InlineData(54.5973, -5.9301, "J")]   // Belfast, Irish Grid too
    [InlineData(51.5080, -0.1281, "TQ")]  // London
    [InlineData(55.9533, -3.1883, "NT")]  // Edinburgh
    public void Format_and_parse_round_trip(double lat, double lon, string letters)
    {
        var text = GridRef.Format(lat, lon)!;
        Assert.StartsWith(letters + " ", text);
        var back = GridRef.Parse(text)!;
        Assert.InRange(Rosa.Core.Places.PlaceIndex.DistanceKm(lat, lon, back.Latitude, back.Longitude), 0, 0.005);
    }

    [Fact]
    public void Itm_and_irish_grid_agree()
    {
        // the Spire, Dublin: ITM 715830 734697
        var (lat, lon) = GridSystem.Itm.ToWgs84(715830, 734697);
        Assert.Equal(53.3498, lat, 2);
        Assert.Equal(-6.2603, lon, 2);
        var (e, n) = GridSystem.Irish.FromWgs84(lat, lon);
        var (lat2, lon2) = GridSystem.Irish.ToWgs84(e, n);
        Assert.InRange(Rosa.Core.Places.PlaceIndex.DistanceKm(lat, lon, lat2, lon2), 0, 0.002);
        Assert.Null(GridRef.Format(48.85, 2.35)); // Paris has no national grid here
    }

    [Fact]
    public void Grid_squares_have_the_right_size()
    {
        var (key, corners) = GridRef.Square(51.8985, -8.4756, 10, 51.9);
        Assert.StartsWith("Irish Grid:", key);
        var w = Rosa.Core.Places.PlaceIndex.DistanceKm(corners[0].Lat, corners[0].Lon, corners[1].Lat, corners[1].Lon);
        Assert.InRange(w, 9.9, 10.1);
        Assert.Equal(key, GridRef.Square(51.8990, -8.4750, 10, 51.9).Key);
        var (fr, _) = GridRef.Square(48.85, 2.35, 10, 48.85);
        Assert.StartsWith("deg:", fr);
    }
}

public class TableImportTests
{
    [Fact]
    public void Degrees_in_any_common_form()
    {
        Assert.Equal(51.706, TableImport.ParseDegrees("51.706", true)!.Value, 6);
        Assert.Equal(51.706, TableImport.ParseDegrees("51,706", true)!.Value, 6);
        Assert.Equal(-8.522, TableImport.ParseDegrees("8.522W", false)!.Value, 6);
        Assert.Equal(51 + 42 / 60.0 + 21.6 / 3600, TableImport.ParseDegrees("51°42'21.6\"N", true)!.Value, 6);
        Assert.Equal(-(8 + 31 / 60.0 + 19.2 / 3600), TableImport.ParseDegrees("8 31 19.2 W", false)!.Value, 6);
        Assert.Equal(51 + 42.36 / 60, TableImport.ParseDegrees("N51 42.36", true)!.Value, 6);
        Assert.Null(TableImport.ParseDegrees("95", true));
        Assert.Null(TableImport.ParseDegrees("near the pier", true));
    }

    [Fact]
    public void Dates_day_first()
    {
        Assert.Equal(new DateTime(2025, 7, 3), TableImport.ParseDate("03/07/2025"));
        Assert.Equal(new DateTime(2025, 7, 3), TableImport.ParseDate("2025-07-03"));
        Assert.Equal(new DateTime(2024, 1, 1), TableImport.ParseDate("2024"));
        Assert.Equal(new DateTime(2026, 6, 14), TableImport.ParseDate("14 Jun 2026"));
        Assert.Null(TableImport.ParseDate("summer"));
    }

    [Fact]
    public void Csv_with_semicolons_and_grid_references()
    {
        var t = TableImport.FromText("records.csv", "Species;Grid ref;Date;Site\nReynoutria japonica;W 7570 6870;12/06/2024;Pier\n\"Impatiens glandulifera\";W76K;2025;\"River bank; east\"\nHeracleum mantegazzianum;nowhere;;\n");
        var map = t.Guess();
        Assert.Equal(0, map.Group);
        Assert.Equal(1, map.GridRef);
        Assert.Equal(2, map.Date);
        Assert.Equal(3, map.Note);
        var rows = t.Read(map);
        Assert.Equal(3, rows.Count);
        Assert.Equal("Reynoutria japonica", rows[0].Group);
        Assert.NotNull(rows[0].Latitude);
        Assert.Equal("W 7570 6870", rows[0].OriginalPosition);
        Assert.Equal("River bank; east", rows[1].Note);
        Assert.Equal(2000 / Math.Sqrt(2), rows[1].UncertaintyM!.Value, 1);
        Assert.Null(rows[2].Latitude);
        Assert.Contains("grid reference", rows[2].Problem);
        Assert.Equal(4, rows[2].RowNumber);
    }

    [Fact]
    public void Excel_with_itm_columns()
    {
        var path = Samples.TempFile(".xlsx");
        using (var wb = new XLWorkbook())
        {
            var ws = wb.AddWorksheet("Records");
            ws.Cell(1, 1).Value = "Taxon";
            ws.Cell(1, 2).Value = "Easting";
            ws.Cell(1, 3).Value = "Northing";
            ws.Cell(1, 4).Value = "Date";
            ws.Cell(2, 1).Value = "Fallopia japonica";
            ws.Cell(2, 2).Value = 715830;
            ws.Cell(2, 3).Value = 734697;
            ws.Cell(2, 4).Value = new DateTime(2025, 5, 2);
            wb.SaveAs(path);
        }

        var t = TableImport.Load(path);
        var map = t.Guess();
        var row = Assert.Single(t.Read(map));
        Assert.Equal(53.3498, row.Latitude!.Value, 2);
        Assert.Equal(new DateTime(2025, 5, 2), row.Date);
        Assert.StartsWith("ITM", row.OriginalPosition);
    }

    [Fact]
    public void Lat_lon_columns()
    {
        var t = TableImport.FromText("x.csv", "name,lat,long,notes\nKnotweed,51.85,-8.29,by the road\n");
        var row = Assert.Single(t.Read(t.Guess()));
        Assert.Equal(51.85, row.Latitude);
        Assert.Equal(-8.29, row.Longitude);
        Assert.Equal("by the road", row.Note);
    }
}

public class FigureDataTests
{
    private static List<StudyRecord> Records() => new()
    {
        new() { Id = 1, Group = "Impatiens glandulifera", Latitude = 51.85, Longitude = -8.29, Date = new DateTime(2025, 7, 1) },
        new() { Id = 2, Group = "Reynoutria japonica", Latitude = 51.86, Longitude = -8.31, Date = new DateTime(2024, 6, 12) },
        new() { Id = 3, Group = "Reynoutria japonica", Latitude = 51.70, Longitude = -8.52, Date = new DateTime(2026, 6, 14) },
        new() { Id = 4, Group = "Heracleum mantegazzianum", Latitude = 51.90, Longitude = -8.47, Date = null },
        new() { Id = 5, Group = "Reynoutria japonica", Latitude = 51.861, Longitude = -8.311, Date = new DateTime(2025, 6, 12), Visible = false },
    };

    private static List<GroupStyle> Groups() => new()
    {
        GroupDefaults.For("Reynoutria japonica", 0),
        GroupDefaults.For("Impatiens glandulifera", 1),
        GroupDefaults.For("Heracleum mantegazzianum", 2),
    };

    [Fact]
    public void Numbered_by_group_then_date_hidden_ones_left_out()
    {
        var pts = FigureData.Points(Records(), new FigureSpec(), Groups());
        Assert.Equal(new long[] { 2, 3, 1, 4 }, pts.Select(p => p.RecordId));
        Assert.Equal(new[] { 1, 2, 3, 4 }, pts.Select(p => p.Number));

        var spec = new FigureSpec { HiddenGroups = { "heracleum mantegazzianum" }, FromYear = 2025 };
        Assert.Equal(new long[] { 3, 1 }, FigureData.Points(Records(), spec, Groups()).Select(p => p.RecordId));
    }

    [Fact]
    public void Panels_by_year_are_cumulative_and_squares_merge_records()
    {
        var spec = new FigureSpec { Panels = SmallMultiples.ByYear, GridSquareKm = 10 };
        var pts = FigureData.Points(Records(), spec, Groups());
        var panels = FigureData.Panels(pts, spec);
        Assert.Equal(new[] { "2024", "2025", "2026" }, panels.Select(p => p.Label));
        Assert.Equal(new[] { 1, 2, 3 }, panels.Select(p => p.Points.Count));
        var byGroup = FigureData.Panels(pts, new FigureSpec { Panels = SmallMultiples.ByGroup });
        Assert.Equal(3, byGroup.Count);

        var close = new List<FigurePoint>
        {
            new(1, "A", 51.8500, -8.2900, null, null, "Map", null, null, 1),
            new(2, "A", 51.8501, -8.2901, null, null, "Map", null, null, 2),
            new(3, "B", 51.8501, -8.2901, null, null, "Map", null, null, 3),
        };
        var sq = FigureData.Squares(close, new FigureSpec { GridSquareKm = 10, CentreLat = 51.85 });
        Assert.Equal(2, sq.Count);
        Assert.Equal(2, sq.Single(s => s.Group == "A").Records);
    }

    [Fact]
    public void Blur_moves_points_to_the_square_centre()
    {
        var (lat, lon) = FigureData.Blur(51.8985, -8.4756, 10);
        var (lat2, lon2) = FigureData.Blur(51.8990, -8.4750, 10);
        Assert.Equal(lat, lat2, 9);
        Assert.Equal(lon, lon2, 9);
        Assert.InRange(Rosa.Core.Places.PlaceIndex.DistanceKm(51.8985, -8.4756, lat, lon), 0, 7.1);
    }

    [Theory]
    [InlineData(60, 10)]
    [InlineData(450, 100)]
    [InlineData(25, 5)]
    [InlineData(9, 2)]
    [InlineData(1.5, 0.2)]
    public void Scale_bar_lengths_are_round(double width, double expected) =>
        Assert.Equal(expected, FigureData.NiceDistanceKm(width), 6);

    [Fact]
    public void Area_fits_the_records()
    {
        var (lat, lon, w) = FigureData.FitArea(new[] { (51.70, -8.52), (51.90, -8.29) }, 11 / 16.0);
        Assert.InRange(lat, 51.79, 51.81);
        Assert.InRange(lon, -8.41, -8.40);
        Assert.InRange(w, 30, 60);
    }

    [Fact]
    public void Darwin_core_and_caption()
    {
        var pts = FigureData.Points(Records(), new FigureSpec(), Groups());
        var csv = DarwinCore.Csv(pts, "Cork Harbour");
        var lines = csv.Trim().Split('\n');
        Assert.Equal(5, lines.Length);
        Assert.StartsWith("occurrenceID,basisOfRecord,scientificName,acceptedNameUsage,taxonID,family,eventDate,decimalLatitude", lines[0]);
        // without the species list the name columns stay empty; the country comes from the nearest town
        Assert.Contains("Cork Harbour-1,HumanObservation,Reynoutria japonica,,,,2024-06-12,51.86,-8.31,WGS84", lines[1]);
        Assert.Contains(",IE,", lines[1]);
        var caption = FigureData.DefaultCaption(pts, new FigureSpec(), "Base map: Natural Earth.");
        Assert.Equal("Records of 3 species, 2024 to 2026 (n = 4). Base map: Natural Earth.", caption);
        Assert.True(GroupStyle.LooksScientific("Reynoutria japonica"));
        Assert.False(GroupStyle.LooksScientific("Japanese knotweed"));
        Assert.False(GroupStyle.LooksScientific("Knotweed"));
        Assert.False(GroupStyle.LooksScientific("Himalayan balsam"));
        Assert.False(GroupStyle.LooksScientific("Giant hogweed"));
        Assert.True(GroupStyle.LooksScientific("Sciurus carolinensis"));
    }

    [Fact]
    public void Base_map_loads_and_has_ireland()
    {
        var b = BaseMapData.Shared;
        Assert.True(b.Land.Count > 1000);
        Assert.Contains(b.Land.Concat(b.Islands), f => f.Intersects(-8.6, 51.7, -8.2, 51.9));
        Assert.True(b.Rivers.Count > 1000);
        Assert.True(b.Borders.Count > 1000);
    }
}

public class StudyStorageTests
{
    [Fact]
    public void Studies_records_groups_and_figures_are_kept()
    {
        var repo = new PhotoRepository(Samples.TempFile(".db"));
        var study = repo.DefaultStudy();
        Assert.Equal("My figures", study.Name);
        Assert.Equal(study.Id, repo.DefaultStudy().Id);
        var recs = new List<StudyRecord>
        {
            new() { StudyId = study.Id, Group = "Reynoutria japonica", Latitude = 51.85, Longitude = -8.29, Date = new DateTime(2025, 7, 1), Source = "Table: x.csv", OriginalPosition = "W 75 68" },
            new() { StudyId = study.Id, Group = "Impatiens glandulifera", Latitude = 51.7, Longitude = -8.5, Source = "Map" },
        };
        repo.SaveRecords(recs);
        Assert.All(recs, r => Assert.True(r.Id > 0));
        var styles = repo.EnsureGroupStyles(study.Id);
        Assert.Equal(2, styles.Count);
        Assert.NotEqual(styles[0].Shape, styles[1].Shape);
        styles[0].Shape = MarkerShape.Star;
        styles[0].Colour = "#123456";
        repo.SaveGroupStyle(study.Id, styles[0]);
        Assert.Equal(MarkerShape.Star, repo.GetGroupStyles(study.Id).First(g => g.Name == styles[0].Name).Shape);

        var fig = new Figure { StudyId = study.Id, Name = "Figure 1", Spec = new FigureSpec { WidthKm = 33, Panels = SmallMultiples.ByYear, HiddenGroups = { "x" } } };
        repo.SaveFigure(fig);
        var back = Assert.Single(repo.GetFigures(study.Id));
        Assert.Equal(33, back.Spec.WidthKm);
        Assert.Equal(SmallMultiples.ByYear, back.Spec.Panels);
        Assert.Equal("x", Assert.Single(back.Spec.HiddenGroups));

        recs[1].Visible = false;
        repo.SaveRecords(new[] { recs[1] });
        Assert.False(repo.GetRecords(study.Id).Single(r => r.Id == recs[1].Id).Visible);
        Assert.Equal(new DateTime(2025, 7, 1), repo.GetRecords(study.Id).Single(r => r.Id == recs[0].Id).Date);

        // send to a colleague and open it there
        var file = Samples.TempFile(StudyFile.Extension);
        StudyFile.Write(file, study, repo.GetGroupStyles(study.Id), repo.GetRecords(study.Id), repo.GetFigures(study.Id));
        var other = new PhotoRepository(Samples.TempFile(".db"));
        var imported = StudyFile.Import(file, other);
        Assert.Equal("My figures", imported.Name);
        Assert.Equal(2, other.GetRecords(imported.Id).Count);
        Assert.Equal(MarkerShape.Star, other.GetGroupStyles(imported.Id).First(g => g.Name == styles[0].Name).Shape);
        Assert.Equal(33, Assert.Single(other.GetFigures(imported.Id)).Spec.WidthKm);
        Assert.Equal("My figures (2)", StudyFile.Import(file, other).Name);

        repo.DeleteStudy(study.Id);
        Assert.Empty(repo.GetRecords(study.Id));
        Assert.Empty(repo.GetFigures(study.Id));
    }
}
