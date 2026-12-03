using System.Diagnostics;
using System.Text;
using ClosedXML.Excel;
using Rosa.Core.Export;
using Rosa.Core.Import;
using Rosa.Core.Storage;
using Rosa.Desktop.Services;

namespace Rosa.Desktop;

/// <summary>
/// Rosa.exe --self-test [samples folder] [report file]
/// Imports the samples into a throwaway library, renders every preview and exports Excel.
/// Writes a report and exits 0 when everything worked. Touches nothing outside %TEMP%.
/// </summary>
public static class SelfTest
{
    public static int Run(string[] args)
    {
        var samples = args.Length > 1 ? args[1] : Path.Combine(AppContext.BaseDirectory, "samples");
        var report = args.Length > 2 ? args[2] : Path.Combine(Path.GetTempPath(), "Rosa-selftest.txt");
        var work = Path.Combine(Path.GetTempPath(), "Rosa-selftest-" + Guid.NewGuid().ToString("N")[..8]);
        var sb = new StringBuilder();
        var ok = true;
        void Line(string s) => sb.AppendLine(s);
        void Check(bool pass, string what)
        {
            ok &= pass;
            Line($"{(pass ? "PASS" : "FAIL")}  {what}");
        }

        var sw = Stopwatch.StartNew();
        Line($"ROSA {AppPaths.Version} self-test, {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        Line($"Samples: {samples}");
        try
        {
            Directory.CreateDirectory(work);
            var repo = new PhotoRepository(Path.Combine(work, "library.db"));
            var s = new ImportService(repo, new MagickPixelAnalyzer(), hasher: new MagickImageHasher()) { Provenance = new C2paVerifier() }
                .ImportAsync(new[] { samples }).GetAwaiter().GetResult();
            Check(s.Found > 0, $"import found {s.Found} photos");
            Check(s.Added == s.Found && s.Failed == 0, $"import added {s.Added}, failed {s.Failed}");

            var photos = repo.GetAll();
            Check(photos.Any(p => p.HasLocation), $"{photos.Count(p => p.HasLocation)} photos have a location");
            Check(photos.Any(p => p.FileName.EndsWith(".heic", StringComparison.OrdinalIgnoreCase) && p.HasLocation),
                "HEIC location read");

            var pixelChecks = photos.Count(p => p.Checks.Any(c => c.CheckId == "A06" && c.Result != Core.Models.CheckResult.NoData));
            Check(pixelChecks > 0, $"pixel checks ran on {pixelChecks} photos");
            if (photos.FirstOrDefault(p => p.FileName == "spliced_patch.jpg") is { } spliced)
            {
                Check(spliced.Checks.Any(c => c.CheckId == "A07" && c.Result == Core.Models.CheckResult.Warn), "pasted-in area found in spliced_patch.jpg");
            }

            if (photos.FirstOrDefault(p => p.FileName == "double_saved.jpg") is { } twice)
            {
                Check(twice.Checks.Any(c => c.CheckId == "A06" && c.Result == Core.Models.CheckResult.Warn), "double save found in double_saved.jpg");
            }

            // 0.5.0: offline place names, source labels, perceptual hashes, privacy copies, PDF
            Check(photos.FirstOrDefault(p => p.FileName == "phone_dublin.jpg")?.Place == "Dublin, Ireland", "offline place name: Dublin, Ireland");
            Check(photos.FirstOrDefault(p => p.FileName == "whatsapp_stripped.jpg")?.Source == Core.Models.SourceKind.MessengerCopy, "messenger copy recognised");
            var hashed = photos.Count(p => p.PerceptualHash != null);
            Check(hashed >= photos.Count - 2, $"perceptual hash made for {hashed} of {photos.Count} photos");
            if (photos.FirstOrDefault(p => p.FileName == "phone_dublin.jpg") is { } dublin)
            {
                var copy = PrivacyCopy.Make(dublin, Path.Combine(work, "copies"));
                var reread = copy.Copy != null ? new Core.Metadata.PhotoMetadataReader().Read(copy.Copy) : null;
                Check(reread is { HasLocation: false, CameraModel: not null }, "copy without location keeps the camera data and drops the GPS position");
                var pdf = Path.Combine(work, "report.pdf");
                PdfReport.Write(new[] { new ViewModels.PhotoItemViewModel(dublin) }, photos, pdf);
                Check(File.Exists(pdf) && new FileInfo(pdf).Length > 10_000, "PDF report written (QuestPDF native library loaded)");
            }

            // 0.8.0: copy-move, Content Credentials library, GPS into copies, map export, backup, OCR, AI pack
            if (photos.FirstOrDefault(p => p.FileName == "cloned_area.jpg") is { } cloned)
            {
                Check(cloned.Checks.Any(c => c.CheckId == "A13" && c.Result == Core.Models.CheckResult.Warn), "copied area found in cloned_area.jpg (A13)");
            }

            try
            {
                var cc = photos.FirstOrDefault(p => p.FileName == "content_credentials.jpg");
                _ = cc != null ? new C2paVerifier().Verify(cc.FilePath) : null;
                Check(true, "Content Credentials library (c2pa) loaded");
            }
            catch (Exception ex) when (ex is DllNotFoundException or TypeInitializationException or EntryPointNotFoundException or BadImageFormatException)
            {
                Check(false, "Content Credentials library (c2pa) did not load: " + ex.Message);
            }
            catch (Exception ex)
            {
                Check(true, $"Content Credentials library (c2pa) loaded; the sample gives: {ex.Message}");
            }

            if (photos.FirstOrDefault(p => p.FileName == "camera_no_gps.jpg") is { } nogps)
            {
                nogps.Latitude = 51.8985; // in memory only: the throwaway library is not saved again
                nogps.Longitude = -8.4756;
                var made = GpsWriter.MakeCopy(nogps, Path.Combine(work, "withgps"));
                var back = made.Copy != null ? new Core.Metadata.PhotoMetadataReader().Read(made.Copy) : null;
                Check(back is { HasLocation: true } && Math.Abs(back.Latitude!.Value - 51.8985) < 0.001, "copy with location: GPS written and read back");
            }

            var kmz = Path.Combine(work, "map.kmz");
            Core.Export.MapExporter.Kmz(photos.Where(p => p.HasLocation).ToList(), kmz, _ => null);
            Check(File.Exists(kmz) && new FileInfo(kmz).Length > 500, "map exported as KMZ");

            var backup = Path.Combine(work, "backup.zip");
            LibraryBackup.Backup(repo, backup);
            LibraryBackup.Restore(backup, Path.Combine(work, "restored.db"));
            Check(new PhotoRepository(Path.Combine(work, "restored.db")).GetAll().Count == photos.Count, "library backed up and restored");

            Line(OcrService.IsAvailable ? $"info  text recognition available ({OcrService.LanguageText})" : "info  text recognition not available on this system");
            var ai = new AiPack(AiPack.DefaultFolder);
            if (ai.IsInstalled && photos.FirstOrDefault(p => p.FileName == "phone_dublin.jpg") is { } pic)
            {
                var r = ai.AnalysePicture(pic.FilePath);
                Check(r.ClipEmbedding.Length == 768, $"AI pack works (ONNX Runtime loaded), best guess {r.Hints.FirstOrDefault()?.Place ?? "none"}");
            }
            else
            {
                Line("info  AI pack not installed (optional)");
            }

            // 0.9.0: figures for papers (SkiaSharp PNG with dpi, PDF, SVG, embedded fonts, Natural Earth base map, grid references)
            {
                var recs = photos.Where(p => p.HasLocation).Select((p, i) => new Core.Figures.StudyRecord
                {
                    Id = i + 1, Group = i % 2 == 0 ? "Reynoutria japonica" : "Impatiens glandulifera", Latitude = p.Latitude!.Value, Longitude = p.Longitude!.Value, Date = p.TakenLocal,
                }).ToList();
                var groups = new List<Core.Figures.GroupStyle> { Core.Figures.GroupDefaults.For("Reynoutria japonica", 0), Core.Figures.GroupDefaults.For("Impatiens glandulifera", 1) };
                var fspec = new Core.Figures.FigureSpec();
                (fspec.CentreLat, fspec.CentreLon, fspec.WidthKm) = Core.Figures.FigureData.FitArea(recs.Select(r => (r.Latitude, r.Longitude)).ToList(), 11 / 16.0);
                var input = new Figures.FigureInput { Spec = fspec, Points = Core.Figures.FigureData.Points(recs, fspec, groups), Groups = groups };
                var png = Figures.FigureRenderer.Png(input, out var flayout);
                File.WriteAllBytes(Path.Combine(work, "figure.png"), png);
                using var pdfStream = File.Create(Path.Combine(work, "figure.pdf"));
                Figures.FigureRenderer.Pdf(input, pdfStream, "Self-test");
                Check(png.Length > 50_000 && flayout.Markers.Count > 0 && pdfStream.Length > 10_000, $"figure for a paper drawn (PNG {png.Length / 1024} KB, PDF {pdfStream.Length / 1024} KB, {flayout.Markers.Count} symbols)");
                // 0.14.0: stands and status, published records as dots, the animation (Magick GIF), a voucher sheet, the methods paragraph
                recs[0].Status = Core.Figures.SiteStatus.Treated;
                var again = new Core.Figures.StudyRecord
                {
                    Id = 900, Group = recs[0].Group, Latitude = recs[0].Latitude + 0.0001, Longitude = recs[0].Longitude,
                    Date = (recs[0].Date ?? DateTime.Today).AddYears(1), Status = Core.Figures.SiteStatus.Gone,
                };
                recs.Add(again);
                var summary = Core.Figures.Sites.Summary(recs, 50);
                Check(Core.Figures.Sites.Assign(recs, 50)[900].Visit == 2 && summary.Contains("no longer found", StringComparison.Ordinal), $"monitoring: {summary}");
                var mspec = fspec.Clone();
                mspec.StatusSymbols = true;
                mspec.KnownRecords = true;
                var known = recs.Take(3).Select((r, i) => new Core.Figures.KnownRecord { Group = r.Group, Latitude = r.Latitude + 0.02, Longitude = r.Longitude + 0.02, Year = 2015, GbifKey = i + 1, DatasetKey = "self-test" }).ToList();
                var minput = new Figures.FigureInput { Spec = mspec, Points = Core.Figures.FigureData.Points(recs, mspec, groups), Groups = groups, Known = known, Stamp = "2026" };
                var (mbmp, mlayout) = Figures.FigureRenderer.Raster(minput, 2f);
                mbmp.Dispose();
                Check(mlayout.KnownDrawn == 3 && mlayout.Items.ContainsKey("stamp"), "published records drawn as dots, year label on the map");
                var years = recs.Where(r => r.Date != null).Select(r => r.Date!.Value.Year).Distinct().Order().ToList();
                if (years.Count >= 2)
                {
                    var frames = years.Select(y =>
                    {
                        var s = fspec.Clone();
                        s.ToYear = y;
                        return new Figures.FigureInput { Spec = s, Points = Core.Figures.FigureData.Points(recs, s, groups), Groups = groups, Stamp = y.ToString(System.Globalization.CultureInfo.InvariantCulture), LegendGroups = groups.Select(g => g.Name).ToList() };
                    }).ToList();
                    var gif = Path.Combine(work, "spread.gif");
                    Figures.FigureExport.SaveAnimationAsync(frames, gif, 800).GetAwaiter().GetResult();
                    using var read = new ImageMagick.MagickImageCollection(gif);
                    Check(read.Count == frames.Count, $"spread over time saved as an animated GIF ({read.Count} years, {new FileInfo(gif).Length / 1024} KB)");
                    if (Figures.FigureExport.CanSaveVideo)
                    {
                        var mp4 = Path.Combine(work, "spread.mp4");
                        try
                        {
                            Figures.FigureExport.SaveVideoAsync(frames, mp4, 1280).GetAwaiter().GetResult();
                            var head = new byte[12];
                            using (var fs = File.OpenRead(mp4))
                            {
                                fs.ReadExactly(head);
                            }

                            Check(System.Text.Encoding.ASCII.GetString(head, 4, 4) == "ftyp" && new FileInfo(mp4).Length > 10_000,
                                $"spread over time saved as an MP4 video by the Windows encoder ({new FileInfo(mp4).Length / 1024} KB)");
                        }
                        catch (Exception ex)
                        {
                            Check(false, $"MP4 video by the Windows encoder: {ex.GetType().Name}: {ex.Message}");
                        }
                    }
                }
                else
                {
                    Line("info  the samples span one year: no animation made");
                }

                var vpath = Path.Combine(work, "vouchers.pdf");
                var vitems = minput.Points.Take(2).Select(p => new VoucherItem { Point = p, Italic = true, NearestKnown = "2.6 km" }).ToList();
                var wasOffline = Figures.TileFetcher.Shared.Offline;
                Figures.TileFetcher.Shared.Offline = true; // the self-test never uses the network: the sheets get the built-in map
                VoucherSheets.WriteAsync(vpath, "Self-test", vitems).GetAwaiter().GetResult();
                Figures.TileFetcher.Shared.Offline = wasOffline;
                Check(new FileInfo(vpath).Length > 20_000, $"voucher sheets written ({new FileInfo(vpath).Length / 1024} KB, 2 pages)");
                var methods = Core.Figures.MethodsText.Write(minput.Points, mspec, new Core.Figures.MethodsText.Facts { AppVersion = AppPaths.Version, BaseMapCredit = Figures.TileFetcher.Credit(mspec.BaseMap) });
                Check(methods.StartsWith("The map shows ", StringComparison.Ordinal) && methods.Contains("ROSA " + AppPaths.Version, StringComparison.Ordinal), "methods paragraph written");
                var visits = Core.Field.VisitGrouper.Group(photos.Where(p => p.TakenLocal != null && p.Source != Core.Models.SourceKind.ScreenshotOrGraphic));
                Check(visits.Count > 0 && visits.Sum(v => v.Photos.Count) > 0, $"field day inbox: {visits.Sum(v => v.Photos.Count)} photos in {visits.Count} visits");

                // 0.15.0: a field day from a folder (as from Google Drive for desktop) and from a zip, copied unchanged
                {
                    var drive = Path.Combine(work, "My Drive", "Field days");
                    Directory.CreateDirectory(drive);
                    foreach (var f in Directory.EnumerateFiles(samples).Where(Core.Util.SupportedFiles.IsSupported))
                    {
                        File.Copy(f, Path.Combine(drive, Path.GetFileName(f)));
                    }

                    var found = Core.Field.FieldSources.Find(work, _ => null, Array.Empty<Core.Field.DriveEntry>());
                    Check(found.Any(f => f.Kind == Core.Field.SourcePlaceKind.GoogleDrive), "Google Drive for desktop folder found by name");
                    using var reader = new Core.Field.FieldSourceReader(Core.Field.FieldSourceKind.Folder, new[] { drive });
                    var cands = reader.List();
                    var days = Core.Field.FieldScanner.Days(reader, cands);
                    var dayWith = days.OrderByDescending(d => d.Value).First().Key;
                    var picked = Core.Field.FieldScanner.Select(reader, cands, new Core.Field.FieldFilter(dayWith, dayWith, null), _ => null);
                    var copyTo = Path.Combine(work, "Field days", Core.Field.FieldDay.FolderName(dayWith, "Self-test"));
                    var made = Core.Field.FieldScanner.Copy(reader, picked, copyTo);
                    var same = made.All(f => picked.Chosen.Any(c => c.Sha256 == Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(f)))));
                    Check(made.Count == picked.Chosen.Count && same && made.Count > 0,
                        $"field day of {Core.Field.FieldFilter.Day(dayWith)}: {made.Count} photos copied unchanged ({picked.Text})");

                    var zip = Path.Combine(work, "Field days-selftest-001.zip");
                    System.IO.Compression.ZipFile.CreateFromDirectory(drive, zip);
                    var pickup = new Core.Field.ZipPickup(work, DateTime.UtcNow.AddMinutes(-1)) { Settle = TimeSpan.Zero };
                    pickup.Check(DateTime.UtcNow);
                    var zips = pickup.Check(DateTime.UtcNow.AddSeconds(1));
                    using var zreader = new Core.Field.FieldSourceReader(Core.Field.FieldSourceKind.Zip, zips ?? new List<string>());
                    var zpicked = Core.Field.FieldScanner.Select(zreader, zreader.List(), new Core.Field.FieldFilter(dayWith, dayWith, null), _ => null);
                    Check(zips?.Count == 1 && zpicked.Chosen.Count == picked.Chosen.Count, $"zip download picked up and read ({zpicked.Chosen.Count} photos of the day inside)");
                    var upload = Core.Field.UploadCheck.Evaluate(new Core.Metadata.PhotoMetadataReader().Read(Path.Combine(samples, "phone_dublin.jpg")));
                    Check(upload.Ok, "upload check: a phone photo keeps its location");
                    // 0.16.3: storage: old plant lists go, the current one and the user's lists stay
                    var store = Path.Combine(work, "storage");
                    Directory.CreateDirectory(store);
                    File.WriteAllText(Path.Combine(store, "species-2000-01-01.db"), "old");
                    File.WriteAllText(Path.Combine(store, $"species-{Core.Species.SpeciesIndex.DataVersion}.db"), "new");
                    File.WriteAllText(Path.Combine(store, "species-lists.json"), "[]");
                    Check(Services.Storage.CleanOldPlantLists(store) == 1 && File.Exists(Path.Combine(store, "species-lists.json")),
                        "storage: an earlier version's plant list is cleaned, the current one and own lists stay");

                    if (File.Exists(Path.Combine(samples, "camera_no_gps.jpg")))
                    {
                        var none = Core.Field.UploadCheck.Evaluate(new Core.Metadata.PhotoMetadataReader().Read(Path.Combine(samples, "camera_no_gps.jpg")));
                        Check(none.Headline == "The camera did not save a location.", $"upload check: a camera without GPS: {none.Headline}");
                    }
                    Check(Core.Field.NameDate.From("PXL_20261121_101233123.jpg") == new DateOnly(2026, 11, 21), "date read from a phone's file name");
                }

                var cobh = Core.Figures.GridRef.Parse("W 7570 6870");
                Check(cobh != null && Core.Places.PlaceIndex.Shared.Nearest(cobh.Latitude, cobh.Longitude)?.Name is "Cobh" or "Passage West" or "Carrigaline" or "Ringaskiddy" or "Monkstown",
                    $"Irish grid reference W 7570 6870 lands near {Core.Places.PlaceIndex.Shared.Nearest(cobh!.Latitude, cobh.Longitude)?.Name}");
            }

            // 0.10.0: species names (GBIF backbone) and invasive lists (GRIIS, EU Union list), from the data inside the exe
            {
                var t0 = sw.Elapsed;
                var species = new Core.Species.SpeciesIndex(Path.Combine(work, "species"));
                species.EnsureReadyAsync().GetAwaiter().GetResult();
                var balsam = species.Check("Impatiens glandulifera");
                var knotweed = species.Check("Fallopia japonica");
                var status = species.StatusFor("Impatiens glandulifera", "IE");
                Check(balsam.Match == Core.Species.NameMatch.Accepted && balsam.Accepted?.Family == "Balsaminaceae",
                    $"plant name list ready in {(sw.Elapsed - t0).TotalSeconds:0} s: Impatiens glandulifera accepted ({balsam.Accepted?.Family})");
                Check(knotweed.Match == Core.Species.NameMatch.Synonym && knotweed.Accepted?.Display == "Reynoutria japonica", "Fallopia japonica is a synonym of Reynoutria japonica");
                Check(status.Any(x => x.IsEuList) && status.Any(x => x.ListCode == "G" && x.Invasive), "Himalayan balsam is invasive in Ireland (GRIIS) and on the EU Union list");
                Check(species.StatusFor("Rhododendron ponticum", "ES").Count == 0, "Rhododendron ponticum is not listed in Spain, where it is native");
                Check(species.StatusAt("Carpobrotus edulis", 28.3, -16.5).Any(x => x.Region == "IC" && x.Invasive), "Canary Islands list: Carpobrotus edulis invasive on Tenerife");
                Check(species.StatusAt("Rhododendron ponticum", 54.597, -5.93).Any(x => x.ListCode == "N" && x.Category == "High impact"),
                    "Ireland 2013 list: Rhododendron ponticum high impact in Belfast (island of Ireland)");
                var own = species.AddUserList("Self-test list", "IE", new[] { ("Buddleja davidii", (string?)"medium") }, "Invasive", null);
                Check(species.StatusFor("Buddleja davidii", "IE").Any(x => x.ListCode == "U" && x.Category == "Medium impact"), "own species list added and found");
                species.RemoveUserList(own);
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            }

            // 0.16.0: Spanish, for the interface and for exports (the table is built into the program)
            {
                var es = Core.Text.L.Entries(Core.Text.L.Spanish).Count;
                Check(es > 2000 && Core.Text.L.In("es", "Add 3 plants to the study") == "Agregar 3 plantas al estudio"
                      && Core.Text.L.In("es", "Field days") == "Jornadas de campo",
                    $"Spanish table: {es} texts, texts with numbers translated");
                using var wb = new ClosedXML.Excel.XLWorkbook();
                var ws = wb.AddWorksheet("Records");
                ws.Cell(1, 1).Value = "Species or group";
                Core.Export.ExcelText.Translate(wb, "es");
                Check(ws.Cell(1, 1).GetString() == "Especie o grupo" && ws.Name == "Registros", "Excel table written in Spanish");
                Line($"      interface language now: {Core.Text.L.Ui}, installer choice: {Services.Languages.InstallerChoice() ?? "none"}");
            }

            // 0.12.0: the species of a photo, and the copy that would go to Pl@ntNet
            {
                var balsamPhoto = photos.First(p => p.FileName == "phone_dublin.jpg");
                balsamPhoto.Species = "Impatiens glandulifera";
                balsamPhoto.SpeciesSource = Core.Models.SpeciesSource.You;
                repo.SaveSpecies(new[] { balsamPhoto });
                Check(repo.GetAll().Single(p => p.Id == balsamPhoto.Id).Species == "Impatiens glandulifera", "species of a photo saved and read back (library schema 9)");
                var copy = PlantNetPictures.Prepare(balsamPhoto.FilePath);
                using var ms = new MemoryStream(copy.Jpeg);
                var dirs = MetadataExtractor.ImageMetadataReader.ReadMetadata(ms);
                Check(!dirs.Any(d => d is MetadataExtractor.Formats.Exif.GpsDirectory or MetadataExtractor.Formats.Exif.ExifIfd0Directory),
                    $"copy for Pl@ntNet has no location or camera data ({copy.Width} x {copy.Height}, {copy.Jpeg.Length / 1024} KB)");
                var heic = photos.FirstOrDefault(p => p.FileName.EndsWith(".heic", StringComparison.OrdinalIgnoreCase));
                if (heic != null)
                {
                    Check(PlantNetPictures.Prepare(heic.FilePath).Jpeg.Length > 1000, "HEIC photo turned into a JPEG for Pl@ntNet");
                }

                // with a real key (ROSA_PLANTNET_KEY), one real request: the test pictures are drawings, so "no plant" is the right answer
                if (Environment.GetEnvironmentVariable("ROSA_PLANTNET_KEY") is { Length: > 0 } key)
                {
                    using var client = new Core.Species.PlantNetClient(key);
                    try
                    {
                        var a = client.IdentifyAsync(new[] { new Core.Species.PlantNetImage(copy.Jpeg) }).GetAwaiter().GetResult();
                        Check(true, $"Pl@ntNet answered with {a.Suggestions.Count} suggestions ({a.Remaining} left today)");
                    }
                    catch (Core.Species.PlantNetException ex)
                    {
                        Check(ex.Problem == Core.Species.PlantNetProblem.NoPlantFound, $"Pl@ntNet reached: {ex.Message}");
                    }
                }
                else
                {
                    Line("      Pl@ntNet itself not called (set ROSA_PLANTNET_KEY to try a real request)");
                }
            }

            // 0.10.0: the library move from the 0.9.x folder, on a copy in the work folder (never the real one)
            {
                var local = Path.Combine(work, "localappdata");
                var old = Path.Combine(local, AppPaths.LegacyFolderName);
                Directory.CreateDirectory(Path.Combine(old, "thumbs"));
                LibraryUpgrade.CountAndCheckpoint(Path.Combine(work, "library.db"));
                File.Copy(Path.Combine(work, "library.db"), Path.Combine(old, "library.db"));
                File.WriteAllText(Path.Combine(old, "thumbs", "t.jpg"), "x");
                var moved = LibraryUpgrade.RunIn(local);
                var copied = File.Exists(Path.Combine(local, AppPaths.FolderName, "library.db"))
                    ? LibraryUpgrade.CountAndCheckpoint(Path.Combine(local, AppPaths.FolderName, "library.db"), checkIntegrity: true)
                    : -1;
                Check(moved is { Warning: false } && copied == photos.Count && File.Exists(Path.Combine(old, "library.db"))
                      && File.Exists(Path.Combine(local, AppPaths.FolderName, "thumbs", "t.jpg")),
                    $"library moved from {AppPaths.LegacyFolderName} to {AppPaths.FolderName} and checked ({copied} photos), old copy kept");
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            }

            var rendered = 0;
            foreach (var p in photos)
            {
                var dest = Path.Combine(work, "thumbs", p.Sha256 + ".jpg");
                var err = ThumbnailRenderer.Render(p.FilePath, dest, ThumbnailService.ThumbSize);
                if (err == null && File.Exists(dest))
                {
                    rendered++;
                }
                else
                {
                    Line($"      no preview for {p.FileName}: {err}");
                }
            }

            Check(rendered == photos.Count, $"previews rendered {rendered} of {photos.Count} (Magick.NET native library loaded)");

            var xlsx = Path.Combine(work, "export.xlsx");
            new ExcelExporter().Export(photos, xlsx);
            using (var wb = new XLWorkbook(xlsx))
            {
                var rows = wb.Worksheet("Photos").LastRowUsed()!.RowNumber() - 1;
                Check(rows == photos.Count, $"Excel export has {rows} photo rows");
            }
        }
        catch (Exception ex)
        {
            Check(false, "unexpected error: " + ex);
        }
        finally
        {
            try
            {
                Directory.Delete(work, recursive: true);
            }
            catch (Exception)
            {
                // SQLite may still hold the file for a moment; it is in %TEMP% anyway.
            }
        }

        Line($"{(ok ? "RESULT: PASS" : "RESULT: FAIL")} in {sw.Elapsed.TotalSeconds:0.0} s");
        File.WriteAllText(report, sb.ToString());
        return ok ? 0 : 1;
    }
}
