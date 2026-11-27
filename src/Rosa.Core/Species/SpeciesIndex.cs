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

    /// <summary>Not a plant, but an animal, fungus or alga that the invasive species lists know (0.11.0).</summary>
    OtherOrganism,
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
        NameMatch.OtherOrganism => "Not a plant: an animal, fungus or alga on the invasive species lists",
        NameMatch.NotReady => "Preparing the plant name list...",
        _ => "",
    };
}

/// <summary>
/// One list that has the species for a place: introduced, or invasive with known impact. ListCode: E EU Union list,
/// G GRIIS checklist, N national list shipped with ROSA (Ireland 2013), U a list the user added.
/// </summary>
public sealed record SpeciesStatus(string ListCode, string Region, bool Invasive, string Year, string? Category = null, string? Title = null)
{
    public const string IrelandTitle = "Invasive Species Ireland risk prioritisation 2013";

    public bool IsEuList => ListCode == "E";

    public string ListName => ListCode switch
    {
        "E" => "EU list of invasive alien species of Union concern",
        "G" => "GRIIS country checklist",
        "N" => Title ?? IrelandTitle,
        _ => Title ?? "Your list",
    };

    /// <summary>The short name in badges and table cells.</summary>
    public string ShortName => ListCode switch
    {
        "E" => "EU list",
        "G" => "GRIIS",
        "N" => "Ireland 2013",
        _ => Title ?? "your list",
    };

    /// <summary>"Invasive in Ireland (GRIIS 2025)", "EU invasive species of Union concern (listed 2017)", "High impact on the island of Ireland (...)".</summary>
    public string Text(Func<string?, string> countryName) => ListCode switch
    {
        "E" => $"EU invasive species of Union concern (listed {Year})",
        "G" => $"{(Invasive ? "Invasive" : "Introduced, not invasive")} in {SpeciesIndex.RegionName(Region, countryName)} (GRIIS {Year})",
        "N" when Category == "Watch list" => $"Watch list for {SpeciesIndex.RegionName(Region, countryName)}: high risk, not recorded there in {Year} ({ListName})",
        _ => $"{Category ?? (Invasive ? "Invasive" : "Listed")} {(Region.Length == 0 ? "everywhere" : "in " + SpeciesIndex.RegionName(Region, countryName))} ({ListName})",
    };
}

/// <summary>A list of species the user added (a national impact list, a regional watch list...), kept on this PC.</summary>
public sealed class SpeciesList
{
    public string Name { get; set; } = "";

    /// <summary>An ISO country code, an area code (IC, PT-30, IE-ISLAND...) or empty for everywhere.</summary>
    public string Region { get; set; } = "";

    public string? Source { get; set; }
    public DateTime Added { get; set; } = DateTime.Now;
    public List<SpeciesListEntry> Entries { get; set; } = new();
}

public sealed class SpeciesListEntry
{
    public string Name { get; set; } = "";
    public string Key { get; set; } = "";
    public long AcceptedId { get; set; }

    /// <summary>"High impact", "Medium impact", "Invasive", "Watch list", "Low impact", "Introduced".</summary>
    public string Category { get; set; } = "Invasive";

    public bool Invasive { get; set; } = true;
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
    public const string DataVersion = "2026-11-24b";

    public const string Credits =
        "Plant names: GBIF Backbone Taxonomy (GBIF Secretariat 2023, doi:10.15468/39omei, CC BY 4.0). " +
        "Introduced and invasive species per country: Global Register of Introduced and Invasive Species, GRIIS " +
        "(Pagad et al. 2022, Sci Data 9:391; IUCN SSC ISSG, version of 28 Apr 2025, CC BY 4.0). " +
        "EU list: invasive alien species of Union concern, Implementing Regulation (EU) 2016/1141 as amended up to (EU) 2025/1422. " +
        "Island of Ireland: Invasive Species Ireland, risk analysis and prioritisation (Kelly et al. 2013), high impact and watch list species.";

    /// <summary>Areas below country level that have their own lists, found by a box around them (south, west, north, east).</summary>
    public static readonly IReadOnlyList<(string Code, string Name, double S, double W, double N, double E)> Areas = new[]
    {
        ("IC", "the Canary Islands", 27.4, -18.4, 29.6, -13.2),
        ("PT-30", "Madeira", 32.3, -17.4, 33.2, -16.1),
        ("PT-20", "the Azores", 36.8, -31.5, 39.9, -24.8),
        ("EC-W", "the Galápagos Islands", -1.6, -92.2, 1.8, -89.0),
        ("SH-AC", "Ascension", -8.1, -14.6, -7.8, -14.2),
        ("SH-TA", "Tristan da Cunha", -40.5, -12.8, -37.0, -9.7),
        ("YE-SU", "Socotra", 11.9, 52.0, 12.9, 54.6),
    };

    /// <summary>Northern Ireland, for lists that cover the whole island of Ireland.</summary>
    private static bool InNorthernIreland(double lat, double lon) => lat is > 54.0 and < 55.32 && lon is > -8.2 and < -5.42;

    /// <summary>"the Canary Islands" for an area code, the country name for an ISO code, "the EU" for EU.</summary>
    public static string RegionName(string? code, Func<string?, string> countryName) => code switch
    {
        null or "" => "everywhere",
        "EU" => "the EU",
        "IE-ISLAND" => "the island of Ireland",
        _ => Areas.FirstOrDefault(a => a.Code == code).Name ?? countryName(code),
    };

    /// <summary>Every list area a position is in: its country, the EU for member states, an island area, the island of Ireland.</summary>
    public static IReadOnlyList<string> RegionsOf(double lat, double lon)
    {
        var list = new List<string>();
        var cc = CountryOf(lat, lon);
        if (cc != null)
        {
            list.AddRange(RegionsOfCountry(cc));
            if (cc == "GB" && InNorthernIreland(lat, lon))
            {
                list.Add("IE-ISLAND");
            }
        }

        foreach (var a in Areas)
        {
            if (lat >= a.S && lat <= a.N && lon >= a.W && lon <= a.E)
            {
                list.Add(a.Code);
            }
        }

        return list;
    }

    /// <summary>A country code with the areas that always contain it (the EU, the island of Ireland).</summary>
    public static IReadOnlyList<string> RegionsOfCountry(string? countryCode)
    {
        if (string.IsNullOrEmpty(countryCode))
        {
            return Array.Empty<string>();
        }

        var cc = countryCode.ToUpperInvariant();
        var list = new List<string> { cc };
        if (EuCountries.Contains(cc))
        {
            list.Add("EU");
        }

        if (cc == "IE")
        {
            list.Add("IE-ISLAND");
        }

        return list;
    }

    /// <summary>The 27 EU member states, where the Union list applies.</summary>
    public static readonly IReadOnlySet<string> EuCountries = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "AT", "BE", "BG", "HR", "CY", "CZ", "DK", "EE", "FI", "FR", "DE", "GR", "HU", "IE", "IT", "LV", "LT", "LU",
        "MT", "NL", "PL", "PT", "RO", "SK", "SI", "ES", "SE",
    };

    private static readonly string[] RankWords = { "subsp.", "ssp.", "var.", "f.", "forma", "subvar.", "×", "x" };

    private readonly string _path;
    private readonly string _folder;
    private readonly object _gate = new();
    private Task? _building;
    private volatile bool _ready;

    public SpeciesIndex(string folder)
    {
        Directory.CreateDirectory(folder);
        _folder = folder;
        _path = Path.Combine(folder, $"species-{DataVersion}.db");
        _ready = File.Exists(_path);
        LoadUserLists();
    }

    // ----- The user's own lists (0.11.0): a JSON file next to the library, survives new data versions -----

    public List<SpeciesList> UserLists { get; private set; } = new();

    public string UserListsPath => Path.Combine(_folder, "species-lists.json");

    private static readonly System.Text.Json.JsonSerializerOptions ListJson = new() { WriteIndented = true };

    private void LoadUserLists()
    {
        try
        {
            UserLists = File.Exists(UserListsPath)
                ? System.Text.Json.JsonSerializer.Deserialize<List<SpeciesList>>(File.ReadAllText(UserListsPath), ListJson) ?? new()
                : new();
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            UserLists = new(); // a broken file never stops the app; it is kept as it is until a list is saved
        }
    }

    private void SaveUserLists()
    {
        var tmp = UserListsPath + ".tmp";
        File.WriteAllText(tmp, System.Text.Json.JsonSerializer.Serialize(UserLists, ListJson));
        File.Move(tmp, UserListsPath, overwrite: true);
    }

    /// <summary>"high impact", "Medium", "watch list", "invasive", "low" become a category and whether it counts as invasive.</summary>
    public static (string Category, bool Invasive) CategoryOf(string? text, string fallback)
    {
        var t = (text ?? "").Trim().ToLowerInvariant();
        if (t.Length == 0)
        {
            t = fallback.ToLowerInvariant();
        }

        return t switch
        {
            _ when t.Contains("high", StringComparison.Ordinal) => ("High impact", true),
            _ when t.Contains("medium", StringComparison.Ordinal) || t.Contains("moderate", StringComparison.Ordinal) => ("Medium impact", true),
            _ when t.Contains("watch", StringComparison.Ordinal) || t.Contains("alert", StringComparison.Ordinal) || t.Contains("potential", StringComparison.Ordinal) => ("Watch list", true),
            _ when t.Contains("low", StringComparison.Ordinal) => ("Low impact", false),
            _ when t.Contains("introduc", StringComparison.Ordinal) || t.Contains("alien", StringComparison.Ordinal) || t.Contains("non-native", StringComparison.Ordinal) => ("Introduced", false),
            _ => ("Invasive", true),
        };
    }

    private static readonly string[] NameHeaders = { "species", "scientific name", "scientificname", "taxon", "taxon name", "name", "species name", "latin name" };
    private static readonly string[] CategoryHeaders = { "category", "impact", "risk", "status", "list", "impact category", "risk category", "level" };

    /// <summary>
    /// Reads a list: Excel, CSV or TSV with a species column (and an optional impact or category column),
    /// or a text file with one name per line. Rows without a name are left out.
    /// </summary>
    public static List<(string Name, string? Category)> ReadListFile(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".txt")
        {
            return File.ReadAllLines(path, Encoding.UTF8)
                .Select(l => l.Trim())
                .Where(l => l.Length > 0 && !l.StartsWith('#'))
                .Select(l => (l.Split('\t')[0].Trim(), l.Contains('\t') ? l.Split('\t')[1].Trim() : (string?)null))
                .ToList();
        }

        var t = Figures.TableImport.Load(path);
        int Find(string[] names) => t.Headers.Select((h, i) => (h: h.Trim().ToLowerInvariant(), i))
            .FirstOrDefault(x => names.Contains(x.h) || names.Any(n => n.Length > 4 && x.h.Contains(n, StringComparison.Ordinal)), (h: "", i: -1)).i;
        var nameCol = Find(NameHeaders);
        if (nameCol < 0)
        {
            nameCol = 0;
        }

        var catCol = Find(CategoryHeaders);
        return t.Rows
            .Select(r => (Name: nameCol < r.Length ? r[nameCol].Trim() : "", Category: catCol >= 0 && catCol < r.Length ? r[catCol].Trim() : null))
            .Where(x => x.Name.Length > 0)
            .ToList();
    }

    /// <summary>Adds a list. Names are matched now (accepted id) so synonyms find it; the list is saved at once.</summary>
    public SpeciesList AddUserList(string name, string region, IEnumerable<(string Name, string? Category)> rows, string defaultCategory, string? source)
    {
        var list = new SpeciesList { Name = name.Trim(), Region = region.Trim(), Source = source };
        foreach (var (n, cat) in rows)
        {
            var key = Key(n);
            if (key.Length == 0 || list.Entries.Any(e => e.Key == key))
            {
                continue;
            }

            var (category, invasive) = CategoryOf(cat, defaultCategory);
            list.Entries.Add(new SpeciesListEntry
            {
                Name = n.Trim(), Key = key, AcceptedId = _ready ? Check(n).AcceptedId : 0, Category = category, Invasive = invasive,
            });
        }

        UserLists.RemoveAll(l => string.Equals(l.Name, list.Name, StringComparison.OrdinalIgnoreCase) && l.Region == list.Region);
        UserLists.Add(list);
        SaveUserLists();
        return list;
    }

    public void RemoveUserList(SpeciesList list)
    {
        UserLists.Remove(list);
        SaveUserLists();
    }

    /// <summary>Lists added before the plant list was ready get their accepted ids once it is.</summary>
    public void RematchUserLists()
    {
        if (!_ready)
        {
            return;
        }

        var changed = false;
        foreach (var e in UserLists.SelectMany(l => l.Entries).Where(e => e.AcceptedId == 0))
        {
            var id = Check(e.Name).AcceptedId;
            if (id != 0)
            {
                e.AcceptedId = id;
                changed = true;
            }
        }

        if (changed)
        {
            SaveUserLists();
        }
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
                CREATE TABLE status (key TEXT, accepted INTEGER, kingdom TEXT, region TEXT, status TEXT, list TEXT, year TEXT, category TEXT);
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
                st.CommandText = "INSERT INTO status VALUES ($k, $acc, $kg, $reg, $st, $list, $year, $cat)";
                var sK = st.Parameters.Add("$k", SqliteType.Text);
                var sAcc = st.Parameters.Add("$acc", SqliteType.Integer);
                var sKg = st.Parameters.Add("$kg", SqliteType.Text);
                var sReg = st.Parameters.Add("$reg", SqliteType.Text);
                var sSt = st.Parameters.Add("$st", SqliteType.Text);
                var sList = st.Parameters.Add("$list", SqliteType.Text);
                var sYear = st.Parameters.Add("$year", SqliteType.Text);
                var sCat = st.Parameters.Add("$cat", SqliteType.Text);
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
                    sCat.Value = f.Length > 7 && f[7].Length > 0 ? f[7] : DBNull.Value;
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
        var names = (invasive.Count > 0 ? invasive : list).Select(s => s.ShortName).Distinct();
        var word = invasive.Count == 0 ? "Introduced"
            : invasive.All(s => s.Category == "Watch list") ? "Watch list"
            : "Invasive";
        return $"{word} ({string.Join(", ", names)})";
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

        // an animal, fungus or alga the lists know is not a typo (zander, Asian hornet, crayfish plague)
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT 1 FROM status WHERE key = $k AND kingdom <> 'P' LIMIT 1";
            cmd.Parameters.AddWithValue("$k", key);
            if (cmd.ExecuteScalar() != null || UserLists.Any(l => l.Entries.Any(e => e.Key == key && e.AcceptedId == 0)))
            {
                return new NameCheck(NameMatch.OtherOrganism, text, null, null, Array.Empty<string>());
            }
        }

        return new NameCheck(NameMatch.NotFound, text, null, null, Close(c, key));
    }

    /// <summary>0.15.0: a name by its GBIF taxon key (for the species GBIF counts near a place); null when not a plant here.</summary>
    public PlantName? NameOf(long gbifKey)
    {
        if (!_ready)
        {
            return null;
        }

        using var c = Open();
        return ById(c, gbifKey);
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

    /// <summary>The lists for a country (with the EU and the island of Ireland where they apply).</summary>
    public IReadOnlyList<SpeciesStatus> StatusFor(string? name, string? countryCode) => StatusIn(name, RegionsOfCountry(countryCode));

    /// <summary>The lists for a position: its country, the EU, island areas (Canaries, Madeira...), the island of Ireland.</summary>
    public IReadOnlyList<SpeciesStatus> StatusAt(string? name, double lat, double lon) => StatusIn(name, RegionsOf(lat, lon));

    /// <summary>
    /// The lists that have this species in any of these areas: GRIIS, the EU Union list, the Irish 2013 lists and the
    /// user's own lists. Matches the typed name, its accepted name and every synonym, so "Fallopia japonica" finds the
    /// lists that say "Reynoutria japonica".
    /// </summary>
    public IReadOnlyList<SpeciesStatus> StatusIn(string? name, IReadOnlyList<string> regions)
    {
        var key = Key(name);
        if (!_ready || key.Length == 0 || regions.Count == 0)
        {
            return Array.Empty<SpeciesStatus>();
        }

        var check = Check(name);
        var all = new List<SpeciesStatus>();
        using (var c = Open())
        using (var cmd = c.CreateCommand())
        {
            var inList = string.Join(", ", regions.Select((_, i) => "$r" + i));
            cmd.CommandText = $"SELECT region, status, list, year, category FROM status WHERE (key = $k OR (accepted = $a AND $a <> 0)) AND region IN ({inList})";
            cmd.Parameters.AddWithValue("$k", key);
            cmd.Parameters.AddWithValue("$a", check.AcceptedId);
            for (var i = 0; i < regions.Count; i++)
            {
                cmd.Parameters.AddWithValue("$r" + i, regions[i]);
            }

            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var st = r.GetString(1);
                all.Add(new SpeciesStatus(r.GetString(2), r.GetString(0), st is "I" or "W", r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4)));
            }
        }

        foreach (var list in UserLists)
        {
            if (list.Region.Length > 0 && !regions.Contains(list.Region, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            var e = list.Entries.FirstOrDefault(x => x.Key == key || (check.AcceptedId != 0 && x.AcceptedId == check.AcceptedId));
            if (e != null)
            {
                all.Add(new SpeciesStatus("U", list.Region, e.Invasive, list.Added.Year.ToString(CultureInfo.InvariantCulture), e.Category, list.Name));
            }
        }

        // one line per list and area; invasive wins over introduced
        return all.GroupBy(s => (s.ListCode, s.Region, s.Title))
            .Select(g => g.OrderByDescending(s => s.Invasive).First())
            .OrderBy(s => s.ListCode switch { "E" => 0, "N" => 1, "U" => 2, _ => 3 }).ThenBy(s => s.Region)
            .ToList();
    }
}
