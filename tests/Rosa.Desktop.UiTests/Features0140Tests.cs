using System.IO.Compression;
using System.Net;
using System.Text;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Rosa.Core.Field;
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

/// <summary>Answers like api.gbif.org: occurrences per taxon key inside the box asked for.</summary>
internal sealed class FakeGbifUi : HttpMessageHandler
{
    public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
    public Dictionary<string, long> Keys { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<(long Taxon, long Key, double Lat, double Lon, int? Year, string Dataset)> Occurrences { get; } = new();
    public List<Uri> Requests { get; } = new();

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var uri = request.RequestUri!;
        Requests.Add(uri);
        var q = System.Web.HttpUtility.ParseQueryString(uri.Query);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        string body;
        if (uri.AbsolutePath.EndsWith("/species/match", StringComparison.Ordinal))
        {
            body = Keys.TryGetValue(q["name"] ?? "", out var k)
                ? string.Create(inv, $"{{\"usageKey\":{k},\"canonicalName\":\"{q["name"]}\",\"matchType\":\"EXACT\"}}")
                : "{\"matchType\":\"NONE\"}";
        }
        else
        {
            double[] Range(string name) => q[name]!.Split(',').Select(v => double.Parse(v, inv)).ToArray();
            var (lat, lon) = (Range("decimalLatitude"), Range("decimalLongitude"));
            var taxon = long.Parse(q["taxonKey"]!, inv);
            var offset = int.Parse(q["offset"] ?? "0", inv);
            var limit = int.Parse(q["limit"] ?? "20", inv);
            var inBox = Occurrences.Where(o => o.Taxon == taxon && o.Lat >= lat[0] && o.Lat <= lat[1] && o.Lon >= lon[0] && o.Lon <= lon[1]).ToList();
            var page = inBox.Skip(offset).Take(limit).ToList();
            body = string.Create(inv, $"{{\"offset\":{offset},\"limit\":{limit},\"endOfRecords\":{(offset + page.Count >= inBox.Count ? "true" : "false")},\"count\":{inBox.Count},\"results\":[") +
                   string.Join(",", page.Select(o => string.Create(inv, $"{{\"key\":{o.Key},\"datasetKey\":\"{o.Dataset}\",\"decimalLatitude\":{o.Lat},\"decimalLongitude\":{o.Lon}{(o.Year is { } y ? $",\"year\":{y}" : "")}}}"))) + "]}";
        }

        return Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
    }
}

/// <summary>0.14.0: published records (GBIF), monitoring, the spread over time, voucher sheets, the pack, the field day inbox.</summary>
public class Features0140Tests
{
    private const string Knot = "Reynoutria japonica";
    private const string Balsam = "Impatiens glandulifera";

    // Cork Harbour: knotweed over four years with a stand visited three times, balsam once
    private const string Csv = "Species,Latitude,Longitude,Date,Status,Recorder\n" +
        "Reynoutria japonica,51.85000,-8.30000,2021-06-10,,A. Byrne\n" +
        "Reynoutria japonica,51.85020,-8.30010,2023-06-12,treated,A. Byrne\n" +
        "Reynoutria japonica,51.85010,-8.30005,2024-06-15,not found,A. Byrne\n" +
        "Reynoutria japonica,51.90000,-8.40000,2022-07-01,,B. Walsh\n" +
        "Reynoutria japonica,52.05000,-8.25000,2024-07-03,,B. Walsh\n" +
        "Impatiens glandulifera,51.88000,-8.45000,2023-08-20,,B. Walsh\n";

    private static async Task<(MainWindow W, MainViewModel Vm, PhotoRepository Repo)> Start(string layout = "Study", bool home = false)
    {
        TileFetcher.Shared.Offline = true;
        PreviewEngine.Synchronous = true;
        var repo = new PhotoRepository(Ui.Temp(".db"));
        await new ImportService(repo, new MagickPixelAnalyzer()).ImportAsync(new[] { Ui.Samples });
        ThumbnailService.Shared = new ThumbnailService(Ui.Temp("-thumbs"));
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        var w = new MainWindow { Width = 1500, Height = 950 };
        var vm = new MainViewModel(repo, w, new AppSettings { StartOnHome = home });
        w.DataContext = vm;
        vm.Load();
        w.Show();
        w.ApplyLayout(1500);
        vm.FigureLayoutIndex = Array.IndexOf(new[] { "Studio", "Wizard", "Study" }, layout);
        Ui.Pump(10);
        return (w, vm, repo);
    }

    private static FiguresViewModel WithTable(MainViewModel vm)
    {
        vm.OpenFiguresCommand.Execute(null);
        var f = vm.Figures;
        var path = Ui.Temp(".csv");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, Csv);
        f.Import.Load(path);
        Assert.Equal(6, f.Import.ReadyCount);
        f.Import.ImportCommand.Execute(null);
        Assert.Equal(6, f.Records.Count);
        Ui.Pump(10);
        return f;
    }

    /// <summary>The key ROSA will ask GBIF with: the plant list's own when it is loaded, else the one the fake match gives.</summary>
    private static long KeyOf(FakeGbifUi fake, string name) =>
        SpeciesIndex.Shared is { IsReady: true } ix && ix.Check(name).Accepted is { } acc ? acc.Id : fake.Keys[name];

    private static IEnumerable<string> Texts(Avalonia.Visual root) =>
        root.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "");

    [AvaloniaFact]
    public async Task Published_records_from_gbif_are_grey_dots_with_a_distance_for_each_record()
    {
        var (w, vm, repo) = await Start();
        var fake = new FakeGbifUi { Keys = { [Knot] = 111, [Balsam] = 222 } };
        GbifClient.HandlerOverride = fake;
        try
        {
            var f = WithTable(vm);
            Assert.False(f.HasKnown);
            Assert.Equal("Get published records", f.FetchKnownText);
            Assert.Contains("Only the species and the map area are sent", f.KnownText);
            Assert.Equal("", f.NoveltyText);

            long knot = KeyOf(fake, Knot), balsam = KeyOf(fake, Balsam);
            for (var i = 0; i < 40; i++)
            {
                fake.Occurrences.Add((knot, 1000 + i, 51.85 + i * 0.0005, -8.31, 2000 + i % 20, i % 2 == 0 ? "ds-a" : "ds-b")); // around the harbour stand
            }

            fake.Occurrences.Add((knot, 2000, 51.905, -8.40, 2015, "ds-a"));     // 560 m from the 2022 record
            fake.Occurrences.Add((knot, 2001, 53.35, -6.26, 2015, "ds-a"));      // Dublin: outside the area
            fake.Occurrences.Add((balsam, 3000, 51.885, -8.45, null, "ds-c"));   // undated

            await f.FetchKnownCommand.ExecuteAsync(null);
            Assert.True(f.HasKnown);
            Assert.Equal(42, repo.GetKnownRecords(f.CurrentStudy!.Id).Count);
            Assert.StartsWith("42 published records of 2 species, fetched ", f.KnownText);
            Assert.True(f.Spec!.KnownRecords);
            Assert.Equal("Get them again", f.FetchKnownText);

            // only the species and a box went out: no position of a record
            var searches = fake.Requests.Where(r => r.AbsolutePath.EndsWith("/occurrence/search", StringComparison.Ordinal)).ToList();
            Assert.Equal(2, searches.Count);
            Assert.DoesNotContain(fake.Requests, r => r.Query.Contains("51.8502", StringComparison.Ordinal) || r.Query.Contains("-8.3001", StringComparison.Ordinal));

            // each record: how far the nearest published record of its species is
            string Near(double lat) => f.Records.Single(r => Math.Abs(r.Resolved.Latitude - lat) < 1e-6).NearestKnownText;
            Assert.Equal("0.6 km", Near(51.90));
            Assert.Equal("0.7 km", Near(51.85));          // 51.85, -8.30 to 51.85, -8.31
            Assert.Equal("none within 10 km", Near(52.05));
            Assert.Equal("0.6 km", Near(51.88));          // the balsam, from its own species only
            Assert.Equal("1 of 6 records have no published record of their species within 10 km (in GBIF; not the same as new to science or to the area).", f.NoveltyText);
            f.Spec.NoveltyKm = 30;
            Assert.Equal("Every record has a published record of its species within 30 km.", f.NoveltyText);
            f.Spec.NoveltyKm = 10;

            // drawn: grey dots in the map, a legend line, a sentence in the caption
            Ui.Pump(10);
            Assert.True(f.Preview.Layout!.KnownDrawn >= 41, $"{f.Preview.Layout.KnownDrawn} dots drawn");
            Assert.Contains("Small grey dots: records published through GBIF.org (accessed ", f.CaptionText);
            Assert.Contains(Texts(w), t => t.StartsWith("42 published records of 2 species", StringComparison.Ordinal));
            Assert.Contains(Texts(w), t => t.StartsWith("1 of 6 records have no published record", StringComparison.Ordinal));
            Ui.Shot(w, "140-published-records.png");
            var withDots = FigureRenderer.Png(f.CurrentInput!, out var layout);
            File.WriteAllBytes(Path.Combine(Ui.OutDir, "140-figure-published.png"), withDots);
            f.Spec.KnownRecords = false;
            Assert.Equal(0, f.Preview.Layout!.KnownDrawn);
            Assert.DoesNotContain("GBIF.org", f.CaptionText);
            var without = FigureRenderer.Png(f.CurrentInput!, out _);
            Assert.NotEqual(withDots.Length, without.Length);
            f.Spec.KnownRecords = true;

            // one small map per year: an undated published record is on none of them, dated ones from their year on
            f.Spec.PanelsIndex = 1;
            FigureRenderer.Png(f.CurrentInput!, out var byYear);
            Assert.Equal(4, byYear.Panels.Count);
            Assert.True(byYear.KnownDrawn < 41);
            f.Spec.PanelsIndex = 0;

            // the methods paragraph and the table know about them
            Assert.Contains("(42 occurrences from 3 datasets) were taken from the GBIF occurrence search", f.MethodsParagraph());
            var xlsx = Ui.Temp(".xlsx");
            FigureExport.SaveTable(FigureData.Points(repo.GetRecords(f.CurrentStudy.Id), f.CurrentSpec!, repo.GetGroupStyles(f.CurrentStudy.Id)), xlsx, "c", p => "x km");
            using (var wb = new ClosedXML.Excel.XLWorkbook(xlsx))
            {
                var ws = wb.Worksheet(1);
                var headers = Enumerable.Range(1, 22).Select(c => ws.Cell(1, c).GetString()).ToList();
                Assert.Contains("Status", headers);
                Assert.Contains("Stand", headers);
                Assert.Contains("Nearest published record of the species (GBIF)", headers);
            }

            // GBIF down: said plainly, what was fetched stays
            fake.Status = HttpStatusCode.ServiceUnavailable;
            await f.FetchKnownCommand.ExecuteAsync(null);
            Assert.Equal("The published records could not be fetched.", vm.Message);
            Assert.Contains("GBIF answered with an error (503)", vm.MessageDetail);
            Assert.Equal(42, repo.GetKnownRecords(f.CurrentStudy.Id).Count);
            Assert.False(f.IsFetchingKnown);

            // a name GBIF does not know is reported, the others still come
            fake.Status = HttpStatusCode.OK;
            if (SpeciesIndex.Shared is not { IsReady: true })
            {
                fake.Keys.Remove(Balsam);
                await f.FetchKnownCommand.ExecuteAsync(null);
                Assert.Contains("GBIF does not know these names: Impatiens glandulifera", vm.MessageDetail);
            }
        }
        finally
        {
            GbifClient.HandlerOverride = null;
            w.Close();
        }
    }

    [AvaloniaFact]
    public async Task Monitoring_status_stands_and_revisits()
    {
        var (w, vm, repo) = await Start();
        try
        {
            var f = WithTable(vm);
            // the table's status column was read; the three records 20 m apart are one stand
            Assert.Equal(new[] { 0, 1, 2, 0, 0, 0 }, f.Records.Select(r => r.StatusIndex));
            Assert.True(f.HasMonitoring);
            Assert.Equal("4 stands: 3 present, 1 no longer found · 1 visited more than once", f.SitesText);
            Assert.Equal("Stand 1, visit 2 of 3", f.Records[1].SiteText);
            Assert.Equal("Stand 4", f.Records[4].SiteText);
            Assert.Contains(Texts(w), t => t.StartsWith("4 stands: 3 present", StringComparison.Ordinal));

            // status symbols and one symbol per stand
            Assert.Equal(6, f.CurrentInput!.Points.Count);
            f.Spec!.StatusSymbols = true;
            Assert.True(f.CurrentInput!.ShowsStatus);
            Assert.Contains("white centre: treated", f.CaptionText);
            var all = FigureRenderer.Png(f.CurrentInput!, out _);
            f.Spec.LatestPerSite = true;
            Assert.Equal(4, f.CurrentInput!.Points.Count);
            Assert.Equal(SiteStatus.Gone, f.CurrentInput.Points.Single(p => p.Site == 1).Status);
            Assert.Equal("4 of 6 on this figure", f.PointsText);
            Ui.Pump(10);
            Ui.Shot(w, "141-monitoring.png");
            var latest = FigureRenderer.Png(f.CurrentInput!, out _);
            File.WriteAllBytes(Path.Combine(Ui.OutDir, "141-figure-status.png"), all);
            Assert.NotEqual(all.Length, latest.Length);

            // a wider "same stand" distance joins nothing here until it reaches the next record (5.5 km away)
            f.Spec.SiteRadiusM = 2000;
            Assert.Equal(4, f.CurrentInput!.Points.Count);
            f.Spec.SiteRadiusM = 50;

            // change the status in the table, and for several rows at once
            f.Records[3].StatusIndex = 1;
            Assert.Equal(SiteStatus.Treated, repo.GetRecords(f.CurrentStudy!.Id)[3].Status);
            Assert.Equal("4 stands: 2 present, 1 treated, 1 no longer found · 1 visited more than once", f.SitesText);
            f.MarkPresentCommand.Execute(new System.Collections.ArrayList { f.Records[3] });
            Assert.Equal(0, f.Records[3].StatusIndex);
            f.MarkTreatedCommand.Execute(new System.Collections.ArrayList { f.Records[4], f.Records[5] });
            Assert.Equal(new[] { SiteStatus.Treated, SiteStatus.Treated }, repo.GetRecords(f.CurrentStudy.Id).Skip(4).Select(r => r.Status));

            // "I went back today": a new visit at the same place
            f.SelectedRecord = f.Records[4];
            f.AddRevisitCommand.Execute("Gone");
            Assert.Equal(7, f.Records.Count);
            var revisit = f.Records.Single(r => r.Record.Note == "Revisit");
            Assert.Equal((2, DateTime.Today, "B. Walsh"), (revisit.StatusIndex, revisit.Record.Date, revisit.Recorder));
            Assert.EndsWith("visit 2 of 2", revisit.SiteText);
            Assert.Same(revisit, f.SelectedRecord);
            Assert.Equal(SiteStatus.Gone, f.CurrentInput!.Points.Single(p => p.RecordId == revisit.Record.Id).Status);

            // the study file takes the status along
            var file = Ui.Temp(StudyFile.Extension);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            StudyFile.Write(file, f.CurrentStudy, repo.GetGroupStyles(f.CurrentStudy.Id), repo.GetRecords(f.CurrentStudy.Id), repo.GetFigures(f.CurrentStudy.Id));
            var there = new PhotoRepository(Ui.Temp(".db"));
            Assert.Equal(3, there.GetRecords(StudyFile.Import(file, there).Id).Count(r => r.Status == SiteStatus.Gone) + 1);
        }
        finally
        {
            w.Close();
        }
    }

    [AvaloniaFact]
    public async Task Spread_over_time_slider_play_and_animation()
    {
        var (w, vm, _) = await Start("Studio");
        try
        {
            var f = WithTable(vm);
            Assert.True(f.HasYears);
            Assert.Equal((2021, 2024), (f.YearMin, f.YearMax));
            Assert.Equal(2024, f.SliderYear);
            Assert.Equal("All years (2021 to 2024)", f.YearText);
            Assert.Contains(Texts(w), t => t == "All years (2021 to 2024)");

            var width = f.CurrentSpec!.WidthKm;
            f.SliderYear = 2022;
            Assert.Equal(width, f.CurrentSpec.WidthKm, 3); // the map stays where it is while the years change
            Assert.Equal("Up to 2022", f.YearText);
            Assert.Equal(2022, f.CurrentSpec!.ToYear);
            Assert.Equal(2, f.CurrentInput!.Points.Count);
            Assert.Equal("2 of 6 on this figure", f.PointsText);
            f.SliderYear = 2024;
            Assert.Null(f.CurrentSpec.ToYear);
            Assert.Equal(6, f.CurrentInput!.Points.Count);

            // play: from the first year, one step at a time, stops at the last
            f.PlayYearsCommand.Execute(null);
            Assert.True(f.IsPlaying);
            Assert.Equal("Stop", f.PlayText);
            Assert.Equal(2021, f.SliderYear);
            Assert.Single(f.CurrentInput!.Points);
            f.StepYear();
            Assert.Equal(2022, f.SliderYear);
            Ui.Pump(5);
            Ui.Shot(w, "142-over-time.png");
            f.StepYear();
            f.StepYear();
            Assert.False(f.IsPlaying);
            Assert.Equal("All years (2021 to 2024)", f.YearText);

            // the animation: a frame for each year with the year on it and one steady legend
            var frames = f.AnimationFrames();
            Assert.Equal(new[] { "2021", "2022", "2023", "2024" }, frames.Select(x => x.Stamp));
            Assert.Equal(new[] { 1, 2, 4, 6 }, frames.Select(x => x.Points.Count));
            Assert.All(frames, x => Assert.Equal(2, x.LegendGroups!.Count));
            var (bmp, layout) = FigureRenderer.Raster(frames[0], 1.5f);
            using (var img = SkiaSharp.SKImage.FromBitmap(bmp))
            using (var data = img.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100))
            {
                File.WriteAllBytes(Path.Combine(Ui.OutDir, "142-frame-2021.png"), data.ToArray());
            }

            bmp.Dispose();
            Assert.True(layout.Items.ContainsKey("stamp"));
            var legendFirst = layout.Items["legend"];
            var (bmp2, layoutLast) = FigureRenderer.Raster(frames[3], 1.5f);
            bmp2.Dispose();
            Assert.Equal(legendFirst.Height, layoutLast.Items["legend"].Height, 0.01);

            var gif = Ui.Temp(".gif");
            Directory.CreateDirectory(Path.GetDirectoryName(gif)!);
            await f.SaveAnimationToAsync(frames, gif);
            Assert.StartsWith("Saved ", vm.Message);
            Assert.Equal("GIF89a", Encoding.ASCII.GetString(File.ReadAllBytes(gif), 0, 6));
            using (var read = new ImageMagick.MagickImageCollection(gif))
            {
                Assert.Equal(4, read.Count);
                Assert.Equal(100u, read[0].AnimationDelay);
                Assert.Equal(300u, read[3].AnimationDelay);
                Assert.InRange((int)read[0].Width, 1100, 1210);
            }

            // records of one year only: nothing to play, the bar is hidden
            f.Records.Skip(1).ToList().ForEach(r => r.Visible = false);
            Assert.False(f.HasYears);
            Assert.Empty(f.AnimationFrames());
        }
        finally
        {
            w.Close();
        }
    }

    [AvaloniaFact]
    public async Task Voucher_sheets_and_everything_for_the_paper_in_one_zip()
    {
        var (w, vm, _) = await Start();
        try
        {
            var f = WithTable(vm);
            // two photo records beside the table rows
            var dublin = vm.AllPhotos.First(p => p.FileName == "phone_dublin.jpg");
            var galway = vm.AllPhotos.First(p => p.FileName == "tz_no_offset_galway.jpg");
            vm.SetSpecies(new[] { dublin }, Knot, SpeciesSource.PlantNet, 0.87);
            Assert.Equal(2, f.AddPhotos(new[] { dublin, galway }, null));
            Assert.Equal(8, f.Records.Count);

            var items = f.VoucherItems();
            Assert.Equal(8, items.Count);
            Assert.Equal(2, items.Count(i => i.Photo != null));
            Assert.All(items.Where(i => i.Point.Group == Knot), i => Assert.True(i.Italic));
            var pdf = Ui.Temp(".pdf");
            Directory.CreateDirectory(Path.GetDirectoryName(pdf)!);
            await f.SaveVouchersToAsync(items, pdf);
            Assert.StartsWith("Saved ", vm.Message);
            Assert.Equal("8 pages, 2 with a photo, its SHA-256 and the result of the photo checks.", vm.MessageDetail);
            var bytes = File.ReadAllBytes(pdf);
            File.Copy(pdf, Path.Combine(Ui.OutDir, "145-vouchers.pdf"), overwrite: true);
            Assert.Equal("%PDF", Encoding.ASCII.GetString(bytes, 0, 4));
            Assert.True(bytes.Length > 60_000, $"{bytes.Length} bytes");

            var methods = f.MethodsParagraph();
            Assert.StartsWith("The map shows 8 records of ", methods);
            Assert.Contains("georeferenced photographs (n = 2)", methods);
            Assert.Contains("tables (n = 6)", methods);
            Assert.Contains("For 1 photograph the identification started from a Pl@ntNet suggestion", methods);
            Assert.EndsWith("Base map: Natural Earth (public domain).", methods);

            var zip = Ui.Temp(".zip");
            await f.SavePackToAsync(zip);
            Assert.StartsWith("Saved ", vm.Message);
            using var z = ZipFile.OpenRead(zip);
            var names = z.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal).ToList();
            Assert.Equal(new[]
            {
                "Figure 1 spread.gif", "Figure 1.pdf", "Figure 1.png", "Figure 1.svg", "README.txt", "caption.txt", "credits.txt", "methods.txt",
                "records-darwin-core.csv", "records.xlsx", "voucher-sheets.pdf",
            }, names);
            string Read(string n)
            {
                using var r = new StreamReader(z.GetEntry(n)!.Open());
                return r.ReadToEnd();
            }

            Assert.Equal(f.CaptionText, Read("caption.txt").Trim());
            Assert.Equal(methods, Read("methods.txt").Trim());
            Assert.Contains("voucher-sheets.pdf  one page for each record", Read("README.txt"));
            Assert.Contains($"Made with ROSA {AppPaths.Version}", Read("credits.txt"));
            Assert.Contains(",occurrenceStatus", Read("records-darwin-core.csv"));
            Assert.All(z.Entries, e => Assert.True(e.Length > 0, e.FullName));
            Assert.Empty(Directory.GetDirectories(Path.GetTempPath(), "Rosa-pack-*"));
            Assert.Empty(Directory.GetDirectories(Path.GetTempPath(), "Rosa-vouchers-*"));
        }
        finally
        {
            w.Close();
        }
    }

    [AvaloniaFact]
    public async Task Field_day_inbox_sorts_new_photos_into_visits()
    {
        var (w, vm, repo) = await Start(home: true);
        try
        {
            // what the library holds, worked out the same way
            var expected = VisitGrouper.Group(VisitGrouper.Candidates(vm.AllPhotos.Select(p => p.Record), new HashSet<long>(), new HashSet<long>()));
            Assert.True(expected.Count >= 3, $"{expected.Count} visits in the samples");
            var photos = expected.Sum(v => v.Photos.Count);
            Assert.DoesNotContain(expected.SelectMany(v => v.Photos), p => p.Source == SourceKind.ScreenshotOrGraphic || p.TakenLocal == null);

            // Home says so
            Assert.True(vm.ShowHome);
            Assert.True(vm.HasInbox);
            Assert.StartsWith($"{photos} photos are not a record yet, from {expected.Count} visits · latest: ", vm.InboxText);
            Assert.Contains(Texts(w), t => t == "Field day inbox");
            Ui.Shot(w, "143-home-inbox.png");

            vm.OpenInboxCommand.Execute(null);
            var inbox = vm.Inbox;
            Assert.True(inbox.IsOpen);
            Assert.Equal(expected.Count, inbox.Visits.Count);
            Assert.Equal($"{photos} photos in {expected.Count} visits", inbox.Summary);
            Assert.Equal("My figures", inbox.Study!.Name);
            Assert.True(Ui.WaitFor(() => inbox.Visits[0].Photos[0].Thumbnail != null, 20000), "the small pictures of a visit did not load");
            Ui.WaitFor(() => inbox.Visits.Take(3).All(v => v.Photos[0].Thumbnail != null), 10000);
            Ui.Shot(w, "144-inbox.png");

            // a visit with located photos: the species is asked for first
            var visit = inbox.Visits.First(v => v.Located > 0);
            var n = visit.Located;
            var ids = visit.Photos.Where(p => p.HasLocation).Select(p => p.Id).ToList();
            Assert.True(visit.NeedsSpecies);
            visit.AddCommand.Execute(null);
            Assert.Equal("Which species is it?", vm.Message);
            Assert.Empty(repo.GetRecords(inbox.Study.Id));

            visit.Species = Knot;
            visit.AddCommand.Execute(null);
            Assert.Equal(n == 1 ? "Added 1 record to \"My figures\"." : $"Added {n} records to \"My figures\".", vm.Message);
            var records = repo.GetRecords(inbox.Study.Id);
            Assert.Equal(n, records.Count);
            Assert.All(records, r => Assert.Equal(Knot, r.Group));
            Assert.All(ids, id => Assert.Equal(Knot, vm.AllPhotos.First(p => p.Id == id).Record.Species));
            Assert.DoesNotContain(inbox.Visits.SelectMany(v => v.Photos), p => ids.Contains(p.Id));

            // not records: set aside, and back again
            var before = inbox.Visits.Count;
            var other = inbox.Visits[0];
            var otherIds = other.Photos.Select(p => p.Id).ToList();
            other.DismissCommand.Execute(null);
            Assert.Equal(before - 1, inbox.Visits.Count);
            Assert.Equal(otherIds.Count, repo.GetInboxDone().Count);
            Assert.Equal("Undo", vm.MessageActionText);
            inbox.UndoDismissCommand.Execute(null);
            Assert.Equal(before, inbox.Visits.Count);
            Assert.Empty(repo.GetInboxDone());

            // a visit without any location cannot be added, and says why
            if (inbox.Visits.FirstOrDefault(v => v.Located == 0) is { } lost)
            {
                Assert.False(lost.CanAdd);
                Assert.True(lost.NoneLocated);
                Assert.EndsWith("none with a location", lost.CountText);
            }

            // show in the library: the photos of the visit are selected there
            var show = inbox.Visits[0];
            show.ShowCommand.Execute(null);
            Assert.False(inbox.IsOpen);
            Assert.False(vm.ShowHome);
            Assert.Equal(show.Photos.Select(p => p.Id).Order(), vm.SelectedItems.Select(p => p.Id).Order());

            // Esc closes the inbox; the study opens from it
            vm.OpenInboxCommand.Execute(null);
            vm.EscapeCommand.Execute(null);
            Assert.False(inbox.IsOpen);
            vm.OpenInboxCommand.Execute(null);
            inbox.OpenStudyCommand.Execute(null);
            Assert.True(vm.IsFiguresOpen);
            Assert.Equal(n, vm.Figures.Records.Count);
        }
        finally
        {
            w.Close();
        }
    }
}
