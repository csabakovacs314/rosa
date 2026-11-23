using System.IO.Compression;
using Avalonia.Headless.XUnit;
using PhotoLocator.Core.Figures;
using PhotoLocator.Core.Import;
using PhotoLocator.Core.Storage;
using PhotoLocator.Desktop.Figures;
using PhotoLocator.Desktop.Services;
using PhotoLocator.Desktop.ViewModels;
using PhotoLocator.Desktop.Views;

namespace PhotoLocator.Desktop.UiTests;

/// <summary>Maps for papers: the studio, the study and the wizard, driven like a person would.</summary>
public class FiguresUiTests
{
    private const string Csv = """
        Species;Grid ref;Date;Site
        Reynoutria japonica;W 7570 6870;12/06/2024;Pier at Cobh
        Reynoutria japonica;W 7330 6990;03/07/2025;Rushbrooke
        Impatiens glandulifera;W 6720 7180;20/07/2024;River Lee, Lee Fields
        Impatiens glandulifera;W 6110 7470;22/07/2025;Inniscarra
        Heracleum mantegazzianum;W 8790 7090;01/06/2025;Midleton
        Heracleum mantegazzianum;somewhere;;
        """;

    private static async Task<(MainWindow W, MainViewModel Vm, PhotoRepository Repo)> Library(string layout = "Studio", double width = 1440)
    {
        TileFetcher.Shared.Offline = true; // tests never download map tiles
        PreviewEngine.Synchronous = true;
        var repo = new PhotoRepository(Ui.Temp(".db"));
        await new ImportService(repo, new MagickPixelAnalyzer()).ImportAsync(new[] { Ui.Samples });
        ThumbnailService.Shared = new ThumbnailService(Ui.Temp("-thumbs"));
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        var w = new MainWindow { Width = width, Height = 900 };
        var vm = new MainViewModel(repo, w);
        w.DataContext = vm;
        vm.Load();
        w.Show();
        w.ApplyLayout(width);
        vm.FigureLayoutIndex = Array.IndexOf(new[] { "Studio", "Wizard", "Study" }, layout);
        return (w, vm, repo);
    }

    private static PhotoItemViewModel Photo(MainViewModel vm, string name) => vm.AllPhotos.First(p => p.FileName == name);

    private static void Tag(MainViewModel vm, string tag, params string[] files)
    {
        vm.SetSelection(files.Select(f => Photo(vm, f)).ToList(), Photo(vm, files[0]));
        vm.NewTag = tag;
        vm.AddTagCommand.Execute(null);
    }

    private static string CsvFile()
    {
        var path = Ui.Temp(".csv");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, Csv);
        return path;
    }

    [AvaloniaFact]
    public async Task Figures_are_always_there_and_the_layout_is_easy_to_switch()
    {
        var (w, vm, _) = await Library("Studio");
        vm.Settings.FigureLayout = "Off"; // a setting kept from 0.9.0
        vm.Figures.LayoutChanged();
        Assert.Equal("Studio", vm.Figures.Layout);
        Assert.True(Avalonia.Controls.NameScopeExtensions.Find<Avalonia.Controls.Primitives.ToggleButton>(w, "FiguresTab")!.IsVisible);
        Assert.Equal(3, vm.FigureLayoutNames.Count);

        // the palette and Ctrl+Shift+1/2/3 open Figures in a layout
        vm.OpenFiguresInCommand.Execute("Study");
        Assert.True(vm.IsFiguresOpen);
        Assert.True(vm.Figures.IsStudy);
        Assert.Equal(2, vm.FigureLayoutIndex);
        vm.Figures.SetLayoutCommand.Execute("Studio");
        Assert.Equal(0, vm.FigureLayoutIndex);
        Ui.Pump(5);
        Ui.Shot(w, "79-figures-layout-switch.png");
        vm.CloseFiguresCommand.Execute(null);

        // the map in the details is there for everyone
        vm.SetSelection(new[] { Photo(vm, "phone_dublin.jpg") }, Photo(vm, "phone_dublin.jpg"));
        Assert.True(Ui.WaitFor(() => vm.DetailsMap != null, 20000));
        Assert.Equal("2 km across", vm.DetailsMapText);
        vm.DetailsMapZoomOutCommand.Execute(null);
        Assert.Equal("6 km across", vm.DetailsMapText);
        Ui.WaitFor(() => false, 1500);
        Ui.Shot(w, "80-details-map.png");
    }

    [AvaloniaFact]
    public async Task Add_photos_from_the_library_or_from_files_on_this_pc()
    {
        var (w, vm, _) = await Library("Studio");
        Tag(vm, "Reynoutria japonica", "phone_dublin.jpg", "phone_dublin_burst.jpg");
        vm.SetSelection(new[] { Photo(vm, "camera_no_gps.jpg") }, Photo(vm, "camera_no_gps.jpg"));
        vm.OpenFiguresCommand.Execute(null);
        var f = vm.Figures;
        var picker = f.Picker;

        // from the library: a tag filters, its name becomes the species
        f.ChooseFromLibraryCommand.Execute(null);
        Assert.True(picker.IsOpen);
        Assert.DoesNotContain(picker.Shown, i => !i.Photo.HasLocation);
        Assert.True(picker.Shown.Count >= 10);
        picker.TagFilter = "Reynoutria japonica";
        Assert.Equal(2, picker.Shown.Count);
        Assert.Equal("Reynoutria japonica", picker.Species);
        picker.ChooseAllShownCommand.Execute(null);
        Assert.Contains("1 without a location", picker.CountText); // camera_no_gps.jpg was selected in the library
        picker.OnlyWithLocation = false;
        picker.TagFilter = LibraryPickerViewModel.AnyTag;
        picker.SearchText = "camera_no_gps";
        Assert.Single(picker.Shown);
        picker.Shown[0].IsChosen = false;
        Assert.Equal("Add 2 photos", picker.AddText);
        picker.SearchText = "";
        Ui.Pump(10);
        Ui.Shot(w, "88-choose-from-library.png");
        picker.AddCommand.Execute(null);
        Assert.False(picker.IsOpen);
        Assert.Equal(2, f.Records.Count);
        Assert.Equal("Reynoutria japonica", Assert.Single(f.Groups).Name);

        // Space ticks the photo with the focus; Esc closes without adding
        f.ChooseFromLibraryCommand.Execute(null);
        picker.ClearChoiceCommand.Execute(null);
        picker.Focused = picker.Shown[0];
        picker.ToggleFocused();
        Assert.Equal(1, picker.ChosenCount);
        vm.EscapeCommand.Execute(null);
        Assert.False(picker.IsOpen);
        Assert.Equal(2, f.Records.Count);

        // from files on this PC: a new file goes into the library and onto the figure
        var dir = Ui.Temp("-pc");
        Directory.CreateDirectory(dir);
        var fresh = Path.Combine(dir, "knotweed_new.jpg");
        File.WriteAllBytes(fresh, File.ReadAllBytes(Path.Combine(Ui.Samples, "phone_dublin.jpg")).Concat(new byte[] { 0 }).ToArray());
        var before = vm.AllPhotos.Count;
        Assert.Equal(1, await f.AddFilesAsync(new[] { fresh }, "Fallopia japonica"));
        Assert.Equal(before + 1, vm.AllPhotos.Count);
        Assert.Equal(3, f.Records.Count);
        Assert.Contains(f.Groups, g => g.Name == "Fallopia japonica");

        // a copy of a library photo under another name is found by its content
        File.Copy(Path.Combine(Ui.Samples, "tz_no_offset_galway.jpg"), Path.Combine(dir, "galway copy.jpg"));
        Assert.Equal(1, await f.AddFilesAsync(new[] { dir }));
        Assert.Equal(before + 1, vm.AllPhotos.Count); // no second copy in the library
        Assert.Equal(4, f.Records.Count);
        Assert.Equal(0, await f.AddFilesAsync(new[] { dir }));
        Assert.Contains("on the figure already", vm.MessageDetail);

        // the wizard can switch layout and keeps what was chosen as a study
        f.SetLayoutCommand.Execute("Wizard");
        var wiz = f.Wizard;
        Assert.True(wiz.IsOpen);
        wiz.ChoosePhotosCommand.Execute(null);
        Assert.False(picker.AsksSpecies);
        picker.TagFilter = "Reynoutria japonica";
        picker.ClearChoiceCommand.Execute(null);
        picker.ChooseAllShownCommand.Execute(null);
        picker.AddCommand.Execute(null);
        Assert.Equal(0, wiz.SourceIndex);
        Assert.Equal("2 photos chosen.", wiz.ChosenText);
        Assert.Contains("2 records", wiz.CountText);
        wiz.SwitchLayoutCommand.Execute("Studio");
        Assert.False(wiz.IsOpen);
        Assert.True(f.IsStudio);
        Assert.StartsWith("Map ", f.CurrentStudy!.Name, StringComparison.Ordinal);
        Assert.Equal(2, f.Records.Count);
    }

    [AvaloniaFact]
    public async Task Studio_tags_a_table_symbols_and_exports()
    {
        var (w, vm, repo) = await Library("Studio");
        Tag(vm, "Reynoutria japonica", "phone_dublin.jpg", "phone_dublin_burst.jpg");
        Tag(vm, "Impatiens glandulifera", "tz_no_offset_galway.jpg");
        vm.OpenFiguresCommand.Execute(null);
        Assert.True(vm.IsFiguresOpen);
        Assert.False(vm.ShowLibraryContent);
        var f = vm.Figures;
        Assert.True(f.IsStudio);
        Assert.Equal("My figures", f.CurrentStudy!.Name);

        f.AddPhotosWithTagCommand.Execute("Reynoutria japonica");
        f.AddPhotosWithTagCommand.Execute("Impatiens glandulifera");
        Assert.Equal(3, f.Records.Count);
        Assert.Equal(2, f.Groups.Count);

        // a colleague's table with grid references
        f.Import.Load(CsvFile());
        Assert.True(f.Import.IsOpen);
        Assert.Equal(5, f.Import.ReadyCount);
        Assert.Contains("Left out: 1", f.Import.Summary);
        Assert.Contains(f.Import.PreviewRows, r => r.Place.Contains("Cobh", StringComparison.Ordinal) || r.Place.Contains("Cork", StringComparison.Ordinal));
        Ui.Pump(5);
        Ui.Shot(w, "81-import-table.png");
        f.Import.ImportCommand.Execute(null);
        Assert.False(f.Import.IsOpen);
        Assert.Equal(8, f.Records.Count);
        Assert.Equal(3, f.Groups.Count);
        Assert.Contains(f.Records, r => r.GridRefText == "W 7570 6870");

        // show only the Cork harbour records: hide the Dublin and Galway photos by zooming to Cork
        var spec = f.CurrentSpec!;
        Assert.True(spec.AutoArea);
        Assert.True(spec.WidthKm > 150, "fits Dublin, Galway and Cork");
        f.Spec!.Numbers = true;
        f.Spec.BaseMapIndex = (int)BaseMapKind.Plain;
        spec.CentreLat = 51.88;
        spec.CentreLon = -8.35;
        spec.WidthKm = 45;
        spec.AutoArea = false;
        f.AreaChanged();
        Assert.True(f.Spec.CoarseWarning);
        Ui.Pump(10);
        Assert.NotNull(f.Preview.Image);
        Assert.True(f.Preview.Layout!.Markers.Count >= 5);

        // symbol of a species
        var knotweed = f.Groups.First(g => g.Name == "Reynoutria japonica");
        knotweed.SetShapeCommand.Execute(MarkerShape.Star);
        Assert.Equal(MarkerShape.Star, repo.GetGroupStyles(f.CurrentStudy.Id).First(g => g.Name == "Reynoutria japonica").Shape);

        // the legend dragged to the bottom right
        var legend = f.Preview.Layout!.Items["legend"];
        var p0 = f.Preview.Layout.Panels[0].Rect;
        Assert.True(FigureCanvas.DropItem(f, "legend", new SkiaSharp.SKPoint(p0.Right - 20, p0.Bottom - 20)));
        Assert.Equal(Corner.BottomRight, spec.LegendCorner);
        Assert.NotEqual(legend, f.Preview.Layout!.Items["legend"]);

        // zoom and pan keep working
        var width = spec.WidthKm;
        FigureCanvas.ZoomAt(f, 2, null);
        Assert.Equal(width / 2, spec.WidthKm, 3);
        FigureCanvas.ZoomAt(f, 0.5, null);
        var lon = spec.CentreLon;
        FigureCanvas.Pan(f, 50, 0);
        Assert.True(spec.CentreLon < lon);
        FigureCanvas.Pan(f, -50, 0);

        // a point added by clicking
        f.IsAddingPoints = true;
        f.NewPointGroup = "Heracleum mantegazzianum";
        var mid = f.Preview.Layout!.Panels[0].Rect;
        f.ClickAt(new SkiaSharp.SKPoint(mid.MidX, mid.MidY));
        Assert.Equal(9, f.Records.Count);
        Assert.Equal("Map", f.SelectedRecord!.Source);
        f.StopPointerCommand.Execute(null);
        Ui.Pump(10);
        Ui.Shot(w, "82-studio.png");

        // export: PNG at 300 dpi, PDF, SVG, the table and Darwin Core
        var input = f.CurrentInput!;
        var dir = Ui.Temp("-figs");
        Directory.CreateDirectory(dir);
        foreach (var ext in new[] { "png", "pdf", "svg" })
        {
            await f.SavePictureToAsync(input, Path.Combine(dir, "fig." + ext), "Figure 1");
            Assert.False(vm.MessageIsWarning, vm.MessageDetail);
            Assert.True(new FileInfo(Path.Combine(dir, "fig." + ext)).Length > 5000, ext);
        }

        File.Copy(Path.Combine(dir, "fig.png"), Path.Combine(Ui.OutDir, "83-exported-figure.png"), overwrite: true);
        var pts = FigureData.Points(FigureData.Resolve(repo.GetRecords(f.CurrentStudy.Id), _ => null), spec, repo.GetGroupStyles(f.CurrentStudy.Id));
        FigureExport.SaveTable(pts, Path.Combine(dir, "t.xlsx"), f.CaptionText);
        FigureExport.SaveTable(pts, Path.Combine(dir, "t.csv"), f.CaptionText);
        Assert.StartsWith("﻿occurrenceID", File.ReadAllText(Path.Combine(dir, "t.csv")));
        Assert.Contains("species", f.CaptionText);

        // kept after closing and opening again
        vm.CloseFiguresCommand.Execute(null);
        Assert.False(vm.IsFiguresOpen);
        var saved = repo.GetFigures(repo.DefaultStudy().Id).Single();
        Assert.Equal(Corner.BottomRight, saved.Spec.LegendCorner);
        Assert.True(saved.Spec.Numbers);
    }

    [AvaloniaFact]
    public async Task Study_with_figures_by_year_and_sharing()
    {
        var (w, vm, repo) = await Library("Study");
        vm.OpenFiguresCommand.Execute(null);
        var f = vm.Figures;
        Assert.True(f.IsStudy);
        f.NewStudyName = "Invasive plants, Cork Harbour";
        f.NewStudyCommand.Execute(null);
        Assert.Equal("Invasive plants, Cork Harbour", f.CurrentStudy!.Name);
        f.Import.Load(CsvFile());
        f.Import.ImportCommand.Execute(null);
        Assert.Equal(5, f.Records.Count);

        f.Spec!.Numbers = true;
        f.NewFigureCommand.Execute(null);
        Assert.Equal(2, f.Figures.Count);
        f.CurrentFigure!.Name = "Spread by year";
        f.Spec!.PanelsIndex = (int)SmallMultiples.ByYear;
        f.Spec.GridSquareIndex = 3; // 10 km squares
        Ui.Pump(10);
        Assert.Equal(2, f.Preview.Layout!.Panels.Count); // 2024 and 2025
        Ui.Shot(w, "84-study.png");

        // one species left out of this figure only
        f.Groups.First(g => g.Name == "Heracleum mantegazzianum").Visible = false;
        Assert.Contains("Heracleum mantegazzianum", f.CurrentSpec!.HiddenGroups);
        Assert.Equal("4 of 5 on this figure", f.PointsText);

        // records table: edit a date, the numbers follow
        var rec = f.Records.First(r => r.Group == "Impatiens glandulifera");
        rec.DateText = "2026-05-01";
        Assert.Equal(new DateTime(2026, 5, 1), repo.GetRecords(f.CurrentStudy.Id).First(r => r.Id == rec.Record.Id).Date);

        // share with a colleague, who opens it
        f.Flush();
        var file = Ui.Temp(StudyFile.Extension);
        StudyFile.Write(file, f.CurrentStudy, repo.GetGroupStyles(f.CurrentStudy.Id), repo.GetRecords(f.CurrentStudy.Id), repo.GetFigures(f.CurrentStudy.Id));
        f.OpenStudyFile(file);
        Assert.Equal("Invasive plants, Cork Harbour (2)", f.CurrentStudy!.Name);
        Assert.Equal(2, f.Figures.Count);
        Assert.Equal(5, f.Records.Count);
        Assert.Contains(f.Figures, x => x.Name == "Spread by year" && x.Figure.Spec.Panels == SmallMultiples.ByYear);

        // switch layout: the same figures in the studio
        f.SetLayoutCommand.Execute("Studio");
        Assert.True(f.IsStudio);
        Assert.Equal("Studio", vm.Settings.FigureLayout);
        Assert.Equal(0, vm.FigureLayoutIndex);
        Assert.Equal(2, f.Figures.Count);
    }

    [AvaloniaFact]
    public async Task Wizard_three_steps_from_selected_photos()
    {
        var (w, vm, repo) = await Library("Wizard");
        Tag(vm, "Reynoutria japonica", "phone_dublin.jpg", "phone_dublin_burst.jpg", "phone_dublin_2.heic");
        Tag(vm, "Impatiens glandulifera", "tz_no_offset_galway.jpg");
        vm.SetSelection(new[] { "phone_dublin.jpg", "phone_dublin_burst.jpg", "phone_dublin_2.heic", "tz_no_offset_galway.jpg", "camera_no_gps.jpg" }.Select(n => Photo(vm, n)).ToList(), Photo(vm, "phone_dublin.jpg"));
        vm.MakeMapOfSelectionCommand.Execute(null);
        var wiz = vm.Figures.Wizard;
        Assert.True(wiz.IsOpen);
        Assert.True(wiz.IsStep1);
        Assert.Equal(0, wiz.SourceIndex);
        Assert.Contains("4 records in 2 groups", wiz.CountText);
        Assert.Contains("1 photo without a location is left out", wiz.CountText);
        Ui.Pump(5);
        Ui.Shot(w, "85-wizard-1.png");

        wiz.NextCommand.Execute(null);
        Assert.True(wiz.IsStep2);
        wiz.SetStyleCommand.Execute("0");
        wiz.Spec.Numbers = true;
        Ui.Pump(10);
        Assert.NotNull(wiz.Preview.Image);
        Ui.Shot(w, "86-wizard-2.png");

        wiz.NextCommand.Execute(null);
        Assert.True(wiz.IsStep3);
        Assert.Contains("Records of 2 species", wiz.Caption);
        wiz.Keep = true;
        var path = Path.Combine(Ui.Temp("-wiz"), "map.png");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await wiz.SaveToAsync(path);
        Assert.True(File.Exists(path));
        Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(path)!, "map records.xlsx")));
        Assert.Contains(repo.GetStudies(), s => s.Name.StartsWith("Map ", StringComparison.Ordinal));
        Ui.Shot(w, "87-wizard-3.png");
        wiz.NextCommand.Execute(null);
        Assert.False(wiz.IsOpen);

        // from a tag, and Esc closes
        wiz.Start(null);
        wiz.SourceIndex = 1;
        wiz.Tag = "Impatiens glandulifera";
        Assert.Contains("1 record in 1 group", wiz.CountText);
        vm.EscapeCommand.Execute(null);
        Assert.False(wiz.IsOpen);
    }
}

/// <summary>Regression: an inspector map asked for before any thumbnail of the photo has its cache folder made.</summary>
public class GeneratedMapCacheTests
{
    [AvaloniaFact]
    public async Task A_map_before_any_thumbnail_is_still_made()
    {
        var svc = new ThumbnailService(Ui.Temp("-fresh-thumbs"));
        var sample = Path.Combine(Ui.Samples, "phone_dublin.jpg");
        var bmp = await svc.GetGeneratedAsync("ab" + new string('0', 62), "noise", dest =>
        {
            File.Copy(sample, dest);
            return null;
        });
        Assert.NotNull(bmp);
        Assert.Null(svc.GeneratedFailure("ab" + new string('0', 62), "noise"));
    }
}
