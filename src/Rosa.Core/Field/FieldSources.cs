using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Rosa.Core.Field;

/// <summary>What kind of place a source is, for its icon and its help text.</summary>
public enum SourcePlaceKind
{
    GoogleDrive,
    OneDrive,
    Dropbox,
    ICloud,
    Device,
    Folder,
}

/// <summary>A place on this PC where field photos can be: found automatically, or remembered from last time.</summary>
public sealed record SourcePlace(SourcePlaceKind Kind, string Label, string Path, string Detail);

/// <summary>A drive of this PC, as the dialog needs it (testable without real drives).</summary>
public sealed record DriveEntry(string Root, string Label, bool Removable);

/// <summary>
/// 0.15.0: finds the places where field photos usually are: Google Drive for desktop (its drive letter or its
/// folder), OneDrive, Dropbox and iCloud folders, and cameras, SD cards and phones that show up with a DCIM folder.
/// </summary>
public static class FieldSources
{
    public static List<SourcePlace> Find(string home, Func<string, string?> env, IEnumerable<DriveEntry> drives)
    {
        var found = new List<SourcePlace>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(SourcePlaceKind kind, string label, string? path, string detail)
        {
            if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
            {
                return;
            }

            var full = System.IO.Path.GetFullPath(path).TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);
            if (seen.Add(full))
            {
                found.Add(new SourcePlace(kind, label, full, detail));
            }
        }

        var driveList = drives.ToList();

        // Google Drive for desktop: a drive (G:) labelled "Google Drive" holding "My Drive", or the mirrored folder
        foreach (var d in driveList)
        {
            var myDrive = System.IO.Path.Combine(d.Root, "My Drive");
            if (d.Label.Contains("Google Drive", StringComparison.OrdinalIgnoreCase) && Directory.Exists(myDrive))
            {
                Add(SourcePlaceKind.GoogleDrive, "Google Drive", myDrive, $"Google Drive for desktop, drive {d.Root.TrimEnd('\\', '/')}");
            }
        }

        Add(SourcePlaceKind.GoogleDrive, "Google Drive", System.IO.Path.Combine(home, "My Drive"), "Google Drive for desktop (mirrored on this PC)");
        Add(SourcePlaceKind.GoogleDrive, "Google Drive", System.IO.Path.Combine(home, "Google Drive", "My Drive"), "Google Drive for desktop");
        Add(SourcePlaceKind.GoogleDrive, "Google Drive", System.IO.Path.Combine(home, "Google Drive"), "Google Drive (older Backup and Sync folder)");

        // OneDrive: personal and work, as Windows tells them
        foreach (var (v, what) in new[] { ("OneDriveConsumer", "OneDrive"), ("OneDriveCommercial", "OneDrive for work or school"), ("OneDrive", "OneDrive") })
        {
            if (env(v) is { Length: > 0 } od)
            {
                Add(SourcePlaceKind.OneDrive, what, od, "Synced folder on this PC");
            }
        }

        // Dropbox: info.json knows where it is; else the usual folder
        foreach (var info in new[] { env("LOCALAPPDATA"), env("APPDATA") }.Where(x => x != null).Select(x => System.IO.Path.Combine(x!, "Dropbox", "info.json")))
        {
            foreach (var p in DropboxPaths(info))
            {
                Add(SourcePlaceKind.Dropbox, "Dropbox", p, "Synced folder on this PC");
            }
        }

        Add(SourcePlaceKind.Dropbox, "Dropbox", System.IO.Path.Combine(home, "Dropbox"), "Synced folder on this PC");

        // iCloud for Windows
        Add(SourcePlaceKind.ICloud, "iCloud Photos", System.IO.Path.Combine(home, "Pictures", "iCloud Photos", "Photos"), "iCloud for Windows");
        Add(SourcePlaceKind.ICloud, "iCloud Photos", System.IO.Path.Combine(home, "Pictures", "iCloud Photos"), "iCloud for Windows");
        Add(SourcePlaceKind.ICloud, "iCloud Drive", System.IO.Path.Combine(home, "iCloudDrive"), "iCloud for Windows");

        // cameras, SD cards and phones with a drive letter
        foreach (var d in driveList)
        {
            var dcim = System.IO.Path.Combine(d.Root, "DCIM");
            if (Directory.Exists(dcim))
            {
                var root = d.Root.TrimEnd('\\', '/');
                var what = d.Label.Length > 0 ? $"{d.Label} ({root})" : root;
                Add(SourcePlaceKind.Device, d.Removable ? $"SD card or camera {what}" : $"Camera folder {what}", dcim, "DCIM folder of a camera, SD card or phone");
            }
        }

        return found;
    }

    private static IEnumerable<string> DropboxPaths(string infoJson)
    {
        if (!File.Exists(infoJson))
        {
            yield break;
        }

        string text;
        try
        {
            text = File.ReadAllText(infoJson);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            yield break;
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(text);
        }
        catch (JsonException)
        {
            yield break;
        }

        using (doc)
        {
            var paths = new List<string>();
            foreach (var account in doc.RootElement.EnumerateObject())
            {
                if (account.Value.ValueKind == JsonValueKind.Object && account.Value.TryGetProperty("path", out var p) && p.ValueKind == JsonValueKind.String)
                {
                    paths.Add(p.GetString()!);
                }
            }

            foreach (var p in paths)
            {
                yield return p;
            }
        }
    }
}

/// <summary>
/// 0.15.0, "Download from Drive": waits for the zip a browser saves into the Downloads folder after the user clicks
/// Download on drive.google.com (or another cloud's website). A large folder comes as several zips
/// (Field days-20261127T110500Z-001.zip, -002.zip): all parts are taken. A zip counts as complete when its size has
/// stayed the same for a while, no download of the browser is still running, and it opens as a zip.
/// </summary>
public sealed partial class ZipPickup
{
    private static readonly string[] Partials = { ".crdownload", ".part", ".partial", ".download", ".tmp" };
    private readonly string _folder;
    private readonly DateTime _sinceUtc;
    private readonly Dictionary<string, (long Size, DateTime FirstSeenSameUtc)> _sizes = new(StringComparer.OrdinalIgnoreCase);

    public ZipPickup(string folder, DateTime sinceUtc)
    {
        _folder = folder;
        _sinceUtc = sinceUtc;
    }

    /// <summary>How long a zip must keep its size to count as complete.</summary>
    public TimeSpan Settle { get; init; } = TimeSpan.FromSeconds(2);

    public string Folder => _folder;

    /// <summary>
    /// One look at the folder. Returns the complete zips (all parts of one download) when there are any and no
    /// download is still running; null while waiting.
    /// </summary>
    public List<string>? Check(DateTime nowUtc)
    {
        if (!Directory.Exists(_folder))
        {
            return null;
        }

        var files = new DirectoryInfo(_folder).EnumerateFiles().ToList();
        var running = files.Any(f => Partials.Contains(f.Extension, StringComparer.OrdinalIgnoreCase) && f.LastWriteTimeUtc >= _sinceUtc.AddMinutes(-1));
        var zips = files.Where(f => f.Extension.Equals(".zip", StringComparison.OrdinalIgnoreCase) && f.LastWriteTimeUtc >= _sinceUtc.AddSeconds(-5))
            .OrderBy(f => f.LastWriteTimeUtc).ToList();
        if (zips.Count == 0)
        {
            return null;
        }

        var settled = new List<FileInfo>();
        foreach (var z in zips)
        {
            if (_sizes.TryGetValue(z.FullName, out var known) && known.Size == z.Length)
            {
                if (nowUtc - known.FirstSeenSameUtc >= Settle)
                {
                    settled.Add(z);
                }
            }
            else
            {
                _sizes[z.FullName] = (z.Length, nowUtc);
            }
        }

        if (running || settled.Count != zips.Count)
        {
            return null;
        }

        // the parts of the newest download belong together; an older zip of another download is left
        var newest = zips[^1];
        var prefix = PartPrefix(newest.Name);
        var chosen = prefix == null
            ? new List<FileInfo> { newest }
            : zips.Where(z => PartPrefix(z.Name) is { } p && string.Equals(p, prefix, StringComparison.OrdinalIgnoreCase)).OrderBy(z => z.Name, StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var z in chosen)
        {
            if (!OpensAsZip(z.FullName))
            {
                return null;
            }
        }

        return chosen.Select(z => z.FullName).ToList();
    }

    /// <summary>"Field days-20261127T110500Z" for "Field days-20261127T110500Z-002.zip"; null when the name has no part number.</summary>
    public static string? PartPrefix(string name)
    {
        var m = PartRegex().Match(name);
        return m.Success ? m.Groups[1].Value : null;
    }

    private static bool OpensAsZip(string path)
    {
        try
        {
            using var z = ZipFile.OpenRead(path);
            _ = z.Entries.Count;
            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    [GeneratedRegex(@"^(.+)-\d{3}\.zip$", RegexOptions.IgnoreCase)]
    private static partial Regex PartRegex();
}
