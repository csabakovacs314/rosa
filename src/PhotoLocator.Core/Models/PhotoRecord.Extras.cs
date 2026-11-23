namespace PhotoLocator.Core.Models;

/// <summary>Fields added in 0.8.0 (schema 3). Kept by Check again; written with their own repository calls.</summary>
public sealed partial class PhotoRecord
{
    /// <summary>0 to 5 stars.</summary>
    public int Rating { get; set; }

    public bool Favourite { get; set; }

    public UserLabel UserLabel { get; set; }

    public List<string> Tags { get; set; } = new();

    public List<long> AlbumIds { get; set; } = new();

    /// <summary>Hash of the JPEG quantization tables: the compression "fingerprint" of the camera or app that saved the file.</summary>
    public string? JpegSignature { get; set; }

    public int? JpegQuality { get; set; }

    /// <summary>Text read from the picture (Windows OCR, on this PC). Empty string: read, no text found. Null: not read yet.</summary>
    public string? OcrText { get; set; }

    /// <summary>CLIP picture embedding (768 numbers, unit length) for search by content. Null: not analysed.</summary>
    public float[]? ClipEmbedding { get; set; }

    /// <summary>Possible places guessed from the picture, best first.</summary>
    public List<GeoHint> GeoHints { get; set; } = new();

    /// <summary>Version of the AI pack that made <see cref="ClipEmbedding"/> and <see cref="GeoHints"/>.</summary>
    public string? AiVersion { get; set; }

    /// <summary>Transient: what the Content Credentials verifier found (set during analysis).</summary>
    public Checks.ProvenanceResult? Provenance { get; set; }
}
