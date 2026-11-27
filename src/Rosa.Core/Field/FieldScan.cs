using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using Rosa.Core.Metadata;
using Rosa.Core.Models;
using Rosa.Core.Util;

namespace Rosa.Core.Field;

/// <summary>One photo file found in a source: a file in a folder, or an entry of a zip.</summary>
public sealed class FieldCandidate
{
    /// <summary>The file path, or the entry's full name inside the zip.</summary>
    public string Path { get; init; } = "";

    public string? ZipPath { get; init; }
    public string Name => System.IO.Path.GetFileName(Path);
    public long Size { get; init; }
    public DateTime FileTimeUtc { get; init; }

    /// <summary>A cloud placeholder (Google Drive streaming, OneDrive files on demand): reading it downloads it.</summary>
    public bool OnlineOnly { get; init; }

    /// <summary>The date in the file or folder name (costs nothing to know).</summary>
    public DateOnly? NameDate { get; init; }

    /// <summary>The best date known so far: the capture date once read, else the name date.</summary>
    public DateOnly? Day { get; set; }

    /// <summary>The photo's metadata, once read.</summary>
    public PhotoRecord? Record { get; set; }

    public string? Sha256 { get; set; }

    /// <summary>The library photo with the same content, if there is one.</summary>
    public long? ExistingPhotoId { get; set; }
}

/// <summary>
/// 0.15.0: reads a field day source without changing it. Folders are read file by file; zips stay open while the
/// reader lives (each entry is read into memory when needed). Nothing is downloaded until a photo is read.
/// </summary>
public sealed class FieldSourceReader : IDisposable
{
    private const FileAttributes RecallOnOpen = (FileAttributes)0x00040000;
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x00400000;
    private readonly Dictionary<string, ZipArchive> _zips = new(StringComparer.OrdinalIgnoreCase);
    private readonly PhotoMetadataReader _meta = new();

    public FieldSourceReader(FieldSourceKind kind, IReadOnlyList<string> paths)
    {
        Kind = kind;
        Paths = paths;
    }

    public FieldSourceKind Kind { get; }
    public IReadOnlyList<string> Paths { get; }

    public void Dispose()
    {
        foreach (var z in _zips.Values)
        {
            z.Dispose();
        }

        _zips.Clear();
    }

    /// <summary>All photo files of the source, cheap: names, sizes, times, the date in the name.</summary>
    public List<FieldCandidate> List(CancellationToken ct = default)
    {
        var list = new List<FieldCandidate>();
        if (Kind == FieldSourceKind.Zip)
        {
            foreach (var zip in Paths)
            {
                var archive = Zip(zip);
                foreach (var e in archive.Entries)
                {
                    ct.ThrowIfCancellationRequested();
                    if (e.Length == 0 || !SupportedFiles.IsSupported(e.Name) || e.FullName.Contains("__MACOSX", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var day = NameDate.From(e.FullName);
                    list.Add(new FieldCandidate
                    {
                        Path = e.FullName, ZipPath = zip, Size = e.Length, FileTimeUtc = e.LastWriteTime.UtcDateTime, NameDate = day, Day = day,
                    });
                }
            }

            return list;
        }

        foreach (var f in SupportedFiles.Expand(Paths))
        {
            ct.ThrowIfCancellationRequested();
            FileInfo info;
            try
            {
                info = new FileInfo(f);
                if (!info.Exists)
                {
                    continue;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            var attrs = info.Attributes;
            var day = NameDate.From(f);
            list.Add(new FieldCandidate
            {
                Path = info.FullName, Size = info.Length, FileTimeUtc = info.LastWriteTimeUtc, NameDate = day, Day = day,
                OnlineOnly = (attrs & (FileAttributes.Offline | RecallOnOpen | RecallOnDataAccess)) != 0,
            });
        }

        return list;
    }

    /// <summary>Reads the photo's metadata and its SHA-256 (one read of the file; a cloud file is downloaded here).</summary>
    public PhotoRecord Read(FieldCandidate c)
    {
        if (c.Record != null)
        {
            return c.Record;
        }

        using (var s = OpenSeekable(c))
        {
            c.Record = _meta.Read(s, c.Name, c.Size);
            s.Position = 0;
            c.Sha256 = Convert.ToHexStringLower(SHA256.HashData(s));
        }

        if (c.ZipPath == null)
        {
            c.Record.FilePath = c.Path;
        }

        c.Record.Sha256 = c.Sha256;
        c.Record.Source = SourceClassifier.Classify(c.Record);
        if (c.Record.TakenLocal is { } t)
        {
            c.Day = DateOnly.FromDateTime(t);
        }

        return c.Record;
    }

    /// <summary>Copies the photo, unchanged, to a new file.</summary>
    public void CopyTo(FieldCandidate c, string target)
    {
        if (c.ZipPath is { } zip)
        {
            var entry = Zip(zip).GetEntry(c.Path) ?? throw new FileNotFoundException($"{c.Name} is no longer in the zip.");
            using (var src = entry.Open())
            using (var dst = new FileStream(target, FileMode.CreateNew, FileAccess.Write))
            {
                src.CopyTo(dst);
            }

            File.SetLastWriteTimeUtc(target, c.FileTimeUtc);
            return;
        }

        File.Copy(c.Path, target, overwrite: false);
        File.SetLastWriteTimeUtc(target, c.FileTimeUtc);
    }

    private Stream OpenSeekable(FieldCandidate c)
    {
        if (c.ZipPath is { } zip)
        {
            var entry = Zip(zip).GetEntry(c.Path) ?? throw new FileNotFoundException($"{c.Name} is no longer in the zip.");
            var ms = new MemoryStream((int)Math.Min(entry.Length, int.MaxValue));
            using (var src = entry.Open())
            {
                src.CopyTo(ms);
            }

            ms.Position = 0;
            return ms;
        }

        return new FileStream(c.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16, FileOptions.SequentialScan);
    }

    private ZipArchive Zip(string path)
    {
        if (!_zips.TryGetValue(path, out var z))
        {
            z = ZipFile.OpenRead(path);
            _zips[path] = z;
        }

        return z;
    }
}

/// <summary>What a scan found for the chosen field work, before anything is copied.</summary>
public sealed class FieldScanResult
{
    public List<FieldCandidate> Chosen { get; } = new();
    public int Seen { get; set; }
    public int OutsideDates { get; set; }
    public int OutsideArea { get; set; }
    public int Screenshots { get; set; }
    public int Unreadable { get; set; }
    public int AlreadyIn => Chosen.Count(c => c.ExistingPhotoId != null);
    public int WithLocation => Chosen.Count(c => c.Record?.HasLocation == true);
    public int WithoutLocation => Chosen.Count - WithLocation;

    /// <summary>Bytes that will be copied to this PC (photos not in the library yet, each once).</summary>
    public long CopyBytes => ToCopy.Sum(c => c.Size);

    public IEnumerable<FieldCandidate> ToCopy => Chosen.Where(c => c.ExistingPhotoId == null).DistinctBy(c => c.Sha256 ?? c.Path);

    /// <summary>"84 photos: 71 with location, 13 without. 3 screenshots left out, 2 already in ROSA. 410 MB will be copied to this PC."</summary>
    public string Text
    {
        get
        {
            if (Chosen.Count == 0)
            {
                return Seen == 0 ? "No photos found there." : $"None of the {N(Seen)} photos there belongs to this field work.";
            }

            var head = Chosen.Count == 1 ? "1 photo" : $"{N(Chosen.Count)} photos";
            var loc = WithoutLocation == 0 ? (Chosen.Count == 1 ? "with location" : "all with location")
                : WithLocation == 0 ? "none with location" : $"{N(WithLocation)} with location, {N(WithoutLocation)} without";
            var notes = new List<string>();
            if (Screenshots > 0)
            {
                notes.Add(Screenshots == 1 ? "1 screenshot left out" : $"{N(Screenshots)} screenshots left out");
            }

            if (AlreadyIn > 0)
            {
                notes.Add($"{N(AlreadyIn)} already in ROSA");
            }

            if (Unreadable > 0)
            {
                notes.Add(Unreadable == 1 ? "1 file could not be read" : $"{N(Unreadable)} files could not be read");
            }

            var copy = CopyBytes > 0 ? $" {Bytes(CopyBytes)} will be copied to this PC." : " Nothing needs copying.";
            return $"{head}: {loc}." + (notes.Count > 0 ? " " + Capital(string.Join(", ", notes)) + "." : "") + copy;
        }
    }

    public static string Bytes(long b) => b < 1 << 20 ? $"{Math.Max(1, b / 1024)} KB" : b < 1L << 30 ? $"{b / (1 << 20)} MB" : string.Create(CultureInfo.InvariantCulture, $"{b / (double)(1L << 30):0.0} GB");

    private static string N(int n) => n.ToString("N0", CultureInfo.InvariantCulture);

    private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}

/// <summary>0.15.0: which photos of a source belong to a piece of field work, reading as little as possible.</summary>
public static class FieldScanner
{
    /// <summary>A photo without a location still belongs to the field work when taken this close in time to one that is in the area.</summary>
    public const int NearInTimeMinutes = 30;

    /// <summary>
    /// The days with photos, for the calendar. Uses the date in the name where there is one; reads the capture
    /// date of the others only when that costs no download.
    /// </summary>
    public static SortedDictionary<DateOnly, int> Days(FieldSourceReader reader, List<FieldCandidate> candidates, IProgress<int>? progress = null, CancellationToken ct = default)
    {
        var days = new SortedDictionary<DateOnly, int>();
        var i = 0;
        foreach (var c in candidates)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report(++i);
            if (c.Day == null && !c.OnlineOnly)
            {
                try
                {
                    reader.Read(c);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    continue;
                }
            }

            if (c.Day is { } d)
            {
                days[d] = days.TryGetValue(d, out var n) ? n + 1 : 1;
            }
        }

        return days;
    }

    /// <summary>
    /// The photos of the field work. Photos whose date is known from the name and lies outside are left without
    /// reading them; a cloud placeholder older than the field work is left too (a file cannot be saved before the
    /// photo was taken). The rest is read: capture date, location, screenshot or not, and whether it is in the
    /// library already (by content).
    /// </summary>
    public static FieldScanResult Select(FieldSourceReader reader, List<FieldCandidate> candidates, FieldFilter filter,
        Func<string, long?> existingBySha, IProgress<int>? progress = null, CancellationToken ct = default)
    {
        var result = new FieldScanResult { Seen = candidates.Count };
        var pending = new List<FieldCandidate>();
        var i = 0;
        foreach (var c in candidates)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report(++i);
            if (filter.HasDates)
            {
                if (c.Day is { } known && c.Record == null && !filter.InDates(known))
                {
                    result.OutsideDates++;
                    continue;
                }

                if (c.Day == null && filter.From is { } from && c.FileTimeUtc < from.ToDateTime(TimeOnly.MinValue).AddDays(-1))
                {
                    result.OutsideDates++;
                    continue;
                }
            }

            PhotoRecord rec;
            try
            {
                rec = reader.Read(c);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                result.Unreadable++;
                continue;
            }

            if (rec.ReadError != null && rec.TakenLocal == null && !rec.HasLocation)
            {
                result.Unreadable++;
                continue;
            }

            if (filter.HasDates && !(c.Day is { } day && filter.InDates(day)))
            {
                result.OutsideDates++;
                continue;
            }

            if (rec.Source == SourceKind.ScreenshotOrGraphic)
            {
                result.Screenshots++;
                continue;
            }

            if (filter.Area is { } area)
            {
                if (!rec.HasLocation)
                {
                    pending.Add(c);
                    continue;
                }

                if (!area.Contains(rec.Latitude!.Value, rec.Longitude!.Value))
                {
                    result.OutsideArea++;
                    continue;
                }
            }

            result.Chosen.Add(c);
        }

        // photos without a location: part of the field work when taken during it
        var times = result.Chosen.Where(c => c.Record?.TakenLocal != null).Select(c => c.Record!.TakenLocal!.Value).ToList();
        foreach (var c in pending)
        {
            if (c.Record?.TakenLocal is { } t && times.Any(x => Math.Abs((x - t).TotalMinutes) <= NearInTimeMinutes))
            {
                result.Chosen.Add(c);
            }
            else
            {
                result.OutsideArea++;
            }
        }

        foreach (var c in result.Chosen)
        {
            if (c.Sha256 is { } sha)
            {
                c.ExistingPhotoId = existingBySha(sha);
            }
        }

        result.Chosen.Sort((a, b) => Nullable.Compare(a.Record?.TakenLocal, b.Record?.TakenLocal) is var x && x != 0 ? x : string.CompareOrdinal(a.Name, b.Name));
        return result;
    }

    /// <summary>
    /// Copies the photos that are not in the library yet into the field day folder, unchanged (same bytes, same
    /// name; " (2)" when two have the same name). Returns the new files. On cancel, what was copied is removed.
    /// </summary>
    public static List<string> Copy(FieldSourceReader reader, FieldScanResult result, string folder, IProgress<int>? progress = null, CancellationToken ct = default)
    {
        Directory.CreateDirectory(folder);
        var made = new List<string>();
        var i = 0;
        try
        {
            foreach (var c in result.ToCopy)
            {
                ct.ThrowIfCancellationRequested();
                var target = Unique(folder, c.Name);
                reader.CopyTo(c, target);
                made.Add(target);
                progress?.Report(++i);
            }
        }
        catch (OperationCanceledException)
        {
            foreach (var f in made)
            {
                TryDelete(f);
            }

            if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
            {
                Directory.Delete(folder);
            }

            throw;
        }

        return made;
    }

    public static string Unique(string folder, string name)
    {
        var target = Path.Combine(folder, name);
        var stem = Path.GetFileNameWithoutExtension(name);
        var ext = Path.GetExtension(name);
        for (var n = 2; File.Exists(target); n++)
        {
            target = Path.Combine(folder, $"{stem} ({n.ToString(CultureInfo.InvariantCulture)}){ext}");
        }

        return target;
    }

    private static void TryDelete(string f)
    {
        try
        {
            File.Delete(f);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // a file left behind in the field day folder is harmless
        }
    }
}
