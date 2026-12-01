using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Rosa.Core.Import;
using Rosa.Core.Metadata;
using Rosa.Core.Species;
using Rosa.Core.Storage;
using Rosa.Desktop.Figures;
using Rosa.Desktop.Services;
using Rosa.Desktop.ViewModels;
using Rosa.Desktop.Views;

namespace Rosa.Desktop.UiTests;

/// <summary>0.16.1: the large Identify window, and why photos have no location.</summary>
public class Features0161Tests
{
    private static readonly Lazy<SpeciesIndex> Species = new(() =>
    {
        var ix = new SpeciesIndex(Path.Combine(Path.GetTempPath(), "rosa-species-test"));
        ix.EnsureReadyAsync().GetAwaiter().GetResult();
        return ix;
    });

    private sealed record Env(MainWindow W, MainViewModel Vm, FakePlantNet PlantNet, FakeGbifNearby Gbif, List<string> Urls);

    private static async Task<Env> Start()
    {
        SpeciesIndex.Shared = Species.Value;
        TileFetcher.Shared.Offline = true;
        PreviewEngine.Synchronous = true;
        FieldDayViewModel.NoPictures = true;
        var plantnet = new FakePlantNet();
        PlantNetClient.HandlerOverride = plantnet;
        var gbif = new FakeGbifNearby();
        GbifClient.HandlerOverride = gbif;
        MainWindow.ConfirmAnswer = _ => true;
        var urls = new List<string>();
        MainWindow.UrlOpener = urls.Add;
        var repo = new PhotoRepository(Ui.Temp(".db"));
        await new ImportService(repo, new MagickPixelAnalyzer()).ImportAsync(new[] { Ui.Samples });
        ThumbnailService.Shared = new ThumbnailService(Ui.Temp("-thumbs"));
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        var w = new MainWindow { Width = 1500, Height = 950 };
        var vm = new MainViewModel(repo, w, new AppSettings { StartOnHome = true, FieldDaysFolder = Ui.Temp("-field-days") });
        w.DataContext = vm;
        vm.Load();
        w.Show();
        w.ApplyLayout(1500);
        Ui.Pump(10);
        return new Env(w, vm, plantnet, gbif, urls);
    }

    private static void End(Env e)
    {
        e.Vm.FieldDays.Close();
        e.Vm.FieldDays.Screen.Close();
        var idle = e.Vm.FieldDays.WhenIdle();
        Ui.WaitFor(() => idle.IsCompleted, 30000);
        Ui.Pump(10);
        PlantNetClient.HandlerOverride = null;
        GbifClient.HandlerOverride = null;
        MainWindow.UrlOpener = null;
        MainWindow.ConfirmAnswer = null;
        e.W.Close();
    }

    /// <summary>Opens the library's photos of a day as a field day (nothing is copied).</summary>
    private static async Task<FieldDayViewModel> OpenDay(Env e, DateOnly day)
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

    private static DateOnly DayOf(string sample) =>
        DateOnly.FromDateTime(new PhotoMetadataReader().Read(Path.Combine(Ui.Samples, sample)).TakenLocal!.Value);

    private static void Key(TopLevel w, Key key, PhysicalKey physical, RawInputModifiers mods = RawInputModifiers.None)
    {
        if (w is IdentifyWindow id)
        {
            // the headless keyboard follows the main window; on Windows the Identify window has the keys while it is active
            var target = id.FocusManager?.GetFocusedElement() is Control c && TopLevel.GetTopLevel(c) == id ? c : id.FindControl<Button>("IdUse")!;
            var args = new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent, Key = key, PhysicalKey = physical,
                KeyModifiers = mods.HasFlag(RawInputModifiers.Control) ? KeyModifiers.Control : KeyModifiers.None, Source = target,
            };
            target.RaiseEvent(args);
            Ui.Pump(4);
            return;
        }

        w.KeyPress(key, mods, physical, null);
        w.KeyRelease(key, mods, physical, null);
        Ui.Pump(4);
    }

    [AvaloniaFact]
    public async Task The_Identify_window_shows_the_plant_large_and_decides_like_the_screen()
    {
        var e = await Start();
        try
        {
            var s = await OpenDay(e, DayOf("phone_dublin.jpg"));
            var view = e.W.GetVisualDescendants().OfType<FieldDayView>().Single();
            Assert.True(s.Plants.Count >= 2, $"{s.Plants.Count} plants");
            s.Selected = s.Plants[0];
            var first = s.Selected!;

            // Pl@ntNet first, on the screen behind
            e.Vm.PlantNetKey = "test-key";
            e.PlantNet.Body = Features0120Tests.Answer;
            await s.IdentifyCommand.ExecuteAsync(null);
            Ui.Pump(10);
            Assert.Equal(2, s.Suggestions.Count);
            Assert.True(Ui.WaitFor(() => s.BigPhoto?.Preview != null, 30000));

            // I opens the window (a window of its own, at least 900 by 600)
            e.W.Activate();
            var list = view.FindControl<ListBox>("PlantList")!;
            Ui.Pump(2);
            var focused = list.ContainerFromItem(s.Selected!)?.Focus() == true || list.Focus();
            Ui.Pump(2);
            Key(e.W, Avalonia.Input.Key.I, PhysicalKey.I);
            Assert.True(s.IdentifyOpen, $"focus: {focused} {e.W.FocusManager?.GetFocusedElement()} {list.IsEffectivelyVisible} {list.Focusable}, can: {s.OpenIdentifyCommand.CanExecute(null)}, open: {s.IsOpen}");
            var id = view.Identify;
            Assert.NotNull(id);
            Assert.True(id!.IsVisible);
            Assert.True(id.Width >= 900 && id.Height >= 600, $"{id.Width} x {id.Height}");
            Assert.Equal($"Identify plant 1 of {s.Plants.Count}", s.IdentifyTitle);
            Assert.Equal(s.IdentifyTitle, id.Title);
            Ui.Pump(10);
            id.Activate();
            id.FindControl<Button>("IdUse")!.Focus();
            Ui.Pump(4);

            // suggestions as cards with the GBIF page
            var cards = id.FindControl<ItemsControl>("IdCards")!;
            Assert.True(cards.IsEffectivelyVisible);
            var top = s.Suggestions[0];
            Assert.True(top.HasGbif);
            top.OpenGbifCommand!.Execute(null);
            Assert.Contains("https://www.gbif.org/species/2891770", e.Urls);

            // a reference picture next to your photo
            FieldDayViewModel.AddLargeForTest(top, s.BigPhoto!.Preview!, "Flower");
            Assert.True(top.HasLarge);
            s.CompareCommand.Execute(top.Large[0]);
            Ui.Pump(6);
            Assert.True(s.IsComparing);
            Assert.True(id.FindControl<Border>("CompareBox")!.IsEffectivelyVisible);
            Assert.Equal("Pl@ntNet reference: Impatiens glandulifera, Flower", s.CompareTitle);
            Ui.Shot(id, "161-identify-compare.png");
            Key(id, Avalonia.Input.Key.Escape, PhysicalKey.Escape);
            Assert.True(id.PlatformImpl != null, $"closed: open {s.IdentifyOpen}, comparing {s.IsComparing}");
            Assert.False(s.IsComparing);
            Assert.True(s.IdentifyOpen);
            Ui.Shot(id, "161-identify.png");

            // 1 uses the first suggestion; the screen behind moves to the next plant with the window
            id.FindControl<Button>("IdUse")!.Focus();
            Key(id, Avalonia.Input.Key.D1, PhysicalKey.Digit1);
            Assert.True(first.IsNamed);
            Assert.Equal("Impatiens glandulifera", first.State.Species);
            Assert.NotEqual(first, s.Selected);
            Assert.Equal($"Identify plant {s.Selected!.Index} of {s.Plants.Count}", id.Title);

            // K back, J forward
            Key(id, Avalonia.Input.Key.K, PhysicalKey.K);
            Assert.Equal(first, s.Selected);
            Key(id, Avalonia.Input.Key.J, PhysicalKey.J);
            Assert.NotEqual(first, s.Selected);

            // Ctrl+Z undoes the decision made in the window
            Key(id, Avalonia.Input.Key.Z, PhysicalKey.Z, RawInputModifiers.Control);
            Assert.True(first.NoName);

            // Esc closes it; the size and place are kept for next time
            Key(id, Avalonia.Input.Key.Escape, PhysicalKey.Escape);
            Ui.Pump(6);
            Assert.False(s.IdentifyOpen);
            Assert.Null(view.Identify);
            Assert.NotNull(e.Vm.Settings.IdentifyWidth);

            // the button opens it again, and closing the field day closes it
            view.FindControl<Button>("FieldOpenIdentify")!.Command!.Execute(null);
            Ui.Pump(6);
            Assert.NotNull(view.Identify);
            s.Close();
            Ui.Pump(6);
            Assert.False(s.IdentifyOpen);
            Assert.Null(view.Identify);
        }
        finally
        {
            End(e);
        }
    }

    [AvaloniaFact]
    public async Task Why_tells_that_the_camera_saved_no_location()
    {
        var e = await Start();
        try
        {
            var s = await OpenDay(e, DayOf("camera_no_gps.jpg"));
            Assert.True(s.HasUnlocated);
            Assert.Contains("Why? tells what happened", s.UnlocatedText);
            await s.WhyNoLocationCommand.ExecuteAsync(null);
            Ui.Pump(6);
            Assert.True(s.HasWhy);
            var view = e.W.GetVisualDescendants().OfType<FieldDayView>().Single();
            Assert.True(view.FindControl<Border>("WhyCard")!.IsEffectivelyVisible);
            var first = s.Plants.SelectMany(p => p.Photos).First(p => !p.HasLocation);
            if (first.Photo.Record.CameraModel is { Length: > 0 })
            {
                Assert.Contains(s.WhyHeadline, new[] { "The camera did not save a location.", "The upload removed the location." });
            }

            Ui.Shot(e.W, "161-why.png");
            s.CloseWhyCommand.Execute(null);
            Assert.False(s.HasWhy);

            // no photo of the day has a place: the nearby species are not an internet problem
            if (s.Plants.All(p => p.Centre == null))
            {
                Assert.True(Ui.WaitFor(() => s.OfflineText.Length > 0, 20000));
                Assert.StartsWith("The species recorded nearby need a location", s.OfflineText);
                Assert.Empty(e.Gbif.Requests);
                Assert.False(s.HasIdentifyPlaceNote && s.Selected?.Centre != null);
            }
        }
        finally
        {
            End(e);
        }
    }
}
