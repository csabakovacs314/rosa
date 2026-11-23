using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ImageMagick;
using PhotoLocator.Core.Models;
using PhotoLocator.Core.Storage;

namespace PhotoLocator.Desktop.Services;

/// <summary>
/// Writes a GPS position into a copy of a photo, so other programs (Windows Photos, Google Photos, Lightroom)
/// see a position that was placed in this app. JPEG: only the EXIF block is replaced, the picture data is copied
/// byte for byte. HEIC and TIFF: converted to a high quality JPEG first. Originals are never changed.
/// </summary>
public static class GpsWriter
{
    public static byte[] WriteJpeg(byte[] jpeg, double lat, double lon, double? altitude = null)
    {
        using var image = new MagickImage(jpeg, new MagickReadSettings { Format = MagickFormat.Jpeg });
        var exif = image.GetExifProfile() ?? new ExifProfile();
        exif.SetValue(ExifTag.GPSVersionID, new byte[] { 2, 3, 0, 0 });
        exif.SetValue(ExifTag.GPSLatitudeRef, lat >= 0 ? "N" : "S");
        exif.SetValue(ExifTag.GPSLatitude, Dms(Math.Abs(lat)));
        exif.SetValue(ExifTag.GPSLongitudeRef, lon >= 0 ? "E" : "W");
        exif.SetValue(ExifTag.GPSLongitude, Dms(Math.Abs(lon)));
        if (altitude is { } alt)
        {
            exif.SetValue(ExifTag.GPSAltitudeRef, alt >= 0 ? (byte)0 : (byte)1);
            exif.SetValue(ExifTag.GPSAltitude, new Rational(Math.Abs(alt)));
        }

        var block = exif.ToByteArray() ?? throw new InvalidOperationException("The EXIF data could not be written.");
        if (!(block.Length > 6 && block[0] == 'E' && block[1] == 'x' && block[2] == 'i' && block[3] == 'f'))
        {
            block = Encoding.ASCII.GetBytes("Exif\0\0").Concat(block).ToArray();
        }

        if (block.Length > 65533)
        {
            throw new InvalidOperationException("The EXIF data is too large for a JPEG.");
        }

        return ReplaceExif(jpeg, block);
    }

    private static Rational[] Dms(double v)
    {
        var d = Math.Floor(v);
        var m = Math.Floor((v - d) * 60);
        var s = (v - d - m / 60) * 3600;
        return new[] { new Rational(d), new Rational(m), new Rational((uint)Math.Round(s * 10000), 10000) };
    }

    /// <summary>Drops the old EXIF APP1 and puts the new one right after SOI (and JFIF APP0, if there).</summary>
    internal static byte[] ReplaceExif(byte[] jpeg, byte[] exifBody)
    {
        using var ms = new MemoryStream();
        ms.Write(jpeg, 0, 2);
        var p = 2;
        var inserted = false;
        void Insert()
        {
            var len = exifBody.Length + 2;
            ms.WriteByte(0xFF);
            ms.WriteByte(0xE1);
            ms.WriteByte((byte)(len >> 8));
            ms.WriteByte((byte)len);
            ms.Write(exifBody);
            inserted = true;
        }

        while (p + 4 <= jpeg.Length && jpeg[p] == 0xFF)
        {
            var marker = jpeg[p + 1];
            if (marker == 0xDA)
            {
                break;
            }

            var len = (jpeg[p + 2] << 8) | jpeg[p + 3];
            var isExif = marker == 0xE1 && p + 10 <= jpeg.Length && jpeg[p + 4] == 'E' && jpeg[p + 5] == 'x' && jpeg[p + 6] == 'i' && jpeg[p + 7] == 'f';
            if (!inserted && marker != 0xE0)
            {
                Insert();
            }

            if (!isExif)
            {
                ms.Write(jpeg, p, Math.Min(len + 2, jpeg.Length - p));
            }

            p += len + 2;
        }

        if (!inserted)
        {
            Insert();
        }

        ms.Write(jpeg, p, jpeg.Length - p);
        return ms.ToArray();
    }

    public static PrivacyCopyResult MakeCopy(PhotoRecord photo, string folder)
    {
        try
        {
            if (photo.Latitude is not { } lat || photo.Longitude is not { } lon)
            {
                return new(photo.FilePath, null, "The photo has no position to write.", null);
            }

            var ext = Path.GetExtension(photo.FilePath).ToLowerInvariant();
            byte[] jpeg;
            string? note = null;
            if (ext is ".jpg" or ".jpeg" or ".jpe")
            {
                jpeg = File.ReadAllBytes(photo.FilePath);
            }
            else
            {
                using var image = ThumbnailRenderer.Open(photo.FilePath, 0) ?? throw new InvalidOperationException("This file type cannot be converted.");
                image.Quality = 95;
                jpeg = image.ToByteArray(MagickFormat.Jpeg);
                note = "converted to JPEG";
            }

            var bytes = WriteJpeg(jpeg, lat, lon, photo.AltitudeM);
            Directory.CreateDirectory(folder);
            var target = PrivacyCopy.FreeName(folder, Path.GetFileNameWithoutExtension(photo.FileName) + " (with location)", ".jpg");
            File.WriteAllBytes(target, bytes);
            return new(photo.FilePath, target, null, note);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or MagickException or InvalidOperationException)
        {
            return new(photo.FilePath, null, ex.Message, null);
        }
    }
}

/// <summary>
/// An evidence package for handing over: the original file untouched, the PDF report, hashes, every check as
/// JSON, the Content Credentials record and the forensic pictures, in one zip.
/// </summary>
public static class EvidencePackage
{
    public static void Write(ViewModels.PhotoItemViewModel photo, IReadOnlyList<PhotoRecord> library, string zipPath)
    {
        var p = photo.Record;
        var temp = Path.Combine(Path.GetTempPath(), "PhotoLocator-evidence-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            if (File.Exists(zipPath))
            {
                File.Delete(zipPath);
            }

            using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
            var original = File.ReadAllBytes(p.FilePath);
            zip.CreateEntryFromFile(p.FilePath, "original/" + p.FileName, CompressionLevel.NoCompression);
            var hashes = new StringBuilder()
                .AppendLine($"File: {p.FileName}")
                .AppendLine($"Size: {original.Length} bytes")
                .AppendLine($"SHA-256: {Convert.ToHexString(SHA256.HashData(original)).ToLowerInvariant()}")
                .AppendLine($"SHA-1: {Convert.ToHexString(SHA1.HashData(original)).ToLowerInvariant()}")
                .AppendLine($"MD5: {Convert.ToHexString(MD5.HashData(original)).ToLowerInvariant()}")
                .AppendLine($"Packed: {DateTime.Now:yyyy-MM-dd HH:mm:ss zzz} by Photo Location Identifier {AppPaths.Version}");
            Add(zip, "hashes.txt", hashes.ToString());
            Add(zip, "checks.json", JsonSerializer.Serialize(new
            {
                p.FileName, p.FilePath, p.Sha256, verdict = Core.Export.ExcelExporter.VerdictText(p.Verdict), engine = p.EngineVersion,
                taken = p.TakenLocal, p.TimeZoneOffset, camera = $"{p.CameraMake} {p.CameraModel}".Trim(), p.Software,
                latitude = p.Latitude, longitude = p.Longitude, locationSource = Core.Export.ExcelExporter.SourceText(p.LocationSource), p.Place,
                yourLabel = p.UserLabel.ToString(),
                checks = p.Checks.Select(c => new { c.CheckId, c.Name, result = c.Result.ToString(), c.Detail }),
            }, new JsonSerializerOptions { WriteIndented = true }));
            if (new C2paVerifier().Verify(p.FilePath) is { Json: { } json })
            {
                Add(zip, "content-credentials.json", json);
            }

            var pdf = Path.Combine(temp, "report.pdf");
            PdfReport.Write(new[] { photo }, library, pdf);
            zip.CreateEntryFromFile(pdf, "report.pdf");
            foreach (var kind in new[] { "noise", "resample", "clone" })
            {
                var img = Path.Combine(temp, kind + ".jpg");
                if (MagickPixelAnalyzer.RenderMap(p.FilePath, kind, img) == null)
                {
                    zip.CreateEntryFromFile(img, $"views/{kind}.jpg");
                }
            }

            if (photo.IsJpeg)
            {
                var ela = Path.Combine(temp, "ela.jpg");
                if (MagickPixelAnalyzer.RenderEla(p.FilePath, ela) == null)
                {
                    zip.CreateEntryFromFile(ela, "views/error-level.jpg");
                }
            }
        }
        finally
        {
            try
            {
                Directory.Delete(temp, true);
            }
            catch (IOException)
            {
                // cleaned by Windows later
            }
        }
    }

    private static void Add(ZipArchive zip, string name, string text)
    {
        using var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
        w.Write(text);
    }
}

/// <summary>Library backup (zip with a consistent copy of the database and the settings) and restore.</summary>
public static class LibraryBackup
{
    public static void Backup(PhotoRepository repo, string zipPath)
    {
        var temp = Path.Combine(Path.GetTempPath(), "pl-backup-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            repo.BackupTo(temp);
            if (File.Exists(zipPath))
            {
                File.Delete(zipPath);
            }

            using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
            zip.CreateEntryFromFile(temp, "library.db");
            var settings = Path.Combine(AppPaths.DataFolder, "settings.json");
            if (File.Exists(settings))
            {
                zip.CreateEntryFromFile(settings, "settings.json");
            }
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            File.Delete(temp);
        }
    }

    /// <summary>Unpacks a backup's library into <paramref name="targetDb"/> (a new file; the current library stays).</summary>
    public static void Restore(string zipPath, string targetDb)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var entry = zip.GetEntry("library.db") ?? throw new InvalidDataException("This zip is not a PhotoLocator library backup.");
        Directory.CreateDirectory(Path.GetDirectoryName(targetDb)!);
        entry.ExtractToFile(targetDb, overwrite: false);
        // check it opens and has photos table
        _ = new PhotoRepository(targetDb).Count();
    }
}
