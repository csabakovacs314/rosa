using System.Diagnostics;
using System.Text.Json;
using Rosa.Core.Storage;

namespace Rosa.Desktop.Services;

/// <summary>What one part of ROSA's storage is, and what deleting it means.</summary>
public enum StorageKind
{
    Tiles,
    Thumbnails,
    PlantList,
    AiPack,
    FieldDayCopies,
    Library,
    OldFolder,
    RestoredLibraries,
}

/// <summary>One part of ROSA's own storage on this PC, with its size.</summary>
public sealed record StoragePart(StorageKind Kind, string Name, string What, string AfterDelete, IReadOnlyList<string> Paths, long Bytes, bool NeedsRestart)
{
    public bool Exists => Bytes > 0;
}

/// <summary>
/// The deletion done after ROSA has closed, by "Rosa.exe --delete-storage plan.json": parts in use (the library, the plant
/// list, the AI pack, the field day copies with their library entries) cannot be deleted while ROSA has them open.
/// </summary>
public sealed class StoragePlan
{
    public List<string> Paths { get; set; } = new();

    /// <summary>The library whose field days and copied photos are forgotten before the copies are deleted.</summary>
    public string? ForgetFieldDaysIn { get; set; }

    public string? FieldDaysFolder { get; set; }
    public int WaitForProcess { get; set; }
    public bool StartAgain { get; set; }
}

/// <summary>
/// 0.16.3: ROSA's own storage (Settings, Storage on this PC): what each part holds, its size, and deleting it. Caches
/// (map tiles, thumbnails) and leftovers (the old PhotoLocator folder, plant lists of earlier versions) go at once; the
/// rest after ROSA closes. Photo files outside ROSA's folders are never touched.
/// </summary>
public static class Storage
{
    /// <summary>For tests: receives the plan instead of a second Rosa.exe being started.</summary>
    public static Action<StoragePlan>? PlanRunner { get; set; }

    public static string DataFolder => AppPaths.DataFolder;

    public static string LegacyFolder => AppPaths.LegacyDataFolder;

    /// <summary>The parts with their sizes. Slow on a large tile cache: call it off the UI thread.</summary>
    /// <param name="fieldDaysFolder">Where field day copies go (Settings).</param>
    /// <param name="fieldDayFolders">The folders of the saved field days: only these are deleted, so other files in a chosen folder stay.</param>
    public static List<StoragePart> Measure(string fieldDaysFolder, IEnumerable<string> fieldDayFolders, string databasePath)
    {
        var data = DataFolder;
        var species = Directory.Exists(data) ? Directory.EnumerateFiles(data, "species-*").ToList() : new List<string>();
        var libraryFiles = new[] { databasePath, databasePath + "-wal", databasePath + "-shm" }.ToList();
        var copies = fieldDayFolders.Where(f => f.Length > 0 && Directory.Exists(f)).ToList();
        if (IsInside(fieldDaysFolder, data) && Directory.Exists(fieldDaysFolder))
        {
            copies.Add(fieldDaysFolder); // ROSA's own folder: also copies of field days forgotten earlier
        }

        var legacy = LegacyFolder;
        var legacyInUse = AppPaths.DataFolderOverride is { } o && SamePath(o, legacy);
        var parts = new List<StoragePart>
        {
            new(StorageKind.Tiles, "Map tiles", "Street, terrain and satellite map pieces kept for offline use.",
                "Downloaded again when a map needs them; field days are not ready offline until then.",
                new[] { Path.Combine(data, "tiles") }, 0, false),
            new(StorageKind.Thumbnails, "Thumbnails and previews", "Small pictures of your photos and the inspector's maps.",
                "Made again from the photos when they are shown.", new[] { Path.Combine(data, "thumbs") }, 0, false),
            new(StorageKind.PlantList, "Plant list", "Plant names and invasive species lists, unpacked from ROSA itself.",
                "Unpacked again when ROSA starts (about a minute). Your own species lists stay.", species.Where(f => !f.EndsWith(".json", StringComparison.OrdinalIgnoreCase)).ToList(), 0, true),
            new(StorageKind.AiPack, "AI pack", "Search by content and place guesses (optional download).",
                "Search by content and place guesses stop until the AI pack is added again.", new[] { AiPack.DefaultFolder }, 0, true),
            new(StorageKind.FieldDayCopies, "Field day copies", $"Photos copied for field days ({fieldDaysFolder}).",
                "The copied photos and the field days are removed from ROSA. Records already added to studies stay. The photos in Google Drive or on the phone are not touched.",
                copies, 0, true),
            new(StorageKind.Library, "Library", "The list of your photos with their checks, places, species, tags, studies, records and figures.",
                "ROSA starts with an empty library. Your photo files stay where they are, so you can add them again.",
                libraryFiles, 0, true),
            new(StorageKind.OldFolder, "Old PhotoLocator folder", "The library of the versions before 0.10, kept after the move to ROSA.",
                "Nothing changes: ROSA uses its own copy.", legacyInUse ? Array.Empty<string>() : new[] { legacy }, 0, false),
        };

        // 0.16.4: libraries made by Restore a backup..., kept beside the library; not the one in use
        var restored = Directory.Exists(data)
            ? Directory.EnumerateFiles(data, "library-restored-*.db*")
                .Where(f => !f.StartsWith(databasePath, StringComparison.OrdinalIgnoreCase)).ToList()
            : new List<string>();
        parts.Add(new StoragePart(StorageKind.RestoredLibraries, "Restored backups", "Libraries made by Restore a backup..., kept beside your library.",
            "They are deleted. The backup zips stay where you saved them.", restored, 0, false));

        return parts.Select(p => p with { Bytes = SizeOf(p.Paths) }).ToList();
    }

    /// <summary>Everything ROSA keeps in its own folders, in bytes.</summary>
    public static long Total(IEnumerable<StoragePart> parts) =>
        parts.Where(p => p.Kind != StorageKind.OldFolder).Sum(p => p.Bytes) + SizeOf(new[] { LegacyFolder });

    public static long SizeOf(IEnumerable<string> paths)
    {
        long n = 0;
        foreach (var path in paths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                if (File.Exists(path))
                {
                    n += new FileInfo(path).Length;
                }
                else if (Directory.Exists(path))
                {
                    n += new DirectoryInfo(path).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // a file in use or gone: counted as nothing
            }
        }

        return n;
    }

    /// <summary>Deletes files and folders now; what is in use stays and is listed.</summary>
    public static List<string> DeleteNow(IEnumerable<string> paths)
    {
        var left = new List<string>();
        foreach (var path in paths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!TryDelete(path))
            {
                left.Add(path);
            }
        }

        return left;
    }

    /// <summary>Earlier versions' plant lists (a new version unpacks its own): deleted at start, nobody uses them.</summary>
    public static int CleanOldPlantLists(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return 0;
        }

        var current = $"species-{Core.Species.SpeciesIndex.DataVersion}.db";
        var n = 0;
        foreach (var f in Directory.EnumerateFiles(folder, "species-*.db*"))
        {
            var name = Path.GetFileName(f);
            if (!name.StartsWith(current, StringComparison.OrdinalIgnoreCase) && TryDelete(f))
            {
                n++;
            }
        }

        return n;
    }

    /// <summary>Hands the plan to a second Rosa.exe that waits for this one to close.</summary>
    public static void RunAfterExit(StoragePlan plan)
    {
        plan.WaitForProcess = Environment.ProcessId;
        if (PlanRunner is { } runner)
        {
            runner(plan);
            return;
        }

        var file = Path.Combine(Path.GetTempPath(), $"rosa-delete-{Guid.NewGuid():N}.json");
        File.WriteAllText(file, JsonSerializer.Serialize(plan));
        if (Environment.ProcessPath is { } exe)
        {
            var start = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
            start.ArgumentList.Add("--delete-storage");
            start.ArgumentList.Add(file);
            Process.Start(start);
        }
    }

    /// <summary>"Rosa.exe --delete-storage plan.json": wait for ROSA to close, delete, start it again if asked.</summary>
    public static int RunPlanFile(string file)
    {
        try
        {
            var plan = JsonSerializer.Deserialize<StoragePlan>(File.ReadAllText(file)) ?? new StoragePlan();
            TryDelete(file);
            if (plan.WaitForProcess > 0)
            {
                try
                {
                    using var p = Process.GetProcessById(plan.WaitForProcess);
                    p.WaitForExit(30000);
                }
                catch (ArgumentException)
                {
                    // already closed
                }
            }

            Run(plan);
            if (plan.StartAgain && Environment.ProcessPath is { } exe)
            {
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false });
            }

            return 0;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return 1;
        }
    }

    /// <summary>The deletion itself (tests call it directly): files still locked get a few more tries.</summary>
    public static List<string> Run(StoragePlan plan)
    {
        if (plan.ForgetFieldDaysIn is { } db && File.Exists(db) && plan.FieldDaysFolder is { Length: > 0 } folder)
        {
            ForgetFieldDays(db, folder);
        }

        var left = plan.Paths.ToList();
        for (var i = 0; i < 10 && left.Count > 0; i++)
        {
            if (i > 0)
            {
                Thread.Sleep(500);
            }

            left = DeleteNow(left);
        }

        return left;
    }

    /// <summary>The field days and the photos copied for them leave the library; records in studies stay (photo_id becomes empty).</summary>
    public static void ForgetFieldDays(string databasePath, string folder)
    {
        var repo = new PhotoRepository(databasePath);
        var prefix = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var ids = repo.GetAll().Where(p => p.FilePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).Select(p => p.Id).ToList();
        repo.Remove(ids);
        foreach (var day in repo.GetFieldDays())
        {
            repo.DeleteFieldDay(day.Id);
        }
    }

    private static bool TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.SetAttributes(path, FileAttributes.Normal);
                File.Delete(path);
            }
            else if (Directory.Exists(path))
            {
                foreach (var f in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(f, FileAttributes.Normal);
                }

                Directory.Delete(path, recursive: true);
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static bool IsInside(string path, string folder)
    {
        var p = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var f = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return p.StartsWith(f, StringComparison.OrdinalIgnoreCase);
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar), Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);

    public static string SizeText(long bytes) => bytes switch
    {
        <= 0 => "empty",
        < 1024 * 1024 => "less than 1 MB",
        < 1024L * 1024 * 1024 => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{bytes / (1024.0 * 1024):0} MB"),
        _ => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{bytes / (1024.0 * 1024 * 1024):0.0} GB"),
    };
}
