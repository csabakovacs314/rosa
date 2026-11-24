using System.Globalization;
using System.IO.Compression;
using System.Reflection;

namespace Rosa.Core.Places;

public sealed record Place(string Name, double Latitude, double Longitude, string CountryCode, string Country, int Population, double DistanceKm)
{
    /// <summary>"Cork, Ireland" or "near Cork, Ireland" when the photo is more than 3 km from the town centre.</summary>
    public string Display => DistanceKm > 3
        ? string.Create(CultureInfo.InvariantCulture, $"{DistanceKm:0} km from {Name}, {Country}")
        : $"{Name}, {Country}";
}

/// <summary>
/// Offline reverse geocoding: the nearest town or city from the GeoNames list of places with 1,000+ inhabitants
/// (CC BY 4.0, geonames.org), bundled with the app. Nothing is sent anywhere.
/// </summary>
public sealed class PlaceIndex
{
    private const double CellDegrees = 1.0;
    private readonly Dictionary<(int, int), List<int>> _cells = new();
    private readonly string[] _names;
    private readonly float[] _lat;
    private readonly float[] _lon;
    private readonly string[] _cc;
    private readonly int[] _pop;
    private readonly Dictionary<string, string> _countries;

    private static readonly Lazy<PlaceIndex> SharedIndex = new(LoadEmbedded, LazyThreadSafetyMode.ExecutionAndPublication);

    public static PlaceIndex Shared => SharedIndex.Value;

    public int Count => _names.Length;

    private PlaceIndex(List<(string Name, float Lat, float Lon, string Cc, int Pop)> rows, Dictionary<string, string> countries)
    {
        _names = new string[rows.Count];
        _lat = new float[rows.Count];
        _lon = new float[rows.Count];
        _cc = new string[rows.Count];
        _pop = new int[rows.Count];
        _countries = countries;
        for (var i = 0; i < rows.Count; i++)
        {
            (_names[i], _lat[i], _lon[i], _cc[i], _pop[i]) = rows[i];
            var key = Cell(rows[i].Lat, rows[i].Lon);
            if (!_cells.TryGetValue(key, out var list))
            {
                _cells[key] = list = new List<int>();
            }

            list.Add(i);
        }
    }

    private static (int, int) Cell(double lat, double lon) =>
        ((int)Math.Floor(lat / CellDegrees), (int)Math.Floor(lon / CellDegrees));

    private static PlaceIndex LoadEmbedded()
    {
        var asm = Assembly.GetExecutingAssembly();
        using var countriesStream = asm.GetManifestResourceStream("Rosa.Core.Places.countries.tsv")!;
        using var cr = new StreamReader(countriesStream);
        var countries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        while (cr.ReadLine() is { } line)
        {
            var c = line.Split('\t');
            if (c.Length >= 2)
            {
                countries[c[0]] = c[1];
            }
        }

        using var gz = new GZipStream(asm.GetManifestResourceStream("Rosa.Core.Places.places.tsv.gz")!, CompressionMode.Decompress);
        using var r = new StreamReader(gz);
        var rows = new List<(string, float, float, string, int)>(180_000);
        while (r.ReadLine() is { } line)
        {
            var c = line.Split('\t');
            if (c.Length < 5)
            {
                continue;
            }

            rows.Add((c[0], float.Parse(c[1], CultureInfo.InvariantCulture), float.Parse(c[2], CultureInfo.InvariantCulture), c[3],
                int.Parse(c[4], CultureInfo.InvariantCulture)));
        }

        return new PlaceIndex(rows, countries);
    }

    private string[]? _folded;

    /// <summary>Lower case without accents: "Kraków" matches "krakow".</summary>
    public static string Fold(string s)
    {
        var d = s.Normalize(System.Text.NormalizationForm.FormD);
        var sb = new System.Text.StringBuilder(d.Length);
        foreach (var ch in d)
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch) != System.Globalization.UnicodeCategory.NonSpacingMark)
            {
                sb.Append(char.ToLowerInvariant(ch));
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// Towns whose name starts with the text (then: contains it), biggest first. "cork", "cork, ie" or
    /// "san jose, cr" narrow by country code or name after a comma.
    /// </summary>
    public List<Place> Search(string text, int max = 8)
    {
        var parts = text.Split(',', 2, StringSplitOptions.TrimEntries);
        var q = Fold(parts[0]);
        var country = parts.Length > 1 ? Fold(parts[1]) : null;
        if (q.Length < 2)
        {
            return new List<Place>();
        }

        var folded = _folded ??= _names.Select(Fold).ToArray();
        bool CountryOk(int i) => country is null or "" ||
                                 Fold(_cc[i]) == country ||
                                 (_countries.TryGetValue(_cc[i], out var cn) && Fold(cn).StartsWith(country, StringComparison.Ordinal));
        var starts = new List<int>();
        var contains = new List<int>();
        for (var i = 0; i < folded.Length; i++)
        {
            if (folded[i].StartsWith(q, StringComparison.Ordinal))
            {
                if (CountryOk(i)) starts.Add(i);
            }
            else if (q.Length >= 3 && folded[i].Contains(q, StringComparison.Ordinal) && CountryOk(i))
            {
                contains.Add(i);
            }
        }

        return starts.OrderByDescending(i => _pop[i]).Concat(contains.OrderByDescending(i => _pop[i]))
            .Take(max)
            .Select(i => new Place(_names[i], _lat[i], _lon[i], _cc[i], _countries.TryGetValue(_cc[i], out var c) ? c : _cc[i], _pop[i], 0))
            .ToList();
    }

    /// <summary>ISO code and English name of every country in the place list.</summary>
    public IReadOnlyDictionary<string, string> Countries => _countries;

    public string CountryName(string? code) => code != null && _countries.TryGetValue(code, out var c) ? c : code ?? "Unknown";

    /// <summary>The biggest places inside a box, largest first (town labels on a figure map).</summary>
    public IReadOnlyList<Place> InBox(double south, double west, double north, double east, int max = 12, int minPopulation = 1000)
    {
        var found = new List<int>();
        for (var cy = (int)Math.Floor(south / CellDegrees); cy <= (int)Math.Floor(north / CellDegrees); cy++)
        {
            for (var cx = (int)Math.Floor(west / CellDegrees); cx <= (int)Math.Floor(east / CellDegrees); cx++)
            {
                if (!_cells.TryGetValue((cy, cx), out var list))
                {
                    continue;
                }

                foreach (var i in list)
                {
                    if (_lat[i] >= south && _lat[i] <= north && _lon[i] >= west && _lon[i] <= east && _pop[i] >= minPopulation)
                    {
                        found.Add(i);
                    }
                }
            }
        }

        return found.OrderByDescending(i => _pop[i]).Take(max)
            .Select(i => new Place(_names[i], _lat[i], _lon[i], _cc[i], _countries.TryGetValue(_cc[i], out var c) ? c : _cc[i], _pop[i], 0))
            .ToList();
    }

    /// <summary>Nearest place within <paramref name="maxKm"/>, or null (at sea, in the wilderness).</summary>
    public Place? Nearest(double lat, double lon, double maxKm = 60)
    {
        var (cy, cx) = Cell(lat, lon);
        var best = -1;
        var bestScore = double.MaxValue;
        var bestKm = 0.0;
        for (var dy = -1; dy <= 1; dy++)
        {
            for (var dx = -1; dx <= 1; dx++)
            {
                var lonCell = cx + dx;
                // wrap around the date line
                if (lonCell < -180) lonCell += 360;
                if (lonCell >= 180) lonCell -= 360;
                if (!_cells.TryGetValue((cy + dy, lonCell), out var list))
                {
                    continue;
                }

                foreach (var i in list)
                {
                    var km = DistanceKm(lat, lon, _lat[i], _lon[i]);
                    if (km > maxKm)
                    {
                        continue;
                    }

                    // Prefer a real town over a tiny hamlet a little closer: distance shrinks slightly with size
                    var score = km / (1 + Math.Log10(Math.Max(1000, _pop[i])) * 0.05);
                    if (score < bestScore)
                    {
                        bestScore = score;
                        best = i;
                        bestKm = km;
                    }
                }
            }
        }

        if (best < 0)
        {
            return null;
        }

        return new Place(_names[best], _lat[best], _lon[best], _cc[best],
            _countries.TryGetValue(_cc[best], out var country) ? country : _cc[best], _pop[best], bestKm);
    }

    public static double DistanceKm(double lat1, double lon1, double lat2, double lon2)
    {
        const double r = 6371.0088;
        var dLat = (lat2 - lat1) * Math.PI / 180;
        var dLon = (lon2 - lon1) * Math.PI / 180;
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                Math.Cos(lat1 * Math.PI / 180) * Math.Cos(lat2 * Math.PI / 180) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * r * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }
}
