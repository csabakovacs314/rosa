using System.Globalization;
using Microsoft.Data.Sqlite;
using Rosa.Core.Models;

namespace Rosa.Core.Storage;

/// <summary>SQLite library. One file, works the same on Windows and Android.</summary>
public sealed partial class PhotoRepository
{
    private const int SchemaVersion = 9;
    private const string IsoLocal = "yyyy-MM-dd'T'HH:mm:ss";
    private const string IsoUtc = "yyyy-MM-dd'T'HH:mm:ss'Z'";

    private readonly string _connectionString;

    public PhotoRepository(string databasePath)
    {
        DatabasePath = Path.GetFullPath(databasePath);
        var dir = Path.GetDirectoryName(DatabasePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = true,
        }.ToString();
        Migrate();
    }

    public string DatabasePath { get; }

    private SqliteConnection Open()
    {
        var c = new SqliteConnection(_connectionString);
        c.Open();
        using var pragma = c.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON; PRAGMA journal_mode = WAL;";
        pragma.ExecuteNonQuery();
        return c;
    }

    private void Migrate()
    {
        using var c = Open();
        using var get = c.CreateCommand();
        get.CommandText = "PRAGMA user_version;";
        var version = Convert.ToInt32(get.ExecuteScalar(), CultureInfo.InvariantCulture);
        if (version >= SchemaVersion)
        {
            return;
        }

        if (version < 1)
        {
            CreateV1(c);
        }

        if (version < 2)
        {
            // 0.5.0: perceptual hash (similar photos) and where the file came from
            using var tx2 = c.BeginTransaction();
            using var alter = c.CreateCommand();
            alter.Transaction = tx2;
            alter.CommandText = """
                ALTER TABLE photos ADD COLUMN phash INTEGER;
                ALTER TABLE photos ADD COLUMN source_kind INTEGER NOT NULL DEFAULT 4;
                CREATE INDEX IF NOT EXISTS ix_photos_folder ON photos(file_path);
                PRAGMA user_version = 2;
                """;
            alter.ExecuteNonQuery();
            tx2.Commit();
        }

        if (version < 3)
        {
            MigrateV3(c);
        }

        if (version < 4)
        {
            MigrateV4(c);
        }

        if (version < 5)
        {
            MigrateV5(c);
        }

        if (version < 6)
        {
            MigrateV6(c);
        }

        if (version < 7)
        {
            MigrateV7(c);
        }

        if (version < 8)
        {
            MigrateV8(c);
        }

        if (version < 9)
        {
            MigrateV9(c);
        }
    }

    internal static void CreateV1(SqliteConnection c)
    {
        using var tx = c.BeginTransaction();
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS photos (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                sha256 TEXT NOT NULL UNIQUE,
                file_path TEXT NOT NULL,
                file_name TEXT NOT NULL,
                file_size INTEGER NOT NULL,
                mime_type TEXT, file_type TEXT, width INTEGER, height INTEGER, read_error TEXT,
                taken_local TEXT, tz_offset TEXT, modified_local TEXT,
                camera_make TEXT, camera_model TEXT, lens_model TEXT, software TEXT, creator_tool TEXT,
                lat REAL, lon REAL, altitude_m REAL, accuracy_m REAL, direction_deg REAL, gps_time_utc TEXT,
                location_source INTEGER NOT NULL DEFAULT 0, place TEXT, country_code TEXT,
                verdict INTEGER NOT NULL DEFAULT 0, fail_count INTEGER NOT NULL DEFAULT 0,
                warn_count INTEGER NOT NULL DEFAULT 0, engine_version TEXT, checked_utc TEXT,
                imported_utc TEXT NOT NULL, reviewed INTEGER NOT NULL DEFAULT 0, notes TEXT
            );
            CREATE INDEX IF NOT EXISTS ix_photos_taken ON photos(taken_local);
            CREATE INDEX IF NOT EXISTS ix_photos_latlon ON photos(lat, lon);
            CREATE TABLE IF NOT EXISTS checks (
                photo_id INTEGER NOT NULL REFERENCES photos(id) ON DELETE CASCADE,
                check_id TEXT NOT NULL, name TEXT NOT NULL, result INTEGER NOT NULL, detail TEXT NOT NULL,
                PRIMARY KEY (photo_id, check_id)
            );
            CREATE TABLE IF NOT EXISTS metadata (
                photo_id INTEGER NOT NULL REFERENCES photos(id) ON DELETE CASCADE,
                grp TEXT NOT NULL, tag TEXT NOT NULL, value TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_metadata_photo ON metadata(photo_id);
            CREATE TABLE IF NOT EXISTS imports (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                started_utc TEXT NOT NULL, finished_utc TEXT, source TEXT NOT NULL,
                found INTEGER NOT NULL DEFAULT 0, added INTEGER NOT NULL DEFAULT 0,
                duplicates INTEGER NOT NULL DEFAULT 0, failed INTEGER NOT NULL DEFAULT 0, cancelled INTEGER NOT NULL DEFAULT 0
            );
            PRAGMA user_version = 1;
            """;
        cmd.ExecuteNonQuery();
        tx.Commit();
    }

    public bool ExistsBySha(string sha256)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM photos WHERE sha256 = $s LIMIT 1;";
        cmd.Parameters.AddWithValue("$s", sha256);
        return cmd.ExecuteScalar() != null;
    }

    public long Insert(PhotoRecord p)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO photos (sha256, file_path, file_name, file_size, mime_type, file_type, width, height, read_error,
                    taken_local, tz_offset, modified_local, camera_make, camera_model, lens_model, software, creator_tool,
                    lat, lon, altitude_m, accuracy_m, direction_deg, gps_time_utc, location_source, place, country_code,
                    verdict, fail_count, warn_count, engine_version, checked_utc, imported_utc, reviewed, notes, phash, source_kind)
                VALUES ($sha, $path, $name, $size, $mime, $ftype, $w, $h, $err,
                    $taken, $tz, $mod, $make, $model, $lens, $sw, $tool,
                    $lat, $lon, $alt, $acc, $dir, $gps, $src, $place, $cc,
                    $verdict, $fails, $warns, $engine, $checked, $imported, $reviewed, $notes, $phash, $skind);
                SELECT last_insert_rowid();
                """;
            AddPhotoParameters(cmd, p);
            p.Id = (long)cmd.ExecuteScalar()!;
        }

        WriteChecks(c, tx, p);
        WriteRawTags(c, tx, p);
        tx.Commit();
        return p.Id;
    }

    /// <summary>Replaces everything known about a photo (after its checks ran again). Keeps its id.</summary>
    public void Update(PhotoRecord p)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                UPDATE photos SET sha256 = $sha, file_path = $path, file_name = $name, file_size = $size, mime_type = $mime,
                    file_type = $ftype, width = $w, height = $h, read_error = $err, taken_local = $taken, tz_offset = $tz,
                    modified_local = $mod, camera_make = $make, camera_model = $model, lens_model = $lens, software = $sw,
                    creator_tool = $tool, lat = $lat, lon = $lon, altitude_m = $alt, accuracy_m = $acc, direction_deg = $dir,
                    gps_time_utc = $gps, location_source = $src, place = $place, country_code = $cc, verdict = $verdict,
                    fail_count = $fails, warn_count = $warns, engine_version = $engine, checked_utc = $checked,
                    imported_utc = $imported, reviewed = $reviewed, notes = $notes, phash = $phash, source_kind = $skind
                WHERE id = $id;
                """;
            AddPhotoParameters(cmd, p);
            cmd.Parameters.AddWithValue("$id", p.Id);
            if (cmd.ExecuteNonQuery() != 1)
            {
                throw new InvalidOperationException($"Photo {p.Id} is not in the library.");
            }
        }

        using (var del = c.CreateCommand())
        {
            del.Transaction = tx;
            del.CommandText = "DELETE FROM metadata WHERE photo_id = $id;";
            del.Parameters.AddWithValue("$id", p.Id);
            del.ExecuteNonQuery();
        }

        WriteChecks(c, tx, p);
        WriteRawTags(c, tx, p);
        tx.Commit();
    }

    private static void AddPhotoParameters(SqliteCommand cmd, PhotoRecord p)
    {
        cmd.Parameters.AddWithValue("$sha", p.Sha256);
        cmd.Parameters.AddWithValue("$path", p.FilePath);
        cmd.Parameters.AddWithValue("$name", p.FileName);
        cmd.Parameters.AddWithValue("$size", p.FileSize);
        cmd.Parameters.AddWithValue("$mime", Db(p.MimeType));
        cmd.Parameters.AddWithValue("$ftype", Db(p.FileType));
        cmd.Parameters.AddWithValue("$w", Db(p.Width));
        cmd.Parameters.AddWithValue("$h", Db(p.Height));
        cmd.Parameters.AddWithValue("$err", Db(p.ReadError));
        cmd.Parameters.AddWithValue("$taken", Db(p.TakenLocal?.ToString(IsoLocal, CultureInfo.InvariantCulture)));
        cmd.Parameters.AddWithValue("$tz", Db(p.TimeZoneOffset));
        cmd.Parameters.AddWithValue("$mod", Db(p.ModifiedLocal?.ToString(IsoLocal, CultureInfo.InvariantCulture)));
        cmd.Parameters.AddWithValue("$make", Db(p.CameraMake));
        cmd.Parameters.AddWithValue("$model", Db(p.CameraModel));
        cmd.Parameters.AddWithValue("$lens", Db(p.LensModel));
        cmd.Parameters.AddWithValue("$sw", Db(p.Software));
        cmd.Parameters.AddWithValue("$tool", Db(p.CreatorTool));
        cmd.Parameters.AddWithValue("$lat", Db(p.Latitude));
        cmd.Parameters.AddWithValue("$lon", Db(p.Longitude));
        cmd.Parameters.AddWithValue("$alt", Db(p.AltitudeM));
        cmd.Parameters.AddWithValue("$acc", Db(p.AccuracyM));
        cmd.Parameters.AddWithValue("$dir", Db(p.DirectionDeg));
        cmd.Parameters.AddWithValue("$gps", Db(p.GpsTimeUtc?.ToString(IsoUtc, CultureInfo.InvariantCulture)));
        cmd.Parameters.AddWithValue("$src", (int)p.LocationSource);
        cmd.Parameters.AddWithValue("$place", Db(p.Place));
        cmd.Parameters.AddWithValue("$cc", Db(p.CountryCode));
        cmd.Parameters.AddWithValue("$verdict", (int)p.Verdict);
        cmd.Parameters.AddWithValue("$fails", p.FailCount);
        cmd.Parameters.AddWithValue("$warns", p.WarnCount);
        cmd.Parameters.AddWithValue("$engine", Db(p.EngineVersion));
        cmd.Parameters.AddWithValue("$checked", Db(p.CheckedUtc?.ToString(IsoUtc, CultureInfo.InvariantCulture)));
        cmd.Parameters.AddWithValue("$imported", p.ImportedUtc.ToString(IsoUtc, CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$reviewed", p.Reviewed ? 1 : 0);
        cmd.Parameters.AddWithValue("$notes", Db(p.Notes));
        cmd.Parameters.AddWithValue("$phash", Db(p.PerceptualHash));
        cmd.Parameters.AddWithValue("$skind", (int)p.Source);
    }

    private static void WriteChecks(SqliteConnection c, SqliteTransaction tx, PhotoRecord p)
    {
        using var del = c.CreateCommand();
        del.Transaction = tx;
        del.CommandText = "DELETE FROM checks WHERE photo_id = $id;";
        del.Parameters.AddWithValue("$id", p.Id);
        del.ExecuteNonQuery();

        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO checks (photo_id, check_id, name, result, detail) VALUES ($id, $cid, $n, $r, $d);";
        var pid = cmd.Parameters.Add("$id", SqliteType.Integer);
        var cid = cmd.Parameters.Add("$cid", SqliteType.Text);
        var n = cmd.Parameters.Add("$n", SqliteType.Text);
        var r = cmd.Parameters.Add("$r", SqliteType.Integer);
        var d = cmd.Parameters.Add("$d", SqliteType.Text);
        foreach (var ch in p.Checks)
        {
            pid.Value = p.Id;
            cid.Value = ch.CheckId;
            n.Value = ch.Name;
            r.Value = (int)ch.Result;
            d.Value = ch.Detail;
            cmd.ExecuteNonQuery();
        }
    }

    private static void WriteRawTags(SqliteConnection c, SqliteTransaction tx, PhotoRecord p)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO metadata (photo_id, grp, tag, value) VALUES ($id, $g, $t, $v);";
        var pid = cmd.Parameters.Add("$id", SqliteType.Integer);
        var g = cmd.Parameters.Add("$g", SqliteType.Text);
        var t = cmd.Parameters.Add("$t", SqliteType.Text);
        var v = cmd.Parameters.Add("$v", SqliteType.Text);
        foreach (var tag in p.RawTags)
        {
            pid.Value = p.Id;
            g.Value = tag.Group;
            t.Value = tag.Tag;
            v.Value = tag.Value;
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>All photos with their checks (raw tags are loaded separately).</summary>
    public List<PhotoRecord> GetAll()
    {
        using var c = Open();
        var list = new List<PhotoRecord>();
        var byId = new Dictionary<long, PhotoRecord>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT * FROM photos ORDER BY COALESCE(taken_local, imported_utc) DESC, id DESC;";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var p = ReadPhoto(r);
                list.Add(p);
                byId[p.Id] = p;
            }
        }

        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT photo_id, check_id, name, result, detail FROM checks ORDER BY photo_id, check_id;";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (byId.TryGetValue(r.GetInt64(0), out var p))
                {
                    p.Checks.Add(new CheckOutcome(r.GetString(1), r.GetString(2), (CheckResult)r.GetInt32(3), r.GetString(4)));
                }
            }
        }

        LoadExtras(c, byId);
        return list;
    }

    public List<RawTag> GetRawTags(long photoId)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT grp, tag, value FROM metadata WHERE photo_id = $id ORDER BY rowid;";
        cmd.Parameters.AddWithValue("$id", photoId);
        using var r = cmd.ExecuteReader();
        var list = new List<RawTag>();
        while (r.Read())
        {
            list.Add(new RawTag(r.GetString(0), r.GetString(1), r.GetString(2)));
        }

        return list;
    }

    public int Count()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM photos;";
        return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    public void SetReviewed(long photoId, bool reviewed)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE photos SET reviewed = $r WHERE id = $id;";
        cmd.Parameters.AddWithValue("$r", reviewed ? 1 : 0);
        cmd.Parameters.AddWithValue("$id", photoId);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Removes photos from the library only. Files on disk are never touched.</summary>
    public int Remove(IEnumerable<long> photoIds)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "DELETE FROM photos WHERE id = $id;";
        var p = cmd.Parameters.Add("$id", SqliteType.Integer);
        var n = 0;
        foreach (var id in photoIds)
        {
            p.Value = id;
            n += cmd.ExecuteNonQuery();
        }

        tx.Commit();
        return n;
    }

    /// <summary>Puts removed photos back with their old ids, checks and metadata (undo of Remove).</summary>
    public void Restore(IEnumerable<PhotoRecord> photos)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        foreach (var p in photos)
        {
            using (var cmd = c.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT OR IGNORE INTO photos (id, sha256, file_path, file_name, file_size, mime_type, file_type, width, height, read_error,
                        taken_local, tz_offset, modified_local, camera_make, camera_model, lens_model, software, creator_tool,
                        lat, lon, altitude_m, accuracy_m, direction_deg, gps_time_utc, location_source, place, country_code,
                        verdict, fail_count, warn_count, engine_version, checked_utc, imported_utc, reviewed, notes, phash, source_kind)
                    VALUES ($id, $sha, $path, $name, $size, $mime, $ftype, $w, $h, $err,
                        $taken, $tz, $mod, $make, $model, $lens, $sw, $tool,
                        $lat, $lon, $alt, $acc, $dir, $gps, $src, $place, $cc,
                        $verdict, $fails, $warns, $engine, $checked, $imported, $reviewed, $notes, $phash, $skind);
                    """;
                AddPhotoParameters(cmd, p);
                cmd.Parameters.AddWithValue("$id", p.Id);
                if (cmd.ExecuteNonQuery() == 0)
                {
                    continue; // the same file was added again meanwhile
                }
            }

            WriteChecks(c, tx, p);
            WriteRawTags(c, tx, p);
            WriteExtras(c, tx, p);
        }

        tx.Commit();
    }

    /// <summary>Sets or clears a photo's position (placed by hand or from a location history) and its place name.</summary>
    public void UpdateLocation(long photoId, double? lat, double? lon, LocationSource source, string? place, string? countryCode, double? accuracyM = null)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            UPDATE photos SET lat = $lat, lon = $lon, location_source = $src, place = $place, country_code = $cc, accuracy_m = $acc,
                altitude_m = CASE WHEN $lat IS NULL THEN NULL ELSE altitude_m END,
                direction_deg = CASE WHEN $lat IS NULL THEN NULL ELSE direction_deg END
            WHERE id = $id;
            """;
        cmd.Parameters.AddWithValue("$lat", Db(lat));
        cmd.Parameters.AddWithValue("$lon", Db(lon));
        cmd.Parameters.AddWithValue("$src", (int)source);
        cmd.Parameters.AddWithValue("$place", Db(place));
        cmd.Parameters.AddWithValue("$cc", Db(countryCode));
        cmd.Parameters.AddWithValue("$acc", Db(accuracyM));
        cmd.Parameters.AddWithValue("$id", photoId);
        cmd.ExecuteNonQuery();
    }

    public void UpdatePlace(long photoId, string? place, string? countryCode)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE photos SET place = $place, country_code = $cc WHERE id = $id;";
        cmd.Parameters.AddWithValue("$place", Db(place));
        cmd.Parameters.AddWithValue("$cc", Db(countryCode));
        cmd.Parameters.AddWithValue("$id", photoId);
        cmd.ExecuteNonQuery();
    }

    public void UpdateHashAndSource(long photoId, long? phash, SourceKind source)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE photos SET phash = $h, source_kind = $k WHERE id = $id;";
        cmd.Parameters.AddWithValue("$h", Db(phash));
        cmd.Parameters.AddWithValue("$k", (int)source);
        cmd.Parameters.AddWithValue("$id", photoId);
        cmd.ExecuteNonQuery();
    }

    public long StartImport(string source)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO imports (started_utc, source) VALUES ($s, $src); SELECT last_insert_rowid();";
        cmd.Parameters.AddWithValue("$s", DateTime.UtcNow.ToString(IsoUtc, CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$src", source);
        return (long)cmd.ExecuteScalar()!;
    }

    public void FinishImport(long importId, int found, int added, int duplicates, int failed, bool cancelled)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            UPDATE imports SET finished_utc = $f, found = $found, added = $added, duplicates = $dup,
                failed = $failed, cancelled = $c WHERE id = $id;
            """;
        cmd.Parameters.AddWithValue("$f", DateTime.UtcNow.ToString(IsoUtc, CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$found", found);
        cmd.Parameters.AddWithValue("$added", added);
        cmd.Parameters.AddWithValue("$dup", duplicates);
        cmd.Parameters.AddWithValue("$failed", failed);
        cmd.Parameters.AddWithValue("$c", cancelled ? 1 : 0);
        cmd.Parameters.AddWithValue("$id", importId);
        cmd.ExecuteNonQuery();
    }

    private static PhotoRecord ReadPhoto(SqliteDataReader r)
    {
        int O(string name) => r.GetOrdinal(name);
        string? S(string name) => r.IsDBNull(O(name)) ? null : r.GetString(O(name));
        double? D(string name) => r.IsDBNull(O(name)) ? null : r.GetDouble(O(name));
        int? I(string name) => r.IsDBNull(O(name)) ? null : r.GetInt32(O(name));
        DateTime? L(string name) => S(name) is { } s
            ? DateTime.SpecifyKind(DateTime.ParseExact(s, IsoLocal, CultureInfo.InvariantCulture), DateTimeKind.Unspecified)
            : null;
        DateTime? U(string name) => S(name) is { } s
            ? DateTime.SpecifyKind(DateTime.ParseExact(s, IsoUtc, CultureInfo.InvariantCulture), DateTimeKind.Utc)
            : null;

        return new PhotoRecord
        {
            Id = r.GetInt64(O("id")),
            Sha256 = r.GetString(O("sha256")),
            FilePath = r.GetString(O("file_path")),
            FileName = r.GetString(O("file_name")),
            FileSize = r.GetInt64(O("file_size")),
            MimeType = S("mime_type"),
            FileType = S("file_type"),
            Width = I("width"),
            Height = I("height"),
            ReadError = S("read_error"),
            TakenLocal = L("taken_local"),
            TimeZoneOffset = S("tz_offset"),
            ModifiedLocal = L("modified_local"),
            CameraMake = S("camera_make"),
            CameraModel = S("camera_model"),
            LensModel = S("lens_model"),
            Software = S("software"),
            CreatorTool = S("creator_tool"),
            Latitude = D("lat"),
            Longitude = D("lon"),
            AltitudeM = D("altitude_m"),
            AccuracyM = D("accuracy_m"),
            DirectionDeg = D("direction_deg"),
            GpsTimeUtc = U("gps_time_utc"),
            LocationSource = (LocationSource)r.GetInt32(O("location_source")),
            Place = S("place"),
            CountryCode = S("country_code"),
            Verdict = (Verdict)r.GetInt32(O("verdict")),
            FailCount = r.GetInt32(O("fail_count")),
            WarnCount = r.GetInt32(O("warn_count")),
            EngineVersion = S("engine_version"),
            CheckedUtc = U("checked_utc"),
            ImportedUtc = U("imported_utc") ?? DateTime.UtcNow,
            Reviewed = r.GetInt32(O("reviewed")) != 0,
            Notes = S("notes"),
            PerceptualHash = r.IsDBNull(O("phash")) ? null : r.GetInt64(O("phash")),
            Source = (SourceKind)r.GetInt32(O("source_kind")),
        };
    }

    private static object Db(object? value) => value ?? DBNull.Value;
}
