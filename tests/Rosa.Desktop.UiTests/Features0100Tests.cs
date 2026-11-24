using Avalonia.Headless.XUnit;
using Rosa.Core.Figures;
using Rosa.Core.Import;
using Rosa.Core.Species;
using Rosa.Core.Storage;
using Rosa.Desktop.Figures;
using Rosa.Desktop.Services;
using Rosa.Desktop.ViewModels;
using Rosa.Desktop.Views;

namespace Rosa.Desktop.UiTests;

/// <summary>0.10.0: the rename to ROSA (library move from the 0.9.x folder), species names and invasive lists, record fields.</summary>
public class Features0100Tests
{
    private static readonly Lazy<SpeciesIndex> Species = new(() =>
    {
        var ix = new SpeciesIndex(Path.Combine(Path.GetTempPath(), "rosa-species-test"));
        ix.EnsureReadyAsync().GetAwaiter().GetResult();
        return ix;
    });

    private const string Csv = """
        Species;Grid ref;Date;Recorder;Determiner;Abundance;Habitat
        Impatiens glandulifera;W 6720 7180;20/07/2024;A. Botanist;B. Expert;c. 200 plants;River bank
        Fallopia japonica;W 7570 6870;12/06/2024;A. Botanist;;3 stands;Road verge
        Impatiens glandulfera;W 6110 7470;22/07/2025;C. Student;;;
        """;

    [AvaloniaFact]
    public async Task Species_names_are_checked_and_invasive_species_flagged_for_the_records_country()
    {
        SpeciesIndex.Shared = Species.Value;
        TileFetcher.Shared.Offline = true;
        PreviewEngine.Synchronous = true;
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
        var f = vm.Figures;

        var csv = Ui.Temp(".csv");
        Directory.CreateDirectory(Path.GetDirectoryName(csv)!);
        File.WriteAllText(csv, Csv);
        f.Import.Load(csv);
        Assert.True(f.Import.RecorderColumn > 0 && f.Import.DeterminerColumn > 0 && f.Import.AbundanceColumn > 0 && f.Import.HabitatColumn > 0,
            "the new columns are guessed from their headers");
        f.Import.ImportCommand.Execute(null);
        Assert.Equal(3, f.Records.Count);
        Assert.Equal(3, f.Groups.Count);

        // accepted name, on the EU list and invasive in Ireland (GRIIS)
        var balsam = f.Groups.First(g => g.Name == "Impatiens glandulifera");
        Assert.Equal(NameMatch.Accepted, balsam.Check!.Match);
        Assert.Contains("Balsaminaceae", balsam.NameStatus);
        Assert.True(balsam.IsInvasive);
        Assert.Equal("Invasive (EU list, Ireland 2013, GRIIS)", balsam.StatusText);
        Assert.Contains("Ireland", balsam.StatusTooltip);

        // a synonym: the lists of the accepted name apply, and one click gives the accepted name
        var knotweed = f.Groups.First(g => g.Name == "Fallopia japonica");
        Assert.Equal(NameMatch.Synonym, knotweed.Check!.Match);
        Assert.Equal("Reynoutria japonica", knotweed.BetterName);
        Assert.True(knotweed.IsInvasive);

        // a typo: flagged, with the likely name
        var typo = f.Groups.First(g => g.Name == "Impatiens glandulfera");
        Assert.True(typo.NameNeedsAttention);
        Assert.Equal("Impatiens glandulifera", typo.BetterName);
        Assert.Equal("Use the suggested name", typo.BetterNameText);
        Ui.Pump(10);
        Ui.Shot(w, "100-species-checks.png");

        typo.UseBetterNameCommand.Execute(null);
        Assert.Equal(2, f.Groups.Count);
        Assert.Equal(2, f.Records.Count(r => r.Group == "Impatiens glandulifera"));

        // record fields: imported, editable, kept
        var rec = f.Records.First(r => r.Habitat == "River bank");
        Assert.Equal("A. Botanist", rec.Recorder);
        Assert.Equal("B. Expert", rec.Determiner);
        Assert.Equal("c. 200 plants", rec.Abundance);
        Assert.StartsWith("Invasive", rec.StatusText);
        rec.Habitat = "Wet woodland, river bank";
        Assert.Contains(repo.GetRecords(f.CurrentStudy!.Id), r => r.Habitat == "Wet woodland, river bank");

        // Darwin Core and Excel carry the names, the fields and the status
        var pts = FigureData.Points(FigureData.Resolve(repo.GetRecords(f.CurrentStudy.Id), _ => null), f.CurrentSpec!, repo.GetGroupStyles(f.CurrentStudy.Id));
        var dwc = DarwinCore.Csv(pts, "test", SpeciesIndex.Shared);
        Assert.Contains("recordedBy,identifiedBy,organismQuantity,habitat,establishmentMeans,degreeOfEstablishment", dwc);
        Assert.Contains("Balsaminaceae", dwc);
        Assert.Contains("Reynoutria japonica Houtt.", dwc);
        Assert.Contains(",IE,A. Botanist,B. Expert,c. 200 plants,", dwc);
        Assert.Contains("introduced,invasive,", dwc);
        var xlsx = Ui.Temp(".xlsx");
        FigureExport.SaveTable(pts, xlsx, "caption");
        using (var wb = new ClosedXML.Excel.XLWorkbook(xlsx))
        {
            var ws = wb.Worksheet(1);
            Assert.Equal("Recorder", ws.Cell(1, 10).GetString());
            Assert.Contains("EU invasive species of Union concern", string.Join("|", ws.Column(16).CellsUsed().Select(c => c.GetString())));
        }

        // autocomplete: the study's names first, then plant names
        var found = (await f.SpeciesPopulator("Heracleum mant", CancellationToken.None)).Cast<string>().ToList();
        Assert.Equal("Heracleum mantegazzianum", found[0]);
        Assert.Equal("Impatiens glandulifera", (await f.SpeciesPopulator("Imp", CancellationToken.None)).Cast<string>().First());
    }

    [Fact]
    public async Task Library_moves_from_the_PhotoLocator_folder_and_is_checked()
    {
        var local = Ui.Temp("-localappdata");
        var oldDir = Path.Combine(local, "PhotoLocator");
        Directory.CreateDirectory(oldDir);
        var oldDb = Path.Combine(oldDir, "library.db");
        var repo = new PhotoRepository(oldDb);
        await new ImportService(repo, new MagickPixelAnalyzer()).ImportAsync(new[] { Ui.Samples });
        var photos = repo.GetAll().Count;
        Assert.True(photos > 0);

        Directory.CreateDirectory(Path.Combine(oldDir, "thumbs", "ab"));
        File.WriteAllText(Path.Combine(oldDir, "thumbs", "ab", "x.jpg"), "thumb");
        Directory.CreateDirectory(Path.Combine(oldDir, "studies"));
        File.WriteAllText(Path.Combine(oldDir, "studies", "keep.txt"), "kept");
        new AppSettings { LibraryPath = oldDb, RecentLibraries = { oldDb, "D:\\elsewhere\\other.db" }, Theme = "Dark" }
            .Save(Path.Combine(oldDir, "settings.json"));

        var outcome = LibraryUpgrade.RunIn(local);

        Assert.NotNull(outcome);
        Assert.False(outcome!.Warning, outcome.Detail);
        Assert.Contains(photos.ToString(System.Globalization.CultureInfo.InvariantCulture) + " photos", outcome.Detail);
        var newDir = Path.Combine(local, "ROSA");
        Assert.Equal(photos, LibraryUpgrade.CountAndCheckpoint(Path.Combine(newDir, "library.db"), checkIntegrity: true));
        Assert.True(File.Exists(oldDb), "the old library stays as a backup");
        Assert.True(File.Exists(Path.Combine(oldDir, "MOVED TO ROSA.txt")));
        Assert.True(File.Exists(Path.Combine(newDir, "studies", "keep.txt")), "other folders are copied");
        Assert.True(File.Exists(Path.Combine(newDir, "thumbs", "ab", "x.jpg")), "caches are moved");
        Assert.False(Directory.Exists(Path.Combine(oldDir, "thumbs")));

        var settings = AppSettings.Load(Path.Combine(newDir, "settings.json"));
        Assert.Equal(Path.Combine(newDir, "library.db"), settings.LibraryPath);
        Assert.Contains("D:\\elsewhere\\other.db", settings.RecentLibraries);
        Assert.Equal("Dark", settings.Theme);

        // A second start finds the new library and does nothing
        Assert.Null(LibraryUpgrade.RunIn(local));
    }

    [AvaloniaFact]
    public void Research_use_is_confirmed_once_and_own_keys_are_kept()
    {
        var w = new MainWindow { Width = 1200, Height = 800 };
        var vm = new MainViewModel(new PhotoRepository(Ui.Temp(".db")), w);
        w.DataContext = vm;
        vm.Load();
        vm.ShowResearchNotice();
        Assert.Equal("ROSA is free for research, teaching and non-profit work", vm.Message);
        Assert.Equal("I use it for research or non-profit work", vm.MessageActionText);
        vm.MessageAction!.Execute(null);
        Assert.True(vm.Settings.ResearchUseConfirmed);
        Assert.Contains("research", vm.AboutText, StringComparison.Ordinal);
        Assert.Contains("GRIIS", vm.AboutText, StringComparison.Ordinal);

        try
        {
            vm.MapTilerKey = " abc123 ";
            Assert.Equal("abc123", vm.Settings.MapTilerKey);
            Assert.StartsWith("https://api.maptiler.com/maps/", Rosa.Desktop.Map.MapController.StreetTileUrl);
            Assert.EndsWith("key=abc123", Rosa.Desktop.Map.MapController.StreetTileUrl);
            Assert.Contains("MapTiler", vm.AttributionText, StringComparison.Ordinal);
            vm.PlantNetKey = "pn-key";
            Assert.Equal("pn-key", vm.Settings.PlantNetKey);
        }
        finally
        {
            vm.MapTilerKey = "";
        }

        Assert.Equal("https://tile.openstreetmap.org/{z}/{x}/{y}.png", Rosa.Desktop.Map.MapController.StreetTileUrl);
        Assert.Equal("© OpenStreetMap contributors", vm.AttributionText);
    }

    [Fact]
    public void Nothing_to_move_on_a_new_PC()
    {
        Assert.Null(LibraryUpgrade.RunIn(Ui.Temp("-empty")));
    }
}
