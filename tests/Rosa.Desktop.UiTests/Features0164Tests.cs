using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using CommunityToolkit.Mvvm.Input;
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

/// <summary>0.16.4: cleaning up: Delete field day, Remove from ROSA, Start over, More library options.</summary>
public class Features0164Tests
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
    public async Task Deleting_a_field_day_takes_its_copies_to_the_Recycle_Bin()
    {
        var e = await Start();
        var recycled = new List<string>();
        RecycleBin.Override = f => { recycled.Add(f); File.Delete(f); };
        try
        {
            var before = e.Vm.AllPhotos.Count;
            var fd = e.Vm.FieldDays;
            fd.ShowDialog();
            var a = NewPhoto("phone_dublin.jpg", "IMG_TEST_1.jpg");
            await fd.ChoosePhotoFilesAsync(new[] { a });
            Assert.True(Ui.WaitFor(() => !fd.IsBusy && fd.Days.Count > 0, 20000), fd.ListingText);
            fd.Days[0].PickCommand.Execute(null);
            Assert.True(Ui.WaitFor(() => !fd.IsBusy && !fd.IsPreviewing && fd.CanCopy, 30000), fd.PreviewText);
            await fd.CopyAndScanCommand.ExecuteAsync(null);
            Assert.True(Ui.WaitFor(() => fd.Screen.IsOpen, 20000));
            Assert.Equal(before + 1, e.Vm.AllPhotos.Count);
            var day = e.Repo.GetFieldDays().Single();
            var copy = Path.Combine(day.Folder, "IMG_TEST_1.jpg");
            Assert.True(File.Exists(copy));

            // on the screen: Delete field day...
            var view = e.W.GetVisualDescendants().OfType<FieldDayView>().Single();
            Assert.True(view.FindControl<Button>("FieldDeleteDay")!.IsEffectivelyVisible);
            string? question = null;
            MainWindow.ConfirmAnswer = q => { question = q; return true; };
            await fd.Screen.DeleteDayCommand.ExecuteAsync(null);
            Assert.StartsWith("Delete the field day", question);
            Assert.Contains("The 1 photo copied for it leaves ROSA", MainWindow.LastConfirmMessage);
            Assert.Empty(e.Repo.GetFieldDays());
            Assert.False(fd.Screen.IsOpen);
            Assert.Equal(before, e.Vm.AllPhotos.Count);
            Assert.Contains(copy, recycled);
            Assert.False(Directory.Exists(day.Folder));   // empty: gone
            Assert.True(File.Exists(a));                   // the original is not touched
            Assert.StartsWith("Deleted the field day", e.Vm.Message);
        }
        finally
        {
            RecycleBin.Override = null;
            End(e);
        }
    }

    [AvaloniaFact]
    public async Task Photos_are_removed_from_where_people_look()
    {
        var e = await Start();
        try
        {
            e.Vm.GoToLibraryCommand.Execute(null);
            Ui.Pump(6);
            var remove = e.W.FindControl<Button>("ToolbarRemove")!;
            e.Vm.SelectedPhoto = null;
            Ui.Pump(2);
            Assert.False(remove.IsVisible);
            var first = e.Vm.Photos[0];
            e.Vm.SelectedPhoto = first;
            Ui.Pump(4);
            Assert.True(remove.IsVisible);
            var grid = e.W.FindControl<DataGrid>("PhotoGrid")!;
            Assert.Contains(grid.ContextMenu!.Items.OfType<MenuItem>(), m => (string?)m.Header == "Remove from ROSA");

            // Delete in the list removes, Ctrl+Z puts it back
            var count = e.Vm.AllPhotos.Count;
            grid.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Delete, Source = grid });
            Ui.Pump(4);
            Assert.Equal(count - 1, e.Vm.AllPhotos.Count);
            Assert.StartsWith("Removed ", e.Vm.Message);
            Assert.EndsWith(" from ROSA.", e.Vm.Message);
            e.Vm.UndoCommand.Execute(null);
            Ui.Pump(4);
            Assert.Equal(count, e.Vm.AllPhotos.Count);
        }
        finally
        {
            End(e);
        }
    }

    [AvaloniaFact]
    public async Task Start_over_saves_a_backup_first_and_library_files_are_out_of_the_way()
    {
        var e = await Start();
        try
        {
            MainViewModel.BackupFolderOverride = Ui.Temp("-backups");
            Assert.False(e.W.FindControl<Button>("ToolbarRemove")!.IsVisible);   // on Home: nothing to remove in sight
            e.Vm.OpenSettingsCommand.Execute(null);
            Assert.True(Ui.WaitFor(() => !e.Vm.IsMeasuringStorage, 20000));
            var settings = e.W.GetVisualDescendants().OfType<SettingsView>().Single();
            var more = settings.FindControl<Expander>("MoreLibraryOptions")!;
            Assert.False(more.IsExpanded);
            Assert.StartsWith($"{e.Vm.AllPhotos.Count} photos · 0 field days · ", e.Vm.LibrarySummary);
            settings.FindControl<Button>("StartOver")!.BringIntoView();
            Ui.Pump(4);
            Ui.Shot(e.W, "164-library-settings.png");

            // a restored backup library shows up in Storage, to be deleted
            File.WriteAllText(Path.Combine(AppPaths.DataFolder, "library-restored-20261201-120000.db"), "x");
            await e.Vm.RefreshStorageAsync();
            var restored = e.Vm.StorageParts.Single(r => r.Part.Kind == StorageKind.RestoredLibraries);
            await restored.DeleteCommand.ExecuteAsync(null);
            Assert.False(File.Exists(Path.Combine(AppPaths.DataFolder, "library-restored-20261201-120000.db")));

            // Start over: a backup zip first, then the library, copies and thumbnails after ROSA closes; ROSA starts again
            var quit = 0;
            e.Vm.QuitRequested += () => quit++;
            await e.Vm.StartOverCommand.ExecuteAsync(null);
            var zip = Assert.Single(Directory.GetFiles(MainViewModel.BackupFolderOverride!, "*.zip"));
            Assert.Contains("before starting over", zip);
            var plan = Assert.Single(e.Plans);
            Assert.True(plan.StartAgain);
            Assert.Contains(e.Repo.DatabasePath, plan.Paths);
            Assert.Contains(Path.Combine(AppPaths.DataFolder, "thumbs"), plan.Paths);
            Assert.Equal(1, quit);
        }
        finally
        {
            MainViewModel.BackupFolderOverride = null;
            End(e);
        }
    }
}
