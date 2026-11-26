using System.Globalization;
using Microsoft.Data.Sqlite;
using Rosa.Core.Figures;

namespace Rosa.Core.Storage;

/// <summary>
/// Schema 7 (0.14.0): the status of a record (monitoring), the published records fetched from GBIF for a study,
/// and which photos have been dealt with in the field day inbox.
/// </summary>
public sealed partial class PhotoRepository
{
    private static void MigrateV7(SqliteConnection c)
    {
        using var tx = c.BeginTransaction();
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        // safe to run again on a library that already has the column (a copy restored into an older version and back)
        cmd.CommandText = "SELECT COUNT(*) FROM pragma_table_info('study_records') WHERE name = 'status';";
        var hasStatus = Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) > 0;
        cmd.CommandText = (hasStatus ? "" : "ALTER TABLE study_records ADD COLUMN status INTEGER NOT NULL DEFAULT 0;") + """

            CREATE TABLE IF NOT EXISTS known_fetches (
                study_id INTEGER NOT NULL REFERENCES studies(id) ON DELETE CASCADE,
                grp TEXT NOT NULL COLLATE NOCASE,
                taxon_key INTEGER NOT NULL,
                matched_name TEXT,
                fetched_utc TEXT NOT NULL,
                south REAL NOT NULL, west REAL NOT NULL, north REAL NOT NULL, east REAL NOT NULL,
                total INTEGER NOT NULL,
                fetched INTEGER NOT NULL,
                PRIMARY KEY (study_id, grp));
            CREATE TABLE IF NOT EXISTS known_records (
                study_id INTEGER NOT NULL REFERENCES studies(id) ON DELETE CASCADE,
                grp TEXT NOT NULL COLLATE NOCASE,
                lat REAL NOT NULL,
                lon REAL NOT NULL,
                year INTEGER,
                gbif_key INTEGER NOT NULL,
                dataset_key TEXT);
            CREATE INDEX IF NOT EXISTS ix_known_records_study ON known_records(study_id, grp);
            CREATE TABLE IF NOT EXISTS inbox_done (photo_id INTEGER PRIMARY KEY REFERENCES photos(id) ON DELETE CASCADE);
            PRAGMA user_version = 7;
            """;
        cmd.ExecuteNonQuery();
        tx.Commit();
    }

    // ----- Published records (GBIF) of a study -----

    public List<KnownFetch> GetKnownFetches(long studyId)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT grp, taxon_key, matched_name, fetched_utc, south, west, north, east, total, fetched FROM known_fetches WHERE study_id = $id ORDER BY grp";
        cmd.Parameters.AddWithValue("$id", studyId);
        using var r = cmd.ExecuteReader();
        var list = new List<KnownFetch>();
        while (r.Read())
        {
            list.Add(new KnownFetch
            {
                Group = r.GetString(0),
                TaxonKey = r.GetInt64(1),
                MatchedName = r.IsDBNull(2) ? null : r.GetString(2),
                FetchedUtc = DateTime.Parse(r.GetString(3), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal),
                South = r.GetDouble(4), West = r.GetDouble(5), North = r.GetDouble(6), East = r.GetDouble(7),
                Total = r.GetInt32(8),
                Fetched = r.GetInt32(9),
            });
        }

        return list;
    }

    public List<KnownRecord> GetKnownRecords(long studyId)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT grp, lat, lon, year, gbif_key, dataset_key FROM known_records WHERE study_id = $id";
        cmd.Parameters.AddWithValue("$id", studyId);
        using var r = cmd.ExecuteReader();
        var list = new List<KnownRecord>();
        while (r.Read())
        {
            list.Add(new KnownRecord
            {
                Group = r.GetString(0),
                Latitude = r.GetDouble(1),
                Longitude = r.GetDouble(2),
                Year = r.IsDBNull(3) ? null : r.GetInt32(3),
                GbifKey = r.GetInt64(4),
                DatasetKey = r.IsDBNull(5) ? null : r.GetString(5),
            });
        }

        return list;
    }

    /// <summary>Replaces what was fetched for one species of a study.</summary>
    public void SaveKnown(long studyId, KnownFetch fetch, IReadOnlyList<KnownRecord> records)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        using (var del = c.CreateCommand())
        {
            del.Transaction = tx;
            del.CommandText = "DELETE FROM known_records WHERE study_id = $s AND grp = $g; DELETE FROM known_fetches WHERE study_id = $s AND grp = $g;";
            del.Parameters.AddWithValue("$s", studyId);
            del.Parameters.AddWithValue("$g", fetch.Group);
            del.ExecuteNonQuery();
        }

        using (var ins = c.CreateCommand())
        {
            ins.Transaction = tx;
            ins.CommandText = """
                INSERT INTO known_fetches(study_id, grp, taxon_key, matched_name, fetched_utc, south, west, north, east, total, fetched)
                VALUES ($s, $g, $k, $m, $t, $so, $we, $no, $ea, $tot, $f);
                """;
            ins.Parameters.AddWithValue("$s", studyId);
            ins.Parameters.AddWithValue("$g", fetch.Group);
            ins.Parameters.AddWithValue("$k", fetch.TaxonKey);
            ins.Parameters.AddWithValue("$m", (object?)fetch.MatchedName ?? DBNull.Value);
            ins.Parameters.AddWithValue("$t", fetch.FetchedUtc.ToString(IsoUtc, CultureInfo.InvariantCulture));
            ins.Parameters.AddWithValue("$so", fetch.South);
            ins.Parameters.AddWithValue("$we", fetch.West);
            ins.Parameters.AddWithValue("$no", fetch.North);
            ins.Parameters.AddWithValue("$ea", fetch.East);
            ins.Parameters.AddWithValue("$tot", fetch.Total);
            ins.Parameters.AddWithValue("$f", records.Count);
            ins.ExecuteNonQuery();
        }

        using (var rec = c.CreateCommand())
        {
            rec.Transaction = tx;
            rec.CommandText = "INSERT INTO known_records(study_id, grp, lat, lon, year, gbif_key, dataset_key) VALUES ($s, $g, $la, $lo, $y, $k, $d)";
            var s = rec.Parameters.Add("$s", SqliteType.Integer);
            var g = rec.Parameters.Add("$g", SqliteType.Text);
            var la = rec.Parameters.Add("$la", SqliteType.Real);
            var lo = rec.Parameters.Add("$lo", SqliteType.Real);
            var y = rec.Parameters.Add("$y", SqliteType.Integer);
            var k = rec.Parameters.Add("$k", SqliteType.Integer);
            var d = rec.Parameters.Add("$d", SqliteType.Text);
            foreach (var r in records)
            {
                s.Value = studyId;
                g.Value = fetch.Group;
                la.Value = r.Latitude;
                lo.Value = r.Longitude;
                y.Value = r.Year is { } year ? year : DBNull.Value;
                k.Value = r.GbifKey;
                d.Value = (object?)r.DatasetKey ?? DBNull.Value;
                rec.ExecuteNonQuery();
            }
        }

        tx.Commit();
    }

    public void DeleteKnown(long studyId)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM known_records WHERE study_id = $s; DELETE FROM known_fetches WHERE study_id = $s;";
        cmd.Parameters.AddWithValue("$s", studyId);
        cmd.ExecuteNonQuery();
    }

    // ----- Field day inbox -----

    /// <summary>Photos that are a record in some study already.</summary>
    public HashSet<long> PhotoIdsInStudies()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT DISTINCT photo_id FROM study_records WHERE photo_id IS NOT NULL";
        using var r = cmd.ExecuteReader();
        var set = new HashSet<long>();
        while (r.Read())
        {
            set.Add(r.GetInt64(0));
        }

        return set;
    }

    /// <summary>Photos the person took out of the inbox ("not records").</summary>
    public HashSet<long> GetInboxDone()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT photo_id FROM inbox_done";
        using var r = cmd.ExecuteReader();
        var set = new HashSet<long>();
        while (r.Read())
        {
            set.Add(r.GetInt64(0));
        }

        return set;
    }

    public void SetInboxDone(IEnumerable<long> photoIds, bool done = true)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        foreach (var id in photoIds)
        {
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = done ? "INSERT OR IGNORE INTO inbox_done(photo_id) VALUES ($id)" : "DELETE FROM inbox_done WHERE photo_id = $id";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }

        tx.Commit();
    }
}
