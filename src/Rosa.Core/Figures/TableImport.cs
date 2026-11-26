using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ClosedXML.Excel;

namespace Rosa.Core.Figures;

public enum CoordinateKind
{
    Auto,
    Degrees,
    GridReference,
    Itm,
    IrishGridEN,
    BritishGridEN,
}

/// <summary>Which column holds what. -1: none.</summary>
public sealed class ColumnMap
{
    public int Group { get; set; } = -1;
    public int Latitude { get; set; } = -1;
    public int Longitude { get; set; } = -1;
    public int GridRef { get; set; } = -1;
    public int Easting { get; set; } = -1;
    public int Northing { get; set; } = -1;
    public int Date { get; set; } = -1;
    public int Note { get; set; } = -1;
    public int Recorder { get; set; } = -1;
    public int Determiner { get; set; } = -1;
    public int Abundance { get; set; } = -1;
    public int Habitat { get; set; } = -1;

    /// <summary>0.14.0: present, treated or no longer found (monitoring tables).</summary>
    public int Status { get; set; } = -1;
    public CoordinateKind Coordinates { get; set; } = CoordinateKind.Auto;
}

public sealed record ImportedRow(int RowNumber, string Group, double? Latitude, double? Longitude, DateTime? Date, string? Note,
    string? OriginalPosition, double? UncertaintyM, string? Problem,
    string? Recorder = null, string? Determiner = null, string? Abundance = null, string? Habitat = null,
    SiteStatus Status = SiteStatus.Present)
{
    /// <summary>Copies the row into a record of a study.</summary>
    public StudyRecord ToRecord(string source, long studyId = 0) => new()
    {
        StudyId = studyId, Group = Group, Latitude = Latitude ?? 0, Longitude = Longitude ?? 0, Date = Date, Note = Note,
        Source = "Table: " + source, OriginalPosition = OriginalPosition, UncertaintyM = UncertaintyM,
        Recorder = Recorder, Determiner = Determiner, Abundance = Abundance, Habitat = Habitat, Status = Status,
    };
}

/// <summary>A colleague's table (CSV, TSV or Excel): reads it, guesses the columns, turns every row into a record.</summary>
public sealed class TableImport
{
    public IReadOnlyList<string> Headers { get; }
    public IReadOnlyList<string[]> Rows { get; }
    public string SourceName { get; }

    private TableImport(string source, IReadOnlyList<string> headers, IReadOnlyList<string[]> rows)
    {
        SourceName = source;
        Headers = headers;
        Rows = rows;
    }

    public static TableImport Load(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        var rows = ext is ".xlsx" or ".xlsm" ? ReadExcel(path) : ReadText(File.ReadAllText(path, Encoding.UTF8));
        rows = rows.Where(r => r.Any(c => !string.IsNullOrWhiteSpace(c))).ToList();
        if (rows.Count == 0)
        {
            throw new InvalidDataException("The file has no rows.");
        }

        var width = rows.Max(r => r.Length);
        var padded = rows.Select(r => r.Length == width ? r : r.Concat(Enumerable.Repeat("", width - r.Length)).ToArray()).ToList();
        return new TableImport(Path.GetFileName(path), padded[0].Select((h, i) => string.IsNullOrWhiteSpace(h) ? $"Column {i + 1}" : h.Trim()).ToList(),
            padded.Skip(1).ToList());
    }

    public static TableImport FromText(string name, string text)
    {
        var rows = ReadText(text);
        return new TableImport(name, rows[0].Select(h => h.Trim()).ToList(), rows.Skip(1).ToList());
    }

    private static List<string[]> ReadExcel(string path)
    {
        using var wb = new XLWorkbook(path);
        var ws = wb.Worksheets.FirstOrDefault(w => w.LastRowUsed() != null) ?? throw new InvalidDataException("The workbook is empty.");
        var range = ws.RangeUsed()!;
        var list = new List<string[]>();
        foreach (var row in range.Rows())
        {
            list.Add(row.Cells().Select(c =>
            {
                if (c.DataType == XLDataType.DateTime)
                {
                    return c.GetDateTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                }

                if (c.DataType == XLDataType.Number)
                {
                    return c.GetDouble().ToString("R", CultureInfo.InvariantCulture);
                }

                return c.GetFormattedString();
            }).ToArray());
        }

        return list;
    }

    /// <summary>CSV with comma, semicolon or tab, quotes allowed (Excel's "Save as CSV" in any locale).</summary>
    internal static List<string[]> ReadText(string text)
    {
        var first = text.Split('\n')[0];
        var sep = new[] { '\t', ';', ',' }.OrderByDescending(c => first.Count(x => x == c)).First();
        var rows = new List<string[]>();
        var cur = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (quoted)
            {
                if (ch == '"' && i + 1 < text.Length && text[i + 1] == '"')
                {
                    cell.Append('"');
                    i++;
                }
                else if (ch == '"')
                {
                    quoted = false;
                }
                else
                {
                    cell.Append(ch);
                }
            }
            else if (ch == '"')
            {
                quoted = true;
            }
            else if (ch == sep)
            {
                cur.Add(cell.ToString());
                cell.Clear();
            }
            else if (ch == '\n')
            {
                cur.Add(cell.ToString().TrimEnd('\r'));
                cell.Clear();
                rows.Add(cur.ToArray());
                cur.Clear();
            }
            else
            {
                cell.Append(ch);
            }
        }

        if (cell.Length > 0 || cur.Count > 0)
        {
            cur.Add(cell.ToString().TrimEnd('\r'));
            rows.Add(cur.ToArray());
        }

        return rows;
    }

    // ----- Guessing the columns -----

    private static readonly string[] GroupNames = { "species", "scientific name", "scientificname", "taxon", "taxon name", "taxonname", "latin name", "name", "species name", "common name", "group" };
    private static readonly string[] LatNames = { "latitude", "lat", "decimallatitude", "decimal latitude", "y", "lat_dd", "latitude (dd)" };
    private static readonly string[] LonNames = { "longitude", "lon", "long", "lng", "decimallongitude", "decimal longitude", "x", "lon_dd", "longitude (dd)" };
    private static readonly string[] RefNames = { "grid reference", "gridref", "grid ref", "gridreference", "grid_ref", "osgr", "irish grid reference", "grid", "location", "ref" };
    private static readonly string[] EastNames = { "easting", "east", "itm easting", "itm_e", "e", "x_itm", "itm x" };
    private static readonly string[] NorthNames = { "northing", "north", "itm northing", "itm_n", "n", "y_itm", "itm y" };
    private static readonly string[] DateNames = { "date", "eventdate", "event date", "date recorded", "recorded", "survey date", "observation date", "year" };
    private static readonly string[] NoteNames = { "note", "notes", "comment", "comments", "remarks", "site", "site name", "locality" };
    private static readonly string[] RecorderNames = { "recorder", "recorded by", "recordedby", "observer", "collector", "surveyor", "recorders" };
    private static readonly string[] DeterminerNames = { "determiner", "identified by", "identifiedby", "determined by", "det.", "det", "verifier" };
    private static readonly string[] AbundanceNames = { "abundance", "count", "quantity", "organismquantity", "number", "individuals", "cover", "dafor", "domin" };
    private static readonly string[] HabitatNames = { "habitat", "habitat type", "vegetation", "biotope" };
    private static readonly string[] StatusNames = { "status", "state", "treatment", "management", "outcome", "occurrencestatus", "occurrence status", "condition" };

    public ColumnMap Guess()
    {
        int Find(string[] names, params int[] skip)
        {
            for (var pass = 0; pass < 2; pass++)
            {
                for (var i = 0; i < Headers.Count; i++)
                {
                    if (skip.Contains(i))
                    {
                        continue;
                    }

                    var h = Headers[i].Trim().ToLowerInvariant();
                    if (pass == 0 ? names.Contains(h) : names.Any(n => n.Length > 3 && h.Contains(n, StringComparison.Ordinal)))
                    {
                        return i;
                    }
                }
            }

            return -1;
        }

        var map = new ColumnMap
        {
            Group = Find(GroupNames),
            Latitude = Find(LatNames),
            Longitude = Find(LonNames),
            GridRef = Find(RefNames),
            Date = Find(DateNames),
        };
        map.Easting = Find(EastNames, map.Latitude, map.Longitude);
        map.Northing = Find(NorthNames, map.Latitude, map.Longitude, map.Easting);
        map.Note = Find(NoteNames, map.Group, map.GridRef);
        map.Recorder = Find(RecorderNames, map.Group);
        map.Determiner = Find(DeterminerNames, map.Group, map.Recorder);
        map.Abundance = Find(AbundanceNames, map.Group, map.Latitude, map.Longitude, map.Easting, map.Northing);
        map.Habitat = Find(HabitatNames, map.Group, map.Note);
        map.Status = Find(StatusNames, map.Group, map.Note, map.Habitat, map.Abundance);

        // a "location" column that holds no grid references is a place name: a note, not a position
        if (map.GridRef >= 0 && !Rows.Take(20).Any(r => GridRef.Parse(r[map.GridRef]) != null))
        {
            if (map.Note < 0)
            {
                map.Note = map.GridRef;
            }

            map.GridRef = -1;
        }

        // x / y that are really degrees
        if (map.Latitude >= 0 && map.Longitude >= 0 && !Rows.Take(20).Any(r => ParseDegrees(r[map.Latitude], true) != null))
        {
            if (map.Easting < 0)
            {
                (map.Easting, map.Northing) = (map.Longitude, map.Latitude);
            }

            map.Latitude = map.Longitude = -1;
        }

        return map;
    }

    // ----- Reading the rows -----

    public IReadOnlyList<ImportedRow> Read(ColumnMap map)
    {
        var list = new List<ImportedRow>();
        for (var i = 0; i < Rows.Count; i++)
        {
            var r = Rows[i];
            string Cell(int c) => c >= 0 && c < r.Length ? r[c].Trim() : "";
            var group = Cell(map.Group);
            var note = Cell(map.Note);
            var (lat, lon, original, unc, problem) = Position(map, Cell);
            var date = ParseDate(Cell(map.Date));
            string? Opt(int c) => Cell(c) is { Length: > 0 } v ? v : null;
            list.Add(new ImportedRow(i + 2, group.Length > 0 ? group : "Unnamed", lat, lon, date, note.Length > 0 ? note : null, original, unc,
                lat == null ? problem ?? "No position" : null, Opt(map.Recorder), Opt(map.Determiner), Opt(map.Abundance), Opt(map.Habitat),
                SiteStatusText.Parse(Cell(map.Status))));
        }

        return list;
    }

    private static (double? Lat, double? Lon, string? Original, double? Unc, string? Problem) Position(ColumnMap map, Func<int, string> cell)
    {
        var kind = map.Coordinates;
        if ((kind is CoordinateKind.Auto or CoordinateKind.Degrees) && map.Latitude >= 0 && map.Longitude >= 0)
        {
            var lat = ParseDegrees(cell(map.Latitude), true);
            var lon = ParseDegrees(cell(map.Longitude), false);
            if (lat != null && lon != null)
            {
                return (lat, lon, null, null, null);
            }

            if (kind == CoordinateKind.Degrees)
            {
                return (null, null, null, null, $"Cannot read \"{cell(map.Latitude)}, {cell(map.Longitude)}\" as degrees");
            }
        }

        if ((kind is CoordinateKind.Auto or CoordinateKind.GridReference) && map.GridRef >= 0)
        {
            var g = GridRef.Parse(cell(map.GridRef));
            if (g != null)
            {
                return (g.Latitude, g.Longitude, cell(map.GridRef), g.SquareM / Math.Sqrt(2), null);
            }

            if (kind == CoordinateKind.GridReference || map.Easting < 0)
            {
                return (null, null, null, null, $"Cannot read \"{cell(map.GridRef)}\" as a grid reference");
            }
        }

        if (map.Easting >= 0 && map.Northing >= 0 &&
            double.TryParse(cell(map.Easting).Replace(" ", "", StringComparison.Ordinal), NumberStyles.Float, CultureInfo.InvariantCulture, out var e) &&
            double.TryParse(cell(map.Northing).Replace(" ", "", StringComparison.Ordinal), NumberStyles.Float, CultureInfo.InvariantCulture, out var n))
        {
            var sys = kind switch
            {
                CoordinateKind.Itm => GridSystem.Itm,
                CoordinateKind.IrishGridEN => GridSystem.Irish,
                CoordinateKind.BritishGridEN => GridSystem.British,
                // ITM eastings in Ireland run from about 410,000 to 770,000, Irish Grid ones from 0 to 370,000
                _ => e is > 400000 and < 800000 && n is > 500000 and < 1000000 ? GridSystem.Itm
                    : e is >= 0 and < 400000 && n is >= 0 and < 500000 ? GridSystem.Irish
                    : (GridSystem?)null,
            };
            if (sys == null)
            {
                return (null, null, null, null, "Easting and northing in an unknown grid: choose the coordinate system");
            }

            var (lat, lon) = sys.ToWgs84(e, n);
            return (lat, lon, string.Create(CultureInfo.InvariantCulture, $"{sys.Name} {e:0} {n:0}"), null, null);
        }

        return (null, null, null, null, null);
    }

    private static readonly Regex Dms = new(@"^\s*(?<h1>[NSEW])?\s*(?<d>-?\d+(?:[.,]\d+)?)\s*[°º:\s]\s*(?:(?<m>\d+(?:[.,]\d+)?)\s*['′:\s]?\s*(?:(?<s>\d+(?:[.,]\d+)?)\s*(?:""|″|'')?)?)?\s*(?<h2>[NSEW])?\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>51.706, 51,706, -8.52, 51°42'21.6"N, 51 42 21.6 N, N51 42.36, 8.52W.</summary>
    public static double? ParseDegrees(string? text, bool isLatitude)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var t = text.Trim();
        double v;
        var hemi = char.ToUpperInvariant(t[^1]);
        var plain = hemi is 'N' or 'S' or 'E' or 'W' ? t[..^1].Trim() : t;
        if (double.TryParse(plain.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v))
        {
            if (hemi is 'S' or 'W')
            {
                v = -Math.Abs(v);
            }
        }
        else
        {
            var m = Dms.Match(t);
            if (!m.Success)
            {
                return null;
            }

            double P(string g) => m.Groups[g].Success && m.Groups[g].Value.Length > 0 ? double.Parse(m.Groups[g].Value.Replace(',', '.'), CultureInfo.InvariantCulture) : 0;
            var d = P("d");
            v = Math.Abs(d) + P("m") / 60 + P("s") / 3600;
            var h = (m.Groups["h1"].Value + m.Groups["h2"].Value).ToUpperInvariant();
            if (d < 0 || h.Contains('S', StringComparison.Ordinal) || h.Contains('W', StringComparison.Ordinal))
            {
                v = -v;
            }
        }

        return Math.Abs(v) <= (isLatitude ? 90 : 180) ? v : null;
    }

    private static readonly string[] DateFormats =
    {
        "yyyy-MM-dd", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm", "dd/MM/yyyy", "d/M/yyyy", "dd.MM.yyyy", "d.M.yyyy",
        "dd-MM-yyyy", "yyyy/MM/dd", "d MMM yyyy", "dd MMM yyyy", "d MMMM yyyy", "MMM yyyy", "yyyy-MM", "yyyy",
    };

    /// <summary>Day first, as written in Ireland and most of Europe. A bare year gives 1 January.</summary>
    public static DateTime? ParseDate(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var t = text.Trim();
        if (DateTime.TryParseExact(t, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var d) ||
            DateTime.TryParseExact(t, DateFormats, CultureInfo.GetCultureInfo("en-IE"), DateTimeStyles.AllowWhiteSpaces, out d))
        {
            return d;
        }

        // Excel serial dates
        if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial) && serial is > 20000 and < 80000)
        {
            return DateTime.FromOADate(serial);
        }

        return null;
    }
}
