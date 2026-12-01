using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Microsoft.Data.Sqlite;
using Rosa.Core.Import;
using Rosa.Core.Metadata;
using Rosa.Core.Species;
using Rosa.Core.Storage;
using Rosa.Desktop.Figures;
using Rosa.Desktop.Services;
using Rosa.Desktop.ViewModels;
using Rosa.Desktop.Views;

namespace Rosa.Desktop.UiTests;

/// <summary>0.16.3: Settings > Storage on this PC, and single photos added to field days.</summary>
public class Features0163Tests
{
    private static readonly Lazy<SpeciesIndex> Species = new(() =>
    {
        var ix = new SpeciesIndex(Path.Combine(Path.GetTempPath(), "rosa-species-test"));
        ix.EnsureReadyAsync().GetAwaiter().GetResult();
        return ix;
    });

    private sealed record Env(MainWindow W, MainViewModel Vm, PhotoRepository Repo, string Local, string Copies, List<StoragePlan> Plans);

    /// <summary>A library of the samples, in a %LOCALAPPDATA% of its own (so nothing real is ever deleted).</summary>
    private static async Task<Env> Start()
    {
        var local = Ui.Temp("-local");
        Directory.CreateDirectory(local);
        AppPaths.LocalAppDataOverride = local;
        SpeciesIndex.Shared = Species.Value;
        TileFetcher.Shared.Offline = true;
        PreviewEngine.Synchronous = true;
        FieldDayViewModel.NoPictures = true;
        MainWindow.ConfirmAnswer = _ => true;
        PlantNetClient.HandlerOverride = new FakePlantNet();
        GbifClient.HandlerOverride = new FakeGbifNearby();
        var plans = new List<StoragePlan>();
        Storage.PlanRunner = plans.Add;
        var repo = new PhotoRepository(Path.Combine(AppPaths.DataFolder, "library.db"));
        await new ImportService(repo, new MagickPixelAnalyzer()).ImportAsync(new[] { Ui.Samples });
        ThumbnailService.Shared = new ThumbnailService(Path.Combine(AppPaths.DataFolder, "thumbs"));
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        var copies = Path.Combine(AppPaths.DataFolder, "Field days");
        var w = new MainWindow { Width = 1500, Height = 950 };
        var vm = new MainViewModel(repo, w, new AppSettings { StartOnHome = true, FieldDaysFolder = copies });
        w.DataContext = vm;
        vm.Load();
        w.Show();
        w.ApplyLayout(1500);
        Ui.Pump(10);
        return new Env(w, vm, repo, local, copies, plans);
    }

    private static void End(Env e)
    {
        e.Vm.FieldDays.Close();
        e.Vm.FieldDays.Screen.Close();
        var idle = e.Vm.FieldDays.WhenIdle();
        Ui.WaitFor(() => idle.IsCompleted, 30000);
        Ui.Pump(10);
        MainWindow.ConfirmAnswer = null;
        PlantNetClient.HandlerOverride = null;
        GbifClient.HandlerOverride = null;
        Storage.PlanRunner = null;
        AppPaths.LocalAppDataOverride = null;
        ThumbnailService.Shared = new ThumbnailService(Ui.Temp("-thumbs"));
        e.W.Close();
    }

    private static DateOnly DayOf(string sample) =>
        DateOnly.FromDateTime(new PhotoMetadataReader().Read(Path.Combine(Ui.Samples, sample)).TakenLocal!.Value);

    /// <summary>A photo the library does not have yet: a sample with a few bytes after its end (still a valid JPEG).</summary>
    private static string NewPhoto(string sample, string name)
    {
        var dir = Ui.Temp("-phone");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, name);
        File.Copy(Path.Combine(Ui.Samples, sample), path);
        File.AppendAllText(path, Guid.NewGuid().ToString());
        return path;
    }

    private static async Task<FieldDayViewModel> OpenLibraryDay(Env e, DateOnly day)
    {
        var fd = e.Vm.FieldDays;
        e.Vm.OpenFieldDaysCommand.Execute(null);
        await fd.ChooseLibraryCommand.ExecuteAsync(null);
        Assert.True(Ui.WaitFor(() => !fd.IsBusy && !fd.IsPreviewing && fd.Days.Count > 0, 30000), fd.PreviewText);
        fd.Days.First(d => d.Day == day).PickCommand.Execute(null);
        Assert.True(Ui.WaitFor(() => !fd.IsBusy && !fd.IsPreviewing && fd.CanCopy, 30000), fd.PreviewText);
        await fd.CopyAndScanCommand.ExecuteAsync(null);
        Assert.True(Ui.WaitFor(() => fd.Screen.IsOpen, 20000));
        Ui.Pump(10);
        return fd.Screen;
    }

    [AvaloniaFact]
    public async Task Storage_lists_each_part_and_deletes_it()
    {
        var e = await Start();
        try
        {
            var data = AppPaths.DataFolder;
            Assert.StartsWith(e.Local, data);
            Directory.CreateDirectory(Path.Combine(data, "tiles", "topo"));
            File.WriteAllBytes(Path.Combine(data, "tiles", "topo", "1.png"), new byte[300_000]);
            Directory.CreateDirectory(Path.Combine(data, "thumbs"));
            File.WriteAllBytes(Path.Combine(data, "thumbs", "a.jpg"), new byte[2_000_000]);
            File.WriteAllBytes(Path.Combine(data, $"species-{SpeciesIndex.DataVersion}.db"), new byte[100]);
            File.WriteAllText(Path.Combine(data, "species-lists.json"), "[]");
            var legacy = AppPaths.LegacyDataFolder;
            Directory.CreateDirectory(legacy);
            File.WriteAllBytes(Path.Combine(legacy, "library.db"), new byte[5000]);
            File.WriteAllText(Path.Combine(legacy, "MOVED TO ROSA.txt"), "moved");

            // Settings measures the parts
            e.Vm.OpenSettingsCommand.Execute(null);
            Assert.True(Ui.WaitFor(() => !e.Vm.IsMeasuringStorage && e.Vm.StorageParts.Count > 0, 20000));
            var names = e.Vm.StorageParts.Select(r => r.Name).ToList();
            Assert.Equal(new[] { "Map tiles", "Thumbnails and previews", "Plant list", "AI pack", "Field day copies", "Library", "Old PhotoLocator folder" }, names);
            var tiles = e.Vm.StorageParts.Single(r => r.Part.Kind == StorageKind.Tiles);
            Assert.Equal("less than 1 MB", tiles.SizeText);
            Assert.Equal("2 MB", e.Vm.StorageParts.Single(r => r.Part.Kind == StorageKind.Thumbnails).SizeText);
            Assert.False(e.Vm.StorageParts.Single(r => r.Part.Kind == StorageKind.AiPack).CanDelete);   // nothing there
            Assert.DoesNotContain(e.Vm.StorageParts.Single(r => r.Part.Kind == StorageKind.PlantList).Part.Paths, p => p.EndsWith(".json", StringComparison.Ordinal));
            Assert.StartsWith("ROSA keeps ", e.Vm.StorageText);
            var view = e.W.GetVisualDescendants().OfType<SettingsView>().Single();
            Ui.Pump(6);
            view.FindControl<StackPanel>("StorageSection")!.BringIntoView();
            Ui.Shot(e.W, "163-storage.png");

            // a cache goes at once, its folder stays for the cache to fill again
            await tiles.DeleteCommand.ExecuteAsync(null);
            Assert.False(File.Exists(Path.Combine(data, "tiles", "topo", "1.png")));
            Assert.True(Directory.Exists(Path.Combine(data, "tiles")));
            Assert.Equal("Deleted from this PC: Map tiles", e.Vm.Message);
            Assert.Empty(e.Plans);

            // the old PhotoLocator folder too; the library is not moved again from it
            await e.Vm.StorageParts.Single(r => r.Part.Kind == StorageKind.OldFolder).DeleteCommand.ExecuteAsync(null);
            Assert.False(Directory.Exists(legacy));
            Assert.DoesNotContain(e.Vm.StorageParts, r => r.Part.Kind == StorageKind.OldFolder);

            // the library is in use: deleted after ROSA closes, and ROSA starts again
            var quit = 0;
            e.Vm.QuitRequested += () => quit++;
            await e.Vm.StorageParts.Single(r => r.Part.Kind == StorageKind.Library).DeleteCommand.ExecuteAsync(null);
            var plan = Assert.Single(e.Plans);
            Assert.True(plan.StartAgain);
            Assert.Contains(e.Repo.DatabasePath, plan.Paths);
            Assert.Equal(1, quit);
            Assert.Equal(Environment.ProcessId, plan.WaitForProcess);

            // everything: ROSA's folder and the old one, and ROSA stays closed
            e.Plans.Clear();
            await e.Vm.DeleteAllStorageCommand.ExecuteAsync(null);
            var all = Assert.Single(e.Plans);
            Assert.False(all.StartAgain);
            Assert.Contains(data, all.Paths);
            Assert.Contains(legacy, all.Paths);

            // what the second Rosa.exe does (on a copy: this window still uses the library)
            SqliteConnection.ClearAllPools();
            var copy = Path.Combine(Ui.Temp("-plan"), "library.db");
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(e.Repo.DatabasePath, copy);
            File.WriteAllText(copy + "-wal", "");
            Assert.Empty(Storage.Run(new StoragePlan { Paths = { copy, copy + "-wal", copy + "-shm" } }));
            Assert.False(File.Exists(copy));
            Assert.False(File.Exists(copy + "-wal"));
        }
        finally
        {
            End(e);
        }
    }

    [AvaloniaFact]
    public void Plant_lists_of_earlier_versions_are_cleaned_and_a_moved_library_is_not_moved_again()
    {
        var dir = Ui.Temp("-species");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "species-2026-11-24.db"), "old");
        File.WriteAllText(Path.Combine(dir, "species-2026-11-24.db-wal"), "old");
        File.WriteAllText(Path.Combine(dir, $"species-{SpeciesIndex.DataVersion}.db"), "new");
        File.WriteAllText(Path.Combine(dir, "species-lists.json"), "[]");
        Assert.Equal(2, Storage.CleanOldPlantLists(dir));
        Assert.True(File.Exists(Path.Combine(dir, $"species-{SpeciesIndex.DataVersion}.db")));
        Assert.True(File.Exists(Path.Combine(dir, "species-lists.json")));

        var local = Ui.Temp("-moved");
        var old = Path.Combine(local, AppPaths.LegacyFolderName);
        Directory.CreateDirectory(old);
        File.WriteAllText(Path.Combine(old, "library.db"), "x");
        File.WriteAllText(Path.Combine(old, "MOVED TO ROSA.txt"), "moved");
        Assert.Null(LibraryUpgrade.RunIn(local));
        Assert.False(Directory.Exists(Path.Combine(local, AppPaths.FolderName)));
    }

    [AvaloniaFact]
    public async Task A_single_photo_joins_a_field_day_and_starts_one()
    {
        var e = await Start();
        try
        {
            var s = await OpenLibraryDay(e, DayOf("phone_dublin.jpg"));
            var plants = s.Plants.Count;
            var view = e.W.GetVisualDescendants().OfType<FieldDayView>().Single();
            Assert.True(view.FindControl<Button>("FieldAddPhotos")!.IsEffectivelyVisible);

            // one photo copied from the phone later
            var later = NewPhoto("phone_dublin_burst.jpg", "IMG_20261014_120000.jpg");
            await s.AddPhotoFilesAsync(new[] { later });
            Assert.Equal("1 photo added to the field day.", s.Note);
            Assert.Contains(s.Selected!.Photos, p => p.Photo.Record.FileName == "IMG_20261014_120000.jpg");

            // a burst photo of a plant already there joins that plant instead of making a new one
            Assert.Equal(plants, s.Plants.Count);
            Assert.True(s.Selected!.Photos.Count >= 2);

            // a photo from somewhere else, at another time, is a plant of its own
            var other = NewPhoto("tz_no_offset_galway.jpg", "IMG_20261014_170000.jpg");
            await s.AddPhotoFilesAsync(new[] { other });
            Assert.Equal(plants + 1, s.Plants.Count);
            var day = e.Repo.GetFieldDays().Single();
            Assert.StartsWith(e.Copies, day.Folder);
            Assert.True(File.Exists(Path.Combine(day.Folder, "IMG_20261014_120000.jpg")));

            // again: nothing new; not a photo: said so
            await s.AddPhotoFilesAsync(new[] { later });
            Assert.Equal("These photos are in this field day already.", s.Note);
            var text = Path.Combine(Ui.Temp("-txt"), "notes.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(text)!);
            File.WriteAllText(text, "x");
            await s.AddPhotoFilesAsync(new[] { text });
            Assert.Equal("None of these files is a photo ROSA can read.", s.Note);
            Ui.Shot(e.W, "163-add-photo.png");

            // Storage counts the field day's copies; forgetting them leaves the library and the field days
            s.Close();
            var copies = Storage.Measure(e.Copies, e.Repo.GetFieldDays().Select(d => d.Folder), e.Repo.DatabasePath).Single(p => p.Kind == StorageKind.FieldDayCopies);
            Assert.True(copies.Bytes > 0);
            Storage.ForgetFieldDays(e.Repo.DatabasePath, e.Copies);
            Assert.Empty(e.Repo.GetFieldDays());
            Assert.DoesNotContain(e.Repo.GetAll(), p => p.FileName == "IMG_20261014_120000.jpg");

            // a new field day from two photo files chosen by hand
            e.Vm.Load();
            var fd = e.Vm.FieldDays;
            fd.ShowDialog();
            var a = NewPhoto("tz_no_offset_galway.jpg", "IMG_A.jpg");
            var b = NewPhoto("phone_dublin.jpg", "IMG_B.jpg");
            await fd.ChoosePhotoFilesAsync(new[] { a, b });
            Assert.StartsWith("2 photos: IMG_A.jpg, IMG_B.jpg", fd.SourcePath);
            Assert.True(Ui.WaitFor(() => !fd.IsBusy && fd.Days.Count > 0, 20000), fd.ListingText);
            fd.Days[0].PickCommand.Execute(null);
            Assert.True(Ui.WaitFor(() => !fd.IsBusy && !fd.IsPreviewing && fd.CanCopy, 30000), fd.PreviewText);
            await fd.CopyAndScanCommand.ExecuteAsync(null);
            Assert.True(Ui.WaitFor(() => fd.Screen.IsOpen, 20000));
            Assert.False(fd.Screen.CanCheckForNew);   // files, not a folder to look in again
            Assert.True(fd.Screen.Plants.Count >= 1);
        }
        finally
        {
            End(e);
        }
    }
}
