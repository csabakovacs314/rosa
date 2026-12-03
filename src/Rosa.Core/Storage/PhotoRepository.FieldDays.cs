using System.Globalization;
using Microsoft.Data.Sqlite;
using Rosa.Core.Field;

namespace Rosa.Core.Storage;

/// <summary>
/// Schema 8 (0.15.0): saved field days (their source, filter and folder), which photos belong to each and to which
/// plant, what was decided per plant, and on study records the qualifier (cf.) and how the name was found.
/// </summary>
public sealed partial class PhotoRepository
{
    private static void MigrateV8(SqliteConnection c)
    {
        using var tx = c.BeginTransaction();
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT name FROM pragma_table_info('study_records');";
        var cols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                cols.Add(r.GetString(0));
            }
        }

        cmd.CommandText = (cols.Contains("qualifier") ? "" : "ALTER TABLE study_records ADD COLUMN qualifier TEXT;") +
                          (cols.Contains("id_remarks") ? "" : "ALTER TABLE study_records ADD COLUMN id_remarks TEXT;") + """

            CREATE TABLE IF NOT EXISTS field_days (
                id INTEGER PRIMARY KEY,
                name TEXT NOT NULL,
                created_utc TEXT NOT NULL,
                source_kind INTEGER NOT NULL,
                source_path TEXT NOT NULL,
                source_label TEXT NOT NULL,
                folder TEXT NOT NULL,
                date_from TEXT, date_to TEXT,
                area_lat REAL, area_lon REAL, area_radius_m REAL, area_label TEXT,
                recorder TEXT, notes TEXT,
                last_scan_utc TEXT,
                nearby_json TEXT, nearby_utc TEXT);
            CREATE TABLE IF NOT EXISTS field_photos (
                day_id INTEGER NOT NULL REFERENCES field_days(id) ON DELETE CASCADE,
                photo_id INTEGER NOT NULL REFERENCES photos(id) ON DELETE CASCADE,
                plant INTEGER NOT NULL,
                organ TEXT,
                PRIMARY KEY (day_id, photo_id));
            CREATE TABLE IF NOT EXISTS field_plants (
                day_id INTEGER NOT NULL REFERENCES field_days(id) ON DELETE CASCADE,
                plant INTEGER NOT NULL,
                species TEXT,
                uncertain INTEGER NOT NULL DEFAULT 0,
                skipped INTEGER NOT NULL DEFAULT 0,
                how TEXT,
                study_id INTEGER,
                PRIMARY KEY (day_id, plant));
            PRAGMA user_version = 8;
            """;
        cmd.ExecuteNonQuery();
        tx.Commit();
    }

    /// <summary>
    /// Schema 9 (0.16.6): photos removed from a field day by hand, by SHA-256 (or "file:" and the path when there is none),
    /// so Check for new photos does not bring them back.
    /// </summary>
    private static void MigrateV9(SqliteConnection c)
    {
        using var tx = c.BeginTransaction();
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS field_left_out (
                day_id INTEGER NOT NULL REFERENCES field_days(id) ON DELETE CASCADE,
                key TEXT NOT NULL,
                PRIMARY KEY (day_id, key));
            PRAGMA user_version = 9;
            """;
        cmd.ExecuteNonQuery();
        tx.Commit();
    }

    /// <summary>Photos added again by hand are no longer left out.</summary>
    public void ForgetFieldLeftOut(long dayId, IEnumerable<string> keys)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        foreach (var k in keys)
        {
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM field_left_out WHERE day_id = $d AND key = $k";
            cmd.Parameters.AddWithValue("$d", dayId);
            cmd.Parameters.AddWithValue("$k", k);
            cmd.ExecuteNonQuery();
        }

        tx.Commit();
    }

    /// <summary>The key a photo is left out by: its SHA-256, else its full path.</summary>
    public static string LeftOutKey(string? sha256, string filePath) =>
        sha256 is { Length: > 0 } s ? s.ToLowerInvariant() : "file:" + Path.GetFullPath(filePath).ToLowerInvariant();

    public HashSet<string> GetFieldLeftOut(long dayId)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT key FROM field_left_out WHERE day_id = $id";
        cmd.Parameters.AddWithValue("$id", dayId);
        using var r = cmd.ExecuteReader();
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (r.Read())
        {
            set.Add(r.GetString(0));
        }

        return set;
    }

    /// <summary>
    /// Takes photos out of a field day: their rows go, the keys are remembered, and plants left without photos are deleted.
    /// The photos themselves are not touched here.
    /// </summary>
    public void RemoveFieldPhotos(long dayId, IReadOnlyCollection<(long PhotoId, string Key)> photos)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        foreach (var (id, key) in photos)
        {
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM field_photos WHERE day_id = $d AND photo_id = $p; INSERT OR IGNORE INTO field_left_out(day_id, key) VALUES ($d, $k);";
            cmd.Parameters.AddWithValue("$d", dayId);
            cmd.Parameters.AddWithValue("$p", id);
            cmd.Parameters.AddWithValue("$k", key);
            cmd.ExecuteNonQuery();
        }

        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM field_plants WHERE day_id = $d AND plant NOT IN (SELECT plant FROM field_photos WHERE day_id = $d);";
            cmd.Parameters.AddWithValue("$d", dayId);
            cmd.ExecuteNonQuery();
        }

        tx.Commit();
    }

    private static string? DateText(DateOnly? d) => d?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static DateOnly? ReadDate(SqliteDataReader r, int i) =>
        r.IsDBNull(i) ? null : DateOnly.ParseExact(r.GetString(i), "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static DateTime? ReadUtc(SqliteDataReader r, int i) =>
        r.IsDBNull(i) ? null : DateTime.Parse(r.GetString(i), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);

    private static double? ReadReal(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetDouble(i);

    private static string? ReadText(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);

    private const string FieldDayCols = "id, name, created_utc, source_kind, source_path, source_label, folder, date_from, date_to, " +
                                        "area_lat, area_lon, area_radius_m, area_label, recorder, notes, last_scan_utc, nearby_json, nearby_utc";

    private static FieldDay ReadFieldDay(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0),
        Name = r.GetString(1),
        CreatedUtc = ReadUtc(r, 2) ?? DateTime.UtcNow,
        SourceKind = (FieldSourceKind)Math.Clamp(r.GetInt32(3), 0, 2),
        SourcePath = r.GetString(4),
        SourceLabel = r.GetString(5),
        Folder = r.GetString(6),
        From = ReadDate(r, 7),
        To = ReadDate(r, 8),
        AreaLat = ReadReal(r, 9),
        AreaLon = ReadReal(r, 10),
        AreaRadiusM = ReadReal(r, 11),
        AreaLabel = ReadText(r, 12),
        Recorder = ReadText(r, 13),
        Notes = ReadText(r, 14),
        LastScanUtc = ReadUtc(r, 15),
        Nearby = FieldDay.ReadNearby(ReadText(r, 16)),
        NearbyUtc = ReadUtc(r, 17),
    };

    /// <summary>The saved field days, newest work first.</summary>
    public List<FieldDay> GetFieldDays()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT {FieldDayCols} FROM field_days ORDER BY COALESCE(date_to, date_from, substr(created_utc, 1, 10)) DESC, id DESC";
        using var r = cmd.ExecuteReader();
        var list = new List<FieldDay>();
        while (r.Read())
        {
            list.Add(ReadFieldDay(r));
        }

        return list;
    }

    public FieldDay? GetFieldDay(long id)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT {FieldDayCols} FROM field_days WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id);
        using var r = cmd.ExecuteReader();
        return r.Read() ? ReadFieldDay(r) : null;
    }

    public void SaveFieldDay(FieldDay d)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = d.Id == 0
            ? """
              INSERT INTO field_days(name, created_utc, source_kind, source_path, source_label, folder, date_from, date_to,
                  area_lat, area_lon, area_radius_m, area_label, recorder, notes, last_scan_utc, nearby_json, nearby_utc)
              VALUES ($n, $c, $k, $sp, $sl, $f, $df, $dt, $la, $lo, $ra, $al, $rec, $no, $ls, $nj, $nu); SELECT last_insert_rowid();
              """
            : """
              UPDATE field_days SET name = $n, source_kind = $k, source_path = $sp, source_label = $sl, folder = $f, date_from = $df,
                  date_to = $dt, area_lat = $la, area_lon = $lo, area_radius_m = $ra, area_label = $al, recorder = $rec, notes = $no,
                  last_scan_utc = $ls, nearby_json = $nj, nearby_utc = $nu WHERE id = $id; SELECT $id;
              """;
        static object V(object? o) => o ?? DBNull.Value;
        cmd.Parameters.AddWithValue("$id", d.Id);
        cmd.Parameters.AddWithValue("$n", d.Name);
        cmd.Parameters.AddWithValue("$c", d.CreatedUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$k", (int)d.SourceKind);
        cmd.Parameters.AddWithValue("$sp", d.SourcePath);
        cmd.Parameters.AddWithValue("$sl", d.SourceLabel);
        cmd.Parameters.AddWithValue("$f", d.Folder);
        cmd.Parameters.AddWithValue("$df", V(DateText(d.From)));
        cmd.Parameters.AddWithValue("$dt", V(DateText(d.To)));
        cmd.Parameters.AddWithValue("$la", V(d.AreaLat));
        cmd.Parameters.AddWithValue("$lo", V(d.AreaLon));
        cmd.Parameters.AddWithValue("$ra", V(d.AreaRadiusM));
        cmd.Parameters.AddWithValue("$al", V(d.AreaLabel));
        cmd.Parameters.AddWithValue("$rec", V(d.Recorder));
        cmd.Parameters.AddWithValue("$no", V(d.Notes));
        cmd.Parameters.AddWithValue("$ls", V(d.LastScanUtc?.ToString("O", CultureInfo.InvariantCulture)));
        cmd.Parameters.AddWithValue("$nj", d.Nearby.Count > 0 ? d.NearbyJson() : DBNull.Value);
        cmd.Parameters.AddWithValue("$nu", V(d.NearbyUtc?.ToString("O", CultureInfo.InvariantCulture)));
        d.Id = Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    /// <summary>Forgets a field day. The photos stay in the library and the copies stay in their folder.</summary>
    public void DeleteFieldDay(long id)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM field_photos WHERE day_id = $id; DELETE FROM field_plants WHERE day_id = $id; DELETE FROM field_left_out WHERE day_id = $id; DELETE FROM field_days WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    public List<FieldPhoto> GetFieldPhotos(long dayId)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT photo_id, plant, organ FROM field_photos WHERE day_id = $id ORDER BY plant, photo_id";
        cmd.Parameters.AddWithValue("$id", dayId);
        using var r = cmd.ExecuteReader();
        var list = new List<FieldPhoto>();
        while (r.Read())
        {
            list.Add(new FieldPhoto(r.GetInt64(0), r.GetInt32(1), ReadText(r, 2)));
        }

        return list;
    }

    /// <summary>Adds or updates photos of a field day (their plant and organ).</summary>
    public void SaveFieldPhotos(long dayId, IEnumerable<FieldPhoto> photos)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        foreach (var p in photos)
        {
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO field_photos(day_id, photo_id, plant, organ) VALUES ($d, $p, $pl, $o) " +
                              "ON CONFLICT(day_id, photo_id) DO UPDATE SET plant = excluded.plant, organ = excluded.organ";
            cmd.Parameters.AddWithValue("$d", dayId);
            cmd.Parameters.AddWithValue("$p", p.PhotoId);
            cmd.Parameters.AddWithValue("$pl", p.Plant);
            cmd.Parameters.AddWithValue("$o", (object?)p.Organ ?? DBNull.Value);
            cmd.ExecuteNonQuery();
        }

        tx.Commit();
    }

    public List<FieldPlant> GetFieldPlants(long dayId)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT plant, species, uncertain, skipped, how, study_id FROM field_plants WHERE day_id = $id ORDER BY plant";
        cmd.Parameters.AddWithValue("$id", dayId);
        using var r = cmd.ExecuteReader();
        var list = new List<FieldPlant>();
        while (r.Read())
        {
            list.Add(new FieldPlant
            {
                Plant = r.GetInt32(0),
                Species = ReadText(r, 1),
                Uncertain = r.GetInt32(2) != 0,
                Skipped = r.GetInt32(3) != 0,
                How = ReadText(r, 4),
                StudyId = r.IsDBNull(5) ? null : r.GetInt64(5),
            });
        }

        return list;
    }

    public void SaveFieldPlants(long dayId, IEnumerable<FieldPlant> plants)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        foreach (var p in plants)
        {
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO field_plants(day_id, plant, species, uncertain, skipped, how, study_id) VALUES ($d, $p, $s, $u, $sk, $h, $st) " +
                              "ON CONFLICT(day_id, plant) DO UPDATE SET species = excluded.species, uncertain = excluded.uncertain, " +
                              "skipped = excluded.skipped, how = excluded.how, study_id = excluded.study_id";
            cmd.Parameters.AddWithValue("$d", dayId);
            cmd.Parameters.AddWithValue("$p", p.Plant);
            cmd.Parameters.AddWithValue("$s", (object?)p.Species ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$u", p.Uncertain ? 1 : 0);
            cmd.Parameters.AddWithValue("$sk", p.Skipped ? 1 : 0);
            cmd.Parameters.AddWithValue("$h", (object?)p.How ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$st", p.StudyId is { } s ? s : DBNull.Value);
            cmd.ExecuteNonQuery();
        }

        tx.Commit();
    }

    /// <summary>Removes the decisions of plants that no longer exist (after a merge).</summary>
    public void DeleteFieldPlants(long dayId, IEnumerable<int> plants)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        foreach (var p in plants)
        {
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM field_plants WHERE day_id = $d AND plant = $p";
            cmd.Parameters.AddWithValue("$d", dayId);
            cmd.Parameters.AddWithValue("$p", p);
            cmd.ExecuteNonQuery();
        }

        tx.Commit();
    }
}
