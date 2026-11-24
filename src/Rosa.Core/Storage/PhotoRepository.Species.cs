using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Rosa.Core.Models;

namespace Rosa.Core.Storage;

/// <summary>Schema 6 (0.12.0): the species of each photo and its last Pl@ntNet identification.</summary>
public sealed partial class PhotoRepository
{
    private static readonly JsonSerializerOptions PlantJson = new() { WriteIndented = false };

    private static void MigrateV6(SqliteConnection c)
    {
        using var tx = c.BeginTransaction();
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            ALTER TABLE photos ADD COLUMN species TEXT;
            ALTER TABLE photos ADD COLUMN species_source INTEGER NOT NULL DEFAULT 0;
            ALTER TABLE photos ADD COLUMN species_score REAL;
            ALTER TABLE photos ADD COLUMN plant_id TEXT;
            CREATE INDEX IF NOT EXISTS ix_photos_species ON photos(species COLLATE NOCASE);
            PRAGMA user_version = 6;
            """;
        cmd.ExecuteNonQuery();
        tx.Commit();
    }

    private static void LoadSpecies(SqliteConnection c, Dictionary<long, PhotoRecord> byId)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, species, species_source, species_score, plant_id FROM photos;";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            if (!byId.TryGetValue(r.GetInt64(0), out var p))
            {
                continue;
            }

            p.Species = r.IsDBNull(1) ? null : r.GetString(1);
            p.SpeciesSource = (SpeciesSource)r.GetInt32(2);
            p.SpeciesScore = r.IsDBNull(3) ? null : r.GetDouble(3);
            p.PlantId = r.IsDBNull(4) ? null : ReadPlantId(r.GetString(4));
        }
    }

    private static PlantIdentification? ReadPlantId(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<PlantIdentification>(json, PlantJson);
        }
        catch (JsonException)
        {
            return null; // a damaged answer is dropped, the species itself stays
        }
    }

    private static void WriteSpecies(SqliteConnection c, SqliteTransaction tx, PhotoRecord p)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE photos SET species = $s, species_source = $src, species_score = $score, plant_id = $pid WHERE id = $id;";
        var species = string.IsNullOrWhiteSpace(p.Species) ? null : p.Species.Trim();
        cmd.Parameters.AddWithValue("$s", (object?)species ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$src", species == null ? 0 : (int)p.SpeciesSource);
        cmd.Parameters.AddWithValue("$score", species != null && p.SpeciesScore is { } sc ? sc : DBNull.Value);
        cmd.Parameters.AddWithValue("$pid", p.PlantId is { } id ? JsonSerializer.Serialize(id, PlantJson) : DBNull.Value);
        cmd.Parameters.AddWithValue("$id", p.Id);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Saves only the species fields and the last identification of these photos.</summary>
    public void SaveSpecies(IEnumerable<PhotoRecord> photos)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        foreach (var p in photos)
        {
            WriteSpecies(c, tx, p);
        }

        tx.Commit();
    }

    /// <summary>How many photos have each species (for the Species section of the library).</summary>
    public Dictionary<string, int> SpeciesCounts()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT species, COUNT(*) FROM photos WHERE species IS NOT NULL GROUP BY species COLLATE NOCASE;";
        using var r = cmd.ExecuteReader();
        var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        while (r.Read())
        {
            d[r.GetString(0)] = Convert.ToInt32(r.GetValue(1), CultureInfo.InvariantCulture);
        }

        return d;
    }
}
