using System.Globalization;
using System.IO.Compression;
using System.Text;
using Microsoft.Data.Sqlite;

namespace Rosa.Core.Species;

/// <summary>How a typed species name compares with the plant name list.</summary>
public enum NameMatch
{
    /// <summary>Nothing typed.</summary>
    Empty,

    /// <summary>The name list is still being prepared (first start only).</summary>
    NotReady,

    Accepted,
    Synonym,

    /// <summary>Not a plant name in the list: a typo, an animal or fungus, a common name, or a very new name.</summary>
    NotFound,
}

/// <summary>A name from the GBIF Backbone Taxonomy (plants only).</summary>
public sealed record PlantName(long Id, string Name, string Author, char Rank, string? Family)
{
    /// <summary>"Pueraria montana var. lobata": GBIF leaves out the rank words, papers do not.</summary>
    public string Display => SpeciesIndex.WithRankWord(Name, Rank);

    public string WithAuthor => Author.Length > 0 ? $"{Display} {Author}" : Display;
}

public sealed record NameCheck(NameMatch Match, string Input, PlantName? Name, PlantName? Accepted, IReadOnlyList<string> Suggestions)
{
    public long AcceptedId => Accepted?.Id ?? 0;

    /// <summary>One plain line for the screen (rule T1: plain words, details in the tooltip).</summary>
    public string Summary => Match switch
    {
        NameMatch.Accepted => Accepted!.Family is { Length: > 0 } f ? $"Accepted name · {f}" : "Accepted name",
        NameMatch.Synonym => $"Synonym of {Accepted!.Display}",
        NameMatch.NotFound => Suggestions.Count > 0 ? $"Not in the plant list. Did you mean {Suggestions[0]}?" : "Not in the plant list",
        NameMatch.NotReady => "Preparing the plant name list...",
        _ => "",
    };
}

/// <summary>One list that has the species for a country: introduced, or invasive with known impact.</summary>
public sealed record SpeciesStatus(string ListCode, string Region, bool Invasive, string Year)
{
    public bool IsEuList => ListCode == "E";

    public string ListName => ListCode switch
    {
        "E" => "EU list of invasive alien species of Union concern",
        "G" => "GRIIS country checklist",
        _ => "Your list",
    };

    /// <summary>"Invasive in Ireland (GRIIS 2025)", "EU invasive species of Union concern (listed 2017)".</summary>
    public string Text(Func<string?, string> countryName) => ListCode switch
    {
        "E" => $"EU invasive species of Union concern (listed {Year})",
        "G" => $"{(Invasive ? "Invasive" : "Introduced, not invasive")} in {countryName(Region)} (GRIIS {Year})",
        _ => $"{(Invasive ? "Invasive" : "Introduced")} in {countryName(Region)}",
    };
}

/// <summary>
/// The offline plant name list (GBIF Backbone Taxonomy, about 1.75 million names and synonyms, CC BY 4.0) and the
/// lists of introduced and invasive species per country (GRIIS, CC BY 4.0) and for the EU (Regulation 1143/2014
/// Union list). The packed data ships inside the program; at first use it is unpacked into a small SQLite file
/// next to the library (about 20 seconds once), so lookups are instant and use little memory.
/// Honest wording (rule L2): a species missing from a list is "not listed", never "not invasive".
/// </summary>
public sealed class SpeciesIndex
{
    /// <summary>Bump when the packed data changes: a new file is made and the old one is ignored.</summary>
    public const string DataVersion = "2026-11-24";

    public const string Credits =
        "Plant names: GBIF Backbone Taxonomy (GBIF Secretariat 2023, doi:10.15468/39omei, CC BY 4.0). " +
        "Introduced and invasive species per country: Global Register of Introduced and Invasive Species, GRIIS " +
        "(Pagad et al. 2022, Sci Data 9:391; IUCN SSC ISSG, version of 28 Apr 2025, CC BY 4.0). " +
        "EU list: invasive alien species of Union concern, Implementing Regulation (EU) 2016/1141 as amended up to (EU) 2025/1422.";

    /// <summary>The 27 EU member states, where the Union list applies.</summary>
    public static readonly IReadOnlySet<string> EuCountries = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "AT", "BE", "BG", "HR", "CY", "CZ", "DK", "EE", "FI", "FR", "DE", "GR", "HU", "IE", "IT", "LV", "LT", "LU",
        "MT", "NL", "PL", "PT", "RO", "SK", "SI", "ES", "SE",
    };

    private static readonly string[] RankWords = { "subsp.", "ssp.", "var.", "f.", "forma", "subvar.", "×", "x" };

    private readonly string _path;
    private readonly object _gate = new();
    private Task? _building;
    private volatile bool _ready;

    public SpeciesIndex(string folder)
    {
        Directory.CreateDirectory(folder);
        _path = Path.Combine(folder, $"species-{DataVersion}.db");
        _ready = File.Exists(_path);
    }

    /// <summary>Set by the app to the data folder's index; tests make their own.</summary>
    public static SpeciesIndex? Shared { get; set; }

    public bool IsReady => _ready;

    public string FilePath => _path;

    private string ConnectionString => new SqliteConnectionStringBuilder
    {
        DataSource = _path,
        Mode = SqliteOpenMode.ReadOnly,
        Pooling = true,
    }.ToString();

    /// <summary>Makes the SQLite file from the packed data when it is not there yet. Safe to call many times.</summary>
    public Task EnsureReadyAsync()
    {
        if (_ready)
        {
            return Task.CompletedTask;
        }

        lock (_gate)
        {
            return _building ??= Task.Run(Build);
        }
    }

    private void Build()
    {
        var temp = _path + ".building";
        if (File.Exists(temp))
        {
            File.Delete(temp);
        }

        var cs = new SqliteConnectionStringBuilder { DataSource = temp, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString();
        using (var c = new SqliteConnection(cs))
        {
            c.Open();
            Exec(c, """
                PRAGMA journal_mode = OFF; PRAGMA synchronous = OFF; PRAGMA page_size = 4096;
                CREATE TABLE names (id INTEGER PRIMARY KEY, accepted INTEGER, rank TEXT, name TEXT COLLATE NOCASE, author TEXT, family TEXT);
                CREATE TABLE status (key TEXT, accepted INTEGER, kingdom TEXT, region TEXT, status TEXT, list TEXT, year TEXT);
                CREATE TABLE info (k TEXT PRIMARY KEY, v TEXT);
                """);
            using (var tx = c.BeginTransaction())
            {
                using var cmd = c.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "INSERT INTO names VALUES ($id, $acc, $rank, $name, $author, $family)";
                var pId = cmd.Parameters.Add("$id", SqliteType.Integer);
                var pAcc = cmd.Parameters.Add("$acc", SqliteType.Integer);
                var pRank = cmd.Parameters.Add("$rank", SqliteType.Text);
                var pName = cmd.Parameters.Add("$name", SqliteType.Text);
                var pAuthor = cmd.Parameters.Add("$author", SqliteType.Text);
                var pFamily = cmd.Parameters.Add("$family", SqliteType.Text);
                cmd.Prepare();
                foreach (var line in Lines("Rosa.Core.Species.plantnames.gz"))
                {
                    var f = line.Split('\t');
                    if (f.Length < 6)
                    {
                        continue;
                    }

                    pId.Value = long.Parse(f[0], CultureInfo.InvariantCulture);
                    pAcc.Value = f[1].Length > 0 ? long.Parse(f[1], CultureInfo.InvariantCulture) : DBNull.Value;
                    pRank.Value = f[2];
                    pName.Value = f[3];
                    pAuthor.Value = f[4];
                    pFamily.Value = f[5].Length > 0 ? f[5] : DBNull.Value;
                    cmd.ExecuteNonQuery();
                }

                using var st = c.CreateCommand();
                st.Transaction = tx;
                st.CommandText = "INSERT INTO status VALUES ($k, $acc, $kg, $reg, $st, $list, $year)";
                var sK = st.Parameters.Add("$k", SqliteType.Text);
                var sAcc = st.Parameters.Add("$acc", SqliteType.Integer);
                var sKg = st.Parameters.Add("$kg", SqliteType.Text);
                var sReg = st.Parameters.Add("$reg", SqliteType.Text);
                var sSt = st.Parameters.Add("$st", SqliteType.Text);
                var sList = st.Parameters.Add("$list", SqliteType.Text);
                var sYear = st.Parameters.Add("$year", SqliteType.Text);
                st.Prepare();
                foreach (var line in Lines("Rosa.Core.Species.invasive.gz"))
                {
                    var f = line.Split('\t');
                    if (f.Length < 7)
                    {
                        continue;
                    }

                    sK.Value = f[0];
                    sAcc.Value = long.Parse(f[1], CultureInfo.InvariantCulture);
                    sKg.Value = f[2];
                    sReg.Value = f[3];
                    sSt.Value = f[4];
                    sList.Value = f[5];
                    sYear.Value = f[6];
                    st.ExecuteNonQuery();
                }

                tx.Commit();
            }

            Exec(c, $"""
                CREATE INDEX names_name ON names (name COLLATE NOCASE);
                CREATE INDEX status_key ON status (key);
                CREATE INDEX status_acc ON status (accepted);
                INSERT INTO info VALUES ('version', '{DataVersion}');
                """);
        }

        SqliteConnection.ClearAllPools();
        File.Move(temp, _path, overwrite: true);
        _ready = true;
    }

    private static void Exec(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static IEnumerable<string> Lines(string resource)
    {
        using var s = typeof(SpeciesIndex).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException("Missing species data: " + resource);
        using var gz = new GZipStream(s, CompressionMode.Decompress);
        using var r = new StreamReader(gz, Encoding.UTF8);
        while (r.ReadLine() is { } line)
        {
            yield return line;
        }
    }

    /// <summary>"Impatiens  glandulifera Royle" -> "impatiens glandulifera"; leaves out rank words and hybrid signs, like GBIF does.</summary>
    public static string Key(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "";
        }

        var words = name.Replace("×", " × ", StringComparison.Ordinal).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var keep = new List<string> { words[0].ToLowerInvariant() };
        foreach (var w in words.Skip(1))
        {
            var lw = w.ToLowerInvariant();
            if (RankWords.Contains(lw))
            {
                continue;
            }

            // stop at the first author word ("Royle", "(Houtt.)", "L."); a capitalised epithet is forgiven
            var epithetLike = w.Length > 1 && w.All(ch => char.IsLetter(ch) || ch == '-');
            if (epithetLike && (char.IsLower(w[0]) || keep.Count == 1))
            {
                keep.Add(lw);
            }
            else
            {
                break;
            }
        }

        return string.Join(' ', keep);
    }

    /// <summary>Adds "subsp.", "var." or "f." before the last word of an infraspecific name.</summary>
    public static string WithRankWord(string name, char rank)
    {
        var word = rank switch { 'U' => "subsp.", 'V' => "var.", 'F' => "f.", _ => null };
        var parts = name.Split(' ');
        return word != null && parts.Length == 3 ? $"{parts[0]} {parts[1]} {word} {parts[2]}" : name;
    }

    private SqliteConnection Open()
    {
        var c = new SqliteConnection(ConnectionString);
        c.Open();
        return c;
    }

    private static PlantName Read(SqliteDataReader r) =>
        new(r.GetInt64(0), r.GetString(1), r.IsDBNull(2) ? "" : r.GetString(2), r.GetString(3)[0], r.IsDBNull(4) ? null : r.GetString(4));

    private const string Cols = "id, name, author, rank, family";

    /// <summary>The country a record is in, from the nearest town in the offline place list (within 300 km).</summary>
    public static string? CountryOf(double lat, double lon) => Places.PlaceIndex.Shared.Nearest(lat, lon, 300)?.CountryCode;

    /// <summary>One short line for a table: "Invasive (EU list, GRIIS)", "Introduced (GRIIS)" or "" when not listed.</summary>
    public static string ShortStatus(IReadOnlyList<SpeciesStatus> list)
    {
        if (list.Count == 0)
        {
            return "";
        }

        var invasive = list.Where(s => s.Invasive).ToList();
        var names = (invasive.Count > 0 ? invasive : list).Select(s => s.IsEuList ? "EU list" : "GRIIS").Distinct();
        return $"{(invasive.Count > 0 ? "Invasive" : "Introduced")} ({string.Join(", ", names)})";
    }

    /// <summary>Checks a typed name: accepted, synonym (and of what), or not found with close names.</summary>
    public NameCheck Check(string? input)
    {
        var text = input?.Trim() ?? "";
        var key = Key(text);
        if (key.Length == 0)
        {
            return new NameCheck(NameMatch.Empty, text, null, null, Array.Empty<string>());
        }

        if (!_ready)
        {
            return new NameCheck(NameMatch.NotReady, text, null, null, Array.Empty<string>());
        }

        using var c = Open();
        using (var cmd = c.CreateCommand())
        {
            // an accepted name wins over a synonym spelled the same
            cmd.CommandText = $"SELECT {Cols}, accepted FROM names WHERE name = $n ORDER BY accepted IS NOT NULL, id LIMIT 1";
            cmd.Parameters.AddWithValue("$n", key);
            using var r = cmd.ExecuteReader();
            if (r.Read())
            {
                var name = Read(r);
                if (r.IsDBNull(5))
                {
                    return new NameCheck(NameMatch.Accepted, text, name, name, Array.Empty<string>());
                }

                var accepted = ById(c, r.GetInt64(5));
                return new NameCheck(accepted != null ? NameMatch.Synonym : NameMatch.NotFound, text, name, accepted, Array.Empty<string>());
            }
        }

        return new NameCheck(NameMatch.NotFound, text, null, null, Close(c, key));
    }

    private static PlantName? ById(SqliteConnection c, long id)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT {Cols} FROM names WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", id);
        using var r = cmd.ExecuteReader();
        return r.Read() ? Read(r) : null;
    }

    /// <summary>Up to three names close to a misspelt one: same genus first, else names starting like it.</summary>
    private static List<string> Close(SqliteConnection c, string key)
    {
        var words = key.Split(' ');
        var candidates = new List<(string Name, char Rank, bool Accepted)>();
        void Load(string like, int max)
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT name, rank, accepted IS NULL FROM names WHERE name LIKE $p LIMIT $max";
            cmd.Parameters.AddWithValue("$p", like);
            cmd.Parameters.AddWithValue("$max", max);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                candidates.Add((r.GetString(0), r.GetString(1)[0], r.GetInt64(2) == 1));
            }
        }

        Load(words[0] + " %", 20000);
        if (candidates.Count == 0 && key.Length >= 3)
        {
            Load(key[..3] + "%", 40000);
        }

        var limit = Math.Max(2, key.Length / 6);
        return candidates
            .Select(x => (x.Name, x.Rank, x.Accepted, D: Distance(key, x.Name.ToLowerInvariant())))
            .Where(x => x.D <= limit)
            .OrderBy(x => x.D).ThenByDescending(x => x.Accepted).ThenBy(x => x.Name.Length)
            .Select(x => WithRankWord(x.Name, x.Rank))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(3)
            .ToList();
    }

    private static int Distance(string a, string b)
    {
        if (Math.Abs(a.Length - b.Length) > 4)
        {
            return 99;
        }

        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++)
        {
            prev[j] = j;
        }

        for (var i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            }

            (prev, cur) = (cur, prev);
        }

        return prev[b.Length];
    }

    /// <summary>Names starting with what was typed, accepted names first, for autocomplete.</summary>
    public IReadOnlyList<string> Suggest(string? typed, int max = 12)
    {
        var key = Key(typed);
        if (!_ready || key.Length < 3)
        {
            return Array.Empty<string>();
        }

        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT name, rank, accepted IS NULL FROM names WHERE name LIKE $p LIMIT 400";
        cmd.Parameters.AddWithValue("$p", key.Replace("%", "", StringComparison.Ordinal).Replace("_", "", StringComparison.Ordinal) + "%");
        var found = new List<(string Name, bool Accepted)>();
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                found.Add((WithRankWord(r.GetString(0), r.GetString(1)[0]), r.GetInt64(2) == 1));
            }
        }

        return found.OrderByDescending(x => x.Accepted).ThenBy(x => x.Name.Length).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.Name).Distinct(StringComparer.OrdinalIgnoreCase).Take(max).ToList();
    }

    /// <summary>
    /// The lists that have this species for a country (ISO code, from where the record is): the GRIIS checklist of
    /// that country, and the EU Union list in EU member states. Matches the typed name, its accepted name and every
    /// synonym, so "Fallopia japonica" finds the lists that say "Reynoutria japonica".
    /// </summary>
    public IReadOnlyList<SpeciesStatus> StatusFor(string? name, string? countryCode)
    {
        var key = Key(name);
        if (!_ready || key.Length == 0)
        {
            return Array.Empty<SpeciesStatus>();
        }

        var check = Check(name);
        var regions = new List<string>();
        if (!string.IsNullOrEmpty(countryCode))
        {
            regions.Add(countryCode.ToUpperInvariant());
            if (EuCountries.Contains(countryCode))
            {
                regions.Add("EU");
            }
        }

        if (regions.Count == 0)
        {
            return Array.Empty<SpeciesStatus>();
        }

        using var c = Open();
        using var cmd = c.CreateCommand();
        var inList = string.Join(", ", regions.Select((_, i) => "$r" + i));
        cmd.CommandText = $"SELECT region, status, list, year FROM status WHERE (key = $k OR (accepted = $a AND $a <> 0)) AND region IN ({inList})";
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$a", check.AcceptedId);
        for (var i = 0; i < regions.Count; i++)
        {
            cmd.Parameters.AddWithValue("$r" + i, regions[i]);
        }

        var all = new List<SpeciesStatus>();
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                all.Add(new SpeciesStatus(r.GetString(2), r.GetString(0), r.GetString(1) == "I", r.GetString(3)));
            }
        }

        // one line per list and region; invasive wins over introduced
        return all.GroupBy(s => (s.ListCode, s.Region))
            .Select(g => g.OrderByDescending(s => s.Invasive).First())
            .OrderBy(s => s.IsEuList ? 0 : 1).ThenBy(s => s.Region)
            .ToList();
    }
}
