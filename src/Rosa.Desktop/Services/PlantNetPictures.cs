using ImageMagick;

namespace Rosa.Desktop.Services;

/// <summary>
/// The copy of a photo that is sent to Pl@ntNet: rotated as the camera intended, the shorter side at most 1280 px
/// (Pl@ntNet scales to that anyway), JPEG quality 90, and with every piece of metadata removed, so no GPS position,
/// camera serial or date leaves the PC. The original file is never changed.
/// </summary>
public static class PlantNetPictures
{
    public const int ShortSide = 1280;

    /// <summary>Recommended by Pl@ntNet; smaller pictures still work, less well.</summary>
    public const int RecommendedShortSide = 800;

    public sealed record Prepared(byte[] Jpeg, int Width, int Height, bool Small);

    public static Prepared Prepare(string path)
    {
        // decode near the target size (fast for big JPEGs), never smaller than needed
        using var image = ThumbnailRenderer.Open(path, ShortSide * 2)
                          ?? throw new InvalidDataException("This file type cannot be sent for plant recognition.");
        var shortSide = Math.Min(image.Width, image.Height);
        if (shortSide > ShortSide)
        {
            var scale = (double)ShortSide / shortSide;
            image.Resize((uint)Math.Max(1, Math.Round(image.Width * scale)), (uint)Math.Max(1, Math.Round(image.Height * scale)));
        }

        image.ColorSpace = ColorSpace.sRGB;
        image.Strip(); // EXIF (GPS), XMP, IPTC, ICC, comments
        image.Format = MagickFormat.Jpeg;
        image.Quality = 90;
        var bytes = image.ToByteArray();
        return new Prepared(bytes, (int)image.Width, (int)image.Height, Math.Min(image.Width, image.Height) < RecommendedShortSide);
    }
}
