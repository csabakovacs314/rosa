using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using CommunityToolkit.Mvvm.Input;
using Avalonia.VisualTree;
using Microsoft.Data.Sqlite;
using Rosa.Core.Figures;
using Avalonia.Interactivity;
using Rosa.Core.Import;
using Rosa.Core.Metadata;
using Rosa.Core.Species;
using Rosa.Core.Storage;
using Rosa.Desktop.Figures;
using Rosa.Desktop.Services;
using Rosa.Desktop.ViewModels;
using Rosa.Desktop.Views;

namespace Rosa.Desktop.UiTests;

/// <summary>0.16.6: removing photos from a field day, plant names on its map, symbols spread apart, field days from Figures.</summary>
public class Features0166Tests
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

    /// <summary>What a click at the middle of a control reaches.</summary>
    private static Avalonia.Visual? HitAt(Window w, Control c)
    {
        var p = c.TranslatePoint(new Avalonia.Point(c.Bounds.Width / 2, c.Bounds.Height / 2), w)!.Value;
        return w.InputHitTest(p) as Avalonia.Visual;
    }

    [AvaloniaFact]
    public async Task A_field_day_opened_from_Figures_can_be_used()
    {
        var e = await Start();
        try
        {
            var screen = await OpenLibraryDay(e, DayOf("phone_dublin.jpg"));
            screen.CloseCommand.Execute(null);
            Ui.Pump(5);

            // Figures (from the wizard, so a study is kept), then Add photos > From a field day, then the saved field day
            e.Vm.OpenFiguresCommand.Execute(null);
            Ui.Pump(10);
            e.Vm.Figures.OpenFieldDaysCommand.Execute(null);
            Ui.Pump(5);
            var fd = e.Vm.FieldDays;
            Assert.True(fd.IsOpen);
            fd.Recent[0].OpenCommand.Execute(null);
            Ui.Pump(10);
            Assert.True(fd.Screen.IsOpen);
            var view = e.W.GetVisualDescendants().OfType<FieldDayView>().Single();
            Assert.True(view.IsEffectivelyVisible);
            Ui.Shot(e.W, "166-field-day-from-figures.png");
            foreach (var name in new[] { "FieldOpenIdentify", "FieldDeleteDay", "PlantList" })
            {
                var c = view.FindControl<Control>(name)!;
                Assert.True(c.IsEffectivelyEnabled, name + " disabled");
                var hit = HitAt(e.W, c);
                Assert.True(hit != null && (hit == c || hit.FindAncestorOfType<FieldDayView>() == view),
                    $"{name}: a click reaches {hit?.GetType().Name} in {hit?.FindAncestorOfType<UserControl>()?.GetType().Name}");
            }
        }
        finally
        {
            End(e);
        }
    }

    [AvaloniaFact]
    public async Task Photos_and_plants_added_by_mistake_can_be_removed()
    {
        var e = await Start();
        try
        {
            var screen = await OpenLibraryDay(e, DayOf("phone_dublin.jpg"));
            var before = e.Vm.AllPhotos.Count;
            var plant = screen.Plants.First(p => p.Photos.Count > 1);
            screen.Selected = plant;
            Ui.Pump(3);
            var gone = plant.Photos[^1];
            screen.SelectedPhoto = gone;
            var view = e.W.GetVisualDescendants().OfType<FieldDayView>().Single();
            Assert.True(view.FindControl<Button>("FieldRemovePhoto")!.IsEffectivelyEnabled);
            Assert.True(view.FindControl<Button>("FieldRemovePlant")!.IsEffectivelyEnabled);

            // Delete on the photos of the plant asks first; No changes nothing
            MainWindow.ConfirmAnswer = _ => false;
            var strip = view.FindControl<ListBox>("PlantPhotoStrip")!;
            strip.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Delete, Source = strip });
            Ui.Pump(5);
            Assert.StartsWith("Remove the photo " + gone.FileName, MainWindow.LastConfirmTitle);
            Assert.Contains("stays there", MainWindow.LastConfirmMessage);
            Assert.Contains(gone, screen.Selected!.Photos);

            // Yes: the photo leaves the field day, stays in the library (it was there before), and stays out after Check for new photos
            MainWindow.ConfirmAnswer = _ => true;
            await screen.RemovePhotoCommand.ExecuteAsync(null);
            Assert.DoesNotContain(screen.Plants.SelectMany(p => p.Photos), p => p.Photo.Id == gone.Photo.Id);
            Assert.Equal(before, e.Vm.AllPhotos.Count);
            Assert.Contains("Removed " + gone.FileName, screen.Note);
            await screen.CheckForNewCommand.ExecuteAsync(null);
            Assert.DoesNotContain(screen.Plants.SelectMany(p => p.Photos), p => p.Photo.Id == gone.Photo.Id);
            Ui.Shot(e.W, "166-photo-removed.png");

            // the whole plant, from the list of plants
            var count = screen.Plants.Count;
            screen.Selected = screen.Plants[0];
            await screen.RemovePlantCommand.ExecuteAsync(null);
            Assert.Equal(count - 1, screen.Plants.Count);
            Assert.NotNull(screen.Selected);
        }
        finally
        {
            End(e);
        }
    }

    [AvaloniaFact]
    public async Task A_photo_ROSA_copied_goes_to_the_Recycle_Bin_when_removed()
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
            var b = NewPhoto("phone_dublin.jpg", "IMG_TEST_2.jpg");
            await fd.ChoosePhotoFilesAsync(new[] { a, b });
            Assert.True(Ui.WaitFor(() => !fd.IsBusy && fd.Days.Count > 0, 20000), fd.ListingText);
            fd.Days[0].PickCommand.Execute(null);
            Assert.True(Ui.WaitFor(() => !fd.IsBusy && !fd.IsPreviewing && fd.CanCopy, 30000), fd.PreviewText);
            await fd.CopyAndScanCommand.ExecuteAsync(null);
            Assert.True(Ui.WaitFor(() => fd.Screen.IsOpen, 20000));
            Assert.Equal(before + 2, e.Vm.AllPhotos.Count);
            var screen = fd.Screen;
            var photo = screen.Plants.SelectMany(p => p.Photos).Single(p => p.FileName == "IMG_TEST_2.jpg");
            screen.Selected = screen.Plants.First(p => p.Photos.Contains(photo));
            screen.SelectedPhoto = photo;
            await screen.RemovePhotoCommand.ExecuteAsync(null);
            Assert.Contains("ROSA copied it for this field day", MainWindow.LastConfirmMessage);
            Assert.Equal(before + 1, e.Vm.AllPhotos.Count);
            Assert.Contains(recycled, f => Path.GetFileName(f) == "IMG_TEST_2.jpg");
            Assert.True(File.Exists(b));   // the original is never touched

            // chosen again by hand, it comes back
            await screen.AddPhotoFilesAsync(new[] { b });
            Assert.Contains(screen.Plants.SelectMany(p => p.Photos), p => p.FileName == "IMG_TEST_2.jpg");
        }
        finally
        {
            RecycleBin.Override = null;
            End(e);
        }
    }

    [AvaloniaFact]
    public async Task The_field_day_map_names_its_plants_and_plants_go_to_more_than_one_study()
    {
        var e = await Start();
        try
        {
            var screen = await OpenLibraryDay(e, DayOf("phone_dublin.jpg"));
            var plant = screen.Plants[0];
            screen.Selected = plant;
            screen.Species = "Bellis perennis";
            screen.UseCommand.Execute(null);
            Ui.Pump(5);
            var labels = screen.MapInput(false)!.PointLabels!;
            Assert.Equal(("Bellis perennis", true), labels[plant.Index]);
            Assert.Contains(labels.Values, l => l.Text.StartsWith("Plant ", StringComparison.Ordinal) && !l.Italic);

            // added to one study, the plant can still go to another (a new figure)
            var first = screen.Study!;
            Assert.Equal("Add 1 plant to the study", screen.AddText);
            screen.AddToStudyCommand.Execute(null);
            Assert.False(screen.AddToStudyCommand.CanExecute(null));
            Assert.Contains("already", screen.AddHint);
            var view = e.W.GetVisualDescendants().OfType<FieldDayView>().Single();
            Ui.Pump(3);
            Assert.True(view.FindControl<Border>("AddHintLine")!.IsEffectivelyVisible);
            Ui.Shot(e.W, "166-field-map-names.png");

            var other = e.Repo.CreateStudy("Second figure");
            screen.Studies.Add(other);
            screen.Study = screen.Studies.Single(s => s.Id == other.Id);
            Assert.Equal("Add 1 plant to the study", screen.AddText);
            Assert.False(screen.HasAddHint);
            screen.AddToStudyCommand.Execute(null);
            Assert.Single(e.Repo.GetRecords(other.Id));
            Assert.Single(e.Repo.GetRecords(first.Id), r => r.Group == "Bellis perennis");
        }
        finally
        {
            End(e);
        }
    }

    [AvaloniaFact]
    public void Symbols_at_one_spot_are_moved_apart_with_a_line_to_it()
    {
        TileFetcher.Shared.Offline = true;
        var spec = new FigureSpec { AutoArea = false, CentreLat = 51.85, CentreLon = -8.35, WidthKm = 8, BaseMap = BaseMapKind.Plain, Numbers = true };
        var groups = new List<GroupStyle> { GroupDefaults.For("Bergenia crassifolia", 0), GroupDefaults.For("Urtica dioica", 1) };
        var pts = new List<FigurePoint>
        {
            new(1, "Bergenia crassifolia", 51.85, -8.35, null, null, "", null, null, 1),
            new(2, "Bergenia crassifolia", 51.85, -8.35, null, null, "", null, null, 2),
            new(3, "Bergenia crassifolia", 51.85001, -8.35001, null, null, "", null, null, 3),
            new(4, "Urtica dioica", 51.8501, -8.3501, null, null, "", null, null, 4),
            new(5, "Urtica dioica", 51.84, -8.32, null, null, "", null, null, 5),   // far away: stays put
        };
        var input = new FigureInput { Spec = spec, Groups = groups, Points = pts };
        var (bmp, layout) = FigureRenderer.Raster(input, 3f);
        using (bmp)
        {
            using var f = File.Create(Path.Combine(Ui.OutDir, "166-spread.png"));
            bmp.Encode(f, SkiaSharp.SKEncodedImageFormat.Png, 90);
        }

        Assert.Equal(4, layout.Spread);
        var rects = layout.Markers.Select(m => m.Rect).ToList();
        Assert.Equal(5, rects.Count);
        for (var i = 0; i < rects.Count; i++)
        {
            for (var j = i + 1; j < rects.Count; j++)
            {
                Assert.False(rects[i].IntersectsWith(rects[j]), $"{i + 1} and {j + 1} overlap");
            }
        }

        spec.SpreadOverlaps = false;
        var (bmp2, layout2) = FigureRenderer.Raster(input, 3f);
        bmp2.Dispose();
        Assert.Equal(0, layout2.Spread);
        Assert.True(layout2.Markers[0].Rect.IntersectsWith(layout2.Markers[1].Rect));
    }
}
