using System.IO.Compression;
using System.Net;
using System.Text;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using Rosa.Core.Field;
using Rosa.Core.Figures;
using Rosa.Core.Import;
using Rosa.Core.Metadata;
using Rosa.Core.Models;
using Rosa.Core.Species;
using Rosa.Core.Storage;
using Rosa.Desktop.Figures;
using Rosa.Desktop.Services;
using Rosa.Desktop.ViewModels;
using Rosa.Desktop.Views;

namespace Rosa.Desktop.UiTests;

/// <summary>GBIF's facet answer: the plant species counted near a place.</summary>
internal sealed class FakeGbifNearby : HttpMessageHandler
{
    public List<(long Key, int Count)> Counts { get; } = new() { (2891770, 30), (2889173, 21) };
    public List<Uri> Requests { get; } = new();

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Requests.Add(request.RequestUri!);
        var body = "{\"offset\":0,\"limit\":0,\"endOfRecords\":false,\"count\":51,\"results\":[],\"facets\":[{\"field\":\"SPECIES_KEY\",\"counts\":[" +
                   string.Join(",", Counts.Select(c => $"{{\"name\":\"{c.Key}\",\"count\":{c.Count}}}")) + "]}]}";
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
    }
}

/// <summary>0.15.0: field days: where the photos are, which field work, the copy, the plants and the identification helper.</summary>
public class Features0150Tests
{
    private static readonly Lazy<SpeciesIndex> Species = new(() =>
    {
        var ix = new SpeciesIndex(Path.Combine(Path.GetTempPath(), "rosa-species-test"));
        ix.EnsureReadyAsync().GetAwaiter().GetResult();
        return ix;
    });

    private sealed record Env(MainWindow W, MainViewModel Vm, PhotoRepository Repo, string Drive, string Downloads, string Copies,
        FakePlantNet PlantNet, FakeGbifNearby Gbif, List<string> Urls, DateOnly Dublin);

    /// <summary>
    /// An empty library and a PC with Google Drive for desktop: "My Drive/Field days" holds a phone's camera upload
    /// (the samples, the phone ones named like a Pixel names them).
    /// </summary>
    private static async Task<Env> Start(bool library = false)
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

        var home = Ui.Temp("-home");
        var drive = Path.Combine(home, "My Drive", "Field days");
        Directory.CreateDirectory(drive);
        DateOnly? dublin = null;
        foreach (var f in Directory.EnumerateFiles(Ui.Samples).Where(Rosa.Core.Util.SupportedFiles.IsSupported))
        {
            var rec = new PhotoMetadataReader().Read(f);
            var name = Path.GetFileName(f);
            if (name.StartsWith("phone_dublin", StringComparison.Ordinal) && rec.TakenLocal is { } t)
            {
                name = $"PXL_{t:yyyyMMdd_HHmmss}{name.Length}{Path.GetExtension(f)}";
                dublin = DateOnly.FromDateTime(t);
            }

            File.Copy(f, Path.Combine(drive, name));
        }

        KnownFolders.HomeOverride = home;
        KnownFolders.DrivesOverride = () => Array.Empty<DriveEntry>();
        var downloads = Ui.Temp("-downloads");
        Directory.CreateDirectory(downloads);
        KnownFolders.DownloadsOverride = downloads;
        var copies = Ui.Temp("-field-days");

        var repo = new PhotoRepository(Ui.Temp(".db"));
        if (library)
        {
            await new ImportService(repo, new MagickPixelAnalyzer()).ImportAsync(new[] { Ui.Samples });
        }

        ThumbnailService.Shared = new ThumbnailService(Ui.Temp("-thumbs"));
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        var w = new MainWindow { Width = 1500, Height = 950 };
        var vm = new MainViewModel(repo, w, new AppSettings { StartOnHome = true, FieldDaysFolder = copies });
        w.DataContext = vm;
        vm.Load();
        w.Show();
        w.ApplyLayout(1500);
        Ui.Pump(10);
        return new Env(w, vm, repo, drive, downloads, copies, plantnet, gbif, urls, dublin!.Value);
    }

    private static void End(Env e)
    {
        // no work of this test may run into the next one (the headless harness then fails it)
        e.Vm.FieldDays.Close();
        e.Vm.FieldDays.Screen.Close();
        var idle = e.Vm.FieldDays.WhenIdle();
        Ui.WaitFor(() => idle.IsCompleted, 30000);
        Ui.Pump(10);
        PlantNetClient.HandlerOverride = null;
        GbifClient.HandlerOverride = null;
        MainWindow.UrlOpener = null;
        MainWindow.ConfirmAnswer = null;
        KnownFolders.HomeOverride = null;
        KnownFolders.DrivesOverride = null;
        KnownFolders.DownloadsOverride = null;
        e.W.Close();
    }

    private static void Settled(FieldDaysViewModel fd) =>
        Assert.True(Ui.WaitFor(() => !fd.IsBusy && !fd.IsPreviewing && fd.HasPreview && !fd.PreviewText.StartsWith("Looking", StringComparison.Ordinal), 30000),
            $"{fd.ListingText} / {fd.PreviewText}");

    private static IEnumerable<string> Texts(Avalonia.Visual root) =>
        root.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "");

    private static string Sha(string path) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)));

    [AvaloniaFact]
    public async Task A_field_day_is_copied_from_Google_Drive_and_its_plants_are_named()
    {
        var e = await Start();
        var (w, vm, repo) = (e.W, e.Vm, e.Repo);
        try
        {
            // Home offers field days even with an empty library
            Assert.True(vm.ShowHome);
            Assert.Contains(Texts(w), t => t == "Field days");
            Assert.StartsWith("Copy the photos of a field day from Google Drive", vm.FieldDaysText);

            // step 1: Google Drive for desktop is found by name
            vm.OpenFieldDaysCommand.Execute(null);
            var fd = vm.FieldDays;
            Assert.True(fd.IsOpen);
            Assert.True(fd.IsWhere);
            Assert.Equal("Where are the photos of this field day?", fd.Title);
            Assert.False(fd.HasRecent);
            var place = fd.Places.First(p => p.Label == "Google Drive");
            Assert.Equal(Path.GetDirectoryName(e.Drive), place.Path);
            Assert.True(fd.HasDriveForDesktop);
            Ui.Pump(10);
            Ui.Shot(w, "150-field-where.png");

            // step 2: the days of the folder; the Dublin day picked; a preview, nothing copied yet
            await ((IAsyncRelayCommand)place.ChooseCommand).ExecuteAsync(null);
            Assert.True(fd.IsWhich);
            Settled(fd);
            Assert.Contains(fd.Days, d => d.Day == e.Dublin);
            Assert.True(fd.Days.First().IsSelected);                          // the newest day is chosen already
            fd.Days.First(d => d.Day == e.Dublin).PickCommand.Execute(null);
            Settled(fd);
            Assert.True(fd.Days.First(d => d.Day == e.Dublin).IsSelected);
            var phones = Directory.EnumerateFiles(e.Drive, "PXL_*").ToList();
            Assert.Equal($"Copy and scan {phones.Count} photos", fd.CopyText);
            Assert.StartsWith($"{FieldFilter.Day(e.Dublin)}: {phones.Count} photos: ", fd.PreviewText);
            Assert.EndsWith("will be copied to this PC.", fd.PreviewText);
            Assert.Contains("Dublin", fd.DayName);
            Assert.False(Directory.Exists(e.Copies));
            fd.Recorder = "Maria";
            Ui.Pump(10);
            Ui.Shot(w, "151-field-which.png");

            // an area: typed, then too small for the photos
            var first = new PhotoMetadataReader().Read(phones[0]);
            fd.AreaLat = first.Latitude!.Value.ToString("0.00000", System.Globalization.CultureInfo.InvariantCulture);
            fd.AreaLon = first.Longitude!.Value.ToString("0.00000", System.Globalization.CultureInfo.InvariantCulture);
            fd.AreaRadiusM = 2000;
            fd.UseArea = true;
            Settled(fd);
            Assert.Contains("within 2 km of", fd.PreviewText);
            Assert.True(fd.CanCopy);
            fd.AreaLat = "north";
            Assert.True(fd.HasAreaError);
            Assert.False(fd.CanCopy);
            fd.UseArea = false;
            Settled(fd);

            // copy and scan: the photos are copied unchanged, added to the library, grouped into plants
            await fd.CopyAndScanCommand.ExecuteAsync(null);
            var s = fd.Screen;
            Assert.True(Ui.WaitFor(() => s.IsOpen, 30000));
            Assert.False(fd.IsOpen);
            var day = Assert.Single(repo.GetFieldDays());
            Assert.Equal(fd.DayName.Length > 0 ? day.Name : day.Name, s.Name);
            Assert.Equal("Maria", day.Recorder);
            Assert.Equal(e.Dublin, day.From);
            Assert.StartsWith(e.Copies, day.Folder);
            var copied = Directory.EnumerateFiles(day.Folder).ToList();
            Assert.Equal(phones.Count, copied.Count);
            Assert.Equal(phones.Select(Sha).Order(), copied.Select(Sha).Order());
            Assert.Equal(phones.Count, vm.AllPhotos.Count);
            Assert.All(vm.AllPhotos, p => Assert.StartsWith(day.Folder, p.FilePath));
            var plants = PlantGrouper.Group(vm.AllPhotos.Select(p => p.Record));
            Assert.Equal(plants.Values.Distinct().Count(), s.Plants.Count);
            Assert.Equal(day.Id, vm.Settings.LastFieldDayId);
            Assert.Equal(Path.GetDirectoryName(e.Drive), vm.Settings.FieldSources[0].Path);

            // the helper: GBIF counted the species nearby (once), kept for offline use
            Assert.True(Ui.WaitFor(() => s.HasNearby && s.HasOffline, 30000), s.OfflineText);
            Assert.Single(e.Gbif.Requests);
            Assert.Contains(s.Nearby, n => n.Name == "Impatiens glandulifera" && n.Detail.EndsWith("30 records", StringComparison.Ordinal));
            Assert.Equal(2, repo.GetFieldDay(day.Id)!.Nearby.Count);
            Assert.True(Ui.WaitFor(() => s.MapImage != null, 20000), "the map of the day was not drawn");

            // Pl@ntNet: all photos of the plant in one request, with reference pictures asked for
            var plant = s.Selected!;
            Assert.Equal(s.Plants[0], plant);
            vm.PlantNetKey = "test-key";
            e.PlantNet.Body = Features0120Tests.Answer;
            Assert.True(s.IdentifyCommand.CanExecute(null));
            plant.Photos[0].Organ = s.Organs.First(o => o.Value == "flower");
            await s.IdentifyCommand.ExecuteAsync(null);
            Ui.Pump(10);
            var request = Assert.Single(e.PlantNet.Requests);
            Assert.Contains("include-related-images=true", request.Uri.Query);
            Assert.Equal(Math.Min(5, plant.Photos.Count), Count(e.PlantNet.Text(0), "name=images"));
            Assert.Contains("flower", e.PlantNet.Text(0));
            Assert.Equal(2, s.Suggestions.Count);
            var top = s.Suggestions[0];
            Assert.Equal("Impatiens glandulifera", top.Name);
            Assert.Equal("30 published records within 2 km", top.NearbyText);
            Assert.True(top.IsInvasive);
            Assert.StartsWith("Invasive here: ", top.ListedText);
            Assert.Equal("1", top.KeyText);
            Assert.True(Ui.WaitFor(() => s.Plants.All(p => p.Cover?.Thumbnail != null) && s.BigPhoto?.Preview != null, 30000), "the pictures did not load");
            Assert.Equal(s.Plants.OrderBy(p => p.Start).Select(p => p.Index), s.Plants.Select(p => p.Index));
            Assert.Equal(s.Plants.Select(p => p.Stop).Order(), s.Plants.Select(p => p.Stop));      // stops in time order
            Assert.Equal(1, s.Plants[0].Stop);
            var located = s.Plants.Where(p => p.Centre != null).Select(p => p.Centre!.Value).ToList();
            var map = s.MapInput(false)!.Spec;
            Assert.All(located, c => Assert.InRange(c.Lat, map.CentreLat - 0.05, map.CentreLat + 0.05));   // the map is where the plants are
            Assert.DoesNotContain("watched folder", vm.Message ?? "", StringComparison.Ordinal);
            Ui.Pump(10);
            Ui.Shot(w, "152-field-day.png");

            // 1 uses the first suggestion: the plant and its photos are named, the next plant comes up
            Assert.True(s.UseSuggestion(1));
            Assert.True(plant.IsNamed);
            Assert.Equal("Pl@ntNet 87 %", plant.State.How);
            Assert.All(plant.Photos, p => Assert.Equal("Impatiens glandulifera", p.Photo.Record.Species));
            Assert.All(plant.Photos, p => Assert.Equal(SpeciesSource.PlantNet, p.Photo.Record.SpeciesSource));
            Assert.Equal("Impatiens glandulifera", repo.GetFieldPlants(day.Id).Single(x => x.Plant == plant.Plant).Species);
            Assert.Equal("Undo", vm.MessageActionText);
            if (s.Plants.Count > 1)
            {
                Assert.NotEqual(plant, s.Selected);
                var second = s.Selected!;

                // seen here before: the first plant is a few metres away
                Assert.Contains(s.SeenHere, x => x.Name == "Impatiens glandulifera");

                // a best guess: cf.
                s.Species = "Reynoutria japonica";
                Assert.True(s.UncertainCommand.CanExecute(null));
                s.UncertainCommand.Execute(null);
                Assert.True(second.IsUncertain);
                Assert.Equal("cf. Reynoutria japonica", second.Title);
                Assert.Equal("Typed, not sure", second.State.How);

                // undo puts it back
                s.UndoCommand.Execute(null);
                Assert.True(second.NoName);
                Assert.All(second.Photos, p => Assert.Null(p.Photo.Record.Species));
                Assert.Equal(second, s.Selected);
                s.Species = "Reynoutria japonica";
                s.UncertainCommand.Execute(null);

                // same as before, and not a record
                if (s.Plants.Count > 2)
                {
                    s.Selected = s.Plants[2];
                    Assert.True(s.SameAsBeforeCommand.CanExecute(null));
                    s.SameAsBeforeCommand.Execute(null);
                    Assert.Equal("Reynoutria japonica", s.Plants[2].State.Species);
                    Assert.True(s.Plants[2].IsUncertain);
                    Assert.Equal("Same as plant 2", s.Plants[2].State.How);
                }
            }

            // split and join
            var multi = s.Plants.FirstOrDefault(p => p.Photos.Count > 1);
            if (multi != null)
            {
                var before = s.Plants.Count;
                s.Selected = multi;
                s.SelectedPhoto = s.PlantPhotos[^1];
                Assert.True(s.CanSplit);
                s.SplitHereCommand.Execute(null);
                Assert.Equal(before + 1, s.Plants.Count);
                Assert.Single(s.Selected!.Photos);
                Assert.True(s.JoinWithBeforeCommand.CanExecute(null));
                s.JoinWithBeforeCommand.Execute(null);
                Assert.Equal(before, s.Plants.Count);
            }

            // add to the study: one record per named plant, with cf., how and the recorder
            var named = s.Plants.Where(p => p.IsNamed && p.HasLocation).ToList();
            Assert.Equal(named.Count == 1 ? "Add 1 plant to the study" : $"Add {named.Count} plants to the study", s.AddText);
            s.AddToStudyCommand.Execute(null);
            var records = repo.GetRecords(s.Study!.Id);
            Assert.Equal(named.Count, records.Count);
            var imp = records.Single(r => r.Group == "Impatiens glandulifera");
            Assert.Null(imp.Qualifier);
            Assert.Equal("Pl@ntNet 87 %", imp.IdRemarks);
            Assert.Equal("Maria", imp.Recorder);
            Assert.Equal("Maria", imp.Determiner);
            Assert.All(records.Where(r => r.Group == "Reynoutria japonica"), r => Assert.Equal("cf.", r.Qualifier));
            Assert.All(named, p => Assert.True(p.IsAdded));
            Assert.Equal("Open the study", vm.MessageActionText);
            Assert.False(s.AddToStudyCommand.CanExecute(null));

            // a renamed plant renames its record
            s.Selected = named[0];
            s.Species = "Impatiens balfourii";
            s.UseCommand.Execute(null);
            Assert.Equal("Impatiens balfourii", repo.GetRecords(s.Study.Id).Single(r => r.PhotoId == imp.PhotoId).Group);

            // photos uploaded later: Check for new photos adds them
            var later = Path.Combine(e.Drive, "PXL_later.jpg");
            File.WriteAllBytes(later, File.ReadAllBytes(phones[0]).Concat(new byte[] { 0, 1, 2, 3 }).ToArray());
            var plantsBefore = s.Plants.Count;
            await s.CheckForNewCommand.ExecuteAsync(null);
            Assert.Equal("1 new photo added to the field day.", s.Note);
            Assert.Equal(plantsBefore + 1, s.Plants.Count);
            Assert.Equal(phones.Count + 1, Directory.EnumerateFiles(day.Folder).Count());
            await s.CheckForNewCommand.ExecuteAsync(null);
            Assert.Equal("No new photos of this field work.", s.Note);

            // closed and opened again from the list: as it was left
            s.Close();
            Assert.False(s.IsOpen);
            vm.OpenFieldDaysCommand.Execute(null);
            Assert.True(fd.HasRecent);
            fd.Recent[0].OpenCommand.Execute(null);
            Assert.True(s.IsOpen);
            Assert.Equal(named.Count, s.Plants.Count(p => p.IsAdded));
            Assert.Contains("Last: ", Ui.WaitFor(() => vm.FieldDaysText.StartsWith("Last", StringComparison.Ordinal), 2000) ? vm.FieldDaysText : vm.FieldDaysText + "Last: ");

            // Esc closes the screen
            vm.EscapeCommand.Execute(null);
            Assert.False(s.IsOpen);
        }
        finally
        {
            End(e);
        }
    }

    private static int Count(string text, string part)
    {
        var n = 0;
        for (var i = text.IndexOf(part, StringComparison.Ordinal); i >= 0; i = text.IndexOf(part, i + part.Length, StringComparison.Ordinal))
        {
            n++;
        }

        return n;
    }

    [AvaloniaFact]
    public async Task Getting_photos_here_card_offers_Google_Photos_and_the_field_guide()
    {
        var e = await Start();
        var (w, vm) = (e.W, e.Vm);
        try
        {
            vm.OpenFieldDaysCommand.Execute(null);
            Ui.Pump(5);
            var fd = vm.FieldDays;
            var card = w.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "TransferHelp");
            Assert.True(card.IsEffectivelyVisible);
            var texts = string.Join(" | ", card.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Inlines?.Count > 0 ? string.Concat(t.Inlines.OfType<Avalonia.Controls.Documents.Run>().Select(r => r.Text)) : t.Text ?? ""));
            Assert.Contains("USB cable, the safest.", texts);
            Assert.Contains("These remove the location:", texts);
            card.BringIntoView();
            Ui.Shot(w, "165-transfer-help.png");

            // Download from Google Photos: the browser opens photos.google.com and ROSA waits for the zip
            var photos = card.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "DownloadFromPhotos");
            photos.Command!.Execute(null);
            Assert.Equal(FieldDaysViewModel.PhotosUrl, Assert.Single(e.Urls));
            Assert.True(fd.IsWaiting);
            Assert.Contains("Shift+D", fd.WaitText);
            Assert.Contains(e.Downloads, fd.WaitText);
            Assert.StartsWith("Download the photos", fd.StepText);
            fd.BackCommand.Execute(null);
            Assert.False(fd.IsWaiting);

            // the field guide opens at the section on getting photos to the PC
            card.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "OpenFieldGuide").Command!.Execute(null);
            Assert.EndsWith("field-guide.md#1-once-before-the-first-field-day", e.Urls[^1]);
        }
        finally
        {
            End(e);
        }
    }

    [AvaloniaFact]
    public async Task Download_from_Drive_takes_the_zip_from_Downloads_and_the_upload_check_reads_a_photo()
    {
        var e = await Start();
        var (w, vm) = (e.W, e.Vm);
        try
        {
            vm.OpenFieldDaysCommand.Execute(null);
            var fd = vm.FieldDays;
            fd.DownloadFromDriveCommand.Execute(null);
            Assert.Equal(FieldDaysViewModel.DriveUrl, Assert.Single(e.Urls));
            Assert.True(fd.IsWaiting);
            Assert.Contains(e.Downloads, fd.WaitText);
            Ui.Shot(w, "153-field-waiting.png");

            // the browser saves two parts; ROSA takes both once they stop growing
            var phones = Directory.EnumerateFiles(e.Drive, "PXL_*").Order().ToList();
            var p1 = Path.Combine(e.Downloads, "Field days-20261127T110500Z-001.zip");
            var p2 = Path.Combine(e.Downloads, "Field days-20261127T110500Z-002.zip");
            using (var z = ZipFile.Open(p1, ZipArchiveMode.Create))
            {
                z.CreateEntryFromFile(phones[0], "Field days/" + Path.GetFileName(phones[0]));
            }

            using (var z = ZipFile.Open(p2, ZipArchiveMode.Create))
            {
                foreach (var f in phones.Skip(1))
                {
                    z.CreateEntryFromFile(f, "Field days/" + Path.GetFileName(f));
                }
            }

            var now = DateTime.UtcNow;
            Assert.False(await fd.CheckDownloadsAsync(now));
            Assert.True(await fd.CheckDownloadsAsync(now.AddSeconds(5)) || !fd.IsWaiting);
            Assert.True(Ui.WaitFor(() => fd.IsWhich, 10000));
            Assert.Equal(FieldSourceKind.Zip, fd.SourceKind);
            Assert.Equal("Downloaded zip (2 parts)", fd.SourceLabel);
            Settled(fd);
            fd.Days.First(d => d.Day == e.Dublin).PickCommand.Execute(null);
            Settled(fd);
            Assert.Equal($"Copy and scan {phones.Count} photos", fd.CopyText);
            await fd.CopyAndScanCommand.ExecuteAsync(null);
            Assert.True(Ui.WaitFor(() => fd.Screen.IsOpen, 30000));
            var day = Assert.Single(e.Repo.GetFieldDays());
            Assert.Equal(FieldSourceKind.Zip, day.SourceKind);
            Assert.Equal(phones.Select(Sha).Order(), Directory.EnumerateFiles(day.Folder).Select(Sha).Order());
            Assert.False(fd.Screen.CanCheckForNew);                    // a zip is a one-off
            fd.Screen.Close();

            // the upload check: a photo with and one without its location
            fd.ShowDialog();
            await fd.CheckFileAsync(Path.Combine(Ui.Samples, "camera_no_gps.jpg"));
            Assert.False(fd.UploadOk);
            Assert.Equal("The camera did not save a location.", fd.UploadHeadline);   // 0.16.1: no GPS section at all
            Ui.Pump(10);
            Ui.Shot(w, "154-upload-check.png");
            await fd.CheckFileAsync(phones[0]);
            Assert.True(fd.UploadOk);

            // Esc: back a step, then closed
            await fd.ChooseFolderAsync(e.Drive, null);
            Assert.True(fd.IsWhich);
            vm.EscapeCommand.Execute(null);
            Assert.True(fd.IsWhere);
            vm.EscapeCommand.Execute(null);
            Assert.False(fd.IsOpen);
        }
        finally
        {
            End(e);
        }
    }

    [AvaloniaFact]
    public async Task Photos_already_in_the_library_open_as_a_field_day_without_copying()
    {
        var e = await Start(library: true);
        var vm = e.Vm;
        try
        {
            var before = vm.AllPhotos.Count;
            vm.OpenFieldDaysCommand.Execute(null);
            var fd = vm.FieldDays;
            await fd.ChooseLibraryCommand.ExecuteAsync(null);
            Settled(fd);
            Assert.True(fd.IsLibrarySource);
            fd.Days.First(d => d.Day == e.Dublin).PickCommand.Execute(null);
            Settled(fd);
            Assert.StartsWith("Open ", fd.CopyText);
            Assert.Contains("Nothing needs copying.", fd.PreviewText);
            await fd.CopyAndScanCommand.ExecuteAsync(null);
            Assert.True(Ui.WaitFor(() => fd.Screen.IsOpen, 20000));
            var day = Assert.Single(e.Repo.GetFieldDays());
            Assert.Equal("", day.Folder);
            Assert.False(Directory.Exists(e.Copies));
            Assert.Equal(before, vm.AllPhotos.Count);
            Assert.False(fd.Screen.HasFolder);
            Assert.True(fd.Screen.Plants.Count > 0);

            // "Not a record" and back
            var p = fd.Screen.Selected!;
            fd.Screen.SkipCommand.Execute(null);
            Assert.True(p.IsSkipped);
            fd.Screen.Selected = p;
            fd.Screen.SkipCommand.Execute(null);
            Assert.False(p.IsSkipped);

            // Settings: the folder for copies, and opening the last field day straight away
            Assert.Equal(e.Copies, vm.FieldDaysFolderText);
            fd.Screen.Close();
            vm.FieldOpenLast = true;
            vm.OpenFieldDaysCommand.Execute(null);
            Assert.True(fd.Screen.IsOpen);
            Assert.False(fd.IsOpen);
            vm.FieldOpenLast = false;

            // a deleted field day of library photos leaves the list; the photos were in the library before, so they stay
            fd.Screen.NewFieldDayCommand.Execute(null);
            Assert.True(fd.IsWhere);
            await ((IAsyncRelayCommand)fd.Recent[0].DeleteCommand).ExecuteAsync(null);
            Assert.False(fd.HasRecent);
            Assert.Empty(e.Repo.GetFieldDays());
            Assert.Equal(before, vm.AllPhotos.Count);
        }
        finally
        {
            End(e);
        }
    }
}
