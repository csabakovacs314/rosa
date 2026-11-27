using System.Net;
using System.Text;
using Microsoft.Data.Sqlite;
using Rosa.Core.Field;
using Rosa.Core.Figures;
using Rosa.Core.Models;
using Rosa.Core.Species;
using Rosa.Core.Storage;

namespace Rosa.Core.Tests;

/// <summary>Answers like api.gbif.org without leaving the machine: pages of occurrences inside the box asked for.</summary>
internal sealed class FakeGbif : HttpMessageHandler
{
    public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
    public string? Body { get; set; }

    /// <summary>All occurrences GBIF "has": key, lat, lon, year, dataset.</summary>
    public List<(long Key, double Lat, double Lon, int? Year, string Dataset)> Occurrences { get; } = new();

    public string MatchBody { get; set; } = """{"usageKey":5334357,"scientificName":"Reynoutria japonica Houtt.","canonicalName":"Reynoutria japonica","rank":"SPECIES","status":"ACCEPTED","confidence":98,"matchType":"EXACT"}""";
    public List<Uri> Requests { get; } = new();

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var uri = request.RequestUri!;
        Requests.Add(uri);
        string body;
        if (Body != null)
        {
            body = Body;
        }
        else if (uri.AbsolutePath.EndsWith("/species/match", StringComparison.Ordinal))
        {
            body = MatchBody;
        }
        else
        {
            var q = System.Web.HttpUtility.ParseQueryString(uri.Query);
            double[] Range(string name) => q[name]!.Split(',').Select(v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            var lat = Range("decimalLatitude");
            var lon = Range("decimalLongitude");
            var offset = int.Parse(q["offset"] ?? "0", System.Globalization.CultureInfo.InvariantCulture);
            var limit = int.Parse(q["limit"] ?? "20", System.Globalization.CultureInfo.InvariantCulture);
            var inBox = Occurrences.Where(o => o.Lat >= lat[0] && o.Lat <= lat[1] && o.Lon >= lon[0] && o.Lon <= lon[1]).ToList();
            var page = inBox.Skip(offset).Take(limit).ToList();
            var sb = new StringBuilder();
            sb.Append(System.Globalization.CultureInfo.InvariantCulture, $"{{\"offset\":{offset},\"limit\":{limit},\"endOfRecords\":{(offset + page.Count >= inBox.Count ? "true" : "false")},\"count\":{inBox.Count},\"results\":[");
            sb.Append(string.Join(",", page.Select(o => string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"{{\"key\":{o.Key},\"datasetKey\":\"{o.Dataset}\",\"basisOfRecord\":\"HUMAN_OBSERVATION\",\"decimalLatitude\":{o.Lat},\"decimalLongitude\":{o.Lon}{(o.Year is { } y ? $",\"year\":{y}" : "")},\"occurrenceStatus\":\"PRESENT\"}}"))));
            sb.Append("]}");
            body = sb.ToString();
        }

        return Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
    }
}

/// <summary>0.14.0: published records (GBIF), the field day inbox, monitoring, the methods paragraph, schema 7.</summary>
public class Features0140Tests
{
    private static StudyRecord Rec(long id, string group, double lat, double lon, int year, SiteStatus status = SiteStatus.Present, int month = 6) =>
        new() { Id = id, Group = group, Latitude = lat, Longitude = lon, Date = new DateTime(year, month, 1), Status = status, Source = "Map" };

    // ----- GBIF -----

    [Fact]
    public async Task Gbif_fetches_the_box_page_by_page_and_says_what_it_asked()
    {
        var fake = new FakeGbif();
        for (var i = 0; i < 700; i++)
        {
            fake.Occurrences.Add((1000 + i, 51.8 + i * 0.0001, -8.3, 2000 + i % 20, i % 3 == 0 ? "ds-a" : "ds-b"));
        }

        fake.Occurrences.Add((9999, 53.3, -6.2, 2020, "ds-c")); // Dublin: outside the box
        using var gbif = new GbifClient(fake);
        var (fetch, records) = await gbif.FetchAsync("Reynoutria japonica", new GbifMatch(5334357, "Reynoutria japonica", true), (51.7, -8.5, 52.0, -8.1));
        Assert.Equal(700, records.Count);
        Assert.Equal(700, fetch.Total);
        Assert.False(fetch.Truncated);
        Assert.Equal(3, fake.Requests.Count); // 300 + 300 + 100
        var first = fake.Requests[0].ToString();
        Assert.StartsWith("https://api.gbif.org/v1/occurrence/search?taxonKey=5334357", first);
        Assert.Contains("hasCoordinate=true", first);
        Assert.Contains("hasGeospatialIssue=false", first);
        Assert.Contains("occurrenceStatus=PRESENT", first);
        Assert.Contains("decimalLatitude=51.7,52", first);
        Assert.Contains("decimalLongitude=-8.5,-8.1", first);
        Assert.Contains("limit=300", first);
        Assert.EndsWith("offset=600", fake.Requests[2].ToString());
        Assert.All(records, r => Assert.Equal("Reynoutria japonica", r.Group));
        Assert.Equal(2005, records[5].Year);
        Assert.Equal(new[] { ("ds-b", 466), ("ds-a", 234) }, GbifCitation.Datasets(records));
        Assert.StartsWith("datasetKey,count\r\nds-b,466\r\n", GbifCitation.DatasetsCsv(records));
        Assert.Contains("700 records from 2 datasets", GbifCitation.Sentence(new[] { fetch }, records));
    }

    [Fact]
    public async Task Gbif_stops_at_the_cap_and_reports_errors_plainly()
    {
        var fake = new FakeGbif();
        for (var i = 0; i < GbifClient.MaxRecords + 500; i++)
        {
            fake.Occurrences.Add((i + 1, 51.8, -8.3, null, "ds"));
        }

        using var gbif = new GbifClient(fake);
        var (fetch, records) = await gbif.FetchAsync("x", new GbifMatch(1, "x", true), (51, -9, 52, -8));
        Assert.Equal(GbifClient.MaxRecords, records.Count);
        Assert.Equal(GbifClient.MaxRecords + 500, fetch.Total);
        Assert.True(fetch.Truncated);
        Assert.Null(records[0].Year);

        fake.Status = HttpStatusCode.TooManyRequests;
        Assert.Equal(GbifProblem.Busy, (await Assert.ThrowsAsync<GbifException>(() => gbif.FetchAsync("x", new GbifMatch(1, "x", true), (51, -9, 52, -8)))).Problem);
        fake.Status = HttpStatusCode.InternalServerError;
        Assert.Equal(GbifProblem.Server, (await Assert.ThrowsAsync<GbifException>(() => gbif.FetchAsync("x", new GbifMatch(1, "x", true), (51, -9, 52, -8)))).Problem);
        fake.Status = HttpStatusCode.OK;
        fake.Body = "<html>maintenance</html>";
        Assert.Equal(GbifProblem.BadAnswer, (await Assert.ThrowsAsync<GbifException>(() => gbif.FetchAsync("x", new GbifMatch(1, "x", true), (51, -9, 52, -8)))).Problem);
    }

    [Fact]
    public async Task Gbif_name_match_takes_the_accepted_species_and_refuses_a_genus()
    {
        var fake = new FakeGbif();
        using var gbif = new GbifClient(fake);
        var m = await gbif.MatchAsync(" Reynoutria japonica ");
        Assert.Equal(new GbifMatch(5334357, "Reynoutria japonica", true), m);
        Assert.Equal("https://api.gbif.org/v1/species/match?name=Reynoutria%20japonica", fake.Requests[0].AbsoluteUri);

        // the live answer for a synonym (26 Nov 2026): the accepted key and species are taken
        fake.MatchBody = """{"usageKey":5334357,"acceptedUsageKey":2889173,"scientificName":"Fallopia japonica (Houtt.) Ronse Decr.","canonicalName":"Fallopia japonica","rank":"SPECIES","status":"SYNONYM","confidence":97,"matchType":"FUZZY","species":"Reynoutria japonica","speciesKey":2889173}""";
        m = await gbif.MatchAsync("Fallopia japonnica");
        Assert.Equal(new GbifMatch(2889173, "Reynoutria japonica", false), m);

        fake.MatchBody = """{"usageKey":2889173,"canonicalName":"Reynoutria","rank":"GENUS","matchType":"HIGHERRANK"}""";
        Assert.Null(await gbif.MatchAsync("Reynoutria nonsensica"));
        fake.MatchBody = """{"confidence":100,"matchType":"NONE","synonym":false}""";
        Assert.Null(await gbif.MatchAsync("zzz"));
        // the newer answer shape nests the key
        fake.MatchBody = """{"usage":{"key":5334357,"canonicalName":"Reynoutria japonica"},"diagnostics":{"matchType":"EXACT"}}""";
        Assert.Equal(5334357, (await gbif.MatchAsync("Reynoutria japonica"))!.TaxonKey);
    }

    [Fact]
    public void Novelty_says_how_far_the_nearest_published_record_is()
    {
        var known = new List<KnownRecord>
        {
            new() { Group = "Reynoutria japonica", Latitude = 51.85, Longitude = -8.30 },
            new() { Group = "Impatiens glandulifera", Latitude = 51.90, Longitude = -8.47 },
        };
        var fetches = new List<KnownFetch>
        {
            new() { Group = "Reynoutria japonica", South = 51.5, North = 52.2, West = -9, East = -8, Total = 1, Fetched = 1 },
            new() { Group = "Impatiens glandulifera", South = 51.5, North = 52.2, West = -9, East = -8, Total = 5000, Fetched = 3000 },
        };
        Assert.InRange(GeoMath.DistanceM(51.85, -8.30, 51.85, -8.2855), 990, 1010);
        Assert.Equal("1.0 km", Novelty.Text(51.85, -8.2855, "reynoutria japonica", known, fetches, 10));
        Assert.Equal("under 100 m", Novelty.Text(51.8501, -8.30, "Reynoutria japonica", known, fetches, 10));
        var far = Novelty.Text(52.1, -8.30, "Reynoutria japonica", known, fetches, 10);
        Assert.Equal("none within 10 km", far);
        Assert.True(Novelty.IsNew(far));
        // outside the area that was fetched, or a species that was not fetched: nothing is claimed
        Assert.Equal("", Novelty.Text(53.3, -6.2, "Reynoutria japonica", known, fetches, 10));
        Assert.Equal("", Novelty.Text(51.85, -8.3, "Heracleum mantegazzianum", known, fetches, 10));
        // more published than fetched: a near one is reported, "none" is never claimed
        Assert.Equal("0.0 km", Novelty.Text(51.90, -8.4701, "Impatiens glandulifera", known, fetches, 10).Replace("under 100 m", "0.0 km", StringComparison.Ordinal));
        Assert.Equal("not checked (too many published records)", Novelty.Text(52.15, -8.2, "Impatiens glandulifera", known, fetches, 10));

        var box = GeoMath.Box(new[] { (51.85, -8.3), (51.9, -8.4) }, 10);
        Assert.InRange(box.S, 51.75, 51.77);
        Assert.InRange(box.N, 51.98, 52.0);
        Assert.InRange(box.W, -8.56, -8.53);
        Assert.InRange(box.E, -8.17, -8.14);
    }

    // ----- Monitoring -----

    [Fact]
    public void Stands_and_their_visits_come_from_distance_and_dates()
    {
        var recs = new List<StudyRecord>
        {
            Rec(1, "Reynoutria japonica", 51.85000, -8.30000, 2023),
            Rec(2, "Reynoutria japonica", 51.85020, -8.30010, 2024, SiteStatus.Treated),   // 23 m away: same stand
            Rec(3, "Reynoutria japonica", 51.85010, -8.30005, 2025, SiteStatus.Gone),
            Rec(4, "Reynoutria japonica", 51.86000, -8.30000, 2024),                       // 1.1 km: another stand
            Rec(5, "Impatiens glandulifera", 51.85001, -8.30001, 2024),                    // same place, other species
        };
        var info = Sites.Assign(recs, 50);
        Assert.Equal(new Sites.Info(1, 1, 3), info[1]);
        Assert.Equal(new Sites.Info(1, 2, 3), info[2]);
        Assert.Equal(new Sites.Info(1, 3, 3), info[3]);
        Assert.Equal(2, info[5].Site == info[4].Site ? -1 : 2);
        Assert.Equal(1, info[4].Visits);
        Assert.Equal("3 stands: 2 present, 1 no longer found · 1 visited more than once", Sites.Summary(recs, 50));

        var styles = new List<GroupStyle> { GroupDefaults.For("Reynoutria japonica", 0), GroupDefaults.For("Impatiens glandulifera", 1) };
        var spec = new FigureSpec();
        var all = FigureData.Points(recs, spec, styles);
        Assert.Equal(5, all.Count);
        Assert.Equal(SiteStatus.Treated, all.Single(p => p.RecordId == 2).Status);
        Assert.Equal((1, 2, 3), (all.Single(p => p.RecordId == 2).Site, all.Single(p => p.RecordId == 2).Visit, all.Single(p => p.RecordId == 2).Visits));

        spec.LatestPerSite = true;
        var latest = FigureData.Points(recs, spec, styles);
        Assert.Equal(new long[] { 3, 4, 5 }, latest.Select(p => p.RecordId).Order());
        Assert.Contains("latest visit", FigureData.DefaultCaption(latest, spec, "Base map: x."));
        // the year slider: up to 2024 the stand was treated, not yet gone
        spec.ToYear = 2024;
        var upTo2024 = FigureData.Points(recs, spec, styles);
        Assert.Equal(SiteStatus.Treated, upTo2024.Single(p => p.Site == 1).Status);
        spec.StatusSymbols = true;
        Assert.Contains("white centre: treated", FigureData.DefaultCaption(upTo2024, spec, ""));

        // a wider radius joins the two knotweed stands
        Assert.Single(Sites.Assign(recs, 1500).Where(kv => kv.Key != 5).Select(kv => kv.Value.Site).Distinct());
    }

    [Theory]
    [InlineData("", SiteStatus.Present)]
    [InlineData("Present", SiteStatus.Present)]
    [InlineData("treated 2025", SiteStatus.Treated)]
    [InlineData("Sprayed", SiteStatus.Treated)]
    [InlineData("Eradicated", SiteStatus.Gone)]
    [InlineData("not found", SiteStatus.Gone)]
    [InlineData("ABSENT", SiteStatus.Gone)]
    public void Status_is_read_as_people_write_it(string text, SiteStatus expected) => Assert.Equal(expected, SiteStatusText.Parse(text));

    [Fact]
    public void A_table_with_a_status_column_and_darwin_core_absence()
    {
        var path = Samples.TempFile(".csv");
        File.WriteAllText(path, "Species,Latitude,Longitude,Date,Status\nReynoutria japonica,51.85,-8.3,2024-05-01,treated\nReynoutria japonica,51.86,-8.3,2025-05-01,not found\nReynoutria japonica,51.87,-8.3,2025-05-01,\n");
        var table = TableImport.Load(path);
        var map = table.Guess();
        Assert.Equal(4, map.Status);
        var rows = table.Read(map);
        Assert.Equal(new[] { SiteStatus.Treated, SiteStatus.Gone, SiteStatus.Present }, rows.Select(r => r.Status));
        var recs = rows.Select((r, i) => { var x = r.ToRecord("t.csv", 1); x.Id = i + 1; return x; }).ToList();
        var pts = FigureData.Points(recs, new FigureSpec(), new[] { GroupDefaults.For("Reynoutria japonica", 0) });
        var lines = DarwinCore.Csv(pts, "t").Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToList();
        // 0.15.0 added identificationQualifier and identificationRemarks after occurrenceStatus
        Assert.EndsWith(",occurrenceStatus,identificationQualifier,identificationRemarks", lines[0]);
        Assert.EndsWith(",present,,", lines[1]);
        Assert.Contains(",treated,", lines[1]);
        Assert.EndsWith(",absent,,", lines[2]);
        Assert.EndsWith(",present,,", lines[3]);
    }

    // ----- Field day inbox -----

    private static PhotoRecord Photo(long id, string taken, double? lat = null, double? lon = null, string? species = null, SourceKind source = SourceKind.Camera) => new()
    {
        Id = id, FileName = $"IMG_{id}.jpg", FilePath = $"C:\\p\\IMG_{id}.jpg", Source = source, Species = species,
        TakenLocal = taken.Length == 0 ? null : DateTime.Parse(taken, System.Globalization.CultureInfo.InvariantCulture), Latitude = lat, Longitude = lon,
    };

    [Fact]
    public void New_photos_fall_into_visits_by_pause_and_distance()
    {
        var photos = new List<PhotoRecord>
        {
            Photo(1, "2026-11-21T10:12:00", 51.850, -8.300, "Reynoutria japonica"),
            Photo(2, "2026-11-21T10:20:00", 51.8502, -8.3001, "Reynoutria japonica"),
            Photo(3, "2026-11-21T10:31:00"),                                   // no position: stays with the visit by time
            Photo(4, "2026-11-21T10:40:00", 51.860, -8.300),                   // 1.1 km on: a new visit although only 9 minutes later
            Photo(5, "2026-11-21T12:30:00", 51.8601, -8.3001),                 // same place after lunch: a new visit
            Photo(6, "2026-11-14T09:00:00", 53.35, -6.26, "Impatiens glandulifera"),
            Photo(7, "", 51.85, -8.3),                                         // no capture time: cannot be placed in a visit
            Photo(8, "2026-11-21T10:13:00", source: SourceKind.ScreenshotOrGraphic),
            Photo(9, "2026-11-21T10:14:00", 51.85, -8.3),                      // already a record
            Photo(10, "2026-11-21T10:15:00", 51.85, -8.3),                     // taken out of the inbox
        };
        var candidates = VisitGrouper.Candidates(photos, new HashSet<long> { 9 }, new HashSet<long> { 10 });
        Assert.Equal(new long[] { 1, 2, 3, 4, 5, 6 }, candidates.Select(p => p.Id));
        var visits = VisitGrouper.Group(candidates);
        Assert.Equal(4, visits.Count);
        Assert.Equal(new long[] { 5 }, visits[0].Photos.Select(p => p.Id));          // newest first
        Assert.Equal(new long[] { 4 }, visits[1].Photos.Select(p => p.Id));
        Assert.Equal(new long[] { 1, 2, 3 }, visits[2].Photos.Select(p => p.Id));
        Assert.Equal(new long[] { 6 }, visits[3].Photos.Select(p => p.Id));
        Assert.Equal("Sat 21 Nov 2026, 10:12 to 10:31", visits[2].WhenText);
        Assert.Equal("Sat 21 Nov 2026, 12:30", visits[0].WhenText);
        Assert.Equal(2, visits[2].WithLocation);
        Assert.Equal("Reynoutria japonica", visits[2].CommonSpecies);
        Assert.Null(visits[1].CommonSpecies);
        Assert.InRange(visits[2].Centre!.Value.Lat, 51.8500, 51.8502);
        Assert.Contains("Dublin", visits[3].PlaceText);
    }

    // ----- Methods paragraph -----

    [Fact]
    public void Methods_paragraph_states_only_what_was_used()
    {
        var recs = new List<StudyRecord>
        {
            new() { Id = 1, Group = "Reynoutria japonica", Latitude = 51.85, Longitude = -8.3, Date = new DateTime(2024, 5, 1), Source = "Photo: a.jpg" },
            new() { Id = 2, Group = "Reynoutria japonica", Latitude = 51.86, Longitude = -8.3, Date = new DateTime(2026, 5, 1), Source = "Table: t.csv" },
            new() { Id = 3, Group = "Impatiens glandulifera", Latitude = 51.87, Longitude = -8.3, Source = "Map" },
        };
        var spec = new FigureSpec();
        var pts = FigureData.Points(recs, spec, Array.Empty<GroupStyle>());
        var plain = MethodsText.Write(pts, spec, new MethodsText.Facts { AppVersion = "0.14.0", BaseMapCredit = "Base map: Natural Earth." });
        Assert.StartsWith("The map shows 3 records of 2 species from 2024 to 2026. Positions come from the GPS position stored in georeferenced photographs (n = 1), field records supplied as tables (n = 1) and positions placed by hand on the map (n = 1); coordinates are WGS84.", plain);
        Assert.EndsWith("The map was drawn with ROSA 0.14.0. Base map: Natural Earth.", plain);
        Assert.DoesNotContain("GBIF", plain);
        Assert.DoesNotContain("Pl@ntNet", plain);
        Assert.DoesNotContain("—", plain);

        spec.KnownRecords = true;
        spec.BlurKm = 1;
        spec.LatestPerSite = true;
        var full = MethodsText.Write(pts, spec, new MethodsText.Facts
        {
            AppVersion = "0.14.0", NamesChecked = true, InvasiveMarked = true, PlantNetPhotos = 1,
            KnownFetches = new[] { new KnownFetch { Group = "Reynoutria japonica", FetchedUtc = new DateTime(2026, 11, 26, 12, 0, 0, DateTimeKind.Utc), Total = 5000, Fetched = 3000 } },
            Known = new[] { new KnownRecord { DatasetKey = "a" }, new KnownRecord { DatasetKey = "b" } },
        });
        Assert.Contains("Positions were rounded to 1 km", full);
        Assert.Contains("within 50 m of each other were treated as visits to the same stand; each stand is shown once", full);
        Assert.Contains("GBIF Backbone Taxonomy", full);
        Assert.Contains("Pagad et al. 2022", full);
        Assert.Contains("For 1 photograph the identification started from a Pl@ntNet suggestion", full);
        Assert.Contains("(2 occurrences from 2 datasets) were taken from the GBIF occurrence search (GBIF.org, accessed 26 November 2026)", full);
        Assert.Contains("only the first 3,000 were used", full);
        Assert.Contains("derived dataset", full);
    }

    // ----- Schema 7 -----

    [Fact]
    public void Status_published_records_and_the_inbox_are_kept_and_shared()
    {
        var repo = new PhotoRepository(Samples.TempFile(".db"));
        var study = repo.DefaultStudy();
        var recs = new List<StudyRecord>
        {
            new() { StudyId = study.Id, Group = "Reynoutria japonica", Latitude = 51.85, Longitude = -8.29, Status = SiteStatus.Treated, Recorder = "A. Byrne", Abundance = "12 stems", Source = "Map" },
            new() { StudyId = study.Id, Group = "Reynoutria japonica", Latitude = 51.86, Longitude = -8.29, Status = SiteStatus.Gone, Source = "Map" },
        };
        repo.SaveRecords(recs);
        Assert.Equal(new[] { SiteStatus.Treated, SiteStatus.Gone }, repo.GetRecords(study.Id).Select(r => r.Status));
        recs[0].Status = SiteStatus.Present;
        repo.SaveRecords(new[] { recs[0] });
        Assert.Equal(SiteStatus.Present, repo.GetRecords(study.Id)[0].Status);

        var fetch = new KnownFetch { Group = "Reynoutria japonica", TaxonKey = 5334357, MatchedName = "Reynoutria japonica", FetchedUtc = new DateTime(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc), South = 51, West = -9, North = 52, East = -8, Total = 5 };
        var known = new List<KnownRecord>
        {
            new() { Group = "x", Latitude = 51.8, Longitude = -8.3, Year = 2019, GbifKey = 11, DatasetKey = "ds-a" },
            new() { Group = "x", Latitude = 51.9, Longitude = -8.4, GbifKey = 12 },
        };
        repo.SaveKnown(study.Id, fetch, known);
        var f = Assert.Single(repo.GetKnownFetches(study.Id));
        Assert.Equal((5334357L, 5, 2, true, new DateTime(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc)), (f.TaxonKey, f.Total, f.Fetched, f.Truncated, f.FetchedUtc));
        var back = repo.GetKnownRecords(study.Id);
        Assert.Equal(2, back.Count);
        Assert.All(back, k => Assert.Equal("Reynoutria japonica", k.Group)); // the species of the fetch
        Assert.Equal((2019, 11L, "ds-a"), (back[0].Year, back[0].GbifKey, back[0].DatasetKey));
        Assert.Null(back[1].Year);
        // fetching again replaces, another study has none
        repo.SaveKnown(study.Id, fetch, known.Take(1).ToList());
        Assert.Single(repo.GetKnownRecords(study.Id));
        var other = repo.CreateStudy("Other");
        Assert.Empty(repo.GetKnownRecords(other.Id));
        repo.DeleteKnown(study.Id);
        Assert.Empty(repo.GetKnownFetches(study.Id));

        // sharing keeps the status and the record fields (lost before 0.14.0)
        var file = Samples.TempFile(StudyFile.Extension);
        StudyFile.Write(file, study, repo.GetGroupStyles(study.Id), repo.GetRecords(study.Id), repo.GetFigures(study.Id));
        var there = new PhotoRepository(Samples.TempFile(".db"));
        var imported = there.GetRecords(StudyFile.Import(file, there).Id);
        Assert.Equal(SiteStatus.Gone, imported[1].Status);
        Assert.Equal(("A. Byrne", "12 stems"), (imported[0].Recorder, imported[0].Abundance));

        // inbox
        Assert.Empty(repo.PhotoIdsInStudies());
        Assert.Empty(repo.GetInboxDone());
    }

    [Fact]
    public void A_library_of_0_13_is_upgraded_to_schema_7()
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
            cmd.CommandText = "ALTER TABLE study_records DROP COLUMN status; DROP TABLE known_records; DROP TABLE known_fetches; DROP TABLE inbox_done; PRAGMA user_version = 6;";
            cmd.ExecuteNonQuery();
        }

        SqliteConnection.ClearAllPools();
        var again = new PhotoRepository(path);
        var rec = Assert.Single(again.GetRecords(study.Id));
        Assert.Equal(SiteStatus.Present, rec.Status);
        Assert.Empty(again.GetKnownRecords(study.Id));
        Assert.Empty(again.GetInboxDone());
    }
}
