using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Rosa.Core.Figures;
using Rosa.Core.Import;
using Rosa.Core.Models;
using Rosa.Core.Species;
using Rosa.Core.Storage;
using Rosa.Desktop.Figures;
using Rosa.Desktop.Services;
using Rosa.Desktop.ViewModels;
using Rosa.Desktop.Views;

namespace Rosa.Desktop.UiTests;

/// <summary>0.14.1: "Name the species" in Maps for papers, and the video button of the Over time bar.</summary>
public class Features0141Tests
{
    private static readonly Lazy<SpeciesIndex> Species = new(() =>
    {
        var ix = new SpeciesIndex(Path.Combine(Path.GetTempPath(), "rosa-species-test"));
        ix.EnsureReadyAsync().GetAwaiter().GetResult();
        return ix;
    });

    private static async Task<(MainWindow W, MainViewModel Vm, FakePlantNet Fake, List<string> Asked)> Studio()
    {
        SpeciesIndex.Shared = Species.Value;
        TileFetcher.Shared.Offline = true;
        PreviewEngine.Synchronous = true;
        var fake = new FakePlantNet();
        PlantNetClient.HandlerOverride = fake;
        var asked = new List<string>();
        MainWindow.ConfirmAnswer = t =>
        {
            asked.Add(t);
            return true;
        };
        var repo = new PhotoRepository(Ui.Temp(".db"));
        await new ImportService(repo, new MagickPixelAnalyzer()).ImportAsync(new[] { Ui.Samples });
        ThumbnailService.Shared = new ThumbnailService(Ui.Temp("-thumbs"));
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        var w = new MainWindow { Width = 1440, Height = 900 };
        var vm = new MainViewModel(repo, w);
        w.DataContext = vm;
        vm.Load();
        w.Show();
        w.ApplyLayout(1440);
        vm.FigureLayoutIndex = 0;
        vm.OpenFiguresCommand.Execute(null);
        vm.Figures.SetLayoutCommand.Execute("Studio");
        vm.Figures.Spec!.BaseMapIndex = (int)BaseMapKind.Plain;
        Ui.Pump(10);
        return (w, vm, fake, asked);
    }

    private static IEnumerable<string> Texts(Avalonia.Visual root) =>
        root.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "");

    private static NameSpeciesView Sheet(MainWindow w) => w.GetVisualDescendants().OfType<NameSpeciesView>().Single();

    [AvaloniaFact]
    public async Task Records_without_a_species_are_named_in_a_window_one_by_one_or_all_at_once()
    {
        var (w, vm, _, _) = await Studio();
        try
        {
            var f = vm.Figures;
            var located = vm.AllPhotos.Where(p => p.HasLocation && !p.HasSpecies).Take(3).ToList();
            Assert.Equal(3, located.Count);
            Assert.Equal(3, f.AddPhotos(located, "No species"));
            Ui.Pump(10);

            var group = f.Groups.Single(g => g.Name == "No species");
            Assert.True(group.CanNameSpecies);
            Assert.Equal("Not in the plant list", group.NameStatus);
            var button = w.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && Equals(b.Content, "Name the species..."));
            Assert.False(Sheet(w).IsEffectivelyVisible);
            button.Command!.Execute(null);
            Ui.Pump(10);

            var n = f.Naming;
            Assert.True(n.IsOpen);
            Assert.True(Sheet(w).IsEffectivelyVisible);
            Assert.Equal(3, n.Rows.Count);
            Assert.Contains("3 records are called \"No species\"", n.Summary);
            Assert.Same(n.Rows[0], n.Selected);
            Assert.True(n.HasPhoto);
            Assert.False(n.UseForThisCommand.CanExecute(null)); // nothing typed yet
            Assert.True(n.NeedsKey);                              // no Pl@ntNet key: says how to get one, no Identify
            Assert.False(n.IdentifyCommand.CanExecute(null));
            Assert.Contains(Texts(Sheet(w)), t => t.Contains("needs your own free Pl@ntNet key"));
            Ui.Shot(w, "97-name-species-open");

            // the plant list answers after three letters, the name is checked while typing
            n.Species = "Papaver rh";
            var found = (await n.SpeciesPopulator("Papaver rh", default)).Cast<string>().ToList();
            Assert.Contains("Papaver rhoeas", found);
            n.Species = "Papaver rhoeas";
            Assert.StartsWith("Accepted name", n.CheckText);
            Assert.False(n.CheckNeedsAttention);
            Assert.Equal("Use for all 3", n.UseAllText);
            n.UseForThisCommand.Execute(null);
            Ui.Pump(10);
            Thread.Sleep(300); // a late answer of the plant list must not put the old name back
            Ui.Pump(10);
            Assert.Equal("", Sheet(w).GetVisualDescendants().OfType<AutoCompleteBox>().First().Text ?? "");

            Assert.Equal("Papaver rhoeas", n.Rows[0].NewName);
            Assert.Same(n.Rows[1], n.Selected);                   // moves on to the next one that waits
            Assert.Equal("", n.Species);
            Assert.Equal("2 of 3 records still to name.", n.Summary);
            Assert.Contains("and on the photo in the library", n.Note);
            Assert.Equal("Papaver rhoeas", located[0].Record.Species);
            Assert.Equal(SpeciesSource.You, located[0].Record.SpeciesSource);
            Assert.Equal(1, f.Records.Count(r => r.Record.Group == "Papaver rhoeas"));
            Assert.Equal(2, f.Records.Count(r => r.Record.Group == "No species"));
            Assert.Contains(f.Groups, g => g.Name == "Papaver rhoeas" && !g.CanNameSpecies);

            // a name the plant list does not have can still be used, with a warning
            n.Species = "Erithacus rubecula";
            Assert.True(n.CheckNeedsAttention);
            Assert.Contains("look it up at GBIF", n.CheckText);
            Assert.Equal("Use for the 2 without a name", n.UseAllText);
            n.UseForAllCommand.Execute(null);
            Ui.Pump(10);
            Assert.True(n.AllDone);
            Assert.Equal("All 3 records have a name now.", n.Summary);
            Assert.Equal("Done", n.CloseText);
            Assert.DoesNotContain(f.Groups, g => g.Name == "No species");
            Assert.Equal(2, f.Records.Count(r => r.Record.Group == "Erithacus rubecula"));
            Assert.Equal("Erithacus rubecula", located[2].Record.Species);
            Ui.Shot(w, "98-name-species-done");

            // Esc closes the window
            vm.EscapeCommand.Execute(null);
            Ui.Pump(5);
            Assert.False(n.IsOpen);
            Assert.False(Sheet(w).IsEffectivelyVisible);
        }
        finally
        {
            PlantNetClient.HandlerOverride = null;
            w.Close();
        }
    }

    [AvaloniaFact]
    public async Task Plantnet_is_asked_about_the_photo_and_its_suggestion_names_the_record()
    {
        var (w, vm, fake, asked) = await Studio();
        try
        {
            vm.PlantNetKey = "test-key";
            fake.Body = Features0120Tests.Answer;
            var f = vm.Figures;
            var photo = vm.AllPhotos.First(p => p.FileName == "phone_dublin.jpg");
            Assert.Equal(1, f.AddPhotos(new[] { photo }, "No species"));
            Ui.Pump(10);
            f.Groups.Single(g => g.Name == "No species").NameSpeciesCommand.Execute(null);
            var n = f.Naming;
            Assert.True(n.HasKey);
            Assert.True(n.IdentifyCommand.CanExecute(null));
            Assert.False(n.ShowUseAll); // one record: no "for all"

            await n.IdentifyCommand.ExecuteAsync(null);
            Ui.Pump(10);
            Assert.Single(asked);                                  // asked once before the first upload
            Assert.Contains("Send pictures to Pl@ntNet?", asked[0]);
            Assert.Single(fake.Requests);
            Assert.DoesNotContain("GPS", fake.Text(0));
            Assert.Equal(2, n.Suggestions.Count);
            Assert.Equal("Impatiens glandulifera", n.Suggestions[0].Name);
            Assert.Equal("87 %", n.Suggestions[0].PercentText);
            Assert.Equal("", n.Note);
            Assert.Contains(Texts(Sheet(w)), t => t == "Pl@ntNet suggests (you decide):");
            Assert.Equal("487 identifications left today on your key", n.RemainingText);
            Assert.Equal("No species", f.Records.Single().Record.Group); // nothing is set until Use
            Ui.Shot(w, "99-name-species-plantnet");

            n.Suggestions[0].UseCommand.Execute(null);
            Ui.Pump(10);
            Assert.Equal("Impatiens glandulifera", f.Records.Single().Record.Group);
            Assert.Equal("Impatiens glandulifera", photo.Record.Species);
            Assert.Equal(SpeciesSource.PlantNet, photo.Record.SpeciesSource);
            Assert.Equal(0.87342, photo.Record.SpeciesScore!.Value, 5);
            Assert.True(n.AllDone);
            Assert.True(n.Suggestions[0].IsInUse);

            // a failure is said in the window, nothing is changed
            fake.Status = System.Net.HttpStatusCode.TooManyRequests;
            var other = vm.AllPhotos.First(p => p.HasLocation && p != photo && !p.HasSpecies);
            f.AddPhotos(new[] { other }, "No species");
            f.Groups.Single(g => g.Name == "No species").NameSpeciesCommand.Execute(null);
            await n.IdentifyCommand.ExecuteAsync(null);
            Assert.True(n.Note.Contains("limit", StringComparison.OrdinalIgnoreCase) || n.Note.Contains("identifications"), n.Note);
            Assert.Empty(n.Suggestions);
            Assert.Equal("No species", f.Records.Single(r => r.Record.PhotoId == other.Id).Record.Group);
        }
        finally
        {
            PlantNetClient.HandlerOverride = null;
            w.Close();
        }
    }

    [AvaloniaFact]
    public async Task A_name_that_is_not_a_plant_is_looked_up_at_gbif()
    {
        var (w, vm, _, _) = await Studio();
        var gbif = new FakeGbifUi();
        gbif.Keys["Vespa velutina"] = 1311477;
        GbifClient.HandlerOverride = gbif;
        try
        {
            var f = vm.Figures;
            var photo = vm.AllPhotos.First(p => p.HasLocation && !p.HasSpecies);
            f.AddPhotos(new[] { photo }, "Unnamed");
            Ui.Pump(5);
            f.Groups.Single(g => g.Name == "Unnamed").NameSpeciesCommand.Execute(null);
            var n = f.Naming;
            n.Species = "Vespa velutina";
            await n.LookUpCommand.ExecuteAsync(null);
            Assert.Contains("GBIF knows Vespa velutina (taxon 1311477)", n.LookUpText);
            Assert.Single(gbif.Requests);
            Assert.DoesNotContain("decimalLatitude", gbif.Requests[0].Query); // only the name is sent

            n.Species = "Nonsense nonsensica";
            await n.LookUpCommand.ExecuteAsync(null);
            Assert.StartsWith("GBIF does not know this name", n.LookUpText);
            n.CloseCommand.Execute(null);
            Assert.Equal("Unnamed", f.Records.Single().Record.Group); // closing changes nothing
        }
        finally
        {
            GbifClient.HandlerOverride = null;
            PlantNetClient.HandlerOverride = null;
            w.Close();
        }
    }

    [AvaloniaFact]
    public async Task The_over_time_bar_offers_a_video_only_where_windows_can_encode_it()
    {
        var (w, vm, _, _) = await Studio();
        try
        {
            var f = vm.Figures;
            Assert.Equal(OperatingSystem.IsWindows(), f.CanSaveVideo);
            if (!f.CanSaveVideo)
            {
                await Assert.ThrowsAsync<PlatformNotSupportedException>(() => FigureExport.SaveVideoAsync(new[] { FigureRenderTests.Input(FigureRenderTests.CorkSpec()) }, Ui.Temp(".mp4")));
            }
        }
        finally
        {
            PlantNetClient.HandlerOverride = null;
            w.Close();
        }
    }
}
