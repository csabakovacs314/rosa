using System.Text.Json;
using System.Text.Json.Serialization;

namespace Rosa.Core.Figures;

/// <summary>
/// A study: the records (photos and points from tables) behind one paper, the symbol of each group (species)
/// and the figures made from them. "My figures" is the study used when the person never makes one.
/// </summary>
public sealed class Study
{
    public long Id { get; set; }
    public string Name { get; set; } = "My figures";
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public string? Notes { get; set; }
}

/// <summary>How the points of one group (usually a species) look on every figure of a study.</summary>
public sealed class GroupStyle
{
    public string Name { get; set; } = "";
    public MarkerShape Shape { get; set; } = MarkerShape.Circle;

    /// <summary>"#RRGGBB".</summary>
    public string Colour { get; set; } = "#0072B2";

    /// <summary>Scientific names are written in italics. Null: decided from the name (two words, first capitalised).</summary>
    public bool? Italic { get; set; }

    public int Sort { get; set; }

    public bool IsItalic => Italic ?? LooksScientific(Name);

    /// <summary>"Reynoutria japonica", "Impatiens glandulifera subsp. x": a capitalised genus and a lower-case epithet.</summary>
    public static bool LooksScientific(string name)
    {
        var w = name.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        // the epithet has a Latin ending: japonica, glandulifera, mantegazzianum, carolinensis, nuttallii, fragrans, vison
        return w.Length >= 2 && w[0].Length > 1 && char.IsUpper(w[0][0]) && w[0].Skip(1).All(char.IsLower) &&
               w[1].Length > 2 && w[1].All(c => char.IsLower(c) || c == '-') &&
               LatinEndings.Any(e => w[1].EndsWith(e, StringComparison.Ordinal));
    }

    private static readonly string[] LatinEndings = { "a", "us", "um", "is", "i", "ae", "es", "ns", "x", "or", "son", "on" };
}

public enum MarkerShape
{
    Circle,
    Triangle,
    Square,
    Diamond,
    InvertedTriangle,
    Star,
    Cross,
    Pentagon,
}

/// <summary>One record: a photo of the library, or a point typed in or imported from a colleague's table.</summary>
public sealed class StudyRecord
{
    public long Id { get; set; }
    public long StudyId { get; set; }

    /// <summary>The library photo, when the record is a photo. Its current position wins over the copy below.</summary>
    public long? PhotoId { get; set; }

    public string Group { get; set; } = "";
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public DateTime? Date { get; set; }
    public string? Note { get; set; }

    /// <summary>"Photo", "Table: knotweed 2025.xlsx", "Map".</summary>
    public string Source { get; set; } = "Map";

    /// <summary>The position as written in the source (a grid reference, DMS), kept for the table export.</summary>
    public string? OriginalPosition { get; set; }

    public double? UncertaintyM { get; set; }
    public bool Visible { get; set; } = true;

    // 0.10.0, Darwin Core recordedBy, identifiedBy, organismQuantity, habitat
    public string? Recorder { get; set; }
    public string? Determiner { get; set; }

    /// <summary>As written: "12 plants", "3 m²", "DAFOR: frequent", "present".</summary>
    public string? Abundance { get; set; }

    public string? Habitat { get; set; }

    /// <summary>0.14.0, monitoring: what was found at this visit. Revisits of the same stand are records near each other.</summary>
    public SiteStatus Status { get; set; }

    /// <summary>0.15.0: "cf." when the name is a best guess that still needs checking (Darwin Core identificationQualifier).</summary>
    public string? Qualifier { get; set; }

    /// <summary>0.15.0: how the name was found, "Pl@ntNet 87 %, checked" (Darwin Core identificationRemarks).</summary>
    public string? IdRemarks { get; set; }
}

/// <summary>What a visit to a stand found. "Gone" is a record of absence: looked for and not found.</summary>
public enum SiteStatus
{
    Present = 0,
    Treated = 1,
    Gone = 2,
}

public static class SiteStatusText
{
    public static readonly string[] Names = { "Present", "Treated", "No longer found" };

    public static string Name(SiteStatus s) => Names[(int)s];

    /// <summary>Reads a status as people write it in tables: "treated", "sprayed 2025", "eradicated", "absent", "not found".</summary>
    public static SiteStatus Parse(string? text)
    {
        var t = (text ?? "").Trim().ToLowerInvariant();
        if (t.Length == 0)
        {
            return SiteStatus.Present;
        }

        if (GoneWords.Any(w => t.Contains(w, StringComparison.Ordinal)))
        {
            return SiteStatus.Gone;
        }

        return TreatedWords.Any(w => t.Contains(w, StringComparison.Ordinal)) ? SiteStatus.Treated : SiteStatus.Present;
    }

    private static readonly string[] GoneWords = { "gone", "absent", "not found", "no longer", "eradicated", "none found", "not present", "extinct", "cleared" };
    private static readonly string[] TreatedWords = { "treat", "spray", "controlled", "cut", "pulled", "removed", "managed", "herbicide", "dug", "mown" };
}

/// <summary>0.14.0: a published record of a species near the study (from GBIF), drawn as a small grey dot behind the study's own records.</summary>
public sealed class KnownRecord
{
    public string Group { get; set; } = "";
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public int? Year { get; set; }

    /// <summary>The GBIF occurrence key: https://www.gbif.org/occurrence/{key}.</summary>
    public long GbifKey { get; set; }

    /// <summary>The dataset the record was published in. GBIF asks users to cite the datasets used.</summary>
    public string? DatasetKey { get; set; }
}

/// <summary>When and for which area the published records of one species were fetched.</summary>
public sealed class KnownFetch
{
    public string Group { get; set; } = "";
    public long TaxonKey { get; set; }
    public string? MatchedName { get; set; }
    public DateTime FetchedUtc { get; set; }
    public double South { get; set; }
    public double West { get; set; }
    public double North { get; set; }
    public double East { get; set; }

    /// <summary>Records GBIF has in the area (may be more than were fetched).</summary>
    public int Total { get; set; }

    public int Fetched { get; set; }
    public bool Truncated => Fetched < Total;
}

/// <summary>A figure: what to show and how it looks. Kept as JSON so new options never need a schema change.</summary>
public sealed class Figure
{
    public long Id { get; set; }
    public long StudyId { get; set; }
    public string Name { get; set; } = "Figure 1";
    public int Sort { get; set; }
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
    public FigureSpec Spec { get; set; } = new();
}

public enum BaseMapKind
{
    /// <summary>Natural Earth coast, lakes, rivers and borders, drawn as lines: offline, crisp at any size, coarse below about 50 km.</summary>
    Plain,
    /// <summary>OpenStreetMap, pale grey: detailed and quiet enough for a paper.</summary>
    LightStreet,
    Street,
    Terrain,
    Satellite,
    None,
}

public enum FigureStyle
{
    /// <summary>Plain base map, shapes differ, prints in grey.</summary>
    Journal,
    /// <summary>Pale street map, coloured symbols, place labels.</summary>
    Report,
    /// <summary>Satellite picture, large numbered symbols.</summary>
    Field,
}

public enum Corner
{
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight,
}

public enum SmallMultiples
{
    None,
    ByYear,
    ByGroup,
}

public sealed class FigureSpec
{
    // ----- Size -----
    public double WidthCm { get; set; } = 16;
    public double HeightCm { get; set; } = 11;
    public int Dpi { get; set; } = 300;

    // ----- Area: centre and the ground distance across the map -----
    public double CentreLat { get; set; } = 51.85;
    public double CentreLon { get; set; } = -8.3;
    public double WidthKm { get; set; } = 60;

    /// <summary>True until the person moves the map: the area then follows the records.</summary>
    public bool AutoArea { get; set; } = true;

    // ----- Look -----
    public FigureStyle Style { get; set; } = FigureStyle.Journal;
    public BaseMapKind BaseMap { get; set; } = BaseMapKind.Plain;
    public bool BlackAndWhite { get; set; }
    public double MarkerSizePt { get; set; } = 7;
    public double FontSizePt { get; set; } = 8;

    // ----- What is on the map -----
    public bool Legend { get; set; } = true;
    public Corner LegendCorner { get; set; } = Corner.TopLeft;
    public string? LegendTitle { get; set; }
    public bool LegendCounts { get; set; } = true;

    /// <summary>0.11.0: an asterisk after invasive species in the legend, with a footnote naming the lists.</summary>
    public bool MarkInvasive { get; set; }
    public bool ScaleBar { get; set; } = true;
    public Corner ScaleCorner { get; set; } = Corner.BottomLeft;
    public bool NorthArrow { get; set; } = true;
    public Corner NorthCorner { get; set; } = Corner.TopRight;
    public bool Inset { get; set; } = true;
    public Corner InsetCorner { get; set; } = Corner.BottomRight;
    public bool Grid { get; set; }
    public bool Numbers { get; set; }
    public bool PlaceLabels { get; set; } = true;
    public bool Frame { get; set; } = true;

    /// <summary>
    /// 0.16.6: symbols that would overlap are moved apart around their common spot, each with a thin line to its true
    /// position, so every record stays visible and countable. On by default (also for figures saved before).
    /// </summary>
    public bool SpreadOverlaps { get; set; } = true;
    public string? Title { get; set; }

    // ----- Records -----
    public List<string> HiddenGroups { get; set; } = new();
    public int? FromYear { get; set; }
    public int? ToYear { get; set; }
    public SmallMultiples Panels { get; set; } = SmallMultiples.None;

    /// <summary>0: points. 1, 2 or 10: presence in grid squares of that size (km), in the national grid where there is one.</summary>
    public int GridSquareKm { get; set; }

    /// <summary>0: exact. Otherwise positions are rounded to this many km (sensitive sites).</summary>
    public int BlurKm { get; set; }

    public string? Caption { get; set; }

    // ----- 0.14.0 -----

    /// <summary>Small grey dots for the published records fetched from GBIF.</summary>
    public bool KnownRecords { get; set; }

    /// <summary>A record with no published record of its species within this many km is worth a mention.</summary>
    public int NoveltyKm { get; set; } = 10;

    /// <summary>Monitoring: symbols filled (present), with a white centre (treated) or hollow (no longer found).</summary>
    public bool StatusSymbols { get; set; }

    /// <summary>Monitoring: one symbol per stand, showing its latest visit.</summary>
    public bool LatestPerSite { get; set; }

    /// <summary>Records of one species within this distance are visits to the same stand.</summary>
    public int SiteRadiusM { get; set; } = 50;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static FigureSpec FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new FigureSpec();
        }

        try
        {
            return JsonSerializer.Deserialize<FigureSpec>(json, Json) ?? new FigureSpec();
        }
        catch (JsonException)
        {
            return new FigureSpec();
        }
    }

    public FigureSpec Clone() => FromJson(ToJson());

    /// <summary>A ready-made look. Keeps the area, size and records.</summary>
    public void ApplyStyle(FigureStyle style)
    {
        Style = style;
        switch (style)
        {
            case FigureStyle.Journal:
                BaseMap = BaseMapKind.Plain;
                BlackAndWhite = false;
                MarkerSizePt = 7;
                PlaceLabels = true;
                Numbers = false;
                Grid = false;
                break;
            case FigureStyle.Report:
                BaseMap = BaseMapKind.LightStreet;
                BlackAndWhite = false;
                MarkerSizePt = 8;
                PlaceLabels = false; // the street map has its own labels
                Numbers = false;
                break;
            case FigureStyle.Field:
                BaseMap = BaseMapKind.Satellite;
                BlackAndWhite = false;
                MarkerSizePt = 10;
                PlaceLabels = true;
                Numbers = true;
                break;
        }
    }

    /// <summary>Common sizes in a document, in cm.</summary>
    public static IReadOnlyList<(string Name, double W, double H)> Sizes { get; } = new[]
    {
        ("Page width, landscape (16 × 11 cm)", 16.0, 11.0),
        ("Page width, square (16 × 16 cm)", 16.0, 16.0),
        ("Full page (16 × 22 cm)", 16.0, 22.0),
        ("Half page width (8 × 8 cm)", 8.0, 8.0),
        ("Slide (25 × 14 cm)", 25.0, 14.06),
    };
}

/// <summary>Symbols given to new groups in turn: shapes differ as well as colours, so a grey print still works.</summary>
public static class GroupDefaults
{
    // Okabe-Ito colours (safe for colour blindness), each with its own shape
    public static readonly (MarkerShape Shape, string Colour)[] Cycle =
    {
        (MarkerShape.Circle, "#0072B2"),
        (MarkerShape.Triangle, "#D55E00"),
        (MarkerShape.Square, "#6A3D9A"),
        (MarkerShape.Diamond, "#009E73"),
        (MarkerShape.InvertedTriangle, "#CC79A7"),
        (MarkerShape.Star, "#E69F00"),
        (MarkerShape.Pentagon, "#56B4E9"),
        (MarkerShape.Cross, "#000000"),
    };

    public static GroupStyle For(string name, int index) => new()
    {
        Name = name,
        Shape = Cycle[index % Cycle.Length].Shape,
        Colour = Cycle[index % Cycle.Length].Colour,
        Sort = index,
    };
}
