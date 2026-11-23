using Microsoft.Data.Sqlite;
using PhotoLocator.Core.Checks;
using PhotoLocator.Core.Export;
using PhotoLocator.Core.Files;
using PhotoLocator.Core.Import;
using PhotoLocator.Core.Location;
using PhotoLocator.Core.Models;
using PhotoLocator.Core.Places;
using PhotoLocator.Core.Similar;
using PhotoLocator.Core.Storage;

namespace PhotoLocator.Core.Tests;

public class ForensicsTests
{
    private static byte[] Noise(int w, int h, int seed)
    {
        var rng = new Random(seed);
        var g = new byte[w * h];
        // smooth texture plus noise, like a photo of foliage
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                g[y * w + x] = (byte)Math.Clamp(110 + 50 * Math.Sin(x / 7.0 + seed) * Math.Cos(y / 11.0) + rng.Next(-25, 26), 0, 255);
            }
        }

        return g;
    }

    [Fact]
    public void Finds_a_copied_area()
    {
        const int w = 400, h = 300;
        var g = Noise(w, h, 1);
        for (var y = 0; y < 60; y++)
        {
            Array.Copy(g, (180 + y) * w + 40, g, (30 + y) * w + 250, 80);
        }

        var r = Forensics.FindCopyMove(g, w, h);
        Assert.True(r.Found, $"{r.MatchedBlocks} blocks");
        Assert.InRange(Math.Abs(r.ShiftX), 208, 212);
        Assert.InRange(Math.Abs(r.ShiftY), 148, 152);
    }

    [Fact]
    public void Nothing_copied_nothing_found()
    {
        var r = Forensics.FindCopyMove(Noise(400, 300, 2), 400, 300);
        Assert.False(r.Found, $"{r.MatchedBlocks} blocks");
    }

    [Fact]
    public void Flat_picture_is_not_a_copy()
    {
        var g = Enumerable.Repeat((byte)128, 400 * 300).ToArray();
        Assert.False(Forensics.FindCopyMove(g, 400, 300).Found);
    }

    [Fact]
    public void Noise_map_shows_a_smoothed_area()
    {
        const int w = 256, h = 256;
        var g = Noise(w, h, 3);
        // a blurred (retouched) square has much less noise
        for (var y = 64; y < 128; y++)
        {
            for (var x = 64; x < 128; x++)
            {
                g[y * w + x] = 120;
            }
        }

        var (map, mw, mh) = Forensics.NoiseMap(g, w, h);
        Assert.Equal(32, mw);
        Assert.Equal(32, mh);
        Assert.True(map[12 * mw + 12] < map[2 * mw + 2] / 3);
        Assert.True(Forensics.NoiseOutlierShare(map) > 0.03);
        Assert.Equal(map.Length, Forensics.ToImage(map).Length);
    }

    [Fact]
    public void Resampling_map_sees_an_upscaled_area()
    {
        const int w = 256, h = 128;
        var rng = new Random(4);
        var g = new byte[w * h];
        for (var i = 0; i < g.Length; i++) g[i] = (byte)rng.Next(256);
        // right half: a 2x upscale (each value interpolated between neighbours) -> periodic prediction error
        for (var y = 0; y < h; y++)
        {
            for (var x = 128; x < w; x += 2)
            {
                var a = g[y * w + x];
                var b = x + 2 < w ? g[y * w + x + 2] : a;
                g[y * w + x + 1] = (byte)((a + b) / 2);
            }
        }

        var (map, mw, _) = Forensics.ResamplingMap(g, w, h);
        Assert.True(map[1 * mw + 3] > 2 * map[1 * mw + 0], $"{map[1 * mw + 3]} vs {map[1 * mw + 0]}");
    }
}

public class CameraProfileTests
{
    private static PhotoRecord Photo(long id, int w, int h, string sig, bool editor = false, UserLabel label = UserLabel.None) => new()
    {
        Id = id, CameraMake = "Xiaomi", CameraModel = "23090RA98G", Width = w, Height = h, JpegSignature = sig, UserLabel = label,
        Jpeg = new Metadata.JpegInfo(),
        Checks = { new CheckOutcome("A01", "x", editor ? CheckResult.Fail : CheckResult.Pass, "") },
    };

    [Fact]
    public void Learns_sizes_and_tables_from_untouched_photos()
    {
        var lib = new List<PhotoRecord>
        {
            Photo(1, 3072, 4096, "AA"), Photo(2, 4096, 3072, "AA"), Photo(3, 3072, 4096, "AA"), Photo(4, 4080, 3060, "AA"),
            Photo(5, 3012, 4150, "AA"),
            Photo(6, 1000, 1000, "BB", editor: true),
        };
        var cp = CameraProfiles.Learn(lib);
        Assert.Equal(CheckResult.Pass, cp.Check(lib[0]).Result);
        var crop = cp.Check(lib[4]);
        Assert.Equal(CheckResult.Warn, crop.Result);
        Assert.Contains("crop", crop.Detail);
        var resaved = cp.Check(Photo(9, 3072, 4096, "CC"));
        Assert.Equal(CheckResult.Warn, resaved.Result);
        Assert.Contains("compression", resaved.Detail);
        // too few references for a camera that appears only once
        var other = Photo(10, 100, 100, "AA");
        other.CameraModel = "Other";
        Assert.Equal(CheckResult.NoData, cp.Check(other).Result);
    }

    [Fact]
    public void Imported_sample_has_14_checks_and_a_signature()
    {
        var rec = new ImportService(new PhotoRepository(Samples.TempFile(".db"))).Analyze(Samples.Path_("phone_dublin.jpg"), "x");
        Assert.Equal(14, rec.Checks.Count);
        Assert.NotNull(rec.JpegSignature);
        Assert.Equal("0.4", rec.EngineVersion);
    }
}

public class ProvenanceCheckTests
{
    private static PhotoRecord With(ProvenanceResult r) => new() { Jpeg = new Metadata.JpegInfo(), Provenance = r };

    [Fact]
    public void Trusted_passes_untrusted_warns_broken_fails()
    {
        var ok = AuthenticityEngine.ContentCredentials(With(new("Trusted", "Leica", "Leica Camera AG", null, null, new[] { "created" }, Array.Empty<string>(), true, null)));
        Assert.Equal(CheckResult.Pass, ok.Result);
        Assert.Contains("Verified", ok.Detail);
        var unknown = AuthenticityEngine.ContentCredentials(With(new("Valid", "cai-prod", null, null, null, Array.Empty<string>(), new[] { "signing certificate untrusted" }, false, null)));
        Assert.Equal(CheckResult.Warn, unknown.Result);
        var broken = AuthenticityEngine.ContentCredentials(With(new("Invalid", "x", null, null, null, Array.Empty<string>(), new[] { "hash mismatch" }, false, null)));
        Assert.Equal(CheckResult.Fail, broken.Result);
        Assert.Contains("hash mismatch", broken.Detail);
        // an untrusted signature alone is a soft warning
        Assert.Equal(Verdict.NoEditSigns, AuthenticityEngine.Decide(new[] { unknown }));
    }
}

public class PlaceSearchTests
{
    [Fact]
    public void Finds_towns_by_name_biggest_first()
    {
        var r = PlaceIndex.Shared.Search("cork");
        Assert.Equal("Cork", r[0].Name);
        Assert.Equal("IE", r[0].CountryCode);
        Assert.Equal("Kraków", PlaceIndex.Shared.Search("krakow")[0].Name);
        Assert.Equal("ES", PlaceIndex.Shared.Search("barcelona, spain")[0].CountryCode);
        Assert.Empty(PlaceIndex.Shared.Search("c"));
        Assert.Equal("Hungary", PlaceIndex.Shared.CountryName("HU"));
    }
}

public class RenameTests
{
    [Fact]
    public void Builds_names_from_metadata_without_clashes()
    {
        var a = new PhotoRecord { FilePath = "/x/IMG_1.JPG", FileName = "IMG_1.JPG", TakenLocal = new DateTime(2026, 7, 23, 11, 2, 3), Place = "Cork, Ireland", CameraMake = "Apple", CameraModel = "iPhone 14" };
        var b = new PhotoRecord { FilePath = "/x/IMG_2.JPG", FileName = "IMG_2.JPG", TakenLocal = new DateTime(2026, 7, 23, 11, 2, 3), Place = "12 km from Cork, Ireland" };
        var c = new PhotoRecord { FilePath = "/x/b?d.png", FileName = "b?d.png" };
        Assert.Equal("2026-07-23_110203_Cork", RenamePattern.Apply(RenamePattern.Default, a, 1));
        Assert.Equal("20260723 Apple iPhone 14 007", RenamePattern.Apply("{date:yyyyMMdd} {camera} {counter}", a, 7));
        Assert.Equal("no-date_photo", RenamePattern.Apply("{date}_{town}_photo", c, 1));
        var plan = RenamePattern.Plan(new[] { a, b, c }, RenamePattern.Default);
        Assert.Equal(3, plan.Select(p => p.NewPath).Distinct().Count());
        Assert.Contains(plan, p => p.NewPath.EndsWith("2026-07-23_110203_Cork (2).jpg", StringComparison.Ordinal));
        Assert.Contains(plan, p => p.NewPath.EndsWith("no-date.png", StringComparison.Ordinal));
    }
}

public class MapExportTests
{
    [Fact]
    public void Kml_and_html_hold_the_located_photos()
    {
        var photos = new[]
        {
            new PhotoRecord { Id = 1, FileName = "a&b.jpg", Latitude = 51.9, Longitude = -8.47, TakenLocal = new DateTime(2026, 1, 2) },
            new PhotoRecord { Id = 2, FileName = "none.jpg" },
        };
        var kml = MapExporter.Kml(photos);
        Assert.Contains("<coordinates>-8.4700000,51.9000000,0</coordinates>", kml);
        Assert.Contains("a&amp;b.jpg", kml);
        Assert.DoesNotContain("none.jpg", kml);
        System.Xml.Linq.XDocument.Parse(kml);
        var html = MapExporter.Html(photos, _ => new byte[] { 1, 2, 3 });
        Assert.Contains("data:image/jpeg;base64,AQID", html);
        var kmz = Samples.TempFile(".kmz");
        Directory.CreateDirectory(Path.GetDirectoryName(kmz)!);
        MapExporter.Kmz(photos, kmz, _ => new byte[] { 1 });
        using var zip = System.IO.Compression.ZipFile.OpenRead(kmz);
        Assert.NotNull(zip.GetEntry("doc.kml"));
        Assert.NotNull(zip.GetEntry("files/1.jpg"));
    }
}

public class StackAndOffsetTests
{
    [Fact]
    public void Stacks_put_the_camera_original_on_top()
    {
        var lib = new[]
        {
            new PhotoRecord { Id = 1, Sha256 = "a", PerceptualHash = 0b1111, Source = SourceKind.MessengerCopy, TakenLocal = new DateTime(2020, 1, 1) },
            new PhotoRecord { Id = 2, Sha256 = "b", PerceptualHash = 0b1110, Source = SourceKind.Camera, TakenLocal = new DateTime(2021, 1, 1) },
            new PhotoRecord { Id = 3, Sha256 = "c", PerceptualHash = ~0L },
        };
        var s = Similarity.Stacks(lib);
        Assert.Equal(2, s[1]);
        Assert.Equal(2, s[2]);
        Assert.False(s.ContainsKey(3));
    }

    [Fact]
    public void Clock_offset_moves_the_match()
    {
        var track = new List<TrackPoint>
        {
            new(new DateTime(2024, 5, 12, 10, 0, 0, DateTimeKind.Utc), 51.0, -8.0),
            new(new DateTime(2024, 5, 12, 11, 0, 0, DateTimeKind.Utc), 52.0, -8.0),
        };
        // the camera clock was one hour ahead: the photo says 11:00, it was taken at 10:00
        var p = new PhotoRecord { Id = 1, TakenLocal = new DateTime(2024, 5, 12, 11, 0, 0), TimeZoneOffset = "+00:00" };
        var m = LocationMatcher.Match(new[] { p }, track, TimeSpan.FromMinutes(5), null, TimeSpan.FromHours(1));
        Assert.Equal(51.0, Assert.Single(m).Latitude, 6);
    }
}

public class SchemaV3Tests
{
    [Fact]
    public async Task Extras_survive_reload_recheck_and_restore()
    {
        var repo = new PhotoRepository(Samples.TempFile(".db"));
        var svc = new ImportService(repo);
        await svc.ImportAsync(new[] { Samples.Path_("phone_dublin.jpg") });
        var p = repo.GetAll()[0];
        Assert.NotNull(p.JpegSignature);
        var album = repo.CreateAlbum("Holiday");
        Assert.Equal(album, repo.CreateAlbum("holiday"));
        p.Rating = 4;
        p.Favourite = true;
        p.UserLabel = UserLabel.Original;
        p.Tags = new() { "dublin", "trip" };
        p.AlbumIds = new() { album };
        p.OcrText = "SPIRE";
        p.ClipEmbedding = new[] { 0.5f, -1f };
        p.GeoHints = new() { new GeoHint("Dublin, Ireland", 53.3, -6.2, 41) };
        repo.SaveExtras(new[] { p });

        await svc.RecheckAsync(repo.GetAll());
        var back = repo.GetAll()[0];
        Assert.Equal(4, back.Rating);
        Assert.True(back.Favourite);
        Assert.Equal(UserLabel.Original, back.UserLabel);
        Assert.Equal(new[] { "dublin", "trip" }, back.Tags);
        Assert.Equal(new[] { album }, back.AlbumIds);
        Assert.Equal("SPIRE", back.OcrText);
        Assert.Equal(new[] { 0.5f, -1f }, back.ClipEmbedding);
        Assert.Equal(41, back.GeoHints[0].Percent);
        Assert.Equal(1, repo.GetAlbums()[0].Count);

        back.RawTags = repo.GetRawTags(back.Id);
        repo.Remove(new[] { back.Id });
        Assert.Equal(0, repo.GetAlbums()[0].Count);
        repo.Restore(new[] { back });
        var again = repo.GetAll()[0];
        Assert.Equal(new[] { "dublin", "trip" }, again.Tags);
        Assert.Equal(1, repo.GetAlbums()[0].Count);

        var copy = Samples.TempFile(".db");
        repo.BackupTo(copy);
        Assert.Single(new PhotoRepository(copy).GetAll());
    }

    [Fact]
    public void Version_2_library_is_upgraded()
    {
        var path = Samples.TempFile(".db");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (var c = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            c.Open();
            PhotoRepository.CreateV1(c);
            using var cmd = c.CreateCommand();
            cmd.CommandText = """
                ALTER TABLE photos ADD COLUMN phash INTEGER;
                ALTER TABLE photos ADD COLUMN source_kind INTEGER NOT NULL DEFAULT 4;
                PRAGMA user_version = 2;
                INSERT INTO photos (sha256, file_path, file_name, file_size, imported_utc) VALUES ('s', 'C:\a\b.jpg', 'b.jpg', 1, '2024-01-01T00:00:00Z');
                """;
            cmd.ExecuteNonQuery();
        }

        var p = Assert.Single(new PhotoRepository(path).GetAll());
        Assert.Equal(0, p.Rating);
        Assert.Empty(p.Tags);
    }
}
