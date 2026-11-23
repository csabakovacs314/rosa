using Microsoft.Data.Sqlite;
using PhotoLocator.Core.Checks;
using PhotoLocator.Core.Import;
using PhotoLocator.Core.Location;
using PhotoLocator.Core.Metadata;
using PhotoLocator.Core.Models;
using PhotoLocator.Core.Places;
using PhotoLocator.Core.Privacy;
using PhotoLocator.Core.Similar;
using PhotoLocator.Core.Storage;

namespace PhotoLocator.Core.Tests;

public class PlaceTests
{
    [Theory]
    [InlineData(53.34981, -6.26031, "Dublin", "IE")]
    [InlineData(51.8979, -8.4706, "Cork", "IE")]
    [InlineData(-22.9068, -43.1729, "Rio de Janeiro", "BR")]
    [InlineData(48.2082, 16.3738, "Vienna", "AT")]
    [InlineData(38.7223, -9.1393, "Lisbon", "PT")]
    public void Nearest_town_is_found_offline(double lat, double lon, string town, string cc)
    {
        var p = PlaceIndex.Shared.Nearest(lat, lon);
        Assert.NotNull(p);
        Assert.Equal(town, p!.Name);
        Assert.Equal(cc, p.CountryCode);
        Assert.True(PlaceIndex.Shared.Count > 100_000);
    }

    [Fact]
    public void Middle_of_the_ocean_has_no_place()
    {
        Assert.Null(PlaceIndex.Shared.Nearest(30.0, -40.0));
    }

    [Fact]
    public void Display_names_country_and_distance()
    {
        var p = PlaceIndex.Shared.Nearest(53.34981, -6.26031)!;
        Assert.Equal("Dublin, Ireland", p.Display);
        var far = new Place("Cork", 51.9, -8.47, "IE", "Ireland", 200000, 12.4);
        Assert.Equal("12 km from Cork, Ireland", far.Display);
    }

    [Fact]
    public void Imported_photo_gets_a_place_name()
    {
        var rec = new ImportService(new PhotoRepository(Samples.TempFile(".db"))).Analyze(Samples.Path_("phone_dublin.jpg"), "x");
        Assert.Equal("Dublin, Ireland", rec.Place);
        Assert.Equal("IE", rec.CountryCode);
    }
}

public class SourceTests
{
    [Theory]
    [InlineData("IMG-20240512-WA0003.jpg", true)]
    [InlineData("WhatsApp Image 2024-05-12 at 10.11.12.jpeg", true)]
    [InlineData("photo_2024-05-12_10-11-12.jpg", true)]
    [InlineData("received_1234567890.jpeg", true)]
    [InlineData("FB_IMG_1715500000000.jpg", true)]
    [InlineData("123456789_987654321_112233445_n.jpg", true)]
    [InlineData("signal-2024-05-12-101112.jpg", true)]
    [InlineData("PXL_20240512_101112345.jpg", false)]
    [InlineData("IMG_1234.JPG", false)]
    public void Messenger_names(string name, bool messenger)
    {
        Assert.Equal(messenger, SourceClassifier.MessengerName(name));
    }

    [Theory]
    [InlineData("download.jpg", true)]
    [InlineData("download (3).png", true)]
    [InlineData("images (1).jpeg", true)]
    [InlineData("pexels-photo-123.jpg", true)]
    [InlineData("holiday.jpg", false)]
    public void Download_names(string name, bool download)
    {
        Assert.Equal(download, SourceClassifier.DownloadName(name));
    }

    [Theory]
    [InlineData("phone_dublin.jpg", SourceKind.Camera)]
    [InlineData("screenshot.png", SourceKind.ScreenshotOrGraphic)]
    [InlineData("whatsapp_stripped.jpg", SourceKind.MessengerCopy)]
    public void Samples_are_labelled(string file, SourceKind kind)
    {
        var rec = Samples.ReadChecked(file);
        Assert.Equal(kind, SourceClassifier.Classify(rec));
    }
}

public class LocationHistoryTests
{
    private static string Write(string ext, string text)
    {
        var path = Samples.TempFile(ext);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    [Fact]
    public void Reads_gpx()
    {
        var f = LocationHistory.Read(Write(".gpx", """
            <?xml version="1.0"?>
            <gpx version="1.1" xmlns="http://www.topografix.com/GPX/1/1"><trk><trkseg>
              <trkpt lat="51.8979" lon="-8.4706"><time>2024-05-12T10:00:00Z</time></trkpt>
              <trkpt lat="51.9000" lon="-8.4800"><time>2024-05-12T10:10:00Z</time></trkpt>
            </trkseg></trk></gpx>
            """));
        Assert.Equal("GPX", f.Format);
        Assert.Equal(2, f.Points.Count);
        Assert.Equal(new DateTime(2024, 5, 12, 10, 0, 0, DateTimeKind.Utc), f.First);
    }

    [Fact]
    public void Reads_takeout_records_json()
    {
        var f = LocationHistory.Read(Write(".json", """
            {"locations":[{"latitudeE7":518979000,"longitudeE7":-84706000,"timestamp":"2024-05-12T10:00:00.000Z"},
                          {"latitudeE7":519000000,"longitudeE7":-84800000,"timestampMs":"1715508600000"}]}
            """));
        Assert.Equal(2, f.Points.Count);
        Assert.Equal(51.8979, f.Points[0].Latitude, 4);
        Assert.Equal(-8.48, f.Points[1].Longitude, 4);
    }

    [Fact]
    public void Reads_semantic_history()
    {
        var f = LocationHistory.Read(Write(".json", """
            {"timelineObjects":[
              {"placeVisit":{"location":{"latitudeE7":518979000,"longitudeE7":-84706000},
                "duration":{"startTimestamp":"2024-05-12T09:00:00Z","endTimestamp":"2024-05-12T09:45:00Z"}}},
              {"activitySegment":{"startLocation":{"latitudeE7":518979000,"longitudeE7":-84706000},
                "endLocation":{"latitudeE7":519500000,"longitudeE7":-84000000},
                "duration":{"startTimestamp":"2024-05-12T09:45:00Z","endTimestamp":"2024-05-12T10:05:00Z"}}}]}
            """));
        Assert.Equal("Google Semantic Location History", f.Format);
        Assert.Equal(3, f.Points.Count); // the 09:45 point appears twice and is kept once
    }

    [Fact]
    public void Reads_android_timeline_export()
    {
        var f = LocationHistory.Read(Write(".json", """
            {"semanticSegments":[
              {"startTime":"2024-05-12T11:00:00.000+01:00","endTime":"2024-05-12T12:00:00.000+01:00",
               "timelinePath":[{"point":"51.8979°, -8.4706°","time":"2024-05-12T11:05:00.000+01:00"}]},
              {"startTime":"2024-05-12T12:00:00.000+01:00","endTime":"2024-05-12T13:00:00.000+01:00",
               "visit":{"topCandidate":{"placeLocation":{"latLng":"51.9000°, -8.4800°"}}}}],
             "rawSignals":[{"position":{"LatLng":"51.8990°, -8.4750°","timestamp":"2024-05-12T11:30:00.000+01:00"}}]}
            """));
        Assert.Equal("Google Maps Timeline (Android export)", f.Format);
        Assert.Equal(4, f.Points.Count);
        Assert.Equal(new DateTime(2024, 5, 12, 10, 5, 0, DateTimeKind.Utc), f.First);
    }

    [Fact]
    public void Reads_ios_timeline_export()
    {
        var f = LocationHistory.Read(Write(".json", """
            [{"startTime":"2024-05-12T10:00:00Z","endTime":"2024-05-12T11:00:00Z",
              "timelinePath":[{"point":"geo:51.8979,-8.4706","durationMinutesOffsetFromStartTime":"0"},
                              {"point":"geo:51.9000,-8.4800","durationMinutesOffsetFromStartTime":"30"}]},
             {"startTime":"2024-05-12T11:00:00Z","endTime":"2024-05-12T12:00:00Z",
              "visit":{"topCandidate":{"placeLocation":"geo:51.9100,-8.4900"}}}]
            """));
        Assert.Equal("Google Maps Timeline (iOS export)", f.Format);
        Assert.Equal(4, f.Points.Count);
        Assert.Equal(new DateTime(2024, 5, 12, 10, 30, 0, DateTimeKind.Utc), f.Points[1].Utc);
    }

    [Fact]
    public void Unknown_json_is_a_clear_error()
    {
        var ex = Assert.Throws<FormatException>(() => LocationHistory.Read(Write(".json", """{"hello":1}""")));
        Assert.Contains("GPX", ex.Message);
    }

    [Theory]
    [InlineData("51.8968437°, -8.4706584°", 51.8968437, -8.4706584)]
    [InlineData("geo:51.89,-8.47", 51.89, -8.47)]
    [InlineData("-22.9, -43.17", -22.9, -43.17)]
    public void Parses_coordinate_text(string text, double lat, double lon)
    {
        Assert.True(LocationHistory.LatLng(text, out var a, out var b));
        Assert.Equal(lat, a, 6);
        Assert.Equal(lon, b, 6);
    }

    [Fact]
    public void Matches_photos_by_time_with_interpolation()
    {
        var track = new List<TrackPoint>
        {
            new(new DateTime(2024, 5, 12, 10, 0, 0, DateTimeKind.Utc), 51.0, -8.0),
            new(new DateTime(2024, 5, 12, 10, 10, 0, DateTimeKind.Utc), 51.01, -8.01),
        };
        var photos = new[]
        {
            new PhotoRecord { Id = 1, FileName = "a.jpg", TakenLocal = new DateTime(2024, 5, 12, 10, 5, 0), TimeZoneOffset = "+00:00" },
            new PhotoRecord { Id = 2, FileName = "b.jpg", TakenLocal = new DateTime(2024, 5, 12, 14, 0, 0), TimeZoneOffset = "+00:00" },
            new PhotoRecord { Id = 3, FileName = "c.jpg", TakenLocal = new DateTime(2024, 5, 12, 10, 5, 0), Latitude = 1, Longitude = 1 },
            // no time zone: read in the given zone (UTC+1 in summer for Dublin)
            new PhotoRecord { Id = 4, FileName = "d.jpg", TakenLocal = new DateTime(2024, 5, 12, 11, 12, 0) },
        };
        var zone = TimeZoneInfo.FindSystemTimeZoneById(OperatingSystem.IsWindows() ? "GMT Standard Time" : "Europe/Dublin");
        var m = LocationMatcher.Match(photos, track, TimeSpan.FromMinutes(30), zone);
        Assert.Equal(new long[] { 1, 4 }, m.Select(x => x.PhotoId).ToArray());
        Assert.Equal(51.005, m[0].Latitude, 6);
        Assert.True(m[0].Interpolated);
        Assert.Equal(85, m[0].ConfidencePercent);
        Assert.False(m[1].Interpolated); // 2 minutes after the last point
        Assert.Equal(95, m[1].ConfidencePercent);
    }
}

public class GpsStripperTests
{
    [Fact]
    public void Removes_location_but_keeps_the_picture_and_camera_data()
    {
        var original = File.ReadAllBytes(Samples.Path_("phone_dublin.jpg"));
        var r = GpsStripper.StripJpeg(original);
        Assert.True(r.HadExifGps);
        var path = Samples.TempFile(".jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, r.Bytes);

        var rec = new PhotoMetadataReader().Read(path);
        Assert.Null(rec.ReadError);
        Assert.False(rec.HasLocation);
        Assert.Equal("Pixel 8", rec.CameraModel);
        Assert.NotNull(rec.TakenLocal);

        // the compressed image data after the start-of-scan marker is byte for byte the same
        static int Sos(byte[] d)
        {
            for (var i = 2; i < d.Length - 1; i++)
            {
                if (d[i] == 0xFF && d[i + 1] == 0xDA) return i;
            }

            return -1;
        }

        Assert.Equal(original.AsSpan(Sos(original)).ToArray(), r.Bytes.AsSpan(Sos(r.Bytes)).ToArray());
    }

    [Fact]
    public void Photo_without_gps_is_unchanged_in_content()
    {
        var original = File.ReadAllBytes(Samples.Path_("camera_no_gps.jpg"));
        var r = GpsStripper.StripJpeg(original);
        Assert.False(r.HadExifGps);
        Assert.Equal(original.Length, r.Bytes.Length);
    }

    [Fact]
    public void Not_a_jpeg_is_refused()
    {
        Assert.Throws<FormatException>(() => GpsStripper.StripJpeg(new byte[] { 0x89, 0x50, 0x4E, 0x47 }));
    }
}

public class SimilarityTests
{
    [Fact]
    public void Difference_hash_and_distance()
    {
        var a = new byte[72];
        for (var i = 0; i < 72; i++) a[i] = (byte)(i % 9 * 20);
        var b = (byte[])a.Clone();
        b[0] = 255;
        Assert.Equal(0, Similarity.Distance(Similarity.DifferenceHash(a), Similarity.DifferenceHash(a)));
        Assert.Equal(1, Similarity.Distance(Similarity.DifferenceHash(a), Similarity.DifferenceHash(b)));
        Assert.Equal(64, Similarity.Distance(0, -1));
    }

    [Fact]
    public void Finds_copies_but_not_itself_or_identical_files()
    {
        var target = new PhotoRecord { Id = 1, Sha256 = "a", PerceptualHash = 0b1111 };
        var lib = new[]
        {
            target,
            new PhotoRecord { Id = 2, Sha256 = "b", PerceptualHash = 0b1110 },
            new PhotoRecord { Id = 3, Sha256 = "c", PerceptualHash = ~0L },
            new PhotoRecord { Id = 4, Sha256 = "d" },
        };
        var s = Similarity.FindFor(target, lib);
        Assert.Single(s);
        Assert.Equal(2, s[0].Photo.Id);
        Assert.Equal(98, s[0].Percent);
        Assert.Equal(1, Similarity.CountAll(lib)[1]);
    }
}

public class HelpAndSchemaTests
{
    [Fact]
    public void Every_check_has_help()
    {
        var rec = Samples.ReadChecked("phone_dublin.jpg");
        Assert.Equal(Samples.CheckCount, rec.Checks.Count);
        foreach (var c in rec.Checks)
        {
            Assert.False(string.IsNullOrWhiteSpace(CheckHelp.For(c.CheckId)), c.CheckId);
            Assert.DoesNotContain("\u2014", CheckHelp.For(c.CheckId));
        }
    }

    [Fact]
    public void Version_1_library_is_upgraded_and_keeps_photos()
    {
        var path = Samples.TempFile(".db");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (var c = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            c.Open();
            PhotoRepository.CreateV1(c);
            using var cmd = c.CreateCommand();
            cmd.CommandText = "INSERT INTO photos (sha256, file_path, file_name, file_size, imported_utc) VALUES ('s', 'C:\\a\\b.jpg', 'b.jpg', 1, '2024-01-01T00:00:00Z');";
            cmd.ExecuteNonQuery();
        }

        var repo = new PhotoRepository(path);
        var p = Assert.Single(repo.GetAll());
        Assert.Equal(SourceKind.Unknown, p.Source);
        Assert.Null(p.PerceptualHash);
        repo.UpdateHashAndSource(p.Id, 42, SourceKind.Camera);
        Assert.Equal(42, repo.GetAll()[0].PerceptualHash);
    }

    [Fact]
    public async Task Removed_photos_can_be_restored_with_checks_and_metadata()
    {
        var repo = new PhotoRepository(Samples.TempFile(".db"));
        await new ImportService(repo).ImportAsync(new[] { Samples.Path_("phone_dublin.jpg"), Samples.Path_("screenshot.png") });
        var all = repo.GetAll();
        foreach (var p in all)
        {
            p.RawTags = repo.GetRawTags(p.Id);
        }

        var tags = all.Sum(p => p.RawTags.Count);
        repo.Remove(all.Select(p => p.Id));
        Assert.Equal(0, repo.Count());
        repo.Restore(all);
        var back = repo.GetAll();
        Assert.Equal(all.Select(p => p.Id).Order(), back.Select(p => p.Id).Order());
        Assert.All(back, p => Assert.Equal(Samples.CheckCount, p.Checks.Count));
        Assert.Equal(tags, back.Sum(p => repo.GetRawTags(p.Id).Count));
    }

    [Fact]
    public async Task Hand_placed_location_survives_a_recheck()
    {
        var repo = new PhotoRepository(Samples.TempFile(".db"));
        var svc = new ImportService(repo);
        await svc.ImportAsync(new[] { Samples.Path_("camera_no_gps.jpg") });
        var p = repo.GetAll()[0];
        repo.UpdateLocation(p.Id, 51.8979, -8.4706, LocationSource.Manual, "Cork, Ireland", "IE");
        await svc.RecheckAsync(repo.GetAll());
        var after = repo.GetAll()[0];
        Assert.Equal(LocationSource.Manual, after.LocationSource);
        Assert.Equal(51.8979, after.Latitude!.Value, 4);
        Assert.Equal("Cork, Ireland", after.Place);
    }
}
