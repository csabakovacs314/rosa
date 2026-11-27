using System.Globalization;
using Microsoft.Data.Sqlite;
using Rosa.Core.Figures;

namespace Rosa.Core.Storage;

/// <summary>Schema 4: studies, their records, group symbols and figures (maps for papers).</summary>
public sealed partial class PhotoRepository
{
    private static void MigrateV4(SqliteConnection c)
    {
        using var tx = c.BeginTransaction();
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS studies (
                id INTEGER PRIMARY KEY,
                name TEXT NOT NULL,
                created_utc TEXT NOT NULL,
                notes TEXT);
            CREATE TABLE IF NOT EXISTS study_groups (
                study_id INTEGER NOT NULL REFERENCES studies(id) ON DELETE CASCADE,
                name TEXT NOT NULL COLLATE NOCASE,
                shape INTEGER NOT NULL,
                colour TEXT NOT NULL,
                italic INTEGER,
                sort INTEGER NOT NULL DEFAULT 0,
                PRIMARY KEY (study_id, name));
            CREATE TABLE IF NOT EXISTS study_records (
                id INTEGER PRIMARY KEY,
                study_id INTEGER NOT NULL REFERENCES studies(id) ON DELETE CASCADE,
                photo_id INTEGER REFERENCES photos(id) ON DELETE SET NULL,
                grp TEXT NOT NULL,
                lat REAL NOT NULL,
                lon REAL NOT NULL,
                date TEXT,
                note TEXT,
                source TEXT NOT NULL,
                original_position TEXT,
                uncertainty_m REAL,
                visible INTEGER NOT NULL DEFAULT 1);
            CREATE INDEX IF NOT EXISTS ix_study_records_study ON study_records(study_id);
            CREATE TABLE IF NOT EXISTS figures (
                id INTEGER PRIMARY KEY,
                study_id INTEGER NOT NULL REFERENCES studies(id) ON DELETE CASCADE,
                name TEXT NOT NULL,
                spec TEXT NOT NULL,
                sort INTEGER NOT NULL DEFAULT 0,
                updated_utc TEXT NOT NULL);
            PRAGMA user_version = 4;
            """;
        cmd.ExecuteNonQuery();
        tx.Commit();
    }

    /// <summary>0.10.0: who recorded and identified a record, how much was there and where it grew (Darwin Core terms).</summary>
    private static void MigrateV5(SqliteConnection c)
    {
        using var tx = c.BeginTransaction();
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            ALTER TABLE study_records ADD COLUMN recorder TEXT;
            ALTER TABLE study_records ADD COLUMN determiner TEXT;
            ALTER TABLE study_records ADD COLUMN abundance TEXT;
            ALTER TABLE study_records ADD COLUMN habitat TEXT;
            PRAGMA user_version = 5;
            """;
        cmd.ExecuteNonQuery();
        tx.Commit();
    }

    // ----- Studies -----

    public List<Study> GetStudies()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, name, created_utc, notes FROM studies ORDER BY id";
        using var r = cmd.ExecuteReader();
        var list = new List<Study>();
        while (r.Read())
        {
            list.Add(new Study
            {
                Id = r.GetInt64(0),
                Name = r.GetString(1),
                CreatedUtc = DateTime.Parse(r.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal),
                Notes = r.IsDBNull(3) ? null : r.GetString(3),
            });
        }

        return list;
    }

    /// <summary>The first study, made on first use ("My figures").</summary>
    public Study DefaultStudy() => GetStudies().FirstOrDefault() ?? CreateStudy("My figures");

    public Study CreateStudy(string name)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO studies(name, created_utc) VALUES ($n, $t); SELECT last_insert_rowid();";
        cmd.Parameters.AddWithValue("$n", name);
        var now = DateTime.UtcNow;
        cmd.Parameters.AddWithValue("$t", now.ToString(IsoUtc, CultureInfo.InvariantCulture));
        return new Study { Id = Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture), Name = name, CreatedUtc = now };
    }

    public void RenameStudy(long id, string name) =>
        Exec("UPDATE studies SET name = $a WHERE id = $id", id, name);

    public void DeleteStudy(long id) => Exec("DELETE FROM studies WHERE id = $id", id);

    // ----- Group symbols -----

    public List<GroupStyle> GetGroupStyles(long studyId)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT name, shape, colour, italic, sort FROM study_groups WHERE study_id = $id ORDER BY sort, name";
        cmd.Parameters.AddWithValue("$id", studyId);
        using var r = cmd.ExecuteReader();
        var list = new List<GroupStyle>();
        while (r.Read())
        {
            list.Add(new GroupStyle
            {
                Name = r.GetString(0),
                Shape = (MarkerShape)r.GetInt32(1),
                Colour = r.GetString(2),
                Italic = r.IsDBNull(3) ? null : r.GetInt32(3) != 0,
                Sort = r.GetInt32(4),
            });
        }

        return list;
    }

    public void SaveGroupStyle(long studyId, GroupStyle g)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO study_groups(study_id, name, shape, colour, italic, sort) VALUES ($s, $n, $sh, $c, $i, $o)
            ON CONFLICT(study_id, name) DO UPDATE SET shape = $sh, colour = $c, italic = $i, sort = $o;
            """;
        cmd.Parameters.AddWithValue("$s", studyId);
        cmd.Parameters.AddWithValue("$n", g.Name);
        cmd.Parameters.AddWithValue("$sh", (int)g.Shape);
        cmd.Parameters.AddWithValue("$c", g.Colour);
        cmd.Parameters.AddWithValue("$i", g.Italic is { } i ? (i ? 1 : 0) : DBNull.Value);
        cmd.Parameters.AddWithValue("$o", g.Sort);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Gives every group used by the records a symbol, keeping the ones already chosen. Returns all, in order.</summary>
    public List<GroupStyle> EnsureGroupStyles(long studyId)
    {
        var styles = GetGroupStyles(studyId);
        var names = GetRecords(studyId).Select(r => r.Group).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var known = new HashSet<string>(styles.Select(s => s.Name), StringComparer.OrdinalIgnoreCase);
        foreach (var n in names.Where(n => !known.Contains(n)))
        {
            var g = GroupDefaults.For(n, styles.Count);
            SaveGroupStyle(studyId, g);
            styles.Add(g);
        }

        return styles;
    }

    // ----- Records -----

    public List<StudyRecord> GetRecords(long studyId)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT id, study_id, photo_id, grp, lat, lon, date, note, source, original_position, uncertainty_m, visible,
                   recorder, determiner, abundance, habitat, status, qualifier, id_remarks
            FROM study_records WHERE study_id = $id ORDER BY id
            """;
        cmd.Parameters.AddWithValue("$id", studyId);
        using var r = cmd.ExecuteReader();
        var list = new List<StudyRecord>();
        while (r.Read())
        {
            list.Add(new StudyRecord
            {
                Id = r.GetInt64(0),
                StudyId = r.GetInt64(1),
                PhotoId = r.IsDBNull(2) ? null : r.GetInt64(2),
                Group = r.GetString(3),
                Latitude = r.GetDouble(4),
                Longitude = r.GetDouble(5),
                Date = r.IsDBNull(6) ? null : DateTime.Parse(r.GetString(6), CultureInfo.InvariantCulture),
                Note = r.IsDBNull(7) ? null : r.GetString(7),
                Source = r.GetString(8),
                OriginalPosition = r.IsDBNull(9) ? null : r.GetString(9),
                UncertaintyM = r.IsDBNull(10) ? null : r.GetDouble(10),
                Visible = r.GetInt32(11) != 0,
                Recorder = r.IsDBNull(12) ? null : r.GetString(12),
                Determiner = r.IsDBNull(13) ? null : r.GetString(13),
                Abundance = r.IsDBNull(14) ? null : r.GetString(14),
                Habitat = r.IsDBNull(15) ? null : r.GetString(15),
                Status = (SiteStatus)Math.Clamp(r.GetInt32(16), 0, 2),
                Qualifier = r.IsDBNull(17) ? null : r.GetString(17),
                IdRemarks = r.IsDBNull(18) ? null : r.GetString(18),
            });
        }

        return list;
    }

    public void SaveRecords(IEnumerable<StudyRecord> records)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        foreach (var rec in records)
        {
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = rec.Id == 0
                ? """
                  INSERT INTO study_records(study_id, photo_id, grp, lat, lon, date, note, source, original_position, uncertainty_m, visible,
                      recorder, determiner, abundance, habitat, status, qualifier, id_remarks)
                  VALUES ($s, $p, $g, $la, $lo, $d, $n, $src, $op, $u, $v, $rec, $det, $ab, $hab, $st, $q, $idr); SELECT last_insert_rowid();
                  """
                : """
                  UPDATE study_records SET photo_id = $p, grp = $g, lat = $la, lon = $lo, date = $d, note = $n, source = $src,
                      original_position = $op, uncertainty_m = $u, visible = $v,
                      recorder = $rec, determiner = $det, abundance = $ab, habitat = $hab, status = $st,
                      qualifier = $q, id_remarks = $idr WHERE id = $id; SELECT $id;
                  """;
            cmd.Parameters.AddWithValue("$id", rec.Id);
            cmd.Parameters.AddWithValue("$s", rec.StudyId);
            cmd.Parameters.AddWithValue("$p", rec.PhotoId is { } p ? p : DBNull.Value);
            cmd.Parameters.AddWithValue("$g", rec.Group);
            cmd.Parameters.AddWithValue("$la", rec.Latitude);
            cmd.Parameters.AddWithValue("$lo", rec.Longitude);
            cmd.Parameters.AddWithValue("$d", rec.Date is { } d ? d.ToString(IsoLocal, CultureInfo.InvariantCulture) : DBNull.Value);
            cmd.Parameters.AddWithValue("$n", (object?)rec.Note ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$src", rec.Source);
            cmd.Parameters.AddWithValue("$op", (object?)rec.OriginalPosition ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$u", rec.UncertaintyM is { } u ? u : DBNull.Value);
            cmd.Parameters.AddWithValue("$v", rec.Visible ? 1 : 0);
            cmd.Parameters.AddWithValue("$rec", (object?)rec.Recorder ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$det", (object?)rec.Determiner ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$ab", (object?)rec.Abundance ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$hab", (object?)rec.Habitat ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$st", (int)rec.Status);
            cmd.Parameters.AddWithValue("$q", (object?)rec.Qualifier ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$idr", (object?)rec.IdRemarks ?? DBNull.Value);
            rec.Id = Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }

        tx.Commit();
    }

    public void DeleteRecords(IEnumerable<long> ids)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        foreach (var id in ids)
        {
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM study_records WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }

        tx.Commit();
    }

    // ----- Figures -----

    public List<Figure> GetFigures(long studyId)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, study_id, name, spec, sort, updated_utc FROM figures WHERE study_id = $id ORDER BY sort, id";
        cmd.Parameters.AddWithValue("$id", studyId);
        using var r = cmd.ExecuteReader();
        var list = new List<Figure>();
        while (r.Read())
        {
            list.Add(new Figure
            {
                Id = r.GetInt64(0),
                StudyId = r.GetInt64(1),
                Name = r.GetString(2),
                Spec = FigureSpec.FromJson(r.GetString(3)),
                Sort = r.GetInt32(4),
                UpdatedUtc = DateTime.Parse(r.GetString(5), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal),
            });
        }

        return list;
    }

    public void SaveFigure(Figure f)
    {
        f.UpdatedUtc = DateTime.UtcNow;
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = f.Id == 0
            ? "INSERT INTO figures(study_id, name, spec, sort, updated_utc) VALUES ($s, $n, $sp, $o, $t); SELECT last_insert_rowid();"
            : "UPDATE figures SET name = $n, spec = $sp, sort = $o, updated_utc = $t WHERE id = $id; SELECT $id;";
        cmd.Parameters.AddWithValue("$id", f.Id);
        cmd.Parameters.AddWithValue("$s", f.StudyId);
        cmd.Parameters.AddWithValue("$n", f.Name);
        cmd.Parameters.AddWithValue("$sp", f.Spec.ToJson());
        cmd.Parameters.AddWithValue("$o", f.Sort);
        cmd.Parameters.AddWithValue("$t", f.UpdatedUtc.ToString(IsoUtc, CultureInfo.InvariantCulture));
        f.Id = Convert.ToInt64(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    public void DeleteFigure(long id) => Exec("DELETE FROM figures WHERE id = $id", id);

    private void Exec(string sql, long id, string? a = null)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$a", (object?)a ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }
}
