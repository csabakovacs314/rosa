using Avalonia;
using System.Net;
using System.Text;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using Rosa.Core.Import;
using Rosa.Core.Models;
using Rosa.Core.Species;
using Rosa.Core.Storage;
using Rosa.Desktop.Figures;
using Rosa.Desktop.Services;
using Rosa.Desktop.ViewModels;
using Rosa.Desktop.Views;

namespace Rosa.Desktop.UiTests;

/// <summary>Answers like Pl@ntNet without leaving the machine, and remembers what was asked.</summary>
internal sealed class FakePlantNet : HttpMessageHandler
{
    public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
    public string Body { get; set; } = Features0120Tests.Answer;
    public List<(Uri Uri, byte[] Body)> Requests { get; } = new();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content != null ? await request.Content.ReadAsByteArrayAsync(ct) : Array.Empty<byte>();
        Requests.Add((request.RequestUri!, body));
        return new HttpResponseMessage(Status) { Content = new StringContent(Body, Encoding.UTF8, "application/json") };
    }

    public string Text(int i) => Encoding.Latin1.GetString(Requests[i].Body);
}

/// <summary>0.12.0: a species field on each photo with the plant list, and plant recognition with Pl@ntNet.</summary>
public class Features0120Tests
{
    internal const string Answer = """
        {
          "predictedOrgans": [ { "image": "a1", "filename": "photo1.jpg", "organ": "flower", "score": 0.93 } ],
          "bestMatch": "Impatiens glandulifera Royle",
          "results": [
            { "score": 0.87342,
              "species": { "scientificNameWithoutAuthor": "Impatiens glandulifera", "scientificNameAuthorship": "Royle",
                "family": { "scientificNameWithoutAuthor": "Balsaminaceae" }, "commonNames": ["Himalayan balsam", "Indian balsam"] },
              "gbif": { "id": "2891770" } },
            { "score": 0.08112,
              "species": { "scientificNameWithoutAuthor": "Impatiens balfourii", "scientificNameAuthorship": "Hook.f.",
                "family": { "scientificNameWithoutAuthor": "Balsaminaceae" }, "commonNames": [] },
              "gbif": { "id": "2891776" } }
          ],
          "version": "2025-01-17 (7.3)",
          "remainingIdentificationRequests": 487
        }
        """;

    private static readonly Lazy<SpeciesIndex> Species = new(() =>
    {
        var ix = new SpeciesIndex(Path.Combine(Path.GetTempPath(), "rosa-species-test"));
        ix.EnsureReadyAsync().GetAwaiter().GetResult();
        return ix;
    });

    private static async Task<(MainWindow W, MainViewModel Vm, PhotoRepository Repo, FakePlantNet Fake, List<string> Asked)> Library()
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
        return (w, vm, repo, fake, asked);
    }

    private static PhotoItemViewModel Dublin(MainViewModel vm) => vm.Photos.First(p => p.FileName == "phone_dublin.jpg");

    /// <summary>Scrolls the details panel to the Species card for a screenshot.</summary>
    private static void ShowSpeciesCard(MainWindow w)
    {
        var box = w.GetVisualDescendants().OfType<AutoCompleteBox>().First(b => b.Name == "SpeciesBox" && b.IsEffectivelyVisible);
        if (box.FindAncestorOfType<ScrollViewer>() is { } sv)
        {
            var y = box.TranslatePoint(new Avalonia.Point(0, 0), (Avalonia.Visual)sv.Content!)!.Value.Y;
            sv.Offset = new Avalonia.Vector(0, Math.Max(0, y - 40));
        }

        Ui.Pump(5);
    }

    private static IEnumerable<string> Texts(Avalonia.Visual root) =>
        root.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "");

    [AvaloniaFact]
    public async Task Species_box_searches_the_plant_list_checks_the_name_and_shows_the_lists_at_the_place()
    {
        var (w, vm, repo, _, _) = await Library();
        try
        {
            vm.SelectedPhoto = Dublin(vm);
            var found = (await vm.PhotoSpeciesPopulator("Impatiens glan", CancellationToken.None)).Cast<string>().ToList();
            Assert.Contains("Impatiens glandulifera", found);

            vm.SpeciesEdit = "Impatiens glandulifera";
            vm.SaveSpeciesCommand.Execute(null);
            Ui.Pump(5);
            Assert.Equal("Impatiens glandulifera", vm.SelectedPhoto!.Record.Species);
            Assert.Equal(SpeciesSource.You, vm.SelectedPhoto.Record.SpeciesSource);
            Assert.Equal("Set by you", vm.SelectedPhoto.SpeciesSourceText);
            Assert.Equal("Accepted name · Balsaminaceae", vm.SpeciesNameStatus);
            Assert.True(vm.SpeciesNameOk);
            Assert.True(vm.SpeciesIsInvasive);
            Assert.Contains("EU list", vm.SpeciesListText);
            Assert.EndsWith(" here", vm.SpeciesListText);
            Assert.Equal("Impatiens glandulifera", repo.GetAll().Single(p => p.FileName == "phone_dublin.jpg").Species);

            // the card is on screen with the check and the red badge
            var texts = Texts(w).ToList();
            Assert.Contains("Accepted name · Balsaminaceae", texts);
            Assert.Contains(texts, t => t.StartsWith("Invasive", StringComparison.Ordinal) && t.EndsWith(" here", StringComparison.Ordinal));

            // a synonym offers the accepted name
            vm.SpeciesEdit = "Fallopia japonica";
            vm.SaveSpeciesCommand.Execute(null);
            Assert.True(vm.SpeciesNeedsAttention);
            Assert.True(vm.HasSpeciesBetterName);
            Assert.Equal("Use the accepted name", vm.SpeciesBetterNameText);
            vm.UseSpeciesBetterNameCommand.Execute(null);
            Assert.Equal("Reynoutria japonica", vm.SelectedPhoto.Record.Species);
            Assert.Equal("Reynoutria japonica", vm.SpeciesEdit);

            // the library gets a Species section that filters
            var nav = vm.SpeciesNav.Single(n => n.Title == "Reynoutria japonica");
            Assert.Equal(1, nav.Count);
            Assert.Contains(vm.SpeciesNav, n => n.Filter == LibraryFilter.NoSpecies && n.Count == Ui.PhotoCount - 1);
            vm.SelectedSpeciesNav = nav;
            Assert.Single(vm.Photos);
            Assert.True(vm.Photos[0].Matches("reynoutria"));

            // maps take the species, not the first tag
            vm.Photos[0].Record.Tags.Add("Aardvark");
            Assert.Equal("Reynoutria japonica", vm.Photos[0].Record.SpeciesOrFirstTag);

            // no location: say why there is no list
            vm.SelectedNav = vm.NavItems[0];
            var noGps = vm.Photos.First(p => !p.HasLocation && p.Record.Source == SourceKind.Camera);
            vm.SelectedPhoto = noGps;
            vm.SpeciesEdit = "Impatiens glandulifera";
            vm.SaveSpeciesCommand.Execute(null);
            Assert.True(vm.SpeciesNeedsLocation);
            Assert.False(vm.SpeciesIsInvasive);
        }
        finally
        {
            MainWindow.ConfirmAnswer = null;
            PlantNetClient.HandlerOverride = null;
            w.Close();
        }
    }

    [AvaloniaFact]
    public async Task One_species_for_many_photos_and_clearing_it()
    {
        var (w, vm, repo, _, _) = await Library();
        try
        {
            var three = vm.Photos.Where(p => p.HasLocation).Take(3).ToList();
            vm.SetSelection(three, three[0]);
            Assert.Equal("No species set yet", vm.SelectionSpeciesText);
            vm.SpeciesEdit = "Buddleja davidii";
            vm.SaveSpeciesCommand.Execute(null);
            Assert.All(three, p => Assert.Equal("Buddleja davidii", p.Record.Species));
            Assert.Equal(3, repo.GetAll().Count(p => p.Species == "Buddleja davidii"));
            Assert.Equal("All are Buddleja davidii", vm.SelectionSpeciesText);
            Assert.Contains("Buddleja davidii set on 3 photos", vm.Message);

            vm.ClearSpeciesCommand.Execute(null);
            Assert.All(three, p => Assert.False(p.HasSpecies));
            Assert.DoesNotContain(repo.GetAll(), p => p.Species != null);
            Assert.False(vm.HasSpeciesNav);
        }
        finally
        {
            MainWindow.ConfirmAnswer = null;
            PlantNetClient.HandlerOverride = null;
            w.Close();
        }
    }

    [AvaloniaFact]
    public async Task Identify_asks_once_shows_suggestions_and_Use_sets_the_species()
    {
        var (w, vm, repo, fake, asked) = await Library();
        try
        {
            vm.SelectedPhoto = Dublin(vm);
            Assert.True(vm.NeedsPlantNetKey);
            await vm.IdentifyCommand.ExecuteAsync(null);
            Assert.Empty(fake.Requests);
            Assert.Equal("Plant recognition needs your own free Pl@ntNet key", vm.Message);

            vm.PlantNetKey = "test-key";
            vm.SelectedOrgan = vm.PlantOrgans.First(o => o.Value == "flower");
            Assert.True(vm.AskBeforePlantNet);
            await vm.IdentifyCommand.ExecuteAsync(null);
            Assert.Equal(new[] { "Send pictures to Pl@ntNet?" }, asked);
            Assert.False(vm.AskBeforePlantNet);
            var (uri, _) = Assert.Single(fake.Requests);
            Assert.Equal("/v2/identify/all", uri.AbsolutePath);
            Assert.Contains("flower", fake.Text(0));

            Assert.Equal(2, vm.PlantSuggestions.Count);
            var top = vm.PlantSuggestions[0];
            Assert.Equal("Impatiens glandulifera", top.Name);
            Assert.Equal("87 %", top.PercentText);
            Assert.Equal("Balsaminaceae · Himalayan balsam, Indian balsam", top.Detail);
            Assert.True(top.CanUse);
            Assert.Contains("saw a flower", vm.PlantIdSummary);
            Assert.Equal("487 identifications left today on your key", vm.PlantNetRemainingText);
            Assert.False(vm.SelectedPhoto!.HasSpecies);
            Assert.True(vm.SelectedPhoto.HasSuggestionWaiting);
            Assert.Contains(vm.SpeciesNav, n => n.Filter == LibraryFilter.SpeciesWaiting && n.Count == 1);
            Ui.Pump(5);
            var texts = Texts(w).ToList();
            ShowSpeciesCard(w);
            Ui.Shot(w, "120-species-suggestions.png");
            Assert.Contains("87 %", texts);
            Assert.DoesNotContain("Pl@ntNet found no plant in the picture.", texts);

            // the answer is kept on the photo: shown again without a new request
            vm.SelectedPhoto = vm.Photos.First(p => p != Dublin(vm));
            Assert.Empty(vm.PlantSuggestions);
            vm.SelectedPhoto = Dublin(vm);
            Assert.Equal(2, vm.PlantSuggestions.Count);
            Assert.Single(fake.Requests);
            Assert.Equal("Impatiens glandulifera", repo.GetAll().Single(p => p.FileName == "phone_dublin.jpg").PlantId!.Suggestions[0].Name);

            vm.PlantSuggestions[0].UseCommand.Execute(null);
            Assert.Equal("Impatiens glandulifera", vm.SelectedPhoto!.Record.Species);
            Assert.Equal(SpeciesSource.PlantNet, vm.SelectedPhoto.Record.SpeciesSource);
            Assert.Equal("Pl@ntNet suggestion (87 %), accepted by you", vm.SelectedPhoto.SpeciesSourceText);
            Assert.True(vm.PlantSuggestions[0].IsInUse);
            Assert.True(vm.SpeciesIsInvasive);
            Assert.DoesNotContain(vm.SpeciesNav, n => n.Filter == LibraryFilter.SpeciesWaiting);
            ShowSpeciesCard(w);
            Ui.Shot(w, "121-species-set.png");
            Avalonia.Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
            Ui.Pump(5);
            Ui.Shot(w, "124-species-set-dark.png");
            Avalonia.Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light;

            // asked once only
            await vm.IdentifyCommand.ExecuteAsync(null);
            Assert.Single(asked);
            Assert.Equal(2, fake.Requests.Count);
        }
        finally
        {
            MainWindow.ConfirmAnswer = null;
            PlantNetClient.HandlerOverride = null;
            w.Close();
        }
    }

    [AvaloniaFact]
    public async Task Several_photos_as_one_plant_or_each_on_its_own()
    {
        var (w, vm, _, fake, asked) = await Library();
        try
        {
            vm.PlantNetKey = "test-key";
            vm.Settings.PlantNetConsented = true;
            var two = vm.Photos.Where(p => p.FileName.StartsWith("phone_dublin", StringComparison.Ordinal)).Take(2).ToList();
            vm.SetSelection(two, two[0]);
            Assert.True(vm.CanIdentifyTogether);
            await vm.IdentifySelectionTogetherCommand.ExecuteAsync(null);
            Assert.Single(fake.Requests);
            Assert.Equal(2, (fake.Text(0).Length - fake.Text(0).Replace("image/jpeg", "").Length) / "image/jpeg".Length);
            Assert.Equal(two[0].Record.PlantId!.Group, two[1].Record.PlantId!.Group);
            Assert.NotNull(two[0].Record.PlantId!.Group);
            Assert.Equal(2, two[0].Record.PlantId!.PhotosTogether);
            Assert.Empty(asked);

            vm.SelectedPhoto = two[1];
            Assert.Contains("2 photos together", vm.PlantIdSummary);
            vm.PlantSuggestions[0].UseCommand.Execute(null);
            Assert.All(two, p => Assert.Equal("Impatiens glandulifera", p.Record.Species));
            vm.SetSelection(two, two[0]);
            Ui.Pump(5);
            Ui.Shot(w, "122-several-photos.png");

            // each on its own asks first, and stops when the answer is no
            var three = vm.Photos.Where(p => !p.HasSpecies && p.Record.Source == SourceKind.Camera).Take(3).ToList();
            vm.SetSelection(three, three[0]);
            MainWindow.ConfirmAnswer = t =>
            {
                asked.Add(t);
                return false;
            };
            await vm.IdentifySelectionEachCommand.ExecuteAsync(null);
            Assert.Equal(new[] { "Identify 3 photos one by one?" }, asked);
            Assert.Single(fake.Requests);

            MainWindow.ConfirmAnswer = t =>
            {
                asked.Add(t);
                return true;
            };
            await vm.IdentifySelectionEachCommand.ExecuteAsync(null);
            Assert.Equal(4, fake.Requests.Count);
            Assert.All(three, p => Assert.Null(p.Record.PlantId!.Group));
            Assert.StartsWith("Pl@ntNet looked at 3 of 3 photos: 3 with suggestions", vm.Message);
            vm.ShowSuggestionsWaitingCommand.Execute(null);
            Assert.Equal(LibraryFilter.SpeciesWaiting, vm.SelectedNav.Filter);
            Assert.Equal(3, vm.Photos.Count);

            // Pl@ntNet takes 5 pictures at most
            vm.SelectedNav = vm.NavItems[0];
            vm.SetSelection(vm.Photos.Take(6).ToList());
            Assert.False(vm.CanIdentifyTogether);
        }
        finally
        {
            MainWindow.ConfirmAnswer = null;
            PlantNetClient.HandlerOverride = null;
            w.Close();
        }
    }

    [AvaloniaFact]
    public async Task No_plant_found_try_anyway_daily_limit_and_a_declined_question()
    {
        var (w, vm, _, fake, asked) = await Library();
        try
        {
            vm.PlantNetKey = "test-key";
            vm.SelectedPhoto = vm.Photos.First(p => p.FileName == "screenshot.png");

            // the first question is declined: nothing is sent
            MainWindow.ConfirmAnswer = t =>
            {
                asked.Add(t);
                return false;
            };
            await vm.IdentifyCommand.ExecuteAsync(null);
            Assert.Empty(fake.Requests);
            Assert.True(vm.AskBeforePlantNet);

            MainWindow.ConfirmAnswer = _ => true;
            fake.Status = HttpStatusCode.NotFound;
            fake.Body = """{ "statusCode": 404, "error": "Not Found", "message": "Species not found" }""";
            await vm.IdentifyCommand.ExecuteAsync(null);
            Assert.True(vm.PlantIdFoundNothing);
            Assert.True(vm.CanTryAnyway);
            Assert.False(vm.HasPlantIdError);
            Ui.Pump(5);
            Assert.Contains("Pl@ntNet found no plant in the picture.", Texts(w));

            fake.Status = HttpStatusCode.OK;
            fake.Body = Answer;
            await vm.TryAnywayCommand.ExecuteAsync(null);
            Assert.Contains("no-reject=true", fake.Requests[^1].Uri.Query);
            Assert.Equal(2, vm.PlantSuggestions.Count);
            Assert.Contains("plant check off", vm.PlantIdSummary);

            fake.Status = HttpStatusCode.TooManyRequests;
            await vm.IdentifyCommand.ExecuteAsync(null);
            Assert.True(vm.HasPlantIdError);
            Assert.Contains("daily Pl@ntNet limit", vm.PlantIdError);
            Assert.Equal("0 identifications left today on your key", vm.PlantNetRemainingText);
            Assert.Equal(2, vm.PlantSuggestions.Count); // the earlier answer stays

            fake.Status = HttpStatusCode.Unauthorized;
            await vm.IdentifyCommand.ExecuteAsync(null);
            Assert.Contains("did not accept the key", vm.PlantIdError);
            Assert.DoesNotContain("test-key", vm.PlantIdError);
        }
        finally
        {
            MainWindow.ConfirmAnswer = null;
            PlantNetClient.HandlerOverride = null;
            w.Close();
        }
    }

    [AvaloniaFact]
    public async Task Floras_load_into_Settings_and_are_used()
    {
        var (w, vm, _, fake, _) = await Library();
        try
        {
            vm.PlantNetKey = "test-key";
            vm.Settings.PlantNetConsented = true;
            fake.Body = """[ { "id": "k-world-flora", "title": "World flora", "speciesCount": 73591 }, { "id": "invasion", "title": "Invasive plants", "speciesCount": 1087 } ]""";
            vm.SelectedPhoto = Dublin(vm);
            await vm.LoadFlorasCommand.ExecuteAsync(null);
            Assert.Equal(3, vm.PlantNetFloras.Count);
            Assert.Contains("lat=", fake.Requests[0].Uri.Query);
            Assert.StartsWith("2 floras, the best fits", vm.FloraStatus);
            vm.SelectedPlantNetFlora = vm.PlantNetFloras.First(f => f.Id == "invasion");
            Assert.Equal("invasion", vm.Settings.PlantNetFlora);

            fake.Body = Answer;
            await vm.IdentifyCommand.ExecuteAsync(null);
            Assert.Equal("/v2/identify/invasion", fake.Requests[^1].Uri.AbsolutePath);
            Assert.Contains("Invasive plants", vm.PlantIdSummary);

            vm.OpenSettingsCommand.Execute(null);
            Ui.Pump(5);
            Assert.Contains("Plant recognition (Pl@ntNet)", Texts(w));
            // the official "Powered by Pl@ntNet" logo, light or dark with the theme
            var logo = w.GetVisualDescendants().OfType<Border>().First(b => b.IsEffectivelyVisible && b.Background is Avalonia.Media.ImageBrush);
            Assert.Equal(131, logo.Bounds.Width, 0);
            Assert.NotNull(((Avalonia.Media.ImageBrush)logo.Background!).Source);
            Ui.Shot(w, "123-plantnet-logo-settings.png");
            vm.CloseSettingsCommand.Execute(null);
        }
        finally
        {
            MainWindow.ConfirmAnswer = null;
            PlantNetClient.HandlerOverride = null;
            w.Close();
        }
    }

    [AvaloniaFact]
    public async Task Tags_that_are_plant_names_fill_the_species_once()
    {
        var (w, vm, repo, _, _) = await Library();
        try
        {
            var a = vm.Photos[0];
            var b = vm.Photos[1];
            a.Record.Tags.AddRange(new[] { "Aardvark trip", "Gunnera tinctoria" });
            b.Record.Tags.Add("holiday");
            repo.SaveExtras(new[] { a.Record, b.Record });
            vm.FillSpeciesFromTags();
            Assert.Equal("Gunnera tinctoria", a.Record.Species);
            Assert.Equal(SpeciesSource.Tag, a.Record.SpeciesSource);
            Assert.False(b.HasSpecies);
            Assert.Contains(a.Record.Tags, t => t == "Gunnera tinctoria");
            Assert.StartsWith("Species filled in from your tags on 1 photos", vm.Message);
            Assert.True(vm.Settings.SpeciesFromTagsDone);

            // only once
            a.Record.Species = null;
            vm.FillSpeciesFromTags();
            Assert.Null(a.Record.Species);
        }
        finally
        {
            MainWindow.ConfirmAnswer = null;
            PlantNetClient.HandlerOverride = null;
            w.Close();
        }
    }

    [AvaloniaFact]
    public void The_copy_sent_to_PlantNet_has_no_location_or_camera_data()
    {
        var src = Path.Combine(Ui.Samples, "phone_dublin.jpg");
        Assert.Contains(ImageMetadataReader.ReadMetadata(src), d => d is GpsDirectory);
        var p = PlantNetPictures.Prepare(src);
        Assert.True(p.Jpeg.Length > 1000);
        Assert.Equal(0xFF, p.Jpeg[0]);
        Assert.Equal(0xD8, p.Jpeg[1]);
        Assert.True(Math.Min(p.Width, p.Height) <= PlantNetPictures.ShortSide);
        using var ms = new MemoryStream(p.Jpeg);
        var dirs = ImageMetadataReader.ReadMetadata(ms);
        Assert.DoesNotContain(dirs, d => d is GpsDirectory or ExifIfd0Directory or ExifSubIfdDirectory);
        Assert.DoesNotContain(dirs, d => d.Name.Contains("XMP", StringComparison.OrdinalIgnoreCase) || d.Name.Contains("IPTC", StringComparison.OrdinalIgnoreCase));

        // HEIC from a phone works too
        var heic = PlantNetPictures.Prepare(Path.Combine(Ui.Samples, "phone_dublin_2.heic"));
        using var hs = new MemoryStream(heic.Jpeg);
        Assert.DoesNotContain(ImageMetadataReader.ReadMetadata(hs), d => d is GpsDirectory);
        Assert.Throws<InvalidDataException>(() => PlantNetPictures.Prepare(Path.Combine(Ui.Samples, "readme_not_a_photo.txt")));
    }
}
