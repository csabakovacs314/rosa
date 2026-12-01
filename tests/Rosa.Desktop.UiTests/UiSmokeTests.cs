using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using ImageMagick;
using Rosa.Core.Import;
using Rosa.Core.Storage;
using Rosa.Desktop;
using Rosa.Desktop.Services;
using Rosa.Desktop.ViewModels;
using Rosa.Desktop.Views;

[assembly: AvaloniaTestApplication(typeof(Rosa.Desktop.UiTests.TestApp))]

// Plain tests and headless UI tests must not run at the same time: the headless session owns the UI dispatcher.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Rosa.Desktop.UiTests;

public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp()
    {
        // no network in tests: map tiles come from the cache or not at all
        Rosa.Desktop.Figures.TileFetcher.Shared.Offline = true;
        return Configure();
    }

    private static AppBuilder Configure() => AppBuilder.Configure<App>()
        .UseSkia()
        .WithInterFont()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

internal static class Ui
{
    public const int PhotoCount = 21;

    public static string Samples => Path.Combine(AppContext.BaseDirectory, "samples");

    public static string Temp(string ext) =>
        Path.Combine(Path.GetTempPath(), "rosa-ui", Guid.NewGuid().ToString("N") + ext);

    public static string OutDir
    {
        get
        {
            var d = Environment.GetEnvironmentVariable("ROSA_SHOTS") ?? Path.Combine(Path.GetTempPath(), "rosa-shots");
            Directory.CreateDirectory(d);
            return d;
        }
    }

    public static void Pump(int times = 5)
    {
        for (var i = 0; i < times; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    /// <summary>Pumps the UI thread until the condition holds (background work posts back to it).</summary>
    public static bool WaitFor(Func<bool> condition, int timeoutMs = 15000)
    {
        var until = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < until)
        {
            Pump(2);
            if (condition())
            {
                return true;
            }

            Thread.Sleep(20);
        }

        return condition();
    }

    /// <summary>The map gets its size on a later layout pass; on a busy PC that can take longer than a few pumps.</summary>
    public static void WaitForMap(MainWindow w)
    {
        // An explicit layout pass each round: in the headless test host a visibility change sometimes waits for a
        // layout pass that never comes (seen on a busy 8-core PC, never in the app itself, which has a real render timer).
        bool Ready()
        {
            w.UpdateLayout();
            return w.Map is { HasViewport: true };
        }

        if (WaitFor(Ready, 8000))
        {
            return;
        }

        // 0.10.0: on the PC the map control sometimes stays 0x0 although it is visible, because the headless host
        // never measures it again. Invalidate the map and its parents and nudge the window size, then wait again.
        var view = Avalonia.Controls.NameScopeExtensions.Find<Avalonia.Controls.Control>(w, "MapView");
        for (var c = view as Avalonia.Visual; c != null; c = Avalonia.VisualTree.VisualExtensions.GetVisualParent(c))
        {
            (c as Avalonia.Layout.Layoutable)?.InvalidateMeasure();
        }

        var width = w.Width;
        w.Width = width + 1;
        w.UpdateLayout();
        w.Width = width;
        Console.WriteLine("MAPNUDGE: the map had no size after 8 s; layout forced again");
        if (WaitFor(Ready, 12000))
        {
            return;
        }

        var chain = new System.Text.StringBuilder();
        for (var c = view as Avalonia.Visual; c != null && c != w; c = Avalonia.VisualTree.VisualExtensions.GetVisualParent(c))
        {
            var ctl = c as Avalonia.Controls.Control;
            chain.Append($" < {c.GetType().Name}{(string.IsNullOrEmpty(ctl?.Name) ? "" : "#" + ctl!.Name)} {c.Bounds.Width:0}x{c.Bounds.Height:0}");
            if (c is Avalonia.Controls.Grid g)
            {
                chain.Append($" rows[{string.Join(",", g.RowDefinitions.Select(r => r.ActualHeight.ToString("0")))}] cols[{string.Join(",", g.ColumnDefinitions.Select(r => r.ActualWidth.ToString("0")))}]");
                chain.Append(" kids[" + string.Join(",", g.Children.Where(k => k.IsVisible).Select(k => $"{k.GetType().Name}#{k.Name} r{Avalonia.Controls.Grid.GetRow(k)} {k.Bounds.Height:0}")) + "]");
            }
        }

        Console.WriteLine("MAPCHAIN" + chain);
        Xunit.Assert.Fail($"the map never got a size: {w.Map?.ViewportText ?? "no map"}; control {view?.Bounds.Width:0}x{view?.Bounds.Height:0}, " +
            $"visible {view?.IsEffectivelyVisible},{chain} window {w.Bounds.Width:0}x{w.Bounds.Height:0}, map view {(w.DataContext as Rosa.Desktop.ViewModels.MainViewModel)?.IsMapView}");
    }

    public static void Shot(Avalonia.Controls.TopLevel w, string name)
    {
        Pump(10);
        using var frame = w.CaptureRenderedFrame();
        frame?.Save(Path.Combine(OutDir, name));
    }
}

public class RendererTests
{
    private static (uint W, uint H) SizeOf(string path)
    {
        var info = new MagickImageInfo(path);
        Assert.Equal(MagickFormat.Jpeg, info.Format);
        return (info.Width, info.Height);
    }

    [Fact]
    public void Exif_rotation_is_applied()
    {
        var dest = Ui.Temp(".jpg");
        Assert.Null(ThumbnailRenderer.Render(Path.Combine(Ui.Samples, "rotated_portrait.jpg"), dest, 160));
        Assert.Equal((120u, 160u), SizeOf(dest)); // stored 1600 x 1200 landscape, shown as portrait
    }

    [Theory]
    [InlineData("phone_dublin.jpg")]
    [InlineData("phone_dublin_2.heic")]
    [InlineData("trip/nested_kinsale.webp")]
    [InlineData("screenshot.png")]
    public void Supported_formats_render(string file)
    {
        var dest = Ui.Temp(".jpg");
        Assert.Null(ThumbnailRenderer.Render(Path.Combine(Ui.Samples, file), dest, 160));
        var (w, h) = SizeOf(dest);
        Assert.Equal(160u, Math.Max(w, h));
    }

    [Fact]
    public void Broken_and_unsupported_files_return_an_error_without_throwing()
    {
        var broken = Ui.Temp(".jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(broken)!);
        File.WriteAllText(broken, "not really a jpeg");
        Assert.NotNull(ThumbnailRenderer.Render(broken, Ui.Temp(".jpg"), 160));
        Assert.NotNull(ThumbnailRenderer.Render(Path.Combine(Ui.Samples, "readme_not_a_photo.txt"), Ui.Temp(".jpg"), 160));
    }

    [Fact]
    public void Content_type_is_never_guessed()
    {
        // A PNG renamed to .jpg is read with the JPEG decoder only, so it fails instead of being sniffed.
        var fake = Ui.Temp(".jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(fake)!);
        File.Copy(Path.Combine(Ui.Samples, "screenshot.png"), fake);
        Assert.NotNull(ThumbnailRenderer.Render(fake, Ui.Temp(".jpg"), 160));
    }
}

public class UiSmokeTests
{
    private static (MainWindow, MainViewModel) Open(PhotoRepository repo)
    {
        ThumbnailService.Shared = new ThumbnailService(Ui.Temp("-thumbs"));
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        var w = new MainWindow { Width = 1320, Height = 840 };
        var vm = new MainViewModel(repo, w);
        w.DataContext = vm;
        vm.Load();
        w.Show();
        return (w, vm);
    }

    [AvaloniaFact]
    public void Empty_library_shows_first_run()
    {
        var (w, vm) = Open(new PhotoRepository(Ui.Temp(".db")));
        Assert.True(vm.ShowEmptyState);
        Ui.Shot(w, "01-empty.png");
    }

    [AvaloniaFact]
    public async Task Library_list_details_previews_and_map_render()
    {
        var repo = new PhotoRepository(Ui.Temp(".db"));
        await new ImportService(repo, new MagickPixelAnalyzer()).ImportAsync(new[] { Ui.Samples });
        var (w, vm) = Open(repo);
        Assert.Equal(Ui.PhotoCount, vm.Photos.Count);

        vm.SelectedPhoto = vm.Photos.First(p => p.FileName == "edited_photoshop_vienna.jpg");
        Assert.True(Ui.WaitFor(() => vm.SelectedPhoto!.Preview != null), "preview did not load");
        Assert.True(Ui.WaitFor(() => vm.Photos.Take(8).All(p => p.Thumbnail != null)), "thumbnails did not load");
        Ui.Shot(w, "02-list-edited.png");

        vm.SelectedPhoto = vm.Photos.First(p => p.FileName == "rotated_portrait.jpg");
        Assert.True(Ui.WaitFor(() => vm.SelectedPhoto!.Preview != null));
        var preview = vm.SelectedPhoto!.Preview!;
        Assert.True(preview.PixelSize.Height > preview.PixelSize.Width, "preview must be portrait");
        Ui.Shot(w, "03-rotated.png");

        vm.SelectedNav = vm.NavItems[3];
        Assert.All(vm.Photos, p => Assert.True(p.Record.NeedsAttention));
        Ui.Shot(w, "04-needs-attention.png");

        vm.SelectedNav = vm.NavItems[0];
        vm.SelectedPhoto = vm.Photos.First(p => p.FileName == "phone_dublin.jpg");
        vm.ShowMapCommand.Execute(null);
        Assert.True(vm.IsMapView);
        Ui.Pump(20);
        w.Map!.ZoomToAll(0);
        Assert.True(Ui.WaitFor(() => w.Map!.PinCount > 0));
        var located = vm.Photos.Count(p => p.HasLocation);
        Assert.InRange(w.Map!.PinCount, 1, located - 1); // at least the Dublin photos are grouped
        Ui.Shot(w, "05-map-clusters.png");

        vm.SearchText = "snapseed";
        Assert.Single(vm.Photos);
        vm.ShowListCommand.Execute(null);
        Ui.Shot(w, "06-search.png");
    }

    [AvaloniaFact]
    public void Missing_file_gives_a_reason_instead_of_a_preview()
    {
        var svc = new ThumbnailService(Ui.Temp("-thumbs"));
        var bmp = svc.GetAsync(new string('a', 64), Ui.Temp(".jpg"), 160).GetAwaiter().GetResult();
        Assert.Null(bmp);
        Assert.True(svc.HasFailed(new string('a', 64), 160));
        Assert.Contains("no longer there", svc.FailureReason(new string('a', 64), 160));
    }

    [AvaloniaFact]
    public void Same_preview_is_served_from_memory()
    {
        var svc = new ThumbnailService(Ui.Temp("-thumbs"));
        var src = Path.Combine(Ui.Samples, "phone_dublin.jpg");
        var sha = new string('b', 64);
        var a = svc.GetAsync(sha, src, 160).GetAwaiter().GetResult();
        var b = svc.GetAsync(sha, src, 160).GetAwaiter().GetResult();
        Assert.NotNull(a);
        Assert.Same(a, b);
        Assert.True(File.Exists(svc.CachePath(sha, 160)));
    }
}

public class Phase2UiTests
{
    private static async Task<(MainWindow W, MainViewModel Vm, PhotoRepository Repo)> Library()
    {
        var repo = new PhotoRepository(Ui.Temp(".db"));
        await new ImportService(repo, new MagickPixelAnalyzer()).ImportAsync(new[] { Ui.Samples });
        ThumbnailService.Shared = new ThumbnailService(Ui.Temp("-thumbs"));
        var w = new MainWindow { Width = 1320, Height = 840 };
        var vm = new MainViewModel(repo, w);
        w.DataContext = vm;
        vm.Load();
        w.Show();
        return (w, vm, repo);
    }

    [AvaloniaFact]
    public async Task Pixel_checks_run_on_import()
    {
        var (_, vm, _) = await Library();
        var spliced = vm.Photos.First(p => p.FileName == "spliced_patch.jpg");
        Assert.Equal(Rosa.Core.Models.Verdict.Inconclusive, spliced.Record.Verdict);
        Assert.Equal(Rosa.Core.Models.CheckResult.Warn, spliced.CheckById("A07")!.Outcome.Result);
        var twice = vm.Photos.First(p => p.FileName == "double_saved.jpg");
        Assert.Contains("quality 70", twice.CheckById("A06")!.Detail);
        Assert.Equal(Rosa.Core.Models.CheckResult.Fail,
            vm.Photos.First(p => p.FileName == "edited_photoshop_vienna.jpg").CheckById("A04")!.Outcome.Result);
    }

    [AvaloniaFact]
    public async Task Inspector_shows_evidence_and_pages_through_photos()
    {
        var (w, vm, _) = await Library();
        vm.SelectedPhoto = vm.Photos.First(p => p.FileName == "edited_photoshop_vienna.jpg");
        vm.OpenInspectorCommand.Execute(null);
        Assert.True(vm.IsInspectorOpen);
        Assert.False(vm.ShowLibraryContent);
        Assert.True(Ui.WaitFor(() => vm.SelectedPhoto!.Preview != null));
        Ui.Shot(w, "10-inspector-photo.png");

        vm.ShowInspectorModeCommand.Execute("ela");
        Assert.True(Ui.WaitFor(() => vm.SelectedPhoto!.ElaImage != null), "error level image did not load");
        Ui.Shot(w, "11-inspector-ela.png");

        vm.ShowInspectorModeCommand.Execute("preview");
        Assert.True(Ui.WaitFor(() => vm.SelectedPhoto!.EmbeddedPreview != null), "embedded preview did not load");
        Ui.Shot(w, "12-inspector-preview.png");

        var before = vm.SelectedPhoto;
        if (vm.NextPhotoCommand.CanExecute(null))
        {
            vm.NextPhotoCommand.Execute(null);
            Assert.NotSame(before, vm.SelectedPhoto);
            vm.PreviousPhotoCommand.Execute(null);
            Assert.Same(before, vm.SelectedPhoto);
        }

        vm.EscapeCommand.Execute(null);
        Assert.False(vm.IsInspectorOpen);
        Assert.True(vm.ShowLibraryContent);
    }

    [AvaloniaFact]
    public async Task Older_results_are_offered_a_recheck()
    {
        var (_, vm, repo) = await Library();
        foreach (var r in repo.GetAll().Take(3))
        {
            r.EngineVersion = "0.1";
            r.RawTags = repo.GetRawTags(r.Id);
            repo.Update(r);
        }

        vm.DismissMessageCommand.Execute(null);
        vm.Load();
        Assert.Equal(3, vm.OutdatedCount);
        Assert.True(vm.HasMessageAction);
        await vm.RecheckOutdatedCommand.ExecuteAsync(null);
        Assert.Equal(0, vm.OutdatedCount);
        Assert.Contains("Checked 3 photos again", vm.Message);
    }

    [AvaloniaFact]
    public async Task Map_card_on_hover_and_click()
    {
        var (w, vm, _) = await Library();
        vm.SelectedPhoto = vm.Photos.First(p => p.FileName == "southern_rio.jpg");
        vm.ShowMapCommand.Execute(null);
        Ui.WaitForMap(w);
        var map = w.Map!;
        map.ShowPhoto(vm.SelectedPhoto.Id, 0); // Rio is alone: a single pin
        Assert.True(Ui.WaitFor(() => map.Clusters.Any(c => c.IsSingle && c.Ids.Contains(vm.SelectedPhoto!.Id))));
        var rio = map.Clusters.First(c => c.Ids.Contains(vm.SelectedPhoto!.Id));
        var (x, y) = map.ScreenOf(rio.X, rio.Y);

        // hover: card opens, not pinned
        map.PointerAt(x + 2, y + 1);
        Assert.True(vm.MapPopup.IsOpen);
        Assert.False(vm.MapPopup.IsPinned);
        Assert.Equal("southern_rio.jpg", vm.MapPopup.Photo!.FileName);
        Assert.True(Ui.WaitFor(() => vm.MapPopup.Photo!.Preview != null));
        w.PlacePopup();
        Ui.Shot(w, "13-map-hover.png");

        // pointer leaves without a click: card goes away
        map.PointerAt(x + 200, y + 200);
        vm.MapPopup.HideIfUnused();
        Assert.False(vm.MapPopup.IsOpen);

        // pointer on the card keeps it (WCAG 1.4.13 hoverable)
        map.PointerAt(x, y);
        map.PointerAt(x + 200, y + 200);
        vm.MapPopup.PointerOnCard = true;
        vm.MapPopup.HideIfUnused();
        Assert.True(vm.MapPopup.IsOpen);
        vm.MapPopup.PointerOnCard = false;

        // click: pinned, stays after the pointer leaves
        map.Tap(rio);
        Assert.True(vm.MapPopup.IsPinned);
        map.PointerAt(x + 200, y + 200);
        vm.MapPopup.HideIfUnused();
        Assert.True(vm.MapPopup.IsOpen);
        w.PlacePopup();
        Ui.Shot(w, "14-map-pinned.png");

        // hovering another pin does not replace a pinned card; Esc closes it
        vm.EscapeCommand.Execute(null);
        Assert.False(vm.MapPopup.IsOpen);

        // click on empty map closes a pinned card
        map.Tap(rio);
        map.Tap(null);
        Assert.False(vm.MapPopup.IsOpen);
    }

    [AvaloniaFact]
    public async Task Same_spot_group_pages_through_its_photos()
    {
        var (w, vm, _) = await Library();
        var dublin = vm.Photos.First(p => p.FileName == "phone_dublin.jpg");
        vm.SelectedPhoto = dublin;
        vm.ShowMapCommand.Execute(null);
        Ui.WaitForMap(w);
        var map = w.Map!;
        map.ShowPhoto(dublin.Id, 0);
        Assert.True(Ui.WaitFor(() => map.Clusters.Any(c => c.Ids.Contains(dublin.Id))));
        var group = map.Clusters.First(c => c.Ids.Contains(dublin.Id));
        Assert.Equal(2, group.Count); // phone_dublin and phone_dublin_burst share one spot
        map.Tap(group);
        Assert.True(vm.MapPopup.IsPinned);
        Assert.True(vm.MapPopup.IsGroup);
        Assert.Contains("at this spot", vm.MapPopup.PositionText);
        var first = vm.MapPopup.Photo;
        vm.MapPopup.NextCommand.Execute(null);
        Assert.NotSame(first, vm.MapPopup.Photo);
        Assert.True(Ui.WaitFor(() => vm.MapPopup.Photo!.Preview != null));
        w.PlacePopup();
        Ui.Shot(w, "15-map-group.png");
    }
}

public class AnalyzerResourceTests
{
    [Fact]
    public void Repeated_analysis_leaves_no_imagemagick_temp_files()
    {
        static int Leftovers() => Directory.GetFileSystemEntries(Path.GetTempPath(), "magick-*").Length;
        var before = Leftovers();
        var reader = new Rosa.Core.Metadata.PhotoMetadataReader();
        var analyzer = new MagickPixelAnalyzer();
        for (var i = 0; i < 25; i++)
        {
            var p = reader.Read(Path.Combine(Ui.Samples, i % 2 == 0 ? "camera_original_noisy.jpg" : "spliced_patch.jpg"));
            p.Sha256 = "x";
            Assert.Null(analyzer.Analyze(p).Error);
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        Assert.True(Leftovers() <= before, $"ImageMagick left {Leftovers() - before} temporary files behind");
    }
}

public class Usability040Tests
{
    private static async Task<(MainWindow W, MainViewModel Vm)> Library()
    {
        var repo = new PhotoRepository(Ui.Temp(".db"));
        await new ImportService(repo, new MagickPixelAnalyzer()).ImportAsync(new[] { Ui.Samples });
        ThumbnailService.Shared = new ThumbnailService(Ui.Temp("-thumbs"));
        var w = new MainWindow { Width = 1320, Height = 840 };
        var vm = new MainViewModel(repo, w);
        w.DataContext = vm;
        vm.Load();
        w.Show();
        return (w, vm);
    }

    [AvaloniaFact]
    public async Task Card_paging_buttons_are_enabled_after_a_single_pin_was_shown_first()
    {
        // The 0.3.0 bug: a single pin left Next disabled, and opening a group at photo 1 did not refresh it.
        var (w, vm) = await Library();
        var dublin = vm.Photos.First(p => p.FileName == "phone_dublin.jpg");
        var rio = vm.Photos.First(p => p.FileName == "southern_rio.jpg");
        vm.SelectedPhoto = dublin;
        vm.ShowMapCommand.Execute(null);
        Ui.WaitForMap(w);
        var map = w.Map!;
        map.ShowPhoto(rio.Id, 0);
        Assert.True(Ui.WaitFor(() => map.Clusters.Any(c => c.IsSingle && c.Ids.Contains(rio.Id))));
        var single = map.Clusters.First(c => c.Ids.Contains(rio.Id));
        var (sx, sy) = map.ScreenOf(single.X, single.Y);
        map.PointerAt(sx, sy);
        Assert.False(vm.MapPopup.NextCommand.CanExecute(null));

        map.ShowPhoto(dublin.Id, 0);
        Assert.True(Ui.WaitFor(() => map.Clusters.Any(c => c.Count == 2 && c.Ids.Contains(dublin.Id))));
        var group = map.Clusters.First(c => c.Ids.Contains(dublin.Id));
        var (gx, gy) = map.ScreenOf(group.X, group.Y);
        map.PointerAt(gx, gy); // hover, not pinned
        Assert.True(vm.MapPopup.IsGroup);
        Assert.True(vm.MapPopup.NextCommand.CanExecute(null), "Next must be enabled on a group");
        Assert.False(vm.MapPopup.PreviousCommand.CanExecute(null));
        vm.MapPopup.NextCommand.Execute(null);
        Assert.True(vm.MapPopup.PreviousCommand.CanExecute(null));
        Assert.False(vm.MapPopup.NextCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task Zoom_closes_an_unpinned_card_but_keeps_a_pinned_one()
    {
        var (w, vm) = await Library();
        var rio = vm.Photos.First(p => p.FileName == "southern_rio.jpg");
        vm.SelectedPhoto = rio;
        vm.ShowMapCommand.Execute(null);
        Ui.WaitForMap(w);
        var map = w.Map!;
        map.ShowPhoto(rio.Id, 0);
        Assert.True(Ui.WaitFor(() => map.Clusters.Any(c => c.Ids.Contains(rio.Id))));
        var pin = map.Clusters.First(c => c.Ids.Contains(rio.Id));
        var (x, y) = map.ScreenOf(pin.X, pin.Y);
        map.PointerAt(x, y);
        Assert.True(vm.MapPopup.IsOpen);
        map.ZoomOut();
        Assert.True(Ui.WaitFor(() => !vm.MapPopup.IsOpen), "unpinned card must close when the groups change");

        map.ShowPhoto(rio.Id, 0);
        Assert.True(Ui.WaitFor(() => map.Clusters.Any(c => c.Ids.Contains(rio.Id))));
        map.Tap(map.Clusters.First(c => c.Ids.Contains(rio.Id)));
        Assert.True(vm.MapPopup.IsPinned);
        map.ZoomOut();
        Ui.Pump(20);
        Assert.True(vm.MapPopup.IsOpen);
    }

    [AvaloniaFact]
    public async Task Library_menu_entries_open_their_list()
    {
        var (w, vm) = await Library();
        vm.ShowMapCommand.Execute(null);
        Assert.True(vm.IsMapView);
        vm.SelectedLibraryNav = vm.LibraryNav.First(n => n.Filter == LibraryFilter.WithLocation);
        Assert.False(vm.IsMapView);
        Assert.All(vm.Photos, p => Assert.True(p.HasLocation));

        // the already selected entry: the view's tap handler calls ShowList
        vm.ShowMapCommand.Execute(null);
        vm.ShowListCommand.Execute(null);
        Assert.False(vm.IsMapView);

        // Source section: one selection across both sections
        vm.SelectedSourceNav = vm.SourceNav.First(n => n.Filter == LibraryFilter.ScreenshotsAndGraphics);
        Assert.Null(vm.SelectedLibraryNav);
        Assert.Equal(LibraryFilter.ScreenshotsAndGraphics, vm.SelectedNav.Filter);
        Assert.Contains(vm.Photos, p => p.FileName == "screenshot.png");
        Assert.All(vm.Photos, p => Assert.Equal(Rosa.Core.Models.Verdict.ScreenshotOrGraphic, p.Record.Verdict));
        Assert.True(vm.SourceNav.First(n => n.Filter == LibraryFilter.CameraPhotos).Count > 10);
        Ui.Shot(w, "20-source-screenshots.png");

        vm.SelectedLibraryNav = vm.LibraryNav[0];
        Assert.Null(vm.SelectedSourceNav);
        Ui.Shot(w, "21-list-tabs.png");
    }

    [AvaloniaFact]
    public async Task Map_tells_how_many_photos_are_missing_and_shows_them()
    {
        var (w, vm) = await Library();
        vm.SelectedPhoto = vm.Photos.First(p => p.FileName == "phone_dublin.jpg");
        vm.ShowMapCommand.Execute(null);
        Assert.True(vm.HasMapMissing);
        Assert.Equal(vm.Photos.Count(p => !p.HasLocation), vm.MapMissingCount);
        Assert.Equal($"Map  {vm.Photos.Count(p => p.HasLocation)}", vm.MapTabText);
        Ui.Pump(10);
        w.Map!.ShowPhoto(vm.SelectedPhoto!.Id, 0);
        Ui.Pump(20);
        Ui.Shot(w, "22-map-note-accuracy.png");
        vm.ShowMissingLocationsCommand.Execute(null);
        Assert.False(vm.IsMapView);
        Assert.Equal(LibraryFilter.NoLocation, vm.SelectedNav.Filter);
    }

    [Fact]
    public void Settings_round_trip_and_survive_a_broken_file()
    {
        var path = Ui.Temp(".json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        new AppSettings { WindowWidth = 1400, MapView = true, Filter = "NeedsAttention", LastExportFolder = "C:\\x" }.Save(path);
        var back = AppSettings.Load(path);
        Assert.Equal(1400, back.WindowWidth);
        Assert.True(back.MapView);
        Assert.Equal("NeedsAttention", back.Filter);
        File.WriteAllText(path, "{ not json");
        Assert.NotNull(AppSettings.Load(path));
    }

    [Theory]
    [InlineData(1, 100, 10, "")]
    [InlineData(50, 100, 60, " · about 60 s left")]
    [InlineData(10, 100, 60, " · about 9 min left")]
    [InlineData(99, 100, 60, " · a few seconds left")]
    public void Time_left(int done, int total, int seconds, string expected) =>
        Assert.Equal(expected, MainViewModel.TimeLeft(TimeSpan.FromSeconds(seconds), done, total));
}
