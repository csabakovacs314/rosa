using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Rosa.Core.Figures;

namespace Rosa.Core.Species;

public enum GbifProblem
{
    /// <summary>No connection, or GBIF did not answer in time.</summary>
    Offline,
    /// <summary>GBIF asked to slow down (HTTP 429).</summary>
    Busy,
    /// <summary>GBIF answered with an error.</summary>
    Server,
    /// <summary>The answer could not be read.</summary>
    BadAnswer,
}

public sealed class GbifException : Exception
{
    public GbifException(GbifProblem problem, string message, Exception? inner = null) : base(message, inner) => Problem = problem;

    public GbifProblem Problem { get; }
}

/// <summary>A species name as GBIF understands it.</summary>
public sealed record GbifMatch(long TaxonKey, string Name, bool Exact);

/// <summary>
/// 0.14.0: published records of a species in an area, from the GBIF occurrence search (https://api.gbif.org/v1, free,
/// no key). Only a species key and a latitude and longitude box are sent: no photos, no positions of the study's records.
/// GBIF gives at most 300 records per request; <see cref="MaxRecords"/> bounds how many are fetched for one species.
/// </summary>
public sealed class GbifClient : IDisposable
{
    public const string BaseUrl = "https://api.gbif.org/v1/";
    public const int PageSize = 300;
    public const int MaxRecords = 3000;

    /// <summary>Tests put a fake handler here so no request leaves the machine.</summary>
    public static HttpMessageHandler? HandlerOverride { get; set; }

    private readonly HttpClient _http;

    public GbifClient(HttpMessageHandler? handler = null)
    {
        var h = handler ?? HandlerOverride;
        _http = h != null ? new HttpClient(h, disposeHandler: false) : new HttpClient();
        _http.Timeout = TimeSpan.FromSeconds(45);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("ROSA/" + (typeof(GbifClient).Assembly.GetName().Version?.ToString(3) ?? "0"));
    }

    public void Dispose() => _http.Dispose();

    /// <summary>Looks a name up in the GBIF backbone (for names the offline plant list does not have: animals, fungi, new names).</summary>
    public async Task<GbifMatch?> MatchAsync(string name, CancellationToken ct = default)
    {
        using var doc = await GetAsync($"{BaseUrl}species/match?name={Uri.EscapeDataString(name.Trim())}", ct).ConfigureAwait(false);
        var root = doc.RootElement;
        // the v1 answer has usageKey and matchType at the top; newer answers nest them in "usage" and "diagnostics"
        var usage = root.TryGetProperty("usage", out var u) && u.ValueKind == JsonValueKind.Object ? u : root;
        var key = Long(usage, "acceptedUsageKey") ?? Long(usage, "usageKey") ?? Long(usage, "key");
        var matchType = Text(root, "matchType") ?? (root.TryGetProperty("diagnostics", out var d) ? Text(d, "matchType") : null) ?? "";
        if (key == null || matchType.Equals("NONE", StringComparison.OrdinalIgnoreCase) || matchType.Equals("HIGHERRANK", StringComparison.OrdinalIgnoreCase))
        {
            return null; // a match to the genus or family only would bring records of other species
        }

        // for a synonym the key above is the accepted species; "species" is its name ("Reynoutria japonica" for "Fallopia japonica")
        var matched = Text(usage, "species") ?? Text(usage, "canonicalName") ?? Text(usage, "scientificName") ?? Text(usage, "name") ?? name;
        return new GbifMatch(key.Value, matched, matchType.Equals("EXACT", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Records of one species (and its synonyms and subspecies) with coordinates inside the box, present and without
    /// known coordinate problems. Stops at <see cref="MaxRecords"/>; the fetch then says how many there are in all.
    /// </summary>
    public async Task<(KnownFetch Fetch, List<KnownRecord> Records)> FetchAsync(string group, GbifMatch match,
        (double S, double W, double N, double E) box, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var records = new List<KnownRecord>();
        var seen = new HashSet<long>();
        var total = 0;
        string F(double v) => v.ToString("0.#####", CultureInfo.InvariantCulture);
        var query = new StringBuilder($"{BaseUrl}occurrence/search?taxonKey={match.TaxonKey.ToString(CultureInfo.InvariantCulture)}")
            .Append("&hasCoordinate=true&hasGeospatialIssue=false&occurrenceStatus=PRESENT")
            .Append($"&decimalLatitude={F(box.S)},{F(box.N)}&decimalLongitude={F(box.W)},{F(box.E)}")
            .Append(CultureInfo.InvariantCulture, $"&limit={PageSize}").ToString();
        for (var offset = 0; offset < MaxRecords; offset += PageSize)
        {
            ct.ThrowIfCancellationRequested();
            using var doc = await GetAsync(query + "&offset=" + offset.ToString(CultureInfo.InvariantCulture), ct).ConfigureAwait(false);
            var root = doc.RootElement;
            total = (int)Math.Min(int.MaxValue, Long(root, "count") ?? 0);
            if (!root.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
            {
                throw new GbifException(GbifProblem.BadAnswer, "GBIF sent an answer ROSA could not read.");
            }

            var got = 0;
            foreach (var r in results.EnumerateArray())
            {
                got++;
                var key = Long(r, "key");
                if (key == null || !seen.Add(key.Value) || Number(r, "decimalLatitude") is not { } lat || Number(r, "decimalLongitude") is not { } lon)
                {
                    continue;
                }

                records.Add(new KnownRecord
                {
                    Group = group,
                    Latitude = lat,
                    Longitude = lon,
                    Year = Long(r, "year") is { } y && y is > 1500 and < 2200 ? (int)y : null,
                    GbifKey = key.Value,
                    DatasetKey = Text(r, "datasetKey"),
                });
            }

            progress?.Report($"{group}: {records.Count} of {Math.Min(total, MaxRecords)}");
            var end = root.TryGetProperty("endOfRecords", out var e) && e.ValueKind == JsonValueKind.True;
            if (end || got == 0)
            {
                break;
            }
        }

        var fetch = new KnownFetch
        {
            Group = group, TaxonKey = match.TaxonKey, MatchedName = match.Name, FetchedUtc = DateTime.UtcNow,
            South = box.S, West = box.W, North = box.N, East = box.E, Total = Math.Max(total, records.Count), Fetched = records.Count,
        };
        return (fetch, records);
    }

    /// <summary>
    /// 0.15.0, field days: the plant species GBIF has published records of near a place, with how many records each
    /// (one request, counted by GBIF: occurrence search with limit 0 and a speciesKey facet). Only the place is sent.
    /// </summary>
    public async Task<List<(long SpeciesKey, int Records)>> NearbySpeciesAsync(double lat, double lon, double radiusKm, int max = 150, CancellationToken ct = default)
    {
        var box = GeoMath.Box(new[] { (lat, lon) }, radiusKm);
        var url = string.Create(CultureInfo.InvariantCulture,
            $"{BaseUrl}occurrence/search?kingdomKey=6&hasCoordinate=true&hasGeospatialIssue=false&occurrenceStatus=PRESENT" +
            $"&decimalLatitude={box.S:0.#####},{box.N:0.#####}&decimalLongitude={box.W:0.#####},{box.E:0.#####}" +
            $"&limit=0&facet=speciesKey&speciesKey.facetLimit={Math.Clamp(max, 1, 1000)}");
        using var doc = await GetAsync(url, ct).ConfigureAwait(false);
        var list = new List<(long, int)>();
        if (doc.RootElement.TryGetProperty("facets", out var facets) && facets.ValueKind == JsonValueKind.Array)
        {
            foreach (var f in facets.EnumerateArray())
            {
                if (!f.TryGetProperty("counts", out var counts) || counts.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var c in counts.EnumerateArray())
                {
                    var name = Text(c, "name");
                    if (long.TryParse(name, NumberStyles.Integer, CultureInfo.InvariantCulture, out var key) && Long(c, "count") is { } n)
                    {
                        list.Add((key, (int)Math.Min(n, int.MaxValue)));
                    }
                }
            }
        }

        return list;
    }

    private async Task<JsonDocument> GetAsync(string url, CancellationToken ct)
    {
        HttpResponseMessage response;
        try
        {
            response = await _http.GetAsync(url, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new GbifException(GbifProblem.Offline, "GBIF could not be reached. Check the internet connection and try again.", ex);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new GbifException(GbifProblem.Offline, "GBIF did not answer in time. Try again in a moment.", ex);
        }

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                throw new GbifException(GbifProblem.Busy, "GBIF is busy and asked to slow down. Try again in a few minutes.");
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new GbifException(GbifProblem.Server, $"GBIF answered with an error ({(int)response.StatusCode}). Try again later.");
            }

            try
            {
                var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
                return JsonDocument.Parse(bytes);
            }
            catch (JsonException ex)
            {
                throw new GbifException(GbifProblem.BadAnswer, "GBIF sent an answer ROSA could not read.", ex);
            }
        }
    }

    private static long? Long(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : null;

    private static double? Number(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var n) ? n : null;

    private static string? Text(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}

/// <summary>What to write when published records from GBIF are used in a paper.</summary>
public static class GbifCitation
{
    public const string GuidelinesUrl = "https://www.gbif.org/citation-guidelines";
    public const string DerivedDatasetUrl = "https://www.gbif.org/derived-dataset/register";

    /// <summary>How many of the records used came from each GBIF dataset, most first.</summary>
    public static List<(string DatasetKey, int Records)> Datasets(IEnumerable<KnownRecord> known) =>
        known.Where(k => !string.IsNullOrEmpty(k.DatasetKey))
            .GroupBy(k => k.DatasetKey!, StringComparer.OrdinalIgnoreCase)
            .Select(g => (g.Key, g.Count()))
            .OrderByDescending(x => x.Item2).ThenBy(x => x.Key, StringComparer.Ordinal).ToList();

    /// <summary>"datasetKey,count" lines: the list GBIF asks for when a derived dataset (one DOI to cite) is registered.</summary>
    public static string DatasetsCsv(IEnumerable<KnownRecord> known)
    {
        var sb = new StringBuilder("datasetKey,count\r\n");
        foreach (var (key, n) in Datasets(known))
        {
            sb.Append(key).Append(',').Append(n.ToString(CultureInfo.InvariantCulture)).Append("\r\n");
        }

        return sb.ToString();
    }

    /// <summary>One sentence for a caption or a methods section.</summary>
    public static string Sentence(IReadOnlyList<KnownFetch> fetches, IReadOnlyList<KnownRecord> known)
    {
        if (fetches.Count == 0)
        {
            return "";
        }

        var day = fetches.Max(f => f.FetchedUtc).ToLocalTime().ToString("d MMMM yyyy", Rosa.Core.Text.L.ExportCulture);
        var datasets = Datasets(known).Count;
        return $"Published records: GBIF.org occurrence search, accessed {day} ({known.Count.ToString("N0", CultureInfo.InvariantCulture)} records" +
               (datasets > 0 ? $" from {datasets} dataset{(datasets == 1 ? "" : "s")}" : "") + ").";
    }
}
