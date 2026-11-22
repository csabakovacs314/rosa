using System.Globalization;
using System.Security.Cryptography;

namespace PhotoLocator.Core.Util;

public static class TimeZoneOffsets
{
    /// <summary>Every UTC offset in use somewhere in the world (standard and summer time).</summary>
    public static readonly IReadOnlyList<TimeSpan> RealOffsets = BuildRealOffsets();

    private static List<TimeSpan> BuildRealOffsets()
    {
        var list = new List<TimeSpan>();
        for (var h = -12; h <= 14; h++)
        {
            list.Add(TimeSpan.FromHours(h));
        }

        foreach (var m in new[] { -570, -210, 210, 270, 330, 345, 390, 525, 570, 630, 765 })
        {
            list.Add(TimeSpan.FromMinutes(m));
        }

        list.Sort();
        return list;
    }

    /// <summary>Parses "+01:00", "-03:30", "+0100" or "Z".</summary>
    public static bool TryParse(string? text, out TimeSpan offset)
    {
        offset = TimeSpan.Zero;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var s = text.Trim().TrimEnd('\0');
        if (s is "Z" or "z")
        {
            return true;
        }

        if (s.Length < 3 || (s[0] != '+' && s[0] != '-'))
        {
            return false;
        }

        var sign = s[0] == '-' ? -1 : 1;
        var digits = s[1..].Replace(":", "");
        if (digits.Length is not (2 or 4) || !digits.All(char.IsDigit))
        {
            return false;
        }

        var hours = int.Parse(digits[..2], CultureInfo.InvariantCulture);
        var minutes = digits.Length == 4 ? int.Parse(digits[2..], CultureInfo.InvariantCulture) : 0;
        if (hours > 14 || minutes > 59)
        {
            return false;
        }

        offset = TimeSpan.FromMinutes(sign * (hours * 60 + minutes));
        return true;
    }

    public static string Format(TimeSpan offset)
    {
        var sign = offset < TimeSpan.Zero ? "-" : "+";
        var abs = offset.Duration();
        return $"{sign}{abs.Hours:00}:{abs.Minutes:00}";
    }
}

public static class Geo
{
    public static string FormatCoordinates(double lat, double lon) =>
        string.Create(CultureInfo.InvariantCulture, $"{lat:F5}, {lon:F5}");

    public static string FormatCoordinatesFull(double lat, double lon) =>
        string.Create(CultureInfo.InvariantCulture, $"{lat:F7}, {lon:F7}");

    public static string OpenStreetMapUrl(double lat, double lon) =>
        string.Create(CultureInfo.InvariantCulture,
            $"https://www.openstreetmap.org/?mlat={lat:F6}&mlon={lon:F6}#map=17/{lat:F6}/{lon:F6}");

    public static bool IsValid(double lat, double lon) =>
        lat is >= -90 and <= 90 && lon is >= -180 and <= 180 && !(lat == 0 && lon == 0) &&
        !double.IsNaN(lat) && !double.IsNaN(lon);
}

public static class Hashing
{
    public static async Task<string> Sha256Async(string path, CancellationToken ct = default)
    {
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        var hash = await SHA256.HashDataAsync(fs, ct).ConfigureAwait(false);
        return Convert.ToHexStringLower(hash);
    }
}

public static class Humanize
{
    public static string Duration(TimeSpan span)
    {
        var d = span.Duration();
        if (d.TotalSeconds < 90)
        {
            return $"{(int)Math.Round(d.TotalSeconds)} s";
        }

        if (d.TotalMinutes < 60)
        {
            return $"{(int)Math.Round(d.TotalMinutes)} min";
        }

        if (d.TotalHours < 48)
        {
            var h = (int)d.TotalHours;
            var m = d.Minutes;
            return m == 0 ? $"{h} h" : $"{h} h {m} min";
        }

        var days = (int)Math.Round(d.TotalDays);
        return $"{days} days";
    }

    public static string FileSize(long bytes)
    {
        string[] units = { "B", "KB", "MB", "GB" };
        double v = bytes;
        var i = 0;
        while (v >= 1024 && i < units.Length - 1)
        {
            v /= 1024;
            i++;
        }

        return i == 0
            ? $"{bytes} B"
            : string.Create(CultureInfo.InvariantCulture, $"{v:0.0} {units[i]}");
    }
}

public static class SupportedFiles
{
    public static readonly IReadOnlySet<string> Extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".jpe", ".heic", ".heif", ".png", ".webp", ".tif", ".tiff",
        ".dng", ".cr2", ".cr3", ".nef", ".arw", ".orf", ".rw2", ".raf", ".pef", ".srw",
    };

    public static bool IsSupported(string path) => Extensions.Contains(Path.GetExtension(path));

    /// <summary>Expands files and folders (recursively) into supported photo files, without duplicates.</summary>
    public static IEnumerable<string> Expand(IEnumerable<string> paths)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
        };

        foreach (var p in paths)
        {
            if (Directory.Exists(p))
            {
                foreach (var f in Directory.EnumerateFiles(p, "*", options))
                {
                    if (IsSupported(f) && seen.Add(Path.GetFullPath(f)))
                    {
                        yield return Path.GetFullPath(f);
                    }
                }
            }
            else if (File.Exists(p) && IsSupported(p) && seen.Add(Path.GetFullPath(p)))
            {
                yield return Path.GetFullPath(p);
            }
        }
    }
}
