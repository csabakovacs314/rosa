using PhotoLocator.Core.Models;

namespace PhotoLocator.Core.Checks;

/// <summary>Measurements that need the decoded pixels (A04, A06, A07). Made by a platform-specific analyzer.</summary>
public sealed class PixelFindings
{
    // A04: embedded preview vs the photo
    public bool PreviewCompared { get; set; }
    public bool PreviewShapeDiffers { get; set; }
    /// <summary>Mean difference over the whole preview, 0..255.</summary>
    public double PreviewMeanDifference { get; set; }
    /// <summary>Largest difference in any small area of the preview, 0..255.</summary>
    public double PreviewMaxAreaDifference { get; set; }
    public string? PreviewArea { get; set; }

    // A06: JPEG ghost curve
    public bool GhostAnalyzed { get; set; }
    /// <summary>Quality of an earlier compression found below the file's own quality, if any.</summary>
    public int? EarlierQuality { get; set; }
    public double GhostDipStrength { get; set; }

    // A07: error level analysis
    public bool ElaAnalyzed { get; set; }
    /// <summary>Share of the image (0..1) in the largest area that stands out.</summary>
    public double ElaOutlierShare { get; set; }
    public string? ElaArea { get; set; }
    public double ElaScore { get; set; }

    public bool CopyMoveAnalyzed { get; set; }
    public CopyMoveResult? CopyMove { get; set; }

    /// <summary>Size of the picture the copy-move search ran on (it works on a reduced copy).</summary>
    public int AnalysisWidth { get; set; }
    public int AnalysisHeight { get; set; }

    public double NoiseOutlierShare { get; set; }

    public string? Error { get; set; }
}

/// <summary>Decodes a photo and measures what the pixel checks need. Desktop: Magick.NET.</summary>
public interface IPixelAnalyzer
{
    /// <summary>Called for JPEG files only. Must not throw for broken files: set Error instead.</summary>
    PixelFindings Analyze(PhotoRecord photo);
}

public static class AreaNames
{
    /// <summary>"upper left", "center", ... for a point given as fractions of width and height.</summary>
    public static string Describe(double fx, double fy)
    {
        var v = fy < 0.34 ? "upper" : fy > 0.66 ? "lower" : "middle";
        var h = fx < 0.34 ? "left" : fx > 0.66 ? "right" : "center";
        return v == "middle" && h == "center" ? "center" : v == "middle" ? $"middle {h}" : $"{v} {h}";
    }
}
