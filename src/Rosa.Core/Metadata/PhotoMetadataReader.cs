using System.Globalization;
using System.Text.RegularExpressions;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using MetadataExtractor.Formats.FileType;
using MetadataExtractor.Formats.Xmp;
using Rosa.Core.Models;
using Rosa.Core.Util;
using MeDirectory = MetadataExtractor.Directory;

namespace Rosa.Core.Metadata;

/// <summary>Reads camera, time and location data from a photo. Never writes to the file.</summary>
public sealed partial class PhotoMetadataReader
{
    private const int MaxRawValueLength = 512;

    public PhotoRecord Read(string path)
    {
        var info = new FileInfo(path);
        var rec = new PhotoRecord
        {
            FilePath = info.FullName,
            FileName = info.Name,
            FileSize = info.Exists ? info.Length : 0,
        };

        IReadOnlyList<MeDirectory> dirs;
        try
        {
            dirs = ImageMetadataReader.ReadMetadata(path);
        }
        catch (Exception ex) when (ex is ImageProcessingException or IOException or UnauthorizedAccessException)
        {
            rec.ReadError = ex.Message;
            return rec;
        }

        Fill(rec, dirs);
        if (JpegInspector.LooksLikeJpeg(path))
        {
            rec.Jpeg = JpegInspector.Read(path);
            if (rec.Jpeg is { Width: > 0, Height: > 0 } j)
            {
                (rec.Width, rec.Height) = (j.Width, j.Height);
            }
        }

        return rec;
    }

    /// <summary>
    /// 0.15.0: the same for a photo that is not a file yet (an entry of a zip downloaded from a cloud drive). The
    /// stream must be seekable; the record has the given name and size but no path.
    /// </summary>
    public PhotoRecord Read(Stream stream, string fileName, long size)
    {
        var rec = new PhotoRecord { FileName = Path.GetFileName(fileName), FileSize = size };
        IReadOnlyList<MeDirectory> dirs;
        try
        {
            stream.Position = 0;
            dirs = ImageMetadataReader.ReadMetadata(stream);
        }
        catch (Exception ex) when (ex is ImageProcessingException or IOException)
        {
            rec.ReadError = ex.Message;
            return rec;
        }

        Fill(rec, dirs);
        stream.Position = 0;
        var head = new byte[2];
        if (stream.Read(head, 0, 2) == 2 && head[0] == 0xFF && head[1] == 0xD8)
        {
            stream.Position = 0;
            rec.Jpeg = JpegInspector.Read(stream);
            if (rec.Jpeg is { Width: > 0, Height: > 0 } j)
            {
                (rec.Width, rec.Height) = (j.Width, j.Height);
            }
        }

        return rec;
    }

    internal static void Fill(PhotoRecord rec, IReadOnlyList<MeDirectory> dirs)
    {
        var fileType = dirs.OfType<FileTypeDirectory>().FirstOrDefault();
        rec.MimeType = fileType?.GetString(FileTypeDirectory.TagDetectedFileMimeType);
        rec.FileType = fileType?.GetString(FileTypeDirectory.TagDetectedFileTypeName);

        var ifd0 = dirs.OfType<ExifIfd0Directory>().FirstOrDefault();
        var sub = dirs.OfType<ExifSubIfdDirectory>().FirstOrDefault();
        var gps = dirs.OfType<GpsDirectory>().FirstOrDefault();
        rec.GpsSection = gps != null;

        rec.CameraMake = Clean(ifd0?.GetString(ExifDirectoryBase.TagMake));
        rec.CameraModel = Clean(ifd0?.GetString(ExifDirectoryBase.TagModel));
        rec.Software = Clean(ifd0?.GetString(ExifDirectoryBase.TagSoftware));
        rec.LensModel = Clean(sub?.GetString(ExifDirectoryBase.TagLensModel));
        rec.TimeZoneOffset = Clean(sub?.GetString(ExifDirectoryBase.TagTimeZoneOriginal));

        if (sub != null && sub.TryGetDateTime(ExifDirectoryBase.TagDateTimeOriginal, out var taken))
        {
            rec.TakenLocal = DateTime.SpecifyKind(taken, DateTimeKind.Unspecified);
        }
        else if (ifd0 != null && ifd0.TryGetDateTime(ExifDirectoryBase.TagDateTimeOriginal, out var taken0))
        {
            rec.TakenLocal = DateTime.SpecifyKind(taken0, DateTimeKind.Unspecified);
        }

        if (ifd0 != null && ifd0.TryGetDateTime(ExifDirectoryBase.TagDateTime, out var modified))
        {
            rec.ModifiedLocal = DateTime.SpecifyKind(modified, DateTimeKind.Unspecified);
        }

        // Recorded size (what the camera wrote) and actual size (the image data itself)
        if (sub != null && sub.TryGetInt32(ExifDirectoryBase.TagExifImageWidth, out var w) &&
            sub.TryGetInt32(ExifDirectoryBase.TagExifImageHeight, out var h) && w > 0 && h > 0)
        {
            rec.RecordedWidth = w;
            rec.RecordedHeight = h;
        }

        (rec.Width, rec.Height) = FindImageSize(dirs);
        if (rec.Width == null)
        {
            (rec.Width, rec.Height) = (rec.RecordedWidth, rec.RecordedHeight);
        }

        if (gps != null)
        {
            ReadGps(rec, gps);
        }

        rec.HasExifThumbnail = dirs.OfType<ExifThumbnailDirectory>()
            .Any(d => d.ContainsTag(ExifThumbnailDirectory.TagThumbnailOffset));

        foreach (var xmp in dirs.OfType<XmpDirectory>())
        {
            ReadXmp(rec, xmp);
        }

        // Raw tags, for the "All metadata" view and search
        foreach (var d in dirs)
        {
            if (d is XmpDirectory)
            {
                continue;
            }

            foreach (var t in d.Tags)
            {
                var value = t.Description ?? "";
                if (value.Length > MaxRawValueLength)
                {
                    value = value[..MaxRawValueLength] + "...";
                }

                rec.RawTags.Add(new RawTag(d.Name, t.Name, value));
            }
        }
    }

    private static void ReadGps(PhotoRecord rec, GpsDirectory gps)
    {
        if (gps.TryGetGeoLocation(out var geo) && Geo.IsValid(geo.Latitude, geo.Longitude))
        {
            rec.Latitude = geo.Latitude;
            rec.Longitude = geo.Longitude;
            rec.LocationSource = LocationSource.Exif;
        }

        if (gps.TryGetRational(GpsDirectory.TagAltitude, out var alt))
        {
            var below = gps.TryGetInt32(GpsDirectory.TagAltitudeRef, out var aref) && aref == 1;
            rec.AltitudeM = Math.Round(alt.ToDouble() * (below ? -1 : 1), 2);
        }

        if (gps.TryGetRational(GpsDirectory.TagImgDirection, out var dir))
        {
            rec.DirectionDeg = Math.Round(dir.ToDouble(), 2);
        }

        if (gps.TryGetRational(GpsDirectory.TagHPositioningError, out var herr))
        {
            rec.AccuracyM = Math.Round(herr.ToDouble(), 2);
        }

        if (gps.TryGetGpsDate(out var gpsDate))
        {
            rec.GpsTimeUtc = DateTime.SpecifyKind(gpsDate, DateTimeKind.Utc);
        }
    }

    private static void ReadXmp(PhotoRecord rec, XmpDirectory xmp)
    {
        IDictionary<string, string> props;
        try
        {
            props = xmp.GetXmpProperties();
        }
        catch (Exception)
        {
            return;
        }

        string? lat = null, lon = null;
        foreach (var (key, value) in props)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            var shown = value.Length > MaxRawValueLength ? value[..MaxRawValueLength] + "..." : value;
            rec.RawTags.Add(new RawTag("XMP", key, shown));

            if (key.Equals("xmp:CreatorTool", StringComparison.OrdinalIgnoreCase))
            {
                rec.CreatorTool = value.Trim();
            }
            else if (key.EndsWith("stEvt:softwareAgent", StringComparison.OrdinalIgnoreCase) &&
                     key.Contains("xmpMM:History", StringComparison.OrdinalIgnoreCase))
            {
                if (!rec.XmpHistoryAgents.Contains(value.Trim()))
                {
                    rec.XmpHistoryAgents.Add(value.Trim());
                }
            }
            else if (key.EndsWith("DigitalSourceType", StringComparison.OrdinalIgnoreCase))
            {
                rec.DigitalSourceType = value.Trim();
            }
            else if (key.Equals("exif:GPSLatitude", StringComparison.OrdinalIgnoreCase))
            {
                lat = value;
            }
            else if (key.Equals("exif:GPSLongitude", StringComparison.OrdinalIgnoreCase))
            {
                lon = value;
            }
        }

        // XMP position only when EXIF had none
        if (!rec.HasLocation && TryParseXmpCoordinate(lat, out var la) && TryParseXmpCoordinate(lon, out var lo) &&
            Geo.IsValid(la, lo))
        {
            rec.Latitude = la;
            rec.Longitude = lo;
            rec.LocationSource = LocationSource.Xmp;
        }
    }

    /// <summary>Parses XMP GPS coordinates: "53,20.9886N" or "53,20,59.3N".</summary>
    internal static bool TryParseXmpCoordinate(string? text, out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var m = XmpCoordinateRegex().Match(text.Trim());
        if (!m.Success)
        {
            return false;
        }

        var deg = double.Parse(m.Groups["d"].Value, CultureInfo.InvariantCulture);
        var min = double.Parse(m.Groups["m"].Value, CultureInfo.InvariantCulture);
        var sec = m.Groups["s"].Success ? double.Parse(m.Groups["s"].Value, CultureInfo.InvariantCulture) : 0;
        value = deg + min / 60 + sec / 3600;
        if (m.Groups["h"].Value is "S" or "W" or "s" or "w")
        {
            value = -value;
        }

        return true;
    }

    [GeneratedRegex(@"^(?<d>\d{1,3}),(?<m>\d{1,2}(?:\.\d+)?)(?:,(?<s>\d{1,2}(?:\.\d+)?))?(?<h>[NSEWnsew])$")]
    private static partial Regex XmpCoordinateRegex();

    private static (int?, int?) FindImageSize(IReadOnlyList<MeDirectory> dirs)
    {
        foreach (var d in dirs)
        {
            int? w = null, h = null;
            foreach (var t in d.Tags)
            {
                if (t.Name.Equals("Image Width", StringComparison.OrdinalIgnoreCase) && d.TryGetInt32(t.Type, out var tw))
                {
                    w = tw;
                }
                else if (t.Name.Equals("Image Height", StringComparison.OrdinalIgnoreCase) && d.TryGetInt32(t.Type, out var th))
                {
                    h = th;
                }
            }

            if (w > 0 && h > 0 && d is not ExifThumbnailDirectory)
            {
                return (w, h);
            }
        }

        return (null, null);
    }

    private static string? Clean(string? s)
    {
        if (s == null)
        {
            return null;
        }

        var t = s.Trim().Trim('\0').Trim();
        return t.Length == 0 ? null : t;
    }
}
