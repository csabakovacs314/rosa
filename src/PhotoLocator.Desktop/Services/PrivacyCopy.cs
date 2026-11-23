using ImageMagick;
using PhotoLocator.Core.Models;
using PhotoLocator.Core.Privacy;

namespace PhotoLocator.Desktop.Services;

public sealed record PrivacyCopyResult(string Source, string? Copy, string? Error, string? Note);

/// <summary>
/// Saves copies of photos without their location, for sharing. Originals are never changed.
/// JPEG: the picture data is copied unchanged and only the GPS data is emptied.
/// HEIC, HEIF and TIFF: converted to a high quality JPEG that keeps the camera data but not the GPS data.
/// PNG and WebP: re-saved without any metadata (these rarely carry a location).
/// </summary>
public static class PrivacyCopy
{
    public static PrivacyCopyResult Make(PhotoRecord photo, string targetFolder)
    {
        try
        {
            if (!File.Exists(photo.FilePath))
            {
                return new(photo.FilePath, null, "The original file is no longer there.", null);
            }

            var ext = Path.GetExtension(photo.FilePath).ToLowerInvariant();
            byte[] bytes;
            string outExt;
            string? note = null;
            if (ext is ".jpg" or ".jpeg" or ".jpe")
            {
                bytes = GpsStripper.StripJpeg(File.ReadAllBytes(photo.FilePath)).Bytes;
                outExt = ext;
            }
            else if (ext is ".heic" or ".heif" or ".tif" or ".tiff")
            {
                using var image = ThumbnailRenderer.Open(photo.FilePath, 0) ?? throw new InvalidOperationException("This file type cannot be converted.");
                image.Quality = 95;
                image.RemoveProfile("xmp");
                bytes = GpsStripper.StripJpeg(image.ToByteArray(MagickFormat.Jpeg)).Bytes;
                outExt = ".jpg";
                note = "converted to JPEG";
            }
            else if (ext is ".png" or ".webp")
            {
                using var image = ThumbnailRenderer.Open(photo.FilePath, 0) ?? throw new InvalidOperationException("This file type cannot be converted.");
                image.Strip();
                if (ext == ".webp")
                {
                    image.Quality = 95;
                }

                bytes = image.ToByteArray(ThumbnailRenderer.FormatOf(photo.FilePath)!.Value);
                outExt = ext;
                note = "all metadata removed";
            }
            else
            {
                return new(photo.FilePath, null, "Raw files cannot be copied without location. Export a JPEG from your raw developer first.", null);
            }

            Directory.CreateDirectory(targetFolder);
            var target = FreeName(targetFolder, Path.GetFileNameWithoutExtension(photo.FileName) + " (no location)", outExt);
            File.WriteAllBytes(target, bytes);
            return new(photo.FilePath, target, null, note);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or MagickException or FormatException or InvalidOperationException)
        {
            return new(photo.FilePath, null, ex.Message, null);
        }
    }

    /// <summary>Never overwrites: "name.jpg", then "name (2).jpg", ...</summary>
    public static string FreeName(string folder, string stem, string ext)
    {
        var path = Path.Combine(folder, stem + ext);
        for (var i = 2; File.Exists(path); i++)
        {
            path = Path.Combine(folder, $"{stem} ({i}){ext}");
        }

        return path;
    }
}
