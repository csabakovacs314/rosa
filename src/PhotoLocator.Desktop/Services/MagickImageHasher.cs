using ImageMagick;
using PhotoLocator.Core.Models;
using PhotoLocator.Core.Similar;

namespace PhotoLocator.Desktop.Services;

/// <summary>Perceptual hash (dHash) from a 9 x 8 grey version of the photo, rotated as the camera intended.</summary>
public sealed class MagickImageHasher : IImageHasher
{
    public long? Hash(PhotoRecord photo) => HashFile(photo.FilePath);

    public static long? HashFile(string path)
    {
        using var image = ThumbnailRenderer.Open(path, 128);
        if (image == null)
        {
            return null;
        }

        image.ColorSpace = ColorSpace.sRGB;
        image.Grayscale(PixelIntensityMethod.Rec709Luma);
        image.Resize(new MagickGeometry(9, 8) { IgnoreAspectRatio = true });
        return Similarity.DifferenceHash(MagickPixelAnalyzer.Gray(image));
    }
}
