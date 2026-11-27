namespace Rosa.Core.Models;

/// <summary>Where the species of a photo came from.</summary>
public enum SpeciesSource
{
    None = 0,

    /// <summary>Typed or chosen by the user.</summary>
    You = 1,

    /// <summary>A Pl@ntNet suggestion the user accepted with "Use".</summary>
    PlantNet = 2,

    /// <summary>Taken once from a tag that is a plant name (0.12.0 upgrade of older libraries).</summary>
    Tag = 3,
}

/// <summary>One species Pl@ntNet proposed for a picture.</summary>
public sealed class PlantSuggestion
{
    /// <summary>Scientific name without the author, e.g. "Impatiens glandulifera".</summary>
    public string Name { get; init; } = "";

    public string? Author { get; init; }
    public string? Family { get; init; }

    /// <summary>0 to 1, as Pl@ntNet gives it.</summary>
    public double Score { get; init; }

    public long? GbifId { get; init; }
    public List<string> CommonNames { get; init; } = new();

    /// <summary>0.15.0: small reference pictures Pl@ntNet showed for the species (when asked for), to compare by eye.</summary>
    public List<PlantImage> Images { get; init; } = new();

    public int Percent => (int)Math.Round(Score * 100, MidpointRounding.AwayFromZero);
}

/// <summary>A reference picture of a species from Pl@ntNet: its small and medium address and who took it.</summary>
public sealed record PlantImage(string Small, string? Medium, string? Organ, string? Credit);

/// <summary>The last Pl@ntNet answer for a photo, kept so it can be shown again without using the daily quota.</summary>
public sealed class PlantIdentification
{
    public DateTime WhenUtc { get; init; }

    /// <summary>Pl@ntNet flora ("all", "k-world-flora", ...).</summary>
    public string Project { get; init; } = "all";

    /// <summary>The organ the user named ("auto", "leaf", "flower", "fruit", "bark").</summary>
    public string Organ { get; init; } = "auto";

    /// <summary>What Pl@ntNet saw in the picture, when it said.</summary>
    public string? PredictedOrgan { get; init; }

    /// <summary>AI engine version Pl@ntNet reported.</summary>
    public string? Engine { get; init; }

    /// <summary>More than 1 when several photos of the same plant were sent together.</summary>
    public int PhotosTogether { get; init; } = 1;

    /// <summary>Same value on every photo that was sent in one request (null: sent alone).</summary>
    public string? Group { get; init; }

    /// <summary>True when the "not a plant" check of Pl@ntNet was turned off for this request.</summary>
    public bool NoReject { get; init; }

    /// <summary>Empty: Pl@ntNet found no plant.</summary>
    public List<PlantSuggestion> Suggestions { get; init; } = new();
}

/// <summary>Schema 6 (0.12.0): the species shown on a photo, and the last plant identification.</summary>
public sealed partial class PhotoRecord
{
    /// <summary>The species of the plant on the photo, as a scientific name. Null: not set.</summary>
    public string? Species { get; set; }

    public SpeciesSource SpeciesSource { get; set; }

    /// <summary>Pl@ntNet score of the accepted suggestion (0 to 1), only for <see cref="SpeciesSource.PlantNet"/>.</summary>
    public double? SpeciesScore { get; set; }

    public PlantIdentification? PlantId { get; set; }

    /// <summary>The species used for maps: the species field, else the first tag (older libraries).</summary>
    public string? SpeciesOrFirstTag => !string.IsNullOrWhiteSpace(Species) ? Species : Tags.FirstOrDefault();
}
