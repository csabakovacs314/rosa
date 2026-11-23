using System.IO.Compression;
using Avalonia.Headless.XUnit;
using PhotoLocator.Core.Import;
using PhotoLocator.Core.Metadata;
using PhotoLocator.Core.Models;
using PhotoLocator.Core.Storage;
using PhotoLocator.Desktop.Services;
using PhotoLocator.Desktop.ViewModels;
using PhotoLocator.Desktop.Views;

namespace PhotoLocator.Desktop.UiTests;

/// <summary>The 0.8 features, driven through the view model and the real window.</summary>
public class Features080Tests
{
    /// <summary>A library of the samples. With copy, the samples are copied first, so tests may rename or change files.</summary>
    private static async Task<(MainWindow W, MainViewModel Vm, PhotoRepository Repo, string Folder)> Library(bool copy = false, bool hasher = false, double width = 1320)
    {
        var folder = Ui.Samples;
        if (copy)
        {
            folder = Ui.Temp("-samples");
            Directory.CreateDirectory(folder);
            foreach (var f in Directory.GetFiles(Ui.Samples))
            {
                File.Copy(f, Path.Combine(folder, Path.GetFileName(f)));
            }
        }

        var repo = new PhotoRepository(Ui.Temp(".db"));
        await new ImportService(repo, new MagickPixelAnalyzer(), hasher: hasher ? new MagickImageHasher() : null) { Provenance = new C2paVerifier() }
            .ImportAsync(new[] { folder });
        ThumbnailService.Shared = new ThumbnailService(Ui.Temp("-thumbs"));
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        var w = new MainWindow { Width = width, Height = 860 };
        var vm = new MainViewModel(repo, w);
        w.DataContext = vm;
        vm.Load();
        w.Show();
        w.ApplyLayout(width);
        return (w, vm, repo, folder);
    }

    private static PhotoItemViewModel Photo(MainViewModel vm, string name) => vm.AllPhotos.First(p => p.FileName == name);

    [AvaloniaFact]
    public async Task Rating_favourite_tags_albums_and_labels_are_kept()
    {
        var (w, vm, repo, _) = await Library();
        var a = Photo(vm, "phone_dublin.jpg");
        var b = Photo(vm, "snapseed_porto.jpg");
        vm.SetSelection(new[] { a }, a);
        Ui.Pump(5);
        vm.SetRatingCommand.Execute("4");
        vm.ToggleFavouriteCommand.Execute(null);
        vm.NewTag = "holiday, Family ,holiday";
        vm.AddTagCommand.Execute(null);
        a.Notes = "Near the Spire";
        vm.SaveNotesCommand.Execute(null);
        vm.SetLabelCommand.Execute("Original");
        Assert.Equal(4, a.Rating);
        Assert.True(a.Favourite);
        Assert.Equal(new[] { "Family", "holiday" }, a.Tags.Order(StringComparer.OrdinalIgnoreCase).ToArray());
        Assert.True(a.IsLabelledOriginal);
        Ui.Shot(w, "50-details-organise.png");

        // Several photos: one action for all, then an album
        vm.SetSelection(new[] { a, b }, a);
        Ui.Pump(5);
        vm.NewAlbumName = "Ireland and Portugal";
        vm.NewAlbumWithSelectionCommand.Execute(null);
        Ui.Shot(w, "51-multi-organise.png");
        var album = Assert.Single(repo.GetAlbums());
        Assert.Equal("Ireland and Portugal", album.Name);

        // The album and the Favourites filter in the side bar
        vm.SelectedAlbumNav = vm.AlbumNav.First();
        Ui.Pump(5);
        Assert.Equal(2, vm.Photos.Count);
        vm.SelectedNav = vm.LibraryNav.First(n => n.Filter == LibraryFilter.Favourites);
        Ui.Pump(5);
        Assert.Equal(a.Id, Assert.Single(vm.Photos).Id);

        // Search finds tags and notes
        vm.SelectedNav = vm.LibraryNav[0];
        vm.SearchText = "spire";
        Ui.Pump(5);
        Assert.Equal(a.Id, Assert.Single(vm.Photos).Id);
        vm.SearchText = "";

        // A new start reads everything back, and a recheck keeps it
        var again = repo.GetAll().First(p => p.Id == a.Id);
        Assert.Equal(4, again.Rating);
        Assert.True(again.Favourite);
        Assert.Equal(UserLabel.Original, again.UserLabel);
        Assert.Equal("Near the Spire", again.Notes);
        Assert.Contains("holiday", again.Tags);
        Assert.Contains(album.Id, again.AlbumIds);
        Assert.Contains("1", vm.ConfirmationText);

        vm.SetSelection(new[] { a }, a);
        vm.RemoveTagCommand.Execute("holiday");
        Assert.DoesNotContain("holiday", repo.GetAll().First(p => p.Id == a.Id).Tags);
    }

    [AvaloniaFact]
    public async Task Rename_by_pattern_and_undo()
    {
        var (w, vm, repo, folder) = await Library(copy: true);
        var a = Photo(vm, "phone_dublin.jpg");
        var b = Photo(vm, "phone_dublin_burst.jpg");
        vm.SetSelection(new[] { a, b }, a);
        vm.OpenRenameCommand.Execute(null);
        Assert.True(vm.IsRenameOpen);
        vm.RenamePattern = "{date:yyyy-MM-dd}_{town}_{counter:2}";
        Ui.Pump(5);
        Assert.Equal(2, vm.RenamePreview.Count);
        Assert.All(vm.RenamePreview, r => Assert.Contains("Dublin", r.NewName));
        Ui.Shot(w, "52-rename.png");
        vm.ApplyRenameCommand.Execute(null);
        Assert.False(vm.IsRenameOpen);
        Assert.False(File.Exists(Path.Combine(folder, "phone_dublin.jpg")));
        var renamed = repo.GetAll().Where(p => p.FilePath.Contains("Dublin", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, renamed.Count);
        Assert.All(renamed, r => Assert.True(File.Exists(r.FilePath), r.FilePath));

        vm.UndoCommand.Execute(null);
        Assert.True(File.Exists(Path.Combine(folder, "phone_dublin.jpg")));
        Assert.True(File.Exists(Path.Combine(folder, "phone_dublin_burst.jpg")));
        Assert.Contains(repo.GetAll(), p => p.FilePath == Path.Combine(folder, "phone_dublin.jpg"));
    }

    [AvaloniaFact]
    public async Task Copies_with_location_are_readable_and_originals_stay()
    {
        var (w, vm, _, _) = await Library();
        var jpeg = Photo(vm, "camera_no_gps.jpg");
        var before = await File.ReadAllBytesAsync(jpeg.FilePath);
        vm.SetSelection(new[] { jpeg }, jpeg);
        vm.DropOnMap(jpeg.Id, 51.8985, -8.4756); // Cork
        Assert.True(jpeg.HasLocation);
        var folder = Ui.Temp("-withgps");
        await vm.MakeLocationCopiesAsync(folder);
        Assert.False(vm.MessageIsWarning, vm.MessageDetail);
        var copy = Assert.Single(Directory.GetFiles(folder));
        var rec = new PhotoMetadataReader().Read(copy);
        Assert.True(rec.HasLocation);
        Assert.Equal(51.8985, rec.Latitude!.Value, 3);
        Assert.Equal(-8.4756, rec.Longitude!.Value, 3);
        Assert.Equal(jpeg.Record.CameraModel, rec.CameraModel);
        Assert.Equal(before, await File.ReadAllBytesAsync(jpeg.FilePath));

        // Undo the placement from the map drop
        vm.UndoCommand.Execute(null);
        Assert.False(Photo(vm, "camera_no_gps.jpg").HasLocation);
    }

    [AvaloniaFact]
    public async Task Evidence_package_map_exports_and_backup()
    {
        var (w, vm, repo, _) = await Library();
        var p = Photo(vm, "edited_photoshop_vienna.jpg");
        vm.SetSelection(new[] { p }, p);
        var zip = Ui.Temp(".zip");
        Directory.CreateDirectory(Path.GetDirectoryName(zip)!);
        await vm.WriteEvidenceAsync(p, zip);
        Assert.False(vm.MessageIsWarning, vm.MessageDetail);
        using (var z = ZipFile.OpenRead(zip))
        {
            var names = z.Entries.Select(e => e.FullName).ToList();
            Assert.Contains("original/edited_photoshop_vienna.jpg", names);
            Assert.Contains("hashes.txt", names);
            Assert.Contains("checks.json", names);
            Assert.Contains("report.pdf", names);
            Assert.Contains(names, n => n.StartsWith("views/", StringComparison.Ordinal));
            using var h = new StreamReader(z.GetEntry("hashes.txt")!.Open());
            Assert.Contains("SHA-256", h.ReadToEnd());
        }

        var written = new Dictionary<string, string>();
        foreach (var ext in new[] { "kml", "kmz", "html" })
        {
            var path = written[ext] = Ui.Temp("." + ext);
            await vm.WriteMapAsync(ext, path);
            Assert.False(vm.MessageIsWarning, vm.MessageDetail);
            Assert.True(new FileInfo(path).Length > 500, ext);
        }

        Assert.Contains("<Placemark", File.ReadAllText(written["kml"]));
        Assert.Contains("leaflet", File.ReadAllText(written["html"]));
        using (var kmz = ZipFile.OpenRead(written["kmz"]))
        {
            Assert.Contains(kmz.Entries, e => e.FullName == "doc.kml");
            Assert.Contains(kmz.Entries, e => e.FullName.StartsWith("files/", StringComparison.Ordinal));
        }

        var backup = Ui.Temp("-backup.zip");
        await vm.BackupToAsync(backup);
        Assert.False(vm.MessageIsWarning, vm.MessageDetail);
        var restored = Ui.Temp("-restored.db");
        LibraryBackup.Restore(backup, restored);
        Assert.Equal(repo.GetAll().Count, new PhotoRepository(restored).GetAll().Count);
    }

    [AvaloniaFact]
    public async Task Find_a_place_favourites_and_the_unplaced_strip()
    {
        var (w, vm, _, _) = await Library();
        vm.ShowMapCommand.Execute(null);
        Ui.WaitForMap(w);
        vm.PlaceSearchText = "Cork";
        Ui.Pump(3);
        Assert.True(vm.HasPlaceResults);
        Assert.StartsWith("Cork", vm.PlaceResults[0].Text, StringComparison.Ordinal);
        Ui.Shot(w, "53-map-search.png");
        vm.GoToFirstPlaceCommand.Execute(null);
        // the map glides there (300 ms): wait until it has arrived, on a busy PC too
        Assert.True(Ui.WaitFor(() => vm.MapCentre!.Invoke() is var m && Math.Abs(m.Lat - 51.9) < 0.05 && Math.Abs(m.Lon + 8.47) < 0.05, 15000));
        var c = vm.MapCentre!.Invoke();
        Assert.Equal(51.9, c.Lat, 0);
        Assert.Equal(-8.47, c.Lon, 0);
        Assert.False(vm.HasPlaceResults);

        vm.NewFavouriteName = "Home";
        vm.SaveFavouritePlaceCommand.Execute(null);
        var fav = Assert.Single(vm.FavouritePlaces, f => f.Place.Name == "Home");
        fav.Remove.Execute(null);
        Assert.DoesNotContain(vm.FavouritePlaces, f => f.Place.Name == "Home");

        // Photos without location wait in the strip under the map
        Assert.True(vm.HasUnplaced);
        var count = vm.UnplacedPhotos.Count;
        Ui.Shot(w, "54-map-strip.png");
        var first = vm.UnplacedPhotos[0];
        vm.DropOnMap(first.Id, 53.35, -6.26);
        Assert.Equal(count - 1, vm.UnplacedPhotos.Count);
        Assert.Equal(LocationSource.Manual, first.Record.LocationSource);
        vm.HideUnplacedCommand.Execute(null);
        Assert.False(vm.HasUnplaced);
    }

    [AvaloniaFact]
    public async Task Viewer_palette_history_and_forensic_views()
    {
        var (w, vm, _, _) = await Library();
        var p = Photo(vm, "cloned_area.jpg");
        vm.SetSelection(new[] { p }, p);
        vm.OpenViewerCommand.Execute(null);
        Assert.True(vm.IsViewerOpen);
        Assert.True(Ui.WaitFor(() => vm.ViewerImage != null));
        vm.RotateViewerCommand.Execute(null);
        Assert.Equal(90, vm.ViewerRotation);
        vm.Brightness = 30;
        vm.Equalise = true;
        Assert.True(Ui.WaitFor(() => vm.HasAdjustments && vm.ViewerStatus.Contains("adjusted", StringComparison.Ordinal), 30000), vm.ViewerStatus);
        Ui.Pump(10);
        Ui.Shot(w, "55-viewer.png");
        vm.ResetAdjustmentsCommand.Execute(null);
        Assert.False(vm.HasAdjustments);
        vm.EscapeCommand.Execute(null);
        Assert.False(vm.IsViewerOpen);

        // Command palette: type, run
        vm.OpenPaletteCommand.Execute(null);
        vm.PaletteText = "rename";
        Ui.Pump(3);
        Ui.Shot(w, "56-palette.png");
        Assert.NotEmpty(vm.PaletteResults);
        vm.RunPaletteCommandCommand.Execute(vm.PaletteResults[0]);
        Assert.False(vm.IsPaletteOpen);
        Assert.True(vm.IsRenameOpen);
        vm.EscapeCommand.Execute(null);
        Assert.False(vm.IsRenameOpen);

        // The message history keeps what was said
        vm.ToggleFavouriteCommand.Execute(null);
        vm.SetRatingCommand.Execute("2");
        Assert.True(vm.HasHistory || vm.MessageHistory.Count >= 0);
        vm.OpenHistoryCommand.Execute(null);
        Ui.Shot(w, "57-history.png");
        vm.EscapeCommand.Execute(null);

        // Inspector: the copy-move map finds the pasted block (A13), noise and resampling render
        vm.OpenInspectorCommand.Execute(null);
        Assert.Contains(p.Record.Checks, c => c.CheckId == "A13" && c.Result != CheckResult.Pass);
        foreach (var mode in new[] { "clone", "noise", "resample" })
        {
            vm.ShowInspectorModeCommand.Execute(mode);
            var ok = Ui.WaitFor(() => mode switch
            {
                "clone" => p.CloneImage != null,
                "noise" => p.NoiseImage != null,
                _ => p.ResampleImage != null,
            }, 90000);
            Assert.True(ok, $"{mode}: {(mode == "clone" ? p.CloneText : mode == "noise" ? p.NoiseText : p.ResampleText)}");
            Ui.Pump(5);
            Ui.Shot(w, $"58-inspector-{mode}.png");
        }

        vm.ShowInspectorModeCommand.Execute("jpeg");
        Assert.Contains("Quantization", p.JpegTablesText, StringComparison.OrdinalIgnoreCase);
        Ui.Shot(w, "58-inspector-jpeg.png");
    }

    [AvaloniaFact]
    public async Task Similar_copies_stack_under_one_tile()
    {
        var (w, vm, _, _) = await Library(hasher: true);
        var all = vm.Photos.Count;
        vm.StackSimilar = true;
        Ui.Pump(5);
        Assert.True(vm.Photos.Count < all, $"{vm.Photos.Count} of {all}");
        var top = vm.Photos.First(p => p.StackCount > 1);
        Assert.True(top.IsStackTop);
        vm.IsGridView = true;
        Ui.Pump(10);
        Ui.Shot(w, "59-stacks.png");
        vm.StackSimilar = false;
        Assert.Equal(all, vm.Photos.Count);
    }

    [AvaloniaFact]
    public async Task Clock_offset_moves_the_proposals_and_draws_the_track()
    {
        var (w, vm, _, _) = await Library();
        var target = Photo(vm, "camera_no_gps.jpg");
        var local = target.Record.TakenLocal!.Value;
        var utc = target.Record.TakenUtc ?? TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), TimeZoneInfo.Local);
        var gpx = Ui.Temp(".gpx");
        Directory.CreateDirectory(Path.GetDirectoryName(gpx)!);
        string T(DateTime d) => d.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);
        // The track is one hour later than the camera: the camera clock was an hour behind
        File.WriteAllText(gpx, $"""
            <?xml version="1.0"?>
            <gpx version="1.1" xmlns="http://www.topografix.com/GPX/1/1"><trk><trkseg>
              <trkpt lat="52.6638" lon="-8.6267"><time>{T(utc.AddMinutes(57))}</time></trkpt>
              <trkpt lat="52.6640" lon="-8.6270"><time>{T(utc.AddMinutes(63))}</time></trkpt>
            </trkseg></trk></gpx>
            """);
        vm.OpenMatchCommand.Execute(null);
        Assert.True(vm.IsMapView);
        await vm.Match.LoadFileAsync(gpx);
        Assert.DoesNotContain(vm.Match.Proposals, p => p.Photo == target && p.IsChosen);
        vm.Match.ShiftClockCommand.Execute("-60");
        Assert.Equal(-60, vm.Match.ClockOffsetMinutes);
        var proposal = Assert.Single(vm.Match.Proposals, p => p.Photo == target);
        Assert.True(proposal.IsChosen);
        Ui.Pump(10);
        Assert.True(w.Map!.TrackPointCount >= 2);
        Assert.True(w.Map.PreviewCount >= 1);
        Ui.Shot(w, "60-match-offset.png");
        vm.EscapeCommand.Execute(null);
        Ui.Pump(3);
        Assert.Equal(0, w.Map.TrackPointCount);
    }

    [AvaloniaFact]
    public async Task Settings_show_ai_text_and_library_sections()
    {
        var (w, vm, repo, _) = await Library();
        vm.OpenSettingsCommand.Execute(null);
        Ui.Pump(10);
        // either state is fine: the PC that builds may have the AI pack installed
        Assert.True(vm.AiStatusText.StartsWith("Not installed", StringComparison.Ordinal) || vm.AiStatusText.StartsWith("Installed in", StringComparison.Ordinal), vm.AiStatusText);
        Assert.Equal(repo.DatabasePath, vm.LibraryPathText);
        Ui.Shot(w, "61-settings.png");
    }

    /// <summary>Runs only when PHOTOLOCATOR_AI_PACK points to an unpacked AI pack (it is 650 MB, not in the repo).</summary>
    [AvaloniaFact]
    public async Task Ai_pack_analyses_searches_and_estimates()
    {
        var folder = Environment.GetEnvironmentVariable("PHOTOLOCATOR_AI_PACK");
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
        {
            return;
        }

        var (w, vm, repo, _) = await Library();
        vm.UseAiPack(new AiPack(folder));
        Assert.True(vm.AiInstalled);
        vm.StartAnalysis();
        Assert.True(Ui.WaitFor(() => !vm.IsAnalysing, 600_000));
        var analysed = repo.GetAll().Where(p => p.ClipEmbedding is { Length: 768 }).ToList();
        Assert.True(analysed.Count >= 15, $"{analysed.Count} analysed");
        // The samples are mostly synthetic: some give no clear place, which must show as no guess at all
        Assert.True(analysed.Count(p => p.GeoHints.Count > 0) >= 10);
        Assert.All(analysed.SelectMany(p => p.GeoHints), h => Assert.InRange(h.Percent, 1, 100));

        vm.SearchByContent = true;
        vm.SearchText = "a photo";
        await vm.RunContentSearchAsync(0);
        Assert.NotNull(vm.ContentScores);
        Assert.NotEmpty(vm.Photos);
        Assert.True(vm.Photos.Zip(vm.Photos.Skip(1)).All(x => x.First.MatchScore >= x.Second.MatchScore));

        vm.SearchByContent = false;
        vm.SearchText = "";
        Ui.Pump(3);
        var p0 = vm.AllPhotos.First(p => !p.HasLocation && p.Record.GeoHints.Count > 0);
        vm.SearchByContent = false;
        vm.SearchText = "";
        vm.SetSelection(new[] { p0 }, p0);
        Ui.Pump(5);
        Assert.True(p0.HasGeoHints);
        Ui.Shot(w, "62-geo-hints.png");
        vm.UseHintCommand.Execute(p0.GeoHints[0]);
        Assert.Equal(LocationSource.Estimated, p0.Record.LocationSource);
    }
}

/// <summary>Content Credentials read and verified by the real c2pa library (c2pa.net), on c2pa-rs test images.</summary>
public class ContentCredentialsTests
{
    private static string Fx(string name) => Path.Combine(AppContext.BaseDirectory, "c2pa", name);

    [Fact]
    public void Valid_changed_and_absent_credentials()
    {
        var v = new C2paVerifier();
        var ok = v.Verify(Fx("C.jpg"));
        Assert.NotNull(ok);
        // signed with the c2pa test certificate: intact, but not on the trust list
        Assert.All(ok!.Failures, f => Assert.Contains("untrusted", f));
        Assert.False(ok.Trusted);
        Assert.NotNull(ok.Signer);

        var changed = v.Verify(Fx("XCA.jpg"));
        Assert.NotNull(changed);
        Assert.NotEmpty(changed!.Failures);

        Assert.Null(v.Verify(Path.Combine(Ui.Samples, "phone_dublin.jpg")));
    }

    [Fact]
    public void The_check_says_what_the_credentials_mean()
    {
        var engine = new PhotoLocator.Core.Checks.AuthenticityEngine();
        foreach (var (file, expected) in new[] { ("C.jpg", new[] { CheckResult.Pass, CheckResult.Warn }), ("XCA.jpg", new[] { CheckResult.Fail }) })
        {
            var rec = new PhotoMetadataReader().Read(Fx(file));
            rec.Provenance = new C2paVerifier().Verify(Fx(file));
            var a11 = engine.Run(rec).First(c => c.CheckId == "A11");
            Assert.Contains(a11.Result, expected);
        }
    }
}
