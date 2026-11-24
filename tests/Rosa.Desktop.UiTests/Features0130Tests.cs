using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Rosa.Core.Import;
using Rosa.Core.Models;
using Rosa.Core.Species;
using Rosa.Core.Storage;
using Rosa.Desktop.Figures;
using Rosa.Desktop.Services;
using Rosa.Desktop.ViewModels;
using Rosa.Desktop.Views;

namespace Rosa.Desktop.UiTests;

/// <summary>0.13.0: Home, the start page with the five steps (layout B), and the way back to it from anywhere.</summary>
public class Features0130Tests
{
    private static readonly Lazy<SpeciesIndex> Species = new(() =>
    {
        var ix = new SpeciesIndex(Path.Combine(Path.GetTempPath(), "rosa-species-test"));
        ix.EnsureReadyAsync().GetAwaiter().GetResult();
        return ix;
    });

    private static async Task<(MainWindow W, MainViewModel Vm, PhotoRepository Repo)> Start(bool withPhotos = true, double width = 1440)
    {
        SpeciesIndex.Shared = Species.Value;
        TileFetcher.Shared.Offline = true;
        PreviewEngine.Synchronous = true;
        var repo = new PhotoRepository(Ui.Temp(".db"));
        if (withPhotos)
        {
            await new ImportService(repo, new MagickPixelAnalyzer()).ImportAsync(new[] { Ui.Samples });
        }

        ThumbnailService.Shared = new ThumbnailService(Ui.Temp("-thumbs"));
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        var w = new MainWindow { Width = width, Height = 900 };
        var vm = new MainViewModel(repo, w, new AppSettings { StartOnHome = true });
        w.DataContext = vm;
        vm.Load();
        w.Show();
        w.ApplyLayout(width);
        Ui.Pump(10);
        return (w, vm, repo);
    }

    private static IEnumerable<string> Texts(Visual root) =>
        root.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "");

    [AvaloniaFact]
    public async Task ROSA_opens_on_Home_with_the_five_steps_and_what_is_left()
    {
        var (w, vm, _) = await Start();
        try
        {
            Assert.True(vm.ShowHome);
            Assert.False(vm.ShowLibraryContent);
            Assert.Equal(new[] { "Add photos", "Check them", "Find locations", "Name the species", "Map and export" }, vm.HomeSteps.Select(s => s.Title));
            var attention = vm.AllPhotos.Count(p => p.Record.NeedsAttention);
            var noLocation = vm.AllPhotos.Count(p => !p.HasLocation && p.Record.Source != SourceKind.ScreenshotOrGraphic);
            Assert.Equal($"{Ui.PhotoCount} in the library", vm.HomeSteps[0].State);
            Assert.True(vm.HomeSteps[0].IsDone);
            Assert.Equal($"{attention} need attention", vm.HomeSteps[1].State);
            Assert.Equal($"Review {attention}", vm.HomeSteps[1].Button);
            Assert.Equal($"{noLocation} without a location", vm.HomeSteps[2].State);
            Assert.Equal("No species named yet", vm.HomeSteps[3].State);
            Assert.Equal("No maps yet", vm.HomeSteps[4].State);
            // one accent button: the first step with work left
            Assert.Single(vm.HomeSteps, s => s.IsPrimary);
            Assert.True(vm.HomeSteps[1].IsPrimary);
            Assert.False(vm.HasContinue);

            var texts = Texts(w).ToList();
            Assert.Contains("From photos to a map, step by step", texts);
            Assert.Contains($"{attention} need attention", texts);
            var cards = w.GetVisualDescendants().OfType<Border>().Count(b => b.IsEffectivelyVisible && b.Classes.Contains("card") &&
                                                                              AutomationPropertiesName(b).StartsWith("Step ", StringComparison.Ordinal));
            Assert.Equal(5, cards);
            var home = w.GetVisualDescendants().OfType<ToggleButton>().Single(b => b.Name == "HomeButton");
            Assert.True(home.IsChecked);
            Ui.Shot(w, "130-home.png");
        }
        finally
        {
            w.Close();
        }
    }

    private static string AutomationPropertiesName(Control c) => Avalonia.Automation.AutomationProperties.GetName(c) ?? "";

    [AvaloniaFact]
    public async Task Steps_open_their_place_and_Home_brings_you_back_from_anywhere()
    {
        var (w, vm, _) = await Start();
        try
        {
            // step 2: the photos that need attention
            vm.HomeSteps[1].Command.Execute(null);
            Assert.False(vm.ShowHome);
            Assert.True(vm.ShowLibraryContent);
            Assert.Equal(LibraryFilter.NeedsAttention, vm.SelectedNav.Filter);

            // Alt+Home from the library
            w.KeyPress(Key.Home, RawInputModifiers.Alt, PhysicalKey.Home, null);
            Ui.Pump(5);
            Assert.True(vm.ShowHome);

            // step 3: Find locations opens its panel over the map
            vm.HomeSteps[2].Command.Execute(null);
            Assert.False(vm.ShowHome);
            Assert.True(vm.Match.IsOpen);
            vm.Match.IsOpen = false;

            // step 5: Figures; Home closes Figures, "Back to photos" goes to the photos
            vm.GoHomeCommand.Execute(null);
            vm.HomeSteps[4].Command.Execute(null);
            Assert.True(vm.IsFiguresOpen);
            Assert.False(vm.ShowHome);
            vm.GoHomeCommand.Execute(null);
            Assert.False(vm.IsFiguresOpen);
            Assert.True(vm.ShowHome);
            vm.HomeSteps[4].Command.Execute(null);
            vm.CloseFiguresCommand.Execute(null);
            Assert.False(vm.ShowHome);
            Assert.True(vm.ShowLibraryContent);

            // the inspector and Settings close too
            vm.SelectedPhoto = vm.Photos[0];
            vm.OpenInspectorCommand.Execute(null);
            vm.OpenSettingsCommand.Execute(null);
            vm.GoHomeCommand.Execute(null);
            Assert.False(vm.IsInspectorOpen);
            Assert.False(vm.IsSettingsOpen);
            Assert.True(vm.ShowHome);

            // typing a search shows the results in the library
            vm.SearchText = "dublin";
            Assert.False(vm.ShowHome);
            Assert.True(vm.Photos.Count > 0);
            vm.SearchText = "";

            // views from the keyboard or the palette leave Home
            vm.GoHomeCommand.Execute(null);
            vm.ShowMapCommand.Execute(null);
            Assert.False(vm.ShowHome);
            Assert.True(vm.IsMapView);

            // step 4 with no species yet: the library and a hint where to type
            vm.GoHomeCommand.Execute(null);
            vm.HomeSteps[3].Command.Execute(null);
            Assert.False(vm.ShowHome);
            Assert.Equal("Name the species", vm.Message);
        }
        finally
        {
            w.Close();
        }
    }

    [AvaloniaFact]
    public async Task Steps_turn_done_and_the_next_one_gets_the_accent_button()
    {
        var (w, vm, repo) = await Start();
        try
        {
            // review everything: step 2 done, step 3 (locations) is next
            foreach (var p in vm.AllPhotos.Where(p => p.Record.NeedsAttention))
            {
                p.Record.Reviewed = true;
                repo.SetReviewed(p.Id, true);
            }

            vm.RefreshHome();
            Assert.True(vm.HomeSteps[1].IsDone);
            Assert.Equal("Nothing needs attention", vm.HomeSteps[1].State);
            Assert.Equal("Open the library", vm.HomeSteps[1].Button);
            Assert.True(vm.HomeSteps[2].IsPrimary);

            // a species named: step 4 counts it
            var dublin = vm.AllPhotos.First(p => p.FileName == "phone_dublin.jpg");
            vm.SetSpecies(new[] { dublin }, "Impatiens glandulifera", SpeciesSource.You, null);
            vm.GoHomeCommand.Execute(null);
            Assert.Equal("1 photos of 1 species", vm.HomeSteps[3].State);
            Assert.True(vm.HomeSteps[3].IsDone);
        }
        finally
        {
            w.Close();
        }
    }

    [AvaloniaFact]
    public async Task Continue_goes_back_to_the_last_study()
    {
        var (w, vm, _) = await Start();
        try
        {
            vm.HomeSteps[4].Command.Execute(null);
            var f = vm.Figures;
            var csv = Ui.Temp(".csv");
            Directory.CreateDirectory(Path.GetDirectoryName(csv)!);
            File.WriteAllText(csv, "Species;Grid ref;Date\nImpatiens glandulifera;W 6720 7180;20/07/2024\nBuddleja davidii;W 7570 6870;12/06/2024\n");
            f.Import.Load(csv);
            f.Import.ImportCommand.Execute(null);
            var study = f.CurrentStudy!;
            vm.GoHomeCommand.Execute(null);

            Assert.True(vm.HasContinue);
            Assert.Equal($"Continue: {study.Name}", vm.ContinueTitle);
            Assert.StartsWith("Study with 2 records, ", vm.ContinueDetail);
            Assert.Contains("Impatiens glandulifera", vm.ContinueDetail);
            Assert.Equal("1 study with records", vm.HomeSteps[4].State);
            Assert.True(vm.HomeSteps[4].IsDone);
            Ui.Pump(5);
            Ui.Shot(w, "131-home-continue.png");

            vm.ContinueStudyCommand.Execute(null);
            Assert.True(vm.IsFiguresOpen);
            Assert.Equal(study.Id, vm.Figures.CurrentStudy!.Id);
        }
        finally
        {
            w.Close();
        }
    }

    [AvaloniaFact]
    public async Task An_empty_library_starts_with_step_1()
    {
        var (w, vm, _) = await Start(withPhotos: false);
        try
        {
            Assert.True(vm.ShowHome);
            Assert.False(vm.ShowEmptyState);
            Assert.True(vm.HomeSteps[0].IsPrimary);
            Assert.Equal("Add photos", vm.HomeSteps[0].Button);
            Assert.Equal("No photos yet", vm.HomeSteps[0].State);
            Assert.Equal("Nothing to check yet", vm.HomeSteps[1].State);
            Assert.StartsWith("Start with step 1.", vm.HomeSubtitle);
            // leaving Home on an empty library shows the first-run card
            vm.GoToLibraryCommand.Execute(null);
            Assert.True(vm.ShowEmptyState);
        }
        finally
        {
            w.Close();
        }
    }

    [AvaloniaFact]
    public async Task Fewer_cards_in_a_row_on_a_narrow_window_and_the_setting_to_start_in_the_library()
    {
        var (w, vm, _) = await Start(width: 900);
        try
        {
            Ui.Pump(10);
            var grid = w.GetVisualDescendants().OfType<UniformGrid>().First(g => g.FindAncestorOfType<HomeView>() != null);
            Assert.Equal(3, grid.Columns);
            Assert.False(vm.ShowNavToggle); // no filters on Home
            vm.GoToLibraryCommand.Execute(null);
            Assert.True(vm.ShowNavToggle);
            vm.GoHomeCommand.Execute(null);
            Ui.Pump(5);
            Ui.Shot(w, "132-home-narrow.png");

            Assert.True(vm.StartOnHome);
            vm.StartOnHome = false;
            Assert.False(vm.Settings.StartOnHome);
        }
        finally
        {
            w.Close();
        }

        var again = new MainViewModel(new PhotoRepository(Ui.Temp(".db")), new MainWindow(), new AppSettings { StartOnHome = false });
        Assert.False(again.ShowHome);
    }
}
