using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Rosa.Core.Models;

namespace Rosa.Core.Species;

/// <summary>Why an identification did not give suggestions.</summary>
public enum PlantNetProblem
{
    NoKey,
    KeyRejected,
    NoPlantFound,
    DailyLimit,
    TooLarge,
    BadRequest,
    Offline,
    ServiceError,
}

public sealed class PlantNetException : Exception
{
    public PlantNetException(PlantNetProblem problem, string message, Exception? inner = null) : base(message, inner) => Problem = problem;

    public PlantNetProblem Problem { get; }

    /// <summary>When the daily quota comes back (from Retry-After), for <see cref="PlantNetProblem.DailyLimit"/>.</summary>
    public DateTimeOffset? RetryAfter { get; init; }
}

/// <summary>One picture to send: a JPEG copy without metadata, and the organ it shows.</summary>
public sealed record PlantNetImage(byte[] Jpeg, string Organ = "auto");

/// <summary>What Pl@ntNet answered.</summary>
public sealed record PlantNetAnswer(IReadOnlyList<PlantSuggestion> Suggestions, string? BestMatch, string? Engine, int? Remaining, string? PredictedOrgan);

/// <summary>A Pl@ntNet flora ("project"): a list of species for an area or a theme.</summary>
public sealed record PlantNetFlora(string Id, string Title, int? SpeciesCount)
{
    public string Display => SpeciesCount is { } n ? $"{Title} ({n.ToString("N0", CultureInfo.InvariantCulture)} species)" : Title;
    public override string ToString() => Rosa.Core.Text.L.T(Display);
}

/// <summary>
/// Client for the Pl@ntNet identification API (https://my.plantnet.org). Each user brings a free key
/// (500 identifications a day). The key is sent as a query parameter, as the API asks, and never written to logs.
/// </summary>
public sealed class PlantNetClient : IDisposable
{
    public const string BaseUrl = "https://my-api.plantnet.org/v2/";
    public const string SignUpUrl = "https://my.plantnet.org/";
    public const int MaxImages = 5;
    public static readonly string[] Organs = { "auto", "leaf", "flower", "fruit", "bark" };

    /// <summary>The flora used when the user has not picked one: the whole world.</summary>
    public static readonly PlantNetFlora AllFloras = new("all", "All floras (worldwide)", null);

    /// <summary>Tests put a fake handler here so no request leaves the machine.</summary>
    public static HttpMessageHandler? HandlerOverride { get; set; }

    private readonly HttpClient _http;
    private readonly string _key;

    public PlantNetClient(string apiKey, HttpMessageHandler? handler = null)
    {
        _key = apiKey?.Trim() ?? "";
        var h = handler ?? HandlerOverride;
        _http = h != null ? new HttpClient(h, disposeHandler: false) : new HttpClient();
        _http.Timeout = TimeSpan.FromSeconds(60);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("ROSA/" + (typeof(PlantNetClient).Assembly.GetName().Version?.ToString(3) ?? "0"));
    }

    public void Dispose() => _http.Dispose();

    /// <summary>
    /// Sends 1 to 5 pictures of the same plant. noReject = true asks for species even when Pl@ntNet thinks the
    /// picture shows no plant (its own advice for research use, when a real plant was rejected).
    /// </summary>
    public async Task<PlantNetAnswer> IdentifyAsync(IReadOnlyList<PlantNetImage> images, string project = "all", bool noReject = false,
        string lang = "en", int results = 5, CancellationToken ct = default, bool relatedImages = false)
    {
        if (_key.Length == 0)
        {
            throw new PlantNetException(PlantNetProblem.NoKey, "Add your own free Pl@ntNet key in Settings > Licence and online services.");
        }

        if (images.Count is < 1 or > MaxImages)
        {
            throw new ArgumentException($"Pl@ntNet takes 1 to {MaxImages} pictures of the same plant.", nameof(images));
        }

        var flora = string.IsNullOrWhiteSpace(project) ? "all" : project.Trim();
        var url = $"{BaseUrl}identify/{Uri.EscapeDataString(flora)}?api-key={Uri.EscapeDataString(_key)}&lang={Uri.EscapeDataString(lang)}" +
                  $"&nb-results={Math.Clamp(results, 1, 20)}&include-related-images={(relatedImages ? "true" : "false")}&no-reject={(noReject ? "true" : "false")}";
        using var form = new MultipartFormDataContent();
        for (var i = 0; i < images.Count; i++)
        {
            var part = new ByteArrayContent(images[i].Jpeg);
            part.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            form.Add(part, "images", $"photo{i + 1}.jpg");
        }

        foreach (var img in images)
        {
            form.Add(new StringContent(Organs.Contains(img.Organ) ? img.Organ : "auto"), "organs");
        }

        HttpResponseMessage response;
        try
        {
            response = await _http.PostAsync(url, form, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new PlantNetException(PlantNetProblem.Offline, "Pl@ntNet could not be reached. Check the internet connection and try again.", ex);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new PlantNetException(PlantNetProblem.Offline, "Pl@ntNet did not answer within a minute. Try again later.", ex);
        }

        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                return Parse(body);
            }

            throw Problem(response, body);
        }
    }

    /// <summary>The floras Pl@ntNet offers, sorted by how well they fit this place when one is given (does not use the quota).</summary>
    public async Task<IReadOnlyList<PlantNetFlora>> FlorasAsync(double? lat = null, double? lon = null, string lang = "en", CancellationToken ct = default)
    {
        if (_key.Length == 0)
        {
            throw new PlantNetException(PlantNetProblem.NoKey, "Add your own free Pl@ntNet key first.");
        }

        var url = $"{BaseUrl}projects?api-key={Uri.EscapeDataString(_key)}&lang={Uri.EscapeDataString(lang)}";
        if (lat is { } la && lon is { } lo)
        {
            url += $"&lat={la.ToString("0.###", CultureInfo.InvariantCulture)}&lon={lo.ToString("0.###", CultureInfo.InvariantCulture)}";
        }

        HttpResponseMessage response;
        try
        {
            response = await _http.GetAsync(url, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new PlantNetException(PlantNetProblem.Offline, "Pl@ntNet could not be reached. Check the internet connection and try again.", ex);
        }

        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw Problem(response, body);
            }

            return ParseFloras(body);
        }
    }

    private static PlantNetException Problem(HttpResponseMessage response, string body)
    {
        var detail = ErrorMessage(body);
        return response.StatusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                new PlantNetException(PlantNetProblem.KeyRejected, "Pl@ntNet did not accept the key. Check it in Settings > Licence and online services (copy it again from my.plantnet.org)."),
            HttpStatusCode.NotFound =>
                new PlantNetException(PlantNetProblem.NoPlantFound, "Pl@ntNet found no plant in the picture."),
            HttpStatusCode.TooManyRequests =>
                new PlantNetException(PlantNetProblem.DailyLimit, "The daily Pl@ntNet limit of your key is used up. It comes back at midnight UTC.")
                {
                    RetryAfter = response.Headers.RetryAfter?.Date ??
                                 (response.Headers.RetryAfter?.Delta is { } d ? DateTimeOffset.UtcNow + d : null),
                },
            HttpStatusCode.RequestEntityTooLarge or HttpStatusCode.RequestUriTooLong =>
                new PlantNetException(PlantNetProblem.TooLarge, "The pictures are too large for Pl@ntNet. Send fewer at once."),
            HttpStatusCode.BadRequest or HttpStatusCode.UnsupportedMediaType =>
                new PlantNetException(PlantNetProblem.BadRequest, "Pl@ntNet could not read the request" + (detail != null ? $": {detail}" : ".")),
            _ => new PlantNetException(PlantNetProblem.ServiceError,
                $"Pl@ntNet answered with an error ({(int)response.StatusCode}). Try again later" + (detail != null ? $": {detail}" : ".")),
        };
    }

    private static string? ErrorMessage(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String
                ? m.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Reads the JSON of POST /v2/identify.</summary>
    public static PlantNetAnswer Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var list = new List<PlantSuggestion>();
        if (root.TryGetProperty("results", out var results) && results.ValueKind == JsonValueKind.Array)
        {
            foreach (var r in results.EnumerateArray())
            {
                if (!r.TryGetProperty("species", out var sp) || sp.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var name = Str(sp, "scientificNameWithoutAuthor");
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                var common = new List<string>();
                if (sp.TryGetProperty("commonNames", out var cn) && cn.ValueKind == JsonValueKind.Array)
                {
                    common.AddRange(cn.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).Where(x => x.Length > 0).Take(4));
                }

                long? gbif = null;
                if (r.TryGetProperty("gbif", out var g) && g.ValueKind == JsonValueKind.Object && g.TryGetProperty("id", out var gid))
                {
                    gbif = gid.ValueKind switch
                    {
                        JsonValueKind.Number when gid.TryGetInt64(out var n) => n,
                        JsonValueKind.String when long.TryParse(gid.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) => n,
                        _ => null,
                    };
                }

                var pictures = new List<PlantImage>();
                if (r.TryGetProperty("images", out var imgs) && imgs.ValueKind == JsonValueKind.Array)
                {
                    foreach (var im in imgs.EnumerateArray().Take(4))
                    {
                        if (im.ValueKind == JsonValueKind.Object && im.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.Object &&
                            Str(u, "s") is { Length: > 0 } small && small.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                        {
                            var credit = Str(im, "citation") ?? Str(im, "author");
                            pictures.Add(new PlantImage(small, Str(u, "m"), Str(im, "organ"), credit));
                        }
                    }
                }

                list.Add(new PlantSuggestion
                {
                    Images = pictures,
                    Name = name.Trim(),
                    Author = Str(sp, "scientificNameAuthorship"),
                    Family = sp.TryGetProperty("family", out var fam) && fam.ValueKind == JsonValueKind.Object ? Str(fam, "scientificNameWithoutAuthor") ?? Str(fam, "scientificName") : null,
                    Score = r.TryGetProperty("score", out var s) && s.ValueKind == JsonValueKind.Number ? Math.Clamp(s.GetDouble(), 0, 1) : 0,
                    GbifId = gbif,
                    CommonNames = common,
                });
            }
        }

        string? organ = null;
        if (root.TryGetProperty("predictedOrgans", out var po) && po.ValueKind == JsonValueKind.Array)
        {
            organ = po.EnumerateArray().Where(o => o.ValueKind == JsonValueKind.Object)
                .OrderByDescending(o => o.TryGetProperty("score", out var sc) && sc.ValueKind == JsonValueKind.Number ? sc.GetDouble() : 0)
                .Select(o => Str(o, "organ")).FirstOrDefault(o => o != null);
        }

        int? remaining = root.TryGetProperty("remainingIdentificationRequests", out var rem) && rem.ValueKind == JsonValueKind.Number && rem.TryGetInt32(out var rr) ? rr : null;
        return new PlantNetAnswer(list.OrderByDescending(x => x.Score).ToList(), Str(root, "bestMatch"), Str(root, "version"), remaining, organ);
    }

    /// <summary>Reads GET /v2/projects: a flat list, or groups with a "projects" array.</summary>
    public static IReadOnlyList<PlantNetFlora> ParseFloras(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var found = new List<PlantNetFlora>();
        void Add(JsonElement p)
        {
            if (p.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            if (p.TryGetProperty("projects", out var inner) && inner.ValueKind == JsonValueKind.Array)
            {
                foreach (var x in inner.EnumerateArray())
                {
                    Add(x);
                }

                return;
            }

            var id = Str(p, "id");
            if (id == null)
            {
                return;
            }

            int? n = p.TryGetProperty("speciesCount", out var c) && c.ValueKind == JsonValueKind.Number && c.TryGetInt32(out var cc) ? cc : null;
            found.Add(new PlantNetFlora(id, Str(p, "title") ?? id, n));
        }

        if (doc.RootElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var p in doc.RootElement.EnumerateArray())
            {
                Add(p);
            }
        }

        return found.DistinctBy(f => f.Id).ToList();
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;
}
