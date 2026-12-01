namespace Rosa.Core.Models;

/// <summary>Where a photo's position came from. Stored so exports show how reliable it is.</summary>
public enum LocationSource
{
    None = 0,
    Exif = 1,
    Xmp = 2,
    Gpx = 3,
    Manual = 4,

    /// <summary>Copied from a photo in the library taken at about the same time.</summary>
    NearbyPhoto = 5,

    /// <summary>Estimated from the picture by the optional AI pack (GeoCLIP): a rough area, never a measured position.</summary>
    Estimated = 6,
}

/// <summary>What the user says about a photo, after looking at it (0.8.0). Overrides nothing; used to measure the checks.</summary>
public enum UserLabel
{
    None = 0,
    Original = 1,
    Edited = 2,
}

/// <summary>One possible place for a photo, guessed from the picture (GeoCLIP).</summary>
public sealed record GeoHint(string Place, double Latitude, double Longitude, int Percent);

/// <summary>Overall result of the authenticity checks. Never "authentic" or "fake" (rule L2).</summary>
public enum Verdict
{
    NotChecked = 0,
    NoEditSigns = 1,
    EditSigns = 2,
    Inconclusive = 3,
    MetadataRemoved = 4,
    /// <summary>No camera data and a screenshot or graphic format/name: not a camera photo at all.</summary>
    ScreenshotOrGraphic = 5,
}

public enum CheckResult
{
    Pass = 0,
    Warn = 1,
    Fail = 2,
    NoData = 3,
}

/// <summary>Result of one check (A01, A02, ...) for one photo.</summary>
public sealed record CheckOutcome(string CheckId, string Name, CheckResult Result, string Detail);

/// <summary>One metadata tag exactly as read from the file.</summary>
public sealed record RawTag(string Group, string Tag, string Value);

/// <summary>Everything the app knows about one photo file.</summary>
public sealed partial class PhotoRecord
{
    public long Id { get; set; }

    // File
    public string Sha256 { get; set; } = "";
    public string FilePath { get; set; } = "";
    public string FileName { get; set; } = "";
    public long FileSize { get; set; }
    public string? MimeType { get; set; }
    public string? FileType { get; set; }
    /// <summary>Actual pixel size of the image data.</summary>
    public int? Width { get; set; }
    public int? Height { get; set; }
    /// <summary>Size the camera wrote into EXIF (PixelXDimension / PixelYDimension), if any.</summary>
    public int? RecordedWidth { get; set; }
    public int? RecordedHeight { get; set; }
    public string? ReadError { get; set; }

    // Capture
    public DateTime? TakenLocal { get; set; }
    /// <summary>OffsetTimeOriginal as written by the camera, for example "+01:00".</summary>
    public string? TimeZoneOffset { get; set; }
    public DateTime? ModifiedLocal { get; set; }
    public string? CameraMake { get; set; }
    public string? CameraModel { get; set; }

    /// <summary>
    /// 0.16.1: whether the file has a GPS section at all, read from the file and not stored in the library (null when not
    /// read). A camera that saves no location writes none; an app that removes the location on upload usually leaves
    /// an empty one.
    /// </summary>
    public bool? GpsSection { get; set; }
    public string? LensModel { get; set; }
    public string? Software { get; set; }
    public string? CreatorTool { get; set; }

    // Location
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public double? AltitudeM { get; set; }
    public double? AccuracyM { get; set; }
    public double? DirectionDeg { get; set; }
    public DateTime? GpsTimeUtc { get; set; }
    public LocationSource LocationSource { get; set; }
    public string? Place { get; set; }
    public string? CountryCode { get; set; }

    // Checks
    public Verdict Verdict { get; set; }
    public int FailCount { get; set; }
    public int WarnCount { get; set; }
    public string? EngineVersion { get; set; }
    public DateTime? CheckedUtc { get; set; }

    // Library
    public DateTime ImportedUtc { get; set; }
    public bool Reviewed { get; set; }
    public string? Notes { get; set; }

    /// <summary>64-bit difference hash of the picture, to find copies and edited versions (0.5.0).</summary>
    public long? PerceptualHash { get; set; }

    /// <summary>Where the file most likely came from (camera, messenger, screenshot, web).</summary>
    public SourceKind Source { get; set; } = SourceKind.Unknown;

    /// <summary>Folder that holds the file.</summary>
    public string Folder => System.IO.Path.GetDirectoryName(FilePath) ?? "";

    // Loaded on demand / filled during extraction
    public List<CheckOutcome> Checks { get; set; } = new();
    public List<RawTag> RawTags { get; set; } = new();
    public List<string> XmpHistoryAgents { get; set; } = new();
    public string? DigitalSourceType { get; set; }
    public bool HasExifThumbnail { get; set; }

    /// <summary>JPEG structure (tables, segments, preview position). Not stored; re-read when checks run.</summary>
    public Metadata.JpegInfo? Jpeg { get; set; }

    /// <summary>Pixel measurements from the platform analyzer. Not stored.</summary>
    public Checks.PixelFindings? Pixels { get; set; }

    public bool HasLocation => Latitude.HasValue && Longitude.HasValue;

    private static readonly string[] GraphicExtensions = { ".png", ".webp", ".gif", ".bmp" };
    private static readonly string[] ScreenshotNames = { "screenshot", "screen shot", "screen_shot", "képernyőkép", "captura de pantalla", "bildschirmfoto", "capture d" };

    /// <summary>A file that is most likely a screenshot or a graphic rather than a photo (only meaningful without camera data).</summary>
    public bool LooksLikeScreenshotOrGraphic =>
        GraphicExtensions.Contains(Path.GetExtension(FileName).ToLowerInvariant()) ||
        ScreenshotNames.Any(n => FileName.Contains(n, StringComparison.OrdinalIgnoreCase));

    public bool HasCameraData =>
        !string.IsNullOrWhiteSpace(CameraMake) || !string.IsNullOrWhiteSpace(CameraModel) || TakenLocal.HasValue;

    public TimeSpan? ParsedOffset => Util.TimeZoneOffsets.TryParse(TimeZoneOffset, out var ts) ? ts : null;

    /// <summary>Capture time in UTC, only when the camera wrote its time zone offset.</summary>
    public DateTime? TakenUtc =>
        TakenLocal.HasValue && ParsedOffset is { } off
            ? DateTime.SpecifyKind(TakenLocal.Value - off, DateTimeKind.Utc)
            : null;

    public bool NeedsAttention => (Verdict is Verdict.EditSigns or Verdict.Inconclusive) && !Reviewed;
}
