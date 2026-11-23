using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using ImageMagick;
using PhotoLocator.Core.Import;
using PhotoLocator.Core.Metadata;
using PhotoLocator.Core.Models;
using PhotoLocator.Core.Storage;
using PhotoLocator.Desktop.Services;
using PhotoLocator.Desktop.ViewModels;
using PhotoLocator.Desktop.Views;

namespace PhotoLocator.Desktop.UiTests;

public class Features050Tests
{
    private static async Task<(MainWindow W, MainViewModel Vm, PhotoRepository Repo)> Library(bool hasher = false, double width = 1320)
    {
        var repo = new PhotoRepository(Ui.Temp(".db"));
        await new ImportService(repo, new MagickPixelAnalyzer(), hasher: hasher ? new MagickImageHasher() : null).ImportAsync(new[] { Ui.Samples });
        ThumbnailService.Shared = new ThumbnailService(Ui.Temp("-thumbs"));
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        var w = new MainWindow { Width = width, Height = 840 };
        var vm = new MainViewModel(repo, w);
        w.DataContext = vm;
        vm.Load();
        w.Show();
        w.ApplyLayout(width);
        return (w, vm, repo);
    }

    private static PhotoItemViewModel Photo(MainViewModel vm, string name) => vm.AllPhotos.First(p => p.FileName == name);

    [AvaloniaFact]
    public async Task Grid_view_and_multi_select_with_batch_actions()
    {
        var (w, vm, repo) = await Library();
        vm.ShowGridCommand.Execute(null);
        Assert.True(vm.IsGridView);
        Assert.False(vm.IsListView);
        Assert.True(Ui.WaitFor(() => vm.Photos.Take(6).All(p => p.Thumbnail != null)), "tiles did not get thumbnails");

        var a = Photo(vm, "phone_dublin.jpg");
        var b = Photo(vm, "snapseed_porto.jpg");
        var c = Photo(vm, "camera_no_gps.jpg");
        vm.SetSelection(new[] { a }, a);
        vm.ToggleSelected(b);
        vm.ToggleSelected(c);
        Assert.Equal(3, vm.SelectedItems.Count);
        Assert.True(vm.HasMultiSelection);
        Assert.False(vm.ShowSingleDetails);
        Assert.Contains("3 photos selected", vm.SelectionTitle);
        Assert.True(vm.SelectionHasNoLocation);
        Ui.Shot(w, "30-grid-multiselect.png");

        vm.MarkReviewedCommand.Execute(null);
        Assert.All(repo.GetAll().Where(p => p.Id == a.Id || p.Id == b.Id || p.Id == c.Id), p => Assert.True(p.Reviewed));

        // Shift: range in list order
        vm.ShowListCommand.Execute(null);
        vm.SetSelection(new[] { vm.Photos[1] }, vm.Photos[1]);
        vm.SelectRangeTo(vm.Photos[4]);
        Assert.Equal(4, vm.SelectedItems.Count);
        Ui.Pump(5);
        Assert.Equal(4, w.FindControl<DataGrid>("PhotoGrid")!.SelectedItems.Count);
        Ui.Shot(w, "31-list-multiselect.png");
    }

    [AvaloniaFact]
    public async Task Remove_can_be_undone()
    {
        var (w, vm, repo) = await Library();
        var a = Photo(vm, "phone_dublin.jpg");
        var b = Photo(vm, "snapseed_porto.jpg");
        vm.SetSelection(new[] { a, b }, a);
        vm.RemoveFromLibraryCommand.Execute(null);
        Assert.Equal(Ui.PhotoCount - 2, repo.Count());
        Assert.Equal("Undo", vm.MessageActionText);
        Ui.Shot(w, "32-removed-undo.png");
        vm.RunMessageActionCommand.Execute(null);
        Assert.Equal(Ui.PhotoCount, repo.Count());
        Assert.Equal(14, repo.GetAll().First(p => p.FileName == "phone_dublin.jpg").Checks.Count);
        Assert.NotEmpty(repo.GetRawTags(a.Id));
        Assert.False(vm.CanUndo);
    }

    [AvaloniaFact]
    public async Task Place_on_map_by_hand_and_undo()
    {
        var (w, vm, repo) = await Library();
        vm.SelectById(Photo(vm, "camera_no_gps.jpg").Id);
        vm.PlaceOnMapCommand.Execute(null);
        Assert.True(vm.IsMapView);
        Assert.True(vm.IsPlacing);
        Assert.False(vm.HasMapMissing); // the placing banner replaces the note
        Ui.Pump(10);
        w.Map!.ZoomToAll(0);
        Ui.Shot(w, "33-placing.png");

        // A click on the map while placing sets the position
        var (lat, lon) = w.Map.LatLonAt(200, 200);
        Assert.InRange(lat, -85, 85);
        vm.PlaceAt(51.8979, -8.4706);
        Assert.False(vm.IsPlacing);
        var placed = repo.GetAll().First(p => p.FileName == "camera_no_gps.jpg");
        Assert.Equal(LocationSource.Manual, placed.LocationSource);
        Assert.Equal("Cork, Ireland", placed.Place);
        Assert.Equal("IE", placed.CountryCode);
        Assert.True(vm.SelectedPhoto!.CanClearLocation);

        vm.UndoCommand.Execute(null);
        Assert.False(repo.GetAll().First(p => p.FileName == "camera_no_gps.jpg").HasLocation);

        // Escape cancels placing
        vm.PlaceOnMapCommand.Execute(null);
        vm.EscapeCommand.Execute(null);
        Assert.False(vm.IsPlacing);
    }

    [AvaloniaFact]
    public async Task Location_history_fills_in_a_photo()
    {
        var (w, vm, repo) = await Library();
        var target = Photo(vm, "camera_no_gps.jpg");
        var local = target.Record.TakenLocal!.Value;
        var utc = target.Record.TakenUtc ?? TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), TimeZoneInfo.Local);
        var gpx = Ui.Temp(".gpx");
        Directory.CreateDirectory(Path.GetDirectoryName(gpx)!);
        string T(DateTime d) => d.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);
        File.WriteAllText(gpx, $"""
            <?xml version="1.0"?>
            <gpx version="1.1" xmlns="http://www.topografix.com/GPX/1/1"><trk><trkseg>
              <trkpt lat="52.6638" lon="-8.6267"><time>{T(utc.AddMinutes(-3))}</time></trkpt>
              <trkpt lat="52.6640" lon="-8.6270"><time>{T(utc.AddMinutes(3))}</time></trkpt>
            </trkseg></trk></gpx>
            """);
        vm.OpenMatchCommand.Execute(null);
        Assert.True(vm.Match.IsOpen);
        await vm.Match.LoadFileAsync(gpx);
        Assert.Null(vm.Match.ErrorText);
        var proposal = Assert.Single(vm.Match.Proposals, p => p.Photo == target);
        Assert.True(proposal.IsChosen);
        Assert.Contains("Limerick", proposal.PlaceText);
        Ui.Shot(w, "34-match-dialog.png");

        vm.Match.ApplyCommand.Execute(null);
        Assert.False(vm.Match.IsOpen);
        var after = repo.GetAll().First(p => p.Id == target.Id);
        Assert.Equal(LocationSource.Gpx, after.LocationSource);
        Assert.Equal(52.6639, after.Latitude!.Value, 3);

        // A file that is not a location history gives a clear message
        var bad = Ui.Temp(".json");
        File.WriteAllText(bad, "{\"x\":1}");
        vm.OpenMatchCommand.Execute(null);
        await vm.Match.LoadFileAsync(bad);
        Assert.NotNull(vm.Match.ErrorText);
        vm.Match.UseLibraryCommand.Execute(null);
        Assert.Null(vm.Match.ErrorText);
        Assert.Contains("Photos in this library", vm.Match.SourceText);
        vm.EscapeCommand.Execute(null);
        Assert.False(vm.Match.IsOpen);
    }

    [AvaloniaFact]
    public async Task Date_filter_by_month_and_range()
    {
        var (w, vm, _) = await Library();
        Assert.True(vm.HasMonths);
        var oct = vm.Months.First(m => m is { Year: 2026, Month: 10 });
        vm.SelectMonthCommand.Execute(oct);
        Assert.Equal("Oct 2026", vm.DateFilterText);
        Assert.NotEmpty(vm.Photos);
        Assert.All(vm.Photos, p => Assert.Equal(10, p.Taken!.Value.Month));
        var octCount = vm.Photos.Count;

        vm.SelectMonthCommand.Execute(vm.Months.First(m => m is { Year: 2026, Month: 8 }));
        Assert.Equal("Aug 2026 to Oct 2026", vm.DateFilterText);
        Assert.True(vm.Photos.Count > octCount);
        Assert.True(vm.Months.First(m => m.Month == 9 && m.Year == 2026).IsInRange);
        var button = w.FindControl<Button>("DateButton")!;
        button.Flyout!.ShowAt(button);
        Ui.Shot(w, "35-date-filter.png");
        button.Flyout.Hide();

        vm.ClearDateCommand.Execute(null);
        Assert.Equal(Ui.PhotoCount, vm.Photos.Count);
    }

    [AvaloniaFact]
    public async Task Hide_screenshots_folders_and_sources()
    {
        var (w, vm, _) = await Library();
        vm.HideScreenshots = true;
        Assert.DoesNotContain(vm.Photos, p => p.FileName == "screenshot.png");
        Assert.True(vm.HasHidden);
        vm.SelectedSourceNav = vm.SourceNav.First(n => n.Filter == LibraryFilter.ScreenshotsAndGraphics);
        Assert.Contains(vm.Photos, p => p.FileName == "screenshot.png");
        vm.HideScreenshots = false;

        Assert.True(vm.HasFolders);
        var trip = vm.FolderNav.First(f => f.Title == "trip");
        vm.SelectedFolderNav = trip;
        Assert.Null(vm.SelectedLibraryNav);
        Assert.Equal(trip.Count, vm.Photos.Count);
        Assert.All(vm.Photos, p => Assert.EndsWith("trip", p.Folder));

        vm.SelectedSourceNav = vm.SourceNav.First(n => n.Filter == LibraryFilter.MessengerCopies);
        Assert.Contains(vm.Photos, p => p.FileName == "whatsapp_stripped.jpg");
        Assert.Null(vm.SelectedFolderNav);
        Ui.Shot(w, "36-messenger.png");
    }

    [AvaloniaFact]
    public async Task Similar_files_are_found_and_compared()
    {
        // A resized, recompressed copy of a sample, as a messenger would make it
        var folder = Ui.Temp("-similar");
        Directory.CreateDirectory(folder);
        using (var img = new MagickImage(Path.Combine(Ui.Samples, "phone_dublin.jpg")))
        {
            img.Resize(new MagickGeometry(800, 0));
            img.Quality = 70;
            img.Strip();
            await img.WriteAsync(Path.Combine(folder, "IMG-20261014-WA0001.jpg"));
        }

        var repo = new PhotoRepository(Ui.Temp(".db"));
        var svc = new ImportService(repo, new MagickPixelAnalyzer(), hasher: new MagickImageHasher());
        await svc.ImportAsync(new[] { Path.Combine(Ui.Samples, "phone_dublin.jpg"), Path.Combine(Ui.Samples, "screenshot.png"), folder });
        ThumbnailService.Shared = new ThumbnailService(Ui.Temp("-thumbs"));
        var w = new MainWindow { Width = 1320, Height = 840 };
        var vm = new MainViewModel(repo, w);
        w.DataContext = vm;
        vm.Load();
        w.Show();

        var copy = Photo(vm, "IMG-20261014-WA0001.jpg");
        Assert.Equal(SourceKind.MessengerCopy, copy.Record.Source);
        Assert.True(copy.HasSimilar);
        vm.SelectById(copy.Id);
        var similar = Assert.Single(vm.SimilarPhotos);
        Assert.Equal("phone_dublin.jpg", similar.Photo.FileName);
        Assert.True(similar.Percent >= 90, $"{similar.Percent} %");
        Assert.False(Photo(vm, "screenshot.png").HasSimilar);

        vm.SelectedNav = vm.NavItems.First(n => n.Filter == LibraryFilter.HasSimilar);
        Assert.Equal(2, vm.Photos.Count);

        vm.ShowSimilarCommand.Execute(null);
        Assert.True(vm.IsInspectorOpen);
        Assert.True(vm.InspectorShowsSimilar);
        Assert.True(Ui.WaitFor(() => vm.SelectedPhoto!.Preview != null && vm.CompareWith!.Photo.Preview != null));
        Assert.True(vm.SimilarPhotos[0].IsCompared);
        Ui.Shot(w, "37-inspector-similar.png");
    }

    [AvaloniaFact]
    public async Task Privacy_copies_have_no_location_and_originals_stay()
    {
        var (w, vm, _) = await Library();
        var jpeg = Photo(vm, "phone_dublin.jpg");
        var heic = Photo(vm, "phone_dublin_2.heic");
        var before = await File.ReadAllBytesAsync(jpeg.FilePath);
        vm.SetSelection(new[] { jpeg, heic }, jpeg);
        var folder = Ui.Temp("-copies");
        await vm.MakePrivacyCopiesAsync(folder);
        Assert.False(vm.MessageIsWarning, vm.MessageDetail);
        var files = Directory.GetFiles(folder).Order().ToList();
        Assert.Equal(2, files.Count);
        foreach (var f in files)
        {
            var rec = new PhotoMetadataReader().Read(f);
            Assert.False(rec.HasLocation, Path.GetFileName(f));
            Assert.NotNull(rec.CameraModel);
            Assert.EndsWith(".jpg", f);
        }

        Assert.Equal(before, await File.ReadAllBytesAsync(jpeg.FilePath));
        // A second copy never overwrites the first
        await vm.MakePrivacyCopiesAsync(folder);
        Assert.Equal(4, Directory.GetFiles(folder).Length);
    }

    [AvaloniaFact]
    public async Task Pdf_report_is_written()
    {
        var (w, vm, _) = await Library();
        vm.SetSelection(new[] { Photo(vm, "edited_photoshop_vienna.jpg"), Photo(vm, "phone_dublin.jpg") });
        var path = Ui.Temp(".pdf");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await vm.WriteReportAsync(path);
        Assert.False(vm.MessageIsWarning, vm.MessageDetail);
        var bytes = await File.ReadAllBytesAsync(path);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
        Assert.True(bytes.Length > 20_000, $"{bytes.Length} bytes");
        File.Copy(path, Path.Combine(Ui.OutDir, "38-report.pdf"), overwrite: true);
    }

    [AvaloniaFact]
    public async Task Map_layers_route_cone_and_keys()
    {
        var (w, vm, _) = await Library();
        vm.SelectById(Photo(vm, "phone_dublin.jpg").Id);
        vm.ShowMapCommand.Execute(null);
        Ui.WaitForMap(w);
        var map = w.Map!;
        map.ShowPhoto(vm.SelectedPhoto!.Id, 0);
        Ui.Pump(10);
        Assert.True(map.HasDirectionCone, "phone_dublin.jpg records a direction");

        vm.SetMapLayerCommand.Execute("Satellite");
        Assert.Equal("Satellite", map.BaseLayer);
        Assert.Contains("EOX", vm.AttributionText);
        vm.SetMapLayerCommand.Execute("Terrain");
        Assert.Equal("Terrain", map.BaseLayer);
        vm.SetMapLayerCommand.Execute("Street");

        vm.ShowRoute = true;
        Ui.Pump(5);
        Assert.True(map.RouteLineCount >= 1, "the Dublin photos of one day make a line");
        map.ZoomToAll(0);
        Ui.Shot(w, "39-route.png");
        vm.ShowRoute = false;
        Assert.Equal(0, map.RouteLineCount);

        // Keyboard: Page Down pins the next pin's card, Enter inspects, arrows move the map
        vm.MapPopup.Close();
        Assert.True(w.HandleMapKey(vm, Key.PageDown));
        Assert.True(vm.MapPopup.IsPinned);
        Assert.True(vm.SelectedPhoto!.HasLocation);
        var first = vm.MapPopup.Photo;
        w.HandleMapKey(vm, Key.PageDown);
        Assert.True(vm.MapPopup.IsPinned);
        Assert.True(w.HandleMapKey(vm, Key.Right));
        Assert.True(w.HandleMapKey(vm, Key.OemPlus));
        Assert.False(w.HandleMapKey(vm, Key.A));
        Assert.True(w.HandleMapKey(vm, Key.Enter));
        Assert.True(vm.IsInspectorOpen);
        Assert.NotNull(first);
    }

    [AvaloniaFact]
    public async Task Dark_theme_and_narrow_window()
    {
        var (w, vm, _) = await Library(width: 1000);
        Assert.True(vm.IsCompact);
        Assert.False(vm.ShowNav);
        vm.ToggleNavCommand.Execute(null);
        Assert.True(vm.ShowNav);
        vm.SelectById(Photo(vm, "edited_photoshop_vienna.jpg").Id);
        Ui.Shot(w, "40-narrow-filters-open.png");
        vm.ToggleNavCommand.Execute(null);

        vm.SelectedTheme = vm.ThemeOptions.First(t => t.Key == "Dark");
        Ui.Pump(5);
        Assert.True(Tone.Dark);
        Assert.Equal("#FF1D3A1D", Tone.Ok.Background.ToString()!.ToUpperInvariant().Replace("#FF", "#FF"));
        Ui.Shot(w, "41-dark-narrow.png");
        vm.ShowMapCommand.Execute(null);
        Ui.Shot(w, "42-dark-map.png");
        vm.SelectedTheme = vm.ThemeOptions.First(t => t.Key == "Light");
        Ui.Pump(5);
        Assert.False(Tone.Dark);
    }

    [AvaloniaFact]
    public async Task Tour_settings_and_help()
    {
        var (w, vm, _) = await Library();
        vm.StartTourCommand.Execute(null);
        Assert.True(vm.IsTourOpen);
        Ui.Shot(w, "43-tour-1.png");
        for (var i = 1; i < vm.TourSteps.Count; i++)
        {
            vm.TourNextCommand.Execute(null);
        }

        Assert.Equal("Done", vm.TourNextText);
        Ui.Shot(w, "44-tour-last.png");
        vm.TourNextCommand.Execute(null);
        Assert.False(vm.IsTourOpen);
        Assert.True(vm.Settings.TourDone);

        vm.OpenSettingsCommand.Execute(null);
        Assert.True(vm.IsSettingsOpen);
        Ui.Shot(w, "45-settings.png");
        vm.EscapeCommand.Execute(null);
        Assert.False(vm.IsSettingsOpen);

        var check = vm.SelectedPhoto!.Checks.First();
        Assert.False(string.IsNullOrWhiteSpace(check.HelpText));
        Assert.Contains(check.Name, check.HelpName);
    }

    [AvaloniaFact]
    public async Task Watched_folder_adds_new_photos()
    {
        var (w, vm, repo) = await Library();
        var folder = Ui.Temp("-watched");
        Directory.CreateDirectory(folder);
        File.Copy(Path.Combine(Ui.Samples, "phone_dublin.jpg"), Path.Combine(folder, "already_there_copy.jpg"));
        // The same picture under a new name is a duplicate (same SHA-256): add a really new one
        using (var img = new MagickImage(Path.Combine(Ui.Samples, "camera_no_gps.jpg")))
        {
            img.Rotate(90);
            await img.WriteAsync(Path.Combine(folder, "new_photo.jpg"));
        }

        vm.AddWatchedFolder(folder);
        Assert.True(vm.HasWatchedFolders);
        // The photo is in the database a moment before the import finishes and reports it
        Assert.True(Ui.WaitFor(() => repo.Count() == Ui.PhotoCount + 1 && vm.IsIdle && (vm.Message ?? "").Contains("watched"), 30000),
            $"the new photo was not added and reported: {repo.Count()} photos, message '{vm.Message}'");
        vm.RemoveWatchedFolderCommand.Execute(folder);
        Assert.False(vm.HasWatchedFolders);
    }

    [AvaloniaFact]
    public async Task Older_library_is_upgraded_in_the_background()
    {
        var (w, vm, repo) = await Library(hasher: false);
        Assert.All(repo.GetAll(), p => Assert.Null(p.PerceptualHash));
        await vm.UpgradeLibraryAsync();
        var all = repo.GetAll();
        Assert.All(all.Where(p => p.ReadError == null && p.FileName.EndsWith(".jpg")), p => Assert.NotNull(p.PerceptualHash));
        // The named samples are in towns; the corpus photos have random positions, some out at sea (no town within 60 km)
        Assert.Equal("Dublin, Ireland", all.First(p => p.FileName == "phone_dublin.jpg").Place);
        Assert.Equal("Vienna, Austria", all.First(p => p.FileName == "edited_photoshop_vienna.jpg").Place);
        Assert.Equal("Rio de Janeiro, Brazil", all.First(p => p.FileName == "southern_rio.jpg").Place);
        Assert.Equal(SourceKind.Camera, all.First(p => p.FileName == "phone_dublin.jpg").Source);
    }
}

public class ShellServiceTests
{
    [Fact]
    public async Task Second_start_hands_its_files_to_the_first()
    {
        var key = "PL-test-" + Guid.NewGuid().ToString("N")[..8];
        using var first = SingleInstance.TryStart(key, Array.Empty<string>());
        Assert.NotNull(first);
        var got = new TaskCompletionSource<IReadOnlyList<string>>();
        first!.Received += p => got.TrySetResult(p);
        await Task.Delay(200);
        var second = SingleInstance.TryStart(key, new[] { Ui.Samples });
        Assert.Null(second);
        var paths = await got.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(Path.GetFullPath(Ui.Samples), Assert.Single(paths));
        Assert.Equal(SingleInstance.KeyFor("/a/b.db"), SingleInstance.KeyFor("/a/B.db"));
    }

    [Fact]
    public async Task Folder_watcher_reports_new_photos_once_quiet()
    {
        var folder = Ui.Temp("-watch");
        Directory.CreateDirectory(folder);
        using var watcher = new FolderWatcher(TimeSpan.FromMilliseconds(300));
        var got = new TaskCompletionSource<IReadOnlyList<string>>();
        watcher.FilesArrived += f => got.TrySetResult(f);
        watcher.Watch(new[] { folder });
        await File.WriteAllTextAsync(Path.Combine(folder, "notes.txt"), "not a photo");
        File.Copy(Path.Combine(Ui.Samples, "phone_dublin.jpg"), Path.Combine(folder, "a.jpg"));
        var files = await got.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("a.jpg", Path.GetFileName(Assert.Single(files)));
        Assert.Single(FolderWatcher.NotYetAdded(new[] { folder }, new HashSet<string>()));
    }

    [Fact]
    public void Privacy_copy_names_never_overwrite()
    {
        var folder = Ui.Temp("-names");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "a (no location).jpg"), "");
        Assert.EndsWith("a (no location) (2).jpg", PrivacyCopy.FreeName(folder, "a (no location)", ".jpg"));
    }
}
