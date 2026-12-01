using System.IO.Compression;
using System.Net;
using System.Text;
using Microsoft.Data.Sqlite;
using Rosa.Core.Field;
using Rosa.Core.Figures;
using Rosa.Core.Metadata;
using Rosa.Core.Models;
using Rosa.Core.Species;
using Rosa.Core.Storage;

namespace Rosa.Core.Tests;

/// <summary>Answers the GBIF occurrence search with a speciesKey facet, like api.gbif.org does.</summary>
internal sealed class FakeGbifFacets : HttpMessageHandler
{
    public List<(long Key, int Count)> Counts { get; } = new();
    public List<Uri> Requests { get; } = new();

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Requests.Add(request.RequestUri!);
        var body = "{\"offset\":0,\"limit\":0,\"endOfRecords\":false,\"count\":" + Counts.Sum(c => c.Count) + ",\"results\":[],\"facets\":[{\"field\":\"SPECIES_KEY\",\"counts\":[" +
                   string.Join(",", Counts.Select(c => $"{{\"name\":\"{c.Key}\",\"count\":{c.Count}}}")) + "]}]}";
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
    }
}

/// <summary>0.15.0: field days (sources, dates in names, the scan, copies, plants, the helpers, schema 8).</summary>
public class Features0150Tests
{
    private static string TempDir()
    {
        var d = Samples.TempFile("");
        Directory.CreateDirectory(d);
        return d;
    }

    /// <summary>A folder like a phone's camera upload: the samples, some renamed the way phones name them.</summary>
    private static string PhoneFolder(out Dictionary<string, PhotoRecord> meta)
    {
        var dir = TempDir();
        meta = new Dictionary<string, PhotoRecord>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in Directory.EnumerateFiles(Samples.Dir).Where(Rosa.Core.Util.SupportedFiles.IsSupported))
        {
            var rec = new PhotoMetadataReader().Read(f);
            var name = rec.TakenLocal is { } t && Path.GetFileName(f).StartsWith("phone_", StringComparison.Ordinal)
                ? $"PXL_{t:yyyyMMdd_HHmmss}{Path.GetFileNameWithoutExtension(f).Length}{Path.GetExtension(f)}"
                : Path.GetFileName(f);
            File.Copy(f, Path.Combine(dir, name));
            meta[name] = rec;
        }

        return dir;
    }

    [Theory]
    [InlineData("PXL_20261121_101233123.jpg", 2026, 11, 21)]
    [InlineData("IMG_20261121_101233.jpg", 2026, 11, 21)]
    [InlineData("20261121_101233.heic", 2026, 11, 21)]
    [InlineData("IMG-20261121-WA0001.jpg", 2026, 11, 21)]
    [InlineData("Field days/2026-11-21/IMG_1234.HEIC", 2026, 11, 21)]
    [InlineData("2026-11-20 Ballincollig/PXL_20261121_101233.jpg", 2026, 11, 21)]
    [InlineData("Screenshot_2026-02-29.png", null, null, null)]
    [InlineData("IMG_1234.HEIC", null, null, null)]
    [InlineData("DSC_202611211012.jpg", null, null, null)]
    public void Dates_are_read_from_file_and_folder_names(string path, int? y, int? m, int? d)
    {
        var day = NameDate.From(path);
        Assert.Equal(y is { } yy ? new DateOnly(yy, m!.Value, d!.Value) : null, day);
    }

    [Fact]
    public void A_filter_says_what_it_keeps()
    {
        var day = new DateOnly(2026, 11, 21);
        Assert.Equal("Sat 21 Nov 2026", new FieldFilter(day, day, null).Text);
        Assert.Equal("1 to 30 Nov 2026", new FieldFilter(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), null).Text);
        Assert.Equal("28 Oct to 3 Nov 2026", new FieldFilter(new DateOnly(2026, 10, 28), new DateOnly(2026, 11, 3), null).Text);
        Assert.Equal("since 21 Nov 2026", new FieldFilter(day, null, null).Text);
        Assert.Equal("all dates, within 1 km of Ballincollig", new FieldFilter(null, null, new FieldArea(51.88, -8.59, 1000, "Ballincollig")).Text);
        Assert.Equal("all dates, within 250 m of 51.8800, -8.5900", new FieldFilter(null, null, new FieldArea(51.88, -8.59, 250)).Text);
        var f = new FieldFilter(day, day, new FieldArea(51.88, -8.59, 500));
        Assert.True(f.InDates(new DateTime(2026, 11, 21, 23, 59, 0)));
        Assert.False(f.InDates(new DateTime(2026, 11, 22, 0, 0, 1)));
        Assert.True(f.Area!.Contains(51.8830, -8.59));
        Assert.False(f.Area.Contains(51.8900, -8.59));
        Assert.True(FieldFilter.All.InDates((DateTime?)null));
        Assert.False(f.InDates((DateTime?)null));
    }

    [Fact]
    public void Folder_names_for_copies_are_safe_on_Windows()
    {
        Assert.Equal("2026-11-21 Ballincollig", FieldDay.FolderName(new DateOnly(2026, 11, 21), "Ballincollig"));
        Assert.Equal("2026-11-21 Lough Hyne A B", FieldDay.FolderName(new DateOnly(2026, 11, 21), "Lough Hyne: A/B?"));
        Assert.Equal("2026-11-21", FieldDay.FolderName(new DateOnly(2026, 11, 21), " "));
        Assert.True(FieldDay.FolderName(new DateOnly(2026, 11, 21), new string('x', 200)).Length <= 80);
    }

    [Fact]
    public void Plants_are_photos_a_few_minutes_and_metres_apart()
    {
        var t = new DateTime(2026, 11, 21, 10, 0, 0);
        PhotoRecord P(long id, int minutes, double? lat = 51.880, double? lon = -8.590) =>
            new() { Id = id, FileName = $"p{id}.jpg", TakenLocal = t.AddMinutes(minutes), Latitude = lat, Longitude = lon };
        var photos = new List<PhotoRecord>
        {
            P(1, 0), P(2, 1), P(3, 2, 51.88005),               // one plant: leaf, flower, habit
            P(4, 2, 51.8805),                                   // 55 m further: the next plant
            P(5, 9),                                            // a pause of 7 minutes: another
            P(6, 10, null, null),                               // no location: same plant as before (time only)
            new() { Id = 7, FileName = "no time.jpg" },         // no capture time: a plant of its own, at the end
        };
        var g = PlantGrouper.Group(photos);
        Assert.Equal(1, g[1]);
        Assert.Equal(1, g[2]);
        Assert.Equal(1, g[3]);
        Assert.Equal(2, g[4]);
        Assert.Equal(3, g[5]);
        Assert.Equal(3, g[6]);
        Assert.Equal(4, g[7]);
    }

    [Fact]
    public void A_folder_source_is_read_by_day_without_reading_photos_named_for_other_days()
    {
        var dir = PhoneFolder(out var meta);
        using var reader = new FieldSourceReader(FieldSourceKind.Folder, new[] { dir });
        var list = reader.List();
        Assert.Equal(meta.Count, list.Count);
        Assert.All(list.Where(c => c.Name.StartsWith("PXL_", StringComparison.Ordinal)), c => Assert.NotNull(c.NameDate));

        var days = FieldScanner.Days(reader, list);
        var dublin = DateOnly.FromDateTime(meta["phone_dublin.jpg".Replace("phone_dublin.jpg", meta.Keys.First(k => k.StartsWith("PXL_", StringComparison.Ordinal)))].TakenLocal!.Value);
        Assert.True(days.ContainsKey(dublin));

        // a fresh reader: photos named for another day are never opened
        using var fresh = new FieldSourceReader(FieldSourceKind.Folder, new[] { dir });
        var candidates = fresh.List();
        var result = FieldScanner.Select(fresh, candidates, new FieldFilter(dublin, dublin, null), _ => null);
        var expected = meta.Where(kv => kv.Value.TakenLocal is { } t && DateOnly.FromDateTime(t) == dublin && kv.Value.Source != SourceKind.ScreenshotOrGraphic).Select(kv => kv.Key).Order().ToList();
        Assert.Equal(expected, result.Chosen.Select(c => c.Name).Order().ToList());
        Assert.All(candidates.Where(c => c.NameDate is { } d && d != dublin), c => Assert.Null(c.Record));
        Assert.All(result.Chosen, c => Assert.Equal(64, c.Sha256!.Length));
        Assert.Equal(result.Chosen.Count, result.Chosen.Count(c => c.Record != null));
        Assert.StartsWith($"{expected.Count} photos: ", result.Text);
        Assert.EndsWith("will be copied to this PC.", result.Text);
    }

    [Fact]
    public void An_area_keeps_nearby_photos_and_those_taken_during_the_field_work()
    {
        var dir = PhoneFolder(out var meta);
        using var reader = new FieldSourceReader(FieldSourceKind.Folder, new[] { dir });
        var list = reader.List();
        var located = meta.Where(kv => kv.Value.HasLocation && kv.Value.TakenLocal != null && kv.Value.Source != SourceKind.ScreenshotOrGraphic).ToList();
        var (name, rec) = located.First(kv => kv.Key.StartsWith("PXL_", StringComparison.Ordinal));
        var area = new FieldArea(rec.Latitude!.Value, rec.Longitude!.Value, 2000, "Dublin");
        var result = FieldScanner.Select(reader, list, new FieldFilter(null, null, area), _ => null);
        Assert.Contains(result.Chosen, c => c.Name == name);
        Assert.All(result.Chosen.Where(c => c.Record!.HasLocation), c => Assert.True(area.Contains(c.Record!.Latitude!.Value, c.Record.Longitude!.Value)));
        Assert.DoesNotContain(result.Chosen, c => c.Record!.Source == SourceKind.ScreenshotOrGraphic);
        Assert.True(result.OutsideArea > 0);
        Assert.Contains("all dates, within 2 km of Dublin", new FieldFilter(null, null, area).Text);

        // photos without a location: kept only when taken within half an hour of one that is in the area
        var times = result.Chosen.Where(c => c.Record!.HasLocation).Select(c => c.Record!.TakenLocal!.Value).ToList();
        Assert.All(result.Chosen.Where(c => !c.Record!.HasLocation), c =>
            Assert.Contains(times, t => Math.Abs((t - c.Record!.TakenLocal!.Value).TotalMinutes) <= FieldScanner.NearInTimeMinutes));
    }

    [Fact]
    public void Photos_are_copied_unchanged_once_and_already_known_ones_are_left()
    {
        var dir = PhoneFolder(out _);
        File.Copy(Directory.EnumerateFiles(dir, "PXL_*").First(), Path.Combine(dir, "sub copy.jpg"));
        using var reader = new FieldSourceReader(FieldSourceKind.Folder, new[] { dir });
        var list = reader.List();
        var known = new PhotoMetadataReader().Read(Samples.Path_("phone_dublin_burst.jpg"));
        var knownSha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Samples.Path_("phone_dublin_burst.jpg"))));
        var result = FieldScanner.Select(reader, list, FieldFilter.All, sha => sha == knownSha ? 42 : null);
        Assert.Equal(1, result.AlreadyIn);
        Assert.Contains("1 already in ROSA", result.Text);

        var target = Path.Combine(TempDir(), "2026-10-14 Dublin");
        var made = FieldScanner.Copy(reader, result, target);
        var shas = made.Select(f => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f)))).ToList();
        Assert.Equal(shas.Count, shas.Distinct().Count());           // the duplicate in the source is copied once
        Assert.DoesNotContain(knownSha, shas);                         // a photo in the library is not copied again
        Assert.Equal(result.ToCopy.Count(), made.Count);
        foreach (var c in result.ToCopy)
        {
            var copy = made.First(f => Path.GetFileName(f) == c.Name || Path.GetFileName(f).StartsWith(Path.GetFileNameWithoutExtension(c.Name), StringComparison.Ordinal));
            Assert.Equal(File.ReadAllBytes(c.Path), File.ReadAllBytes(copy));
        }

        // a name taken already gets " (2)"
        Assert.Equal(Path.Combine(target, Path.GetFileNameWithoutExtension(made[0]) + " (2)" + Path.GetExtension(made[0])), FieldScanner.Unique(target, Path.GetFileName(made[0])));
        _ = known;
    }

    [Fact]
    public void Cancelling_a_copy_leaves_nothing_behind()
    {
        var dir = PhoneFolder(out _);
        using var reader = new FieldSourceReader(FieldSourceKind.Folder, new[] { dir });
        var result = FieldScanner.Select(reader, reader.List(), FieldFilter.All, _ => null);
        var target = Path.Combine(TempDir(), "cancelled");
        using var cts = new CancellationTokenSource();
        var progress = new SyncProgress(i =>
        {
            if (i == 3)
            {
                cts.Cancel();
            }
        });
        Assert.Throws<OperationCanceledException>(() => FieldScanner.Copy(reader, result, target, progress, cts.Token));
        Assert.False(Directory.Exists(target));
    }

    private sealed class SyncProgress(Action<int> report) : IProgress<int>
    {
        public void Report(int value) => report(value);
    }

    [Fact]
    public void A_zip_from_a_cloud_drive_is_read_and_copied_without_unpacking_everything()
    {
        var dir = PhoneFolder(out var meta);
        var zipDir = TempDir();
        var zip1 = Path.Combine(zipDir, "Field days-20261127T110500Z-001.zip");
        var zip2 = Path.Combine(zipDir, "Field days-20261127T110500Z-002.zip");
        var files = Directory.EnumerateFiles(dir).Order().ToList();
        using (var z = ZipFile.Open(zip1, ZipArchiveMode.Create))
        {
            foreach (var f in files.Take(files.Count / 2))
            {
                z.CreateEntryFromFile(f, "Field days/2026-11-21/" + Path.GetFileName(f));
            }
        }

        using (var z = ZipFile.Open(zip2, ZipArchiveMode.Create))
        {
            foreach (var f in files.Skip(files.Count / 2))
            {
                z.CreateEntryFromFile(f, "Field days/2026-11-21/" + Path.GetFileName(f));
            }

            z.CreateEntry("Field days/notes.txt");
        }

        using var reader = new FieldSourceReader(FieldSourceKind.Zip, new[] { zip1, zip2 });
        var list = reader.List();
        Assert.Equal(files.Count, list.Count);
        // the folder name "2026-11-21" counts as the date where the file name has none
        Assert.All(list, c => Assert.NotNull(c.NameDate));
        var result = FieldScanner.Select(reader, list, FieldFilter.All, _ => null);
        Assert.True(result.WithLocation > 0);
        var phone = result.Chosen.First(c => c.Name.StartsWith("PXL_", StringComparison.Ordinal));
        Assert.Equal(meta[phone.Name].Latitude, phone.Record!.Latitude);
        Assert.Equal(meta[phone.Name].TakenLocal, phone.Record.TakenLocal);
        var target = Path.Combine(TempDir(), "from zip");
        var made = FieldScanner.Copy(reader, result, target);
        var copy = made.First(f => Path.GetFileName(f) == phone.Name);
        Assert.Equal(File.ReadAllBytes(Path.Combine(dir, phone.Name)), File.ReadAllBytes(copy));
    }

    [Fact]
    public void The_zip_a_browser_downloads_is_picked_up_when_complete()
    {
        var downloads = TempDir();
        var start = DateTime.UtcNow;
        File.WriteAllText(Path.Combine(downloads, "old.zip"), "not mine");
        File.SetLastWriteTimeUtc(Path.Combine(downloads, "old.zip"), start.AddHours(-2));
        var pickup = new ZipPickup(downloads, start) { Settle = TimeSpan.FromSeconds(2) };
        Assert.Null(pickup.Check(start));

        // the browser is still writing: part 1 done, part 2 in progress
        var p1 = Path.Combine(downloads, "Field days-20261127T110500Z-001.zip");
        using (var z = ZipFile.Open(p1, ZipArchiveMode.Create))
        {
            z.CreateEntryFromFile(Samples.Path_("phone_dublin.jpg"), "Field days/phone_dublin.jpg");
        }

        var partial = Path.Combine(downloads, "Field days-20261127T110500Z-002.zip.crdownload");
        File.WriteAllText(partial, "...");
        Assert.Null(pickup.Check(start.AddSeconds(1)));
        Assert.Null(pickup.Check(start.AddSeconds(5)));   // still running

        var p2 = Path.Combine(downloads, "Field days-20261127T110500Z-002.zip");
        using (var z = ZipFile.Open(p2, ZipArchiveMode.Create))
        {
            z.CreateEntryFromFile(Samples.Path_("phone_dublin_burst.jpg"), "Field days/phone_dublin_burst.jpg");
        }

        File.Delete(partial);
        Assert.Null(pickup.Check(start.AddSeconds(6)));   // part 2 seen for the first time
        var found = pickup.Check(start.AddSeconds(9));
        Assert.NotNull(found);
        Assert.Equal(new[] { p1, p2 }, found);
        Assert.Equal("Field days-20261127T110500Z", ZipPickup.PartPrefix("Field days-20261127T110500Z-002.zip"));
        Assert.Null(ZipPickup.PartPrefix("Field days.zip"));

        // a broken zip is not taken
        var downloads2 = TempDir();
        var bad = new ZipPickup(downloads2, start) { Settle = TimeSpan.Zero };
        File.WriteAllText(Path.Combine(downloads2, "broken.zip"), "PK... not really");
        Assert.Null(bad.Check(start));
        Assert.Null(bad.Check(start.AddSeconds(3)));
    }

    [Fact]
    public void Drive_for_desktop_sync_folders_and_camera_cards_are_found()
    {
        var home = TempDir();
        Directory.CreateDirectory(Path.Combine(home, "My Drive", "Field days"));
        Directory.CreateDirectory(Path.Combine(home, "Dropbox"));
        Directory.CreateDirectory(Path.Combine(home, "Pictures", "iCloud Photos", "Photos"));
        var onedrive = Path.Combine(home, "OneDrive");
        Directory.CreateDirectory(onedrive);
        var gdrive = TempDir();
        Directory.CreateDirectory(Path.Combine(gdrive, "My Drive"));
        var card = TempDir();
        Directory.CreateDirectory(Path.Combine(card, "DCIM", "100OLYMP"));
        var plain = TempDir();
        var env = new Dictionary<string, string> { ["OneDrive"] = onedrive };
        var found = FieldSources.Find(home, v => env.TryGetValue(v, out var s) ? s : null, new[]
        {
            new DriveEntry(gdrive, "Google Drive", false),
            new DriveEntry(card, "OM SYSTEM", true),
            new DriveEntry(plain, "Data", false),
        });
        Assert.Contains(found, f => f.Kind == SourcePlaceKind.GoogleDrive && f.Path == Path.Combine(gdrive, "My Drive") && f.Detail.Contains("drive", StringComparison.Ordinal));
        Assert.Contains(found, f => f.Kind == SourcePlaceKind.GoogleDrive && f.Path == Path.Combine(home, "My Drive"));
        Assert.Contains(found, f => f.Kind == SourcePlaceKind.OneDrive && f.Path == onedrive);
        Assert.Contains(found, f => f.Kind == SourcePlaceKind.Dropbox);
        Assert.Contains(found, f => f.Kind == SourcePlaceKind.ICloud && f.Path.EndsWith("Photos", StringComparison.Ordinal));
        var dev = Assert.Single(found, f => f.Kind == SourcePlaceKind.Device);
        Assert.Equal(Path.Combine(card, "DCIM"), dev.Path);
        Assert.StartsWith("SD card or camera OM SYSTEM", dev.Label);
        Assert.DoesNotContain(found, f => f.Path.StartsWith(plain, StringComparison.Ordinal));
        Assert.Equal(found.Count, found.Select(f => f.Path).Distinct().Count());
    }

    [Fact]
    public void The_upload_check_says_whether_the_location_survived()
    {
        var ok = UploadCheck.Evaluate(new PhotoMetadataReader().Read(Samples.Path_("phone_dublin.jpg")));
        Assert.True(ok.Ok);
        Assert.Equal("Your upload keeps the location. Good to go.", ok.Headline);
        Assert.Contains("phone_dublin.jpg: at 53.", ok.Detail);

        var noGps = UploadCheck.Evaluate(new PhotoMetadataReader().Read(Samples.Path_("camera_no_gps.jpg")));
        Assert.False(noGps.Ok);
        Assert.Equal("The camera did not save a location.", noGps.Headline);   // 0.16.1: no GPS section at all
        Assert.Contains("Location tags", noGps.Detail);
        Assert.Contains("Allow only while using the app", noGps.Detail);

        var stripped = UploadCheck.Evaluate(new PhotoMetadataReader().Read(Samples.Path_("whatsapp_stripped.jpg")));
        Assert.False(stripped.Ok);
        Assert.Equal("This photo has no camera data at all.", stripped.Headline);

        var dir = TempDir();
        File.Copy(Samples.Path_("camera_no_gps.jpg"), Path.Combine(dir, "a.jpg"));
        File.Copy(Samples.Path_("phone_dublin.jpg"), Path.Combine(dir, "b.jpg"));
        File.SetLastWriteTimeUtc(Path.Combine(dir, "a.jpg"), DateTime.UtcNow);
        File.SetLastWriteTimeUtc(Path.Combine(dir, "b.jpg"), DateTime.UtcNow.AddDays(-1));
        Assert.Equal(Path.Combine(dir, "a.jpg"), UploadCheck.Newest(dir));
    }

    [Fact]
    public void Seen_here_lists_own_records_nearest_first()
    {
        var known = new[]
        {
            ("Impatiens glandulifera", 51.8800, -8.5900),
            ("Impatiens glandulifera", 51.8801, -8.5900),
            ("Reynoutria japonica", 51.8850, -8.5900),     // about 550 m
            ("Buddleja davidii", 51.9000, -8.5900),        // about 2.2 km: too far
            ("", 51.88, -8.59),
        };
        var seen = FieldHelp.SeenHere(known, 51.8800, -8.5900);
        Assert.Equal(new[] { "Impatiens glandulifera", "Reynoutria japonica" }, seen.Select(s => s.Name));
        Assert.True(seen[0].AtStand);
        Assert.Equal(2, seen[0].Records);
        Assert.Equal("here", seen[0].DistanceText);
        Assert.False(seen[1].AtStand);
        Assert.EndsWith("m away", seen[1].DistanceText);
    }

    [Fact]
    public async Task GBIF_counts_the_plant_species_near_a_place()
    {
        var fake = new FakeGbifFacets();
        fake.Counts.AddRange(new[] { (2891770L, 30), (2889173L, 21) });
        using var gbif = new GbifClient(fake);
        var found = await gbif.NearbySpeciesAsync(51.8853, -8.5874, 2);
        Assert.Equal(new[] { (2891770L, 30), (2889173L, 21) }, found);
        var q = System.Web.HttpUtility.ParseQueryString(fake.Requests.Single().Query);
        Assert.Equal("6", q["kingdomKey"]);
        Assert.Equal("0", q["limit"]);
        Assert.Equal("speciesKey", q["facet"]);
        Assert.Equal("PRESENT", q["occurrenceStatus"]);
        var lat = q["decimalLatitude"]!.Split(',').Select(v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        Assert.InRange(lat[1] - lat[0], 0.035, 0.037);                  // 2 km each way
        Assert.DoesNotContain("api-key", fake.Requests.Single().Query, StringComparison.Ordinal);
    }

    [Fact]
    public void PlantNet_reference_pictures_are_read_from_the_answer()
    {
        var json = """
            {"results":[{"score":0.87,"species":{"scientificNameWithoutAuthor":"Impatiens glandulifera","family":{"scientificNameWithoutAuthor":"Balsaminaceae"},"commonNames":["Himalayan balsam"]},
              "gbif":{"id":"2891770"},
              "images":[{"organ":"flower","author":"A. Botanist","license":"cc-by-sa","citation":"A. Botanist / Pl@ntNet, cc-by-sa","url":{"o":"https://bs.plantnet.org/image/o/1","m":"https://bs.plantnet.org/image/m/1","s":"https://bs.plantnet.org/image/s/1"}},
                        {"organ":"leaf","url":{"s":"http://not-https.example/s/2"}}]}],
             "remainingIdentificationRequests":499}
            """;
        var a = PlantNetClient.Parse(json);
        var s = Assert.Single(a.Suggestions);
        var img = Assert.Single(s.Images);                  // only https pictures are kept
        Assert.Equal("https://bs.plantnet.org/image/s/1", img.Small);
        Assert.Equal("flower", img.Organ);
        Assert.Equal("A. Botanist / Pl@ntNet, cc-by-sa", img.Credit);
        Assert.Equal(2891770, s.GbifId);
    }

    [Fact]
    public void Field_days_are_kept_in_the_library_with_their_plants()
    {
        var repo = new PhotoRepository(Samples.TempFile(".db"));
        Assert.Empty(repo.GetFieldDays());
        var photo = new PhotoMetadataReader().Read(Samples.Path_("phone_dublin.jpg"));
        photo.Id = repo.Insert(photo);
        var day = new FieldDay
        {
            Name = "Sat 21 Nov 2026, Ballincollig", SourceKind = FieldSourceKind.Folder, SourcePath = @"G:\My Drive\Field days", SourceLabel = "Google Drive",
            Folder = @"C:\ROSA\Field days\2026-11-21 Ballincollig", Recorder = "Maria", LastScanUtc = new DateTime(2026, 11, 21, 18, 0, 0, DateTimeKind.Utc),
            Nearby = { new NearbySpecies(2891770, "Impatiens glandulifera", "Balsaminaceae", 30) }, NearbyUtc = DateTime.UtcNow,
        };
        day.SetFilter(new FieldFilter(new DateOnly(2026, 11, 21), new DateOnly(2026, 11, 21), new FieldArea(51.8853, -8.5874, 1000, "Ballincollig")));
        repo.SaveFieldDay(day);
        Assert.True(day.Id > 0);
        repo.SaveFieldPhotos(day.Id, new[] { new FieldPhoto(photo.Id, 1, "flower") });
        repo.SaveFieldPlants(day.Id, new[] { new FieldPlant { Plant = 1, Species = "Impatiens glandulifera", Uncertain = true, How = "Pl@ntNet 87 %, not sure" } });

        var back = Assert.Single(repo.GetFieldDays());
        Assert.Equal(day.Name, back.Name);
        Assert.Equal(day.Filter, back.Filter);
        Assert.Equal("Maria", back.Recorder);
        Assert.Equal(day.LastScanUtc, back.LastScanUtc);
        Assert.Equal("Impatiens glandulifera", Assert.Single(back.Nearby).Name);
        Assert.Equal(new FieldPhoto(photo.Id, 1, "flower"), Assert.Single(repo.GetFieldPhotos(day.Id)));
        var plant = Assert.Single(repo.GetFieldPlants(day.Id));
        Assert.True(plant.Uncertain);
        Assert.Equal("Pl@ntNet 87 %, not sure", plant.How);

        // changing the plant number (split/join) and organ updates the same row
        repo.SaveFieldPhotos(day.Id, new[] { new FieldPhoto(photo.Id, 2, null) });
        Assert.Equal(new FieldPhoto(photo.Id, 2, null), Assert.Single(repo.GetFieldPhotos(day.Id)));
        repo.DeleteFieldPlants(day.Id, new[] { 1 });
        Assert.Empty(repo.GetFieldPlants(day.Id));

        repo.DeleteFieldDay(day.Id);
        Assert.Empty(repo.GetFieldDays());
        Assert.Empty(repo.GetFieldPhotos(day.Id));
        Assert.Single(repo.GetAll());              // the photo stays in the library
    }

    [Fact]
    public void Records_keep_cf_and_how_the_name_was_found_in_the_library_the_study_file_and_Darwin_Core()
    {
        var repo = new PhotoRepository(Samples.TempFile(".db"));
        var study = repo.DefaultStudy();
        repo.SaveRecords(new[]
        {
            new StudyRecord { StudyId = study.Id, Group = "Impatiens glandulifera", Latitude = 51.88, Longitude = -8.59, Source = "Photo: a.jpg", Qualifier = "cf.", IdRemarks = "Pl@ntNet 87 %, not sure" },
            new StudyRecord { StudyId = study.Id, Group = "Buddleja davidii", Latitude = 51.881, Longitude = -8.59, Source = "Map" },
        });
        var recs = repo.GetRecords(study.Id);
        Assert.Equal("cf.", recs[0].Qualifier);
        Assert.Equal("Pl@ntNet 87 %, not sure", recs[0].IdRemarks);
        Assert.Null(recs[1].Qualifier);

        var file = Samples.TempFile(StudyFile.Extension);
        StudyFile.Write(file, study, repo.GetGroupStyles(study.Id), recs, Array.Empty<Figure>());
        var there = new PhotoRepository(Samples.TempFile(".db"));
        var opened = StudyFile.Import(file, there);
        var theirs = there.GetRecords(opened.Id);
        Assert.Equal("cf.", theirs.Single(r => r.Group == "Impatiens glandulifera").Qualifier);
        Assert.Equal("Pl@ntNet 87 %, not sure", theirs.Single(r => r.Group == "Impatiens glandulifera").IdRemarks);

        var points = FigureData.Points(FigureData.Resolve(recs, _ => null), new FigureSpec(), Array.Empty<GroupStyle>());
        var csv = DarwinCore.Csv(points, "test").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.EndsWith(",occurrenceStatus,identificationQualifier,identificationRemarks", csv[0].TrimEnd('\r'));
        Assert.EndsWith(",present,cf.,\"Pl@ntNet 87 %, not sure\"", csv.Single(l => l.Contains("Impatiens", StringComparison.Ordinal)).TrimEnd('\r'));
        Assert.EndsWith(",present,,", csv.Single(l => l.Contains("Buddleja", StringComparison.Ordinal)).TrimEnd('\r'));
    }

    [Fact]
    public void A_library_of_0_14_is_upgraded_to_schema_8()
    {
        var path = Samples.TempFile(".db");
        var repo = new PhotoRepository(path);
        var study = repo.DefaultStudy();
        repo.SaveRecords(new[] { new StudyRecord { StudyId = study.Id, Group = "x", Latitude = 1, Longitude = 2, Source = "Map" } });
        SqliteConnection.ClearAllPools();
        using (var c = new SqliteConnection($"Data Source={path}"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "ALTER TABLE study_records DROP COLUMN qualifier; ALTER TABLE study_records DROP COLUMN id_remarks; " +
                              "DROP TABLE field_photos; DROP TABLE field_plants; DROP TABLE field_days; PRAGMA user_version = 7;";
            cmd.ExecuteNonQuery();
        }

        SqliteConnection.ClearAllPools();
        var again = new PhotoRepository(path);
        var rec = Assert.Single(again.GetRecords(study.Id));
        Assert.Null(rec.Qualifier);
        Assert.Empty(again.GetFieldDays());

        // run again on a library that already has the columns (restored into an older version and back)
        SqliteConnection.ClearAllPools();
        using (var c = new SqliteConnection($"Data Source={path}"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "PRAGMA user_version = 7;";
            cmd.ExecuteNonQuery();
        }

        SqliteConnection.ClearAllPools();
        Assert.Single(new PhotoRepository(path).GetRecords(study.Id));
    }
}
