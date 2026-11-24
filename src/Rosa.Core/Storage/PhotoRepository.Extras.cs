using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Rosa.Core.Models;

namespace Rosa.Core.Storage;

public sealed record Album(long Id, string Name, int Count);

/// <summary>Schema 3 (0.8.0): ratings, favourites, your own verdict, tags, albums, text and AI results.</summary>
public sealed partial class PhotoRepository
{
    private static void MigrateV3(SqliteConnection c)
    {
        using var tx = c.BeginTransaction();
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            ALTER TABLE photos ADD COLUMN rating INTEGER NOT NULL DEFAULT 0;
            ALTER TABLE photos ADD COLUMN favourite INTEGER NOT NULL DEFAULT 0;
            ALTER TABLE photos ADD COLUMN user_label INTEGER NOT NULL DEFAULT 0;
            ALTER TABLE photos ADD COLUMN jpeg_sig TEXT;
            ALTER TABLE photos ADD COLUMN jpeg_quality INTEGER;
            ALTER TABLE photos ADD COLUMN ocr_text TEXT;
            ALTER TABLE photos ADD COLUMN clip_embed BLOB;
            ALTER TABLE photos ADD COLUMN geo_hints TEXT;
            ALTER TABLE photos ADD COLUMN ai_version TEXT;
            CREATE TABLE IF NOT EXISTS tags (
                photo_id INTEGER NOT NULL REFERENCES photos(id) ON DELETE CASCADE,
                tag TEXT NOT NULL COLLATE NOCASE,
                PRIMARY KEY (photo_id, tag));
            CREATE INDEX IF NOT EXISTS ix_tags_tag ON tags(tag);
            CREATE TABLE IF NOT EXISTS albums (
                id INTEGER PRIMARY KEY,
                name TEXT NOT NULL UNIQUE COLLATE NOCASE,
                created_utc TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS album_photos (
                album_id INTEGER NOT NULL REFERENCES albums(id) ON DELETE CASCADE,
                photo_id INTEGER NOT NULL REFERENCES photos(id) ON DELETE CASCADE,
                PRIMARY KEY (album_id, photo_id));
            PRAGMA user_version = 3;
            """;
        cmd.ExecuteNonQuery();
        tx.Commit();
    }

    private static void LoadExtras(SqliteConnection c, Dictionary<long, PhotoRecord> byId)
    {
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT id, rating, favourite, user_label, jpeg_sig, jpeg_quality, ocr_text, clip_embed, geo_hints, ai_version FROM photos;";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (!byId.TryGetValue(r.GetInt64(0), out var p))
                {
                    continue;
                }

                p.Rating = r.GetInt32(1);
                p.Favourite = r.GetInt32(2) != 0;
                p.UserLabel = (UserLabel)r.GetInt32(3);
                p.JpegSignature = r.IsDBNull(4) ? null : r.GetString(4);
                p.JpegQuality = r.IsDBNull(5) ? null : r.GetInt32(5);
                p.OcrText = r.IsDBNull(6) ? null : r.GetString(6);
                p.ClipEmbedding = r.IsDBNull(7) ? null : FromBlob((byte[])r.GetValue(7));
                p.GeoHints = r.IsDBNull(8) ? new() : JsonSerializer.Deserialize<List<GeoHint>>(r.GetString(8)) ?? new();
                p.AiVersion = r.IsDBNull(9) ? null : r.GetString(9);
            }
        }

        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT photo_id, tag FROM tags ORDER BY tag;";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (byId.TryGetValue(r.GetInt64(0), out var p))
                {
                    p.Tags.Add(r.GetString(1));
                }
            }
        }

        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT album_id, photo_id FROM album_photos;";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                if (byId.TryGetValue(r.GetInt64(1), out var p))
                {
                    p.AlbumIds.Add(r.GetInt64(0));
                }
            }
        }
        LoadSpecies(c, byId);
    }

    /// <summary>Writes every schema-3 and schema-6 field of a photo (used by Restore and SaveExtras).</summary>
    private static void WriteExtras(SqliteConnection c, SqliteTransaction tx, PhotoRecord p)
    {
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                UPDATE photos SET rating = $rating, favourite = $fav, user_label = $label, jpeg_sig = $sig, jpeg_quality = $q, notes = $notes,
                    ocr_text = $ocr, clip_embed = $clip, geo_hints = $hints, ai_version = $ai WHERE id = $id;
                DELETE FROM tags WHERE photo_id = $id;
                DELETE FROM album_photos WHERE photo_id = $id;
                """;
            cmd.Parameters.AddWithValue("$rating", Math.Clamp(p.Rating, 0, 5));
            cmd.Parameters.AddWithValue("$fav", p.Favourite ? 1 : 0);
            cmd.Parameters.AddWithValue("$notes", (object?)p.Notes ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$label", (int)p.UserLabel);
            cmd.Parameters.AddWithValue("$sig", (object?)p.JpegSignature ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$q", (object?)p.JpegQuality ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$ocr", (object?)p.OcrText ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$clip", p.ClipEmbedding is { } e ? ToBlob(e) : DBNull.Value);
            cmd.Parameters.AddWithValue("$hints", p.GeoHints.Count > 0 ? JsonSerializer.Serialize(p.GeoHints) : DBNull.Value);
            cmd.Parameters.AddWithValue("$ai", (object?)p.AiVersion ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$id", p.Id);
            cmd.ExecuteNonQuery();
        }

        foreach (var t in p.Tags.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT OR IGNORE INTO tags (photo_id, tag) VALUES ($id, $t);";
            cmd.Parameters.AddWithValue("$id", p.Id);
            cmd.Parameters.AddWithValue("$t", t);
            cmd.ExecuteNonQuery();
        }

        foreach (var a in p.AlbumIds.Distinct())
        {
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT OR IGNORE INTO album_photos (album_id, photo_id) SELECT $a, $id WHERE EXISTS (SELECT 1 FROM albums WHERE id = $a);";
            cmd.Parameters.AddWithValue("$id", p.Id);
            cmd.Parameters.AddWithValue("$a", a);
            cmd.ExecuteNonQuery();
        }
        WriteSpecies(c, tx, p);
    }

    /// <summary>Saves rating, favourite, label, tags, albums, text and AI results of these photos.</summary>
    public void SaveExtras(IEnumerable<PhotoRecord> photos)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        foreach (var p in photos)
        {
            WriteExtras(c, tx, p);
        }

        tx.Commit();
    }

    /// <summary>
    /// Saves only what the background analysis found (text, picture embedding, place hints), so it can never
    /// overwrite a rating, tag or note the user changed meanwhile.
    /// </summary>
    public void SaveAnalysis(IReadOnlyList<PhotoRecord> photos)
    {
        using var c = Open();
        {
            using var tx = c.BeginTransaction();
            foreach (var p in photos)
            {
                using var cmd = c.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "UPDATE photos SET ocr_text = $ocr, clip_embed = $clip, geo_hints = $hints, ai_version = $ai WHERE id = $id";
                cmd.Parameters.AddWithValue("$id", p.Id);
                cmd.Parameters.AddWithValue("$ocr", (object?)p.OcrText ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$clip", p.ClipEmbedding is { } e ? ToBlob(e) : DBNull.Value);
                cmd.Parameters.AddWithValue("$hints", p.GeoHints.Count > 0 ? JsonSerializer.Serialize(p.GeoHints) : DBNull.Value);
                cmd.Parameters.AddWithValue("$ai", (object?)p.AiVersion ?? DBNull.Value);
                cmd.ExecuteNonQuery();
            }

            tx.Commit();
        }
    }

    /// <summary>The JPEG fingerprint is stored with the import (Insert and Update stay as they were in schema 2).</summary>
    public void SaveJpegSignature(long photoId, string? signature, int? quality)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE photos SET jpeg_sig = $s, jpeg_quality = $q WHERE id = $id;";
        cmd.Parameters.AddWithValue("$s", (object?)signature ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$q", (object?)quality ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$id", photoId);
        cmd.ExecuteNonQuery();
    }

    /// <summary>After a rename or move by this app: the new path and name.</summary>
    public void UpdatePath(long photoId, string newPath)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE photos SET file_path = $p, file_name = $n WHERE id = $id;";
        cmd.Parameters.AddWithValue("$p", newPath);
        cmd.Parameters.AddWithValue("$n", Path.GetFileName(newPath));
        cmd.Parameters.AddWithValue("$id", photoId);
        cmd.ExecuteNonQuery();
    }

    // ----- Albums -----

    public List<Album> GetAlbums()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT a.id, a.name, COUNT(ap.photo_id) FROM albums a LEFT JOIN album_photos ap ON ap.album_id = a.id
            GROUP BY a.id ORDER BY a.name COLLATE NOCASE;
            """;
        using var r = cmd.ExecuteReader();
        var list = new List<Album>();
        while (r.Read())
        {
            list.Add(new Album(r.GetInt64(0), r.GetString(1), r.GetInt32(2)));
        }

        return list;
    }

    /// <summary>Creates an album, or returns the one with that name.</summary>
    public long CreateAlbum(string name)
    {
        using var c = Open();
        using (var ins = c.CreateCommand())
        {
            ins.CommandText = "INSERT OR IGNORE INTO albums (name, created_utc) VALUES ($n, $t);";
            ins.Parameters.AddWithValue("$n", name.Trim());
            ins.Parameters.AddWithValue("$t", DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            ins.ExecuteNonQuery();
        }

        using var get = c.CreateCommand();
        get.CommandText = "SELECT id FROM albums WHERE name = $n;";
        get.Parameters.AddWithValue("$n", name.Trim());
        return Convert.ToInt64(get.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    public void RenameAlbum(long id, string name)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE albums SET name = $n WHERE id = $id;";
        cmd.Parameters.AddWithValue("$n", name.Trim());
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    public void DeleteAlbum(long id)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM albums WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    // ----- Backup -----

    /// <summary>A consistent copy of the library while it is open (SQLite online backup).</summary>
    public void BackupTo(string targetDbPath)
    {
        if (File.Exists(targetDbPath))
        {
            File.Delete(targetDbPath);
        }

        using var source = Open();
        using var target = new SqliteConnection($"Data Source={targetDbPath};Pooling=False");
        target.Open();
        source.BackupDatabase(target);
    }

    internal static byte[] ToBlob(float[] v)
    {
        var b = new byte[v.Length * 4];
        Buffer.BlockCopy(v, 0, b, 0, b.Length);
        return b;
    }

    internal static float[] FromBlob(byte[] b)
    {
        var v = new float[b.Length / 4];
        Buffer.BlockCopy(b, 0, v, 0, v.Length * 4);
        return v;
    }
}
