using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Rosa.Core.Figures;
using Rosa.Core.Models;
using Rosa.Core.Places;

namespace Rosa.Core.Field;

/// <summary>Where the photos of a field day came from.</summary>
public enum FieldSourceKind
{
    /// <summary>A folder: on this PC, a synced cloud folder (Google Drive for desktop, OneDrive, ...), an SD card or phone drive.</summary>
    Folder = 0,

    /// <summary>One or more zip files, for example a folder downloaded from drive.google.com.</summary>
    Zip = 1,

    /// <summary>Photos that are in the library already.</summary>
    Library = 2,
}

/// <summary>An area on the ground: a circle around a point.</summary>
public sealed record FieldArea(double Latitude, double Longitude, double RadiusM, string? Label = null)
{
    public bool Contains(double lat, double lon) => GeoMath.DistanceM(Latitude, Longitude, lat, lon) <= RadiusM;

    public string RadiusText => RadiusM < 1000 ? $"{RadiusM:0} m" : $"{RadiusM / 1000:0.#} km";

    public string Text => Label is { Length: > 0 } l
        ? $"within {RadiusText} of {l}"
        : string.Create(CultureInfo.InvariantCulture, $"within {RadiusText} of {Latitude:0.0000}, {Longitude:0.0000}");
}

/// <summary>
/// 0.15.0: which photos belong to a piece of field work: a day or an interval (dates are the photo's own local
/// capture date), and/or an area. Any part may be missing.
/// </summary>
public sealed record FieldFilter(DateOnly? From, DateOnly? To, FieldArea? Area)
{
    public static readonly FieldFilter All = new(null, null, null);

    public bool HasDates => From != null || To != null;

    public bool InDates(DateOnly day) => (From is not { } f || day >= f) && (To is not { } t || day <= t);

    public bool InDates(DateTime? taken) => taken is { } t ? InDates(DateOnly.FromDateTime(t)) : !HasDates;

    /// <summary>"Sat 21 Nov 2026", "1 to 30 Nov 2026", "since 21 Nov 2026", "all dates", plus the area.</summary>
    public string Text
    {
        get
        {
            var dates = (From, To) switch
            {
                ({ } f, { } t) when f == t => Day(f),
                ({ } f, { } t) => $"{Short(f, t)} to {t.ToString("d MMM yyyy", Rosa.Core.Text.L.UiCulture)}",
                ({ } f, null) => $"since {f.ToString("d MMM yyyy", Rosa.Core.Text.L.UiCulture)}",
                (null, { } t) => $"until {t.ToString("d MMM yyyy", Rosa.Core.Text.L.UiCulture)}",
                _ => "all dates",
            };
            return Area is { } a ? $"{dates}, {a.Text}" : dates;
        }
    }

    public static string Day(DateOnly d) => d.ToString("ddd d MMM yyyy", Rosa.Core.Text.L.UiCulture);

    private static string Short(DateOnly f, DateOnly t) =>
        f.Year != t.Year ? f.ToString("d MMM yyyy", Rosa.Core.Text.L.UiCulture)
        : f.Month != t.Month ? f.ToString("d MMM", Rosa.Core.Text.L.UiCulture)
        : f.Day.ToString(CultureInfo.InvariantCulture);
}

/// <summary>A saved field day: the photos of one piece of field work, copied into their own folder.</summary>
public sealed class FieldDay
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public FieldSourceKind SourceKind { get; set; }

    /// <summary>The folder, or the zip files separated by '|', or empty for the library.</summary>
    public string SourcePath { get; set; } = "";

    /// <summary>"Field days (Google Drive)", "SD card E:", "Downloaded zip".</summary>
    public string SourceLabel { get; set; } = "";

    /// <summary>Where the copies are kept; empty for photos that were in the library already.</summary>
    public string Folder { get; set; } = "";

    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    public double? AreaLat { get; set; }
    public double? AreaLon { get; set; }
    public double? AreaRadiusM { get; set; }
    public string? AreaLabel { get; set; }
    public string? Recorder { get; set; }
    public string? Notes { get; set; }
    public DateTime? LastScanUtc { get; set; }

    /// <summary>The species GBIF counted near the field day (kept for offline use).</summary>
    public List<NearbySpecies> Nearby { get; set; } = new();

    public DateTime? NearbyUtc { get; set; }

    public FieldFilter Filter => new(From, To,
        AreaLat is { } la && AreaLon is { } lo && AreaRadiusM is { } r ? new FieldArea(la, lo, r, AreaLabel) : null);

    public void SetFilter(FieldFilter f)
    {
        From = f.From;
        To = f.To;
        AreaLat = f.Area?.Latitude;
        AreaLon = f.Area?.Longitude;
        AreaRadiusM = f.Area?.RadiusM;
        AreaLabel = f.Area?.Label;
    }

    public string NearbyJson() => JsonSerializer.Serialize(Nearby);

    public static List<NearbySpecies> ReadNearby(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new();
        }

        try
        {
            return JsonSerializer.Deserialize<List<NearbySpecies>>(json) ?? new();
        }
        catch (JsonException)
        {
            return new();
        }
    }

    /// <summary>A folder name for the copies: "2026-11-21 Ballincollig", without characters Windows refuses.</summary>
    public static string FolderName(DateOnly? day, string? place)
    {
        var date = day?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var name = string.IsNullOrWhiteSpace(place) ? date : $"{date} {place.Trim()}";
        var bad = Path.GetInvalidFileNameChars().Concat(new[] { '<', '>', ':', '"', '/', '\\', '|', '?', '*' }).ToHashSet();
        var clean = new string(name.Select(ch => bad.Contains(ch) || char.IsControl(ch) ? ' ' : ch).ToArray());
        clean = Regex.Replace(clean, @"\s+", " ").Trim().TrimEnd('.');
        return clean.Length > 80 ? clean[..80].TrimEnd() : clean;
    }
}

/// <summary>A photo of a field day: which plant it shows (number within the day) and which organ.</summary>
public sealed record FieldPhoto(long PhotoId, int Plant, string? Organ);

/// <summary>What was decided about one plant of a field day.</summary>
public sealed class FieldPlant
{
    public int Plant { get; set; }
    public string? Species { get; set; }

    /// <summary>"cf.": the name is a best guess and should be checked.</summary>
    public bool Uncertain { get; set; }

    /// <summary>Not a record (a habitat picture, a blurred one).</summary>
    public bool Skipped { get; set; }

    /// <summary>How the name was found: "Pl@ntNet 87 %", "Seen here before", "Typed".</summary>
    public string? How { get; set; }

    /// <summary>The study the plant was added to, if any.</summary>
    public long? StudyId { get; set; }
}

/// <summary>A species GBIF has published records of near a place.</summary>
public sealed record NearbySpecies(long Key, string Name, string? Family, int Records);

/// <summary>A species of the user's own records near a place.</summary>
public sealed record SeenSpecies(string Name, double NearestM, int Records)
{
    public bool AtStand => NearestM <= FieldHelp.StandM;

    public string DistanceText => NearestM < 10 ? "here" : NearestM < 1000 ? $"{NearestM:0} m away" : $"{NearestM / 1000:0.#} km away";
}

/// <summary>0.15.0: dates in file and folder names, which cost nothing to read (no download from a cloud drive).</summary>
public static partial class NameDate
{
    /// <summary>
    /// The date in IMG_20261121_101233.jpg, PXL_20261121_101233123.jpg, 20261121_101233.heic, IMG-20261121-WA0001.jpg
    /// or a folder "2026-11-21": the last plausible one in the path wins (the file name before its folders).
    /// </summary>
    public static DateOnly? From(string path)
    {
        var parts = path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (var i = parts.Length - 1; i >= 0; i--)
        {
            foreach (Match m in DateRegex().Matches(parts[i]))
            {
                if (int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var y) &&
                    int.TryParse(m.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var mo) &&
                    int.TryParse(m.Groups[3].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var d) &&
                    y is >= 2000 and <= 2099 && d <= DateTime.DaysInMonth(y, mo))
                {
                    return new DateOnly(y, mo, d);
                }
            }
        }

        return null;
    }

    [GeneratedRegex(@"(?<!\d)(20\d{2})[-_.]?(0[1-9]|1[0-2])[-_.]?(0[1-9]|[12]\d|3[01])(?!\d{3})")]
    private static partial Regex DateRegex();
}

/// <summary>0.15.0: the photos of one plant inside a field day.</summary>
public static class PlantGrouper
{
    /// <summary>A new plant starts after this pause between photos...</summary>
    public const int GapMinutes = 3;

    /// <summary>...or this far from the photo before.</summary>
    public const int GapMetres = 20;

    /// <summary>Numbers the plants 1, 2, 3 in time order. Photos without a capture time each get their own plant at the end.</summary>
    public static Dictionary<long, int> Group(IEnumerable<PhotoRecord> photos, int gapMinutes = GapMinutes, int gapMetres = GapMetres)
    {
        var result = new Dictionary<long, int>();
        var plant = 0;
        PhotoRecord? last = null;
        PhotoRecord? lastLocated = null;
        var list = photos.ToList();
        foreach (var p in list.Where(p => p.TakenLocal != null).OrderBy(p => p.TakenLocal).ThenBy(p => p.FileName, StringComparer.OrdinalIgnoreCase))
        {
            var pause = last == null || (p.TakenLocal!.Value - last.TakenLocal!.Value).TotalMinutes > gapMinutes;
            var moved = lastLocated != null && p.HasLocation &&
                        GeoMath.DistanceM(lastLocated.Latitude!.Value, lastLocated.Longitude!.Value, p.Latitude!.Value, p.Longitude!.Value) > gapMetres;
            if (pause || moved)
            {
                plant++;
                lastLocated = null;
            }

            result[p.Id] = plant;
            last = p;
            if (p.HasLocation)
            {
                lastLocated = p;
            }
        }

        foreach (var p in list.Where(p => p.TakenLocal == null).OrderBy(p => p.FileName, StringComparer.OrdinalIgnoreCase))
        {
            result[p.Id] = ++plant;
        }

        return result;
    }
}

/// <summary>0.15.0: what the identification helper knows besides Pl@ntNet.</summary>
public static class FieldHelp
{
    /// <summary>Within this distance an earlier record is "this stand" (as in monitoring).</summary>
    public const double StandM = 50;

    /// <summary>Own records are looked for this far away.</summary>
    public const double SeenM = 1000;

    /// <summary>GBIF is asked for species this far around.</summary>
    public const double NearbyKm = 2;

    /// <summary>Species of the user's own named photos and records within 1 km, nearest first.</summary>
    public static List<SeenSpecies> SeenHere(IEnumerable<(string Species, double Lat, double Lon)> known, double lat, double lon, double maxM = SeenM)
    {
        return known
            .Where(k => !string.IsNullOrWhiteSpace(k.Species))
            .Select(k => (k.Species, M: GeoMath.DistanceM(lat, lon, k.Lat, k.Lon)))
            .Where(k => k.M <= maxM)
            .GroupBy(k => k.Species.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => new SeenSpecies(g.Key, g.Min(x => x.M), g.Count()))
            .OrderBy(s => s.NearestM).ThenByDescending(s => s.Records)
            .ToList();
    }

    /// <summary>The middle of a set of positions; null when none.</summary>
    public static (double Lat, double Lon)? Centre(IEnumerable<PhotoRecord> photos)
    {
        var located = photos.Where(p => p.HasLocation).ToList();
        return located.Count == 0 ? null : (located.Average(p => p.Latitude!.Value), located.Average(p => p.Longitude!.Value));
    }

    /// <summary>"Ballincollig, Ireland" for the middle of the photos, or "".</summary>
    public static string PlaceOf(IEnumerable<PhotoRecord> photos) =>
        Centre(photos) is { } c ? PlaceIndex.Shared.Nearest(c.Lat, c.Lon)?.Name ?? "" : "";
}

/// <summary>
/// 0.15.0, the upload check: does the way photos get from the phone to the PC keep their location? Upload menus
/// differ between phones and change with app updates, so ROSA looks at a real photo instead of trusting steps.
/// </summary>
public static class UploadCheck
{
    public sealed record Result(bool Ok, string Headline, string Detail);

    /// <summary>The newest photo file in a folder (by its time on disk), or null.</summary>
    public static string? Newest(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return null;
        }

        return Rosa.Core.Util.SupportedFiles.Expand(new[] { folder })
            .Select(f => new FileInfo(f))
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .FirstOrDefault()?.FullName;
    }

    public static Result Evaluate(PhotoRecord p)
    {
        var name = p.FileName;
        var when = p.TakenLocal is { } t ? t.ToString("d MMM yyyy, HH:mm", Rosa.Core.Text.L.UiCulture) : null;
        if (p.HasLocation)
        {
            var at = string.Create(CultureInfo.InvariantCulture, $"{p.Latitude:0.0000}, {p.Longitude:0.0000}");
            return new Result(true, "Your upload keeps the location. Good to go.",
                $"{name}: at {at}{(when != null ? $", taken {when}" : "")}. Photos uploaded the same way will go on the map by themselves.");
        }

        if (p.GpsSection == true && string.IsNullOrEmpty(p.CameraMake) && string.IsNullOrEmpty(p.CameraModel))
        {
            // 0.16.2: an empty GPS section, and the maker, model and time taken out while the rest stays: the pattern of a
            // phone's privacy option for sharing (Xiaomi Gallery, Samsung Gallery, iPhone share sheet). A chat app removes all.
            var app = p.Software is { Length: > 0 } sw ? $" ({sw})" : "";
            return new Result(false, "Sharing removed the location and the phone's details.",
                $"{name} still has the camera app's own data{app}, but its location, phone model and capture time were taken out, and an empty GPS section was left behind. " +
                "That is what a phone's privacy option for sharing does.\n" +
                "1. Xiaomi, Redmi and POCO Gallery: when you tap Share, turn off Remove location info (privacy protection) at the top of the share screen. " +
                "Samsung Gallery: turn off the option that removes location data when sharing. iPhone: in the share sheet, tap Options and turn Location on.\n" +
                "2. Or skip sharing: copy the photos with a USB cable (File transfer, Internal storage, DCIM, Camera), or let Google Photos back them up and use Download from Google Photos in ROSA, or upload them from inside the Drive app with + and Upload.\n" +
                "3. Send one new photo that way and check again.");
        }

        if (p.TakenLocal == null && string.IsNullOrEmpty(p.CameraModel))
        {
            return new Result(false, "This photo has no camera data at all.",
                $"{name} has no capture time and no camera model: it was probably sent through a chat app or saved as a copy, which removes all of it. " +
                "Upload the original photo file instead, then check again.");
        }

        var steps = CameraSteps(p.CameraMake) +
            "2. Android, every phone: Settings, Apps, Camera, Permissions, Location: Allow only while using the app, with Precise location on. " +
            "iPhone: Settings, Privacy and Security, Location Services, Camera, While Using the App, Precise Location on.\n" +
            "3. Take a new photo outdoors, upload it and check again. A phone timeline or GPX track of the day can still place the photos you already took.";
        // "Canon EOS R6", not "Canon Canon EOS R6": many cameras repeat the maker in the model
        var camera = p.CameraModel is { Length: > 0 } model && p.CameraMake is { Length: > 0 } make && model.StartsWith(make, StringComparison.OrdinalIgnoreCase)
            ? model
            : string.Join(' ', new[] { p.CameraMake, p.CameraModel }.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct());
        var which = camera.Length > 0 ? $" ({camera})" : "";
        if (p.GpsSection == false)
        {
            // no GPS section at all: the camera wrote none (an upload that strips the position leaves an empty one)
            return new Result(false, "The camera did not save a location.",
                $"{name}{(when != null ? $" (taken {when})" : "")} has camera data{which} but no GPS section at all, so the camera most likely did not record a position. " +
                "An app that removes the location while uploading usually leaves an empty GPS section behind.\n" + steps);
        }

        if (p.GpsSection == true)
        {
            return new Result(false, "The upload removed the location.",
                $"{name}{(when != null ? $" (taken {when})" : "")} has camera data{which} and an empty GPS section: the camera saved a position, and the way the photo was uploaded removed it.\n" +
                "1. iPhone: the share sheet has Options at the top with a Location switch: turn it on. " +
                "Android: copy the photos with a USB cable, or let Google Photos back them up and use Download from Google Photos in ROSA, or upload with the Google Drive app's + button instead of the Gallery's Share button.\n" +
                "2. Never send field photos through chat apps, e-mail with reduced size, or the automatic camera upload of OneDrive or Dropbox on Android.\n" +
                "3. Upload one new photo that way and check again.");
        }

        return new Result(false, "This photo arrived without a location.",
            $"{name}{(when != null ? $" (taken {when})" : "")} has camera data but no position: the camera did not record it, or the way it was uploaded removed it.\n" +
            "1. Check that the camera saves the location. Android: the Camera app's settings, often called Location tags or Save location. " +
            "iPhone: Settings, Privacy, Location Services, Camera, While Using.\n" +
            "2. Try another way of uploading. iPhone: the share sheet has Options at the top with a Location switch. " +
            "Android: uploading from the Google Drive app's + button or from the Files app usually keeps the original file.\n" +
            "3. Take a new photo outdoors and check again. A phone timeline or GPX track of the day can also put the location back.");
    }

    /// <summary>Where the camera's own location switch is, by maker (the first step of the advice).</summary>
    public static string CameraSteps(string? make)
    {
        var m = (make ?? "").ToLowerInvariant();
        return m switch
        {
            _ when m.Contains("xiaomi") || m.Contains("redmi") || m.Contains("poco") =>
                "1. Xiaomi, Redmi and POCO: open Camera, the menu at the top right, Settings, and turn on Save location info (it is off when the phone is new).\n",
            _ when m.Contains("samsung") => "1. Samsung: open Camera, Settings (the gear), and turn on Location tags.\n",
            _ when m.Contains("google") => "1. Google Pixel: open Camera, Settings, and turn on Save location.\n",
            _ when m.Contains("apple") => "1. iPhone: the Camera app has no switch of its own; the location permission below decides.\n",
            _ when m.Contains("huawei") || m.Contains("honor") => "1. Huawei and Honor: open Camera, Settings, and turn on GPS tag.\n",
            _ when m.Contains("oneplus") || m.Contains("oppo") || m.Contains("realme") => "1. OnePlus, OPPO and realme: open Camera, Settings, and turn on Location (or Save location).\n",
            _ when m.Contains("motorola") => "1. Motorola: open Camera, Settings, and turn on Save location.\n",
            _ => "1. Open the Camera app's settings and turn on the location setting (often called Location tags, Save location or GPS tag).\n",
        };
    }
}
