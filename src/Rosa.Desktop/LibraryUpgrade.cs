using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;

namespace Rosa.Desktop;

/// <summary>
/// First start of ROSA after Photo Location Identifier 0.9.x: the library moves from %LOCALAPPDATA%\PhotoLocator
/// to %LOCALAPPDATA%\ROSA. The library and settings are copied and checked (same number of photos, SQLite
/// integrity check) before ROSA uses them. Only then are the big caches (map tiles, thumbnails, AI pack) moved,
/// because they can be rebuilt or installed again. The old folder stays as a backup with a note in it (rule L1:
/// nothing the user owns disappears without them deciding it).
/// </summary>
public static class LibraryUpgrade
{
    public sealed record Outcome(bool Warning, string Title, string Detail, bool UseOldFolder = false);

    /// <summary>What happened at this start, shown once in the message bar; null when there was nothing to do.</summary>
    public static Outcome? Last { get; private set; }

    private static readonly string[] MovedFolders = { "tiles", "thumbs", "models" };

    public static Outcome? Run()
    {
        Last = RunIn(AppPaths.LocalAppData, AppPaths.IsPortable);
        if (Last is { UseOldFolder: true })
        {
            AppPaths.DataFolderOverride = Path.Combine(AppPaths.LocalAppData, AppPaths.LegacyFolderName);
        }

        return Last;
    }

    /// <summary>The move for one %LOCALAPPDATA% (tests pass a temporary folder).</summary>
    public static Outcome? RunIn(string localAppData, bool portable = false)
    {
        if (portable
            || Environment.GetEnvironmentVariable("ROSA_DB") is { Length: > 0 }
            || Environment.GetEnvironmentVariable("PHOTOLOCATOR_DB") is { Length: > 0 })
        {
            return null;
        }

        var oldDir = Path.Combine(localAppData, AppPaths.LegacyFolderName);
        var newDir = Path.Combine(localAppData, AppPaths.FolderName);
        var oldDb = Path.Combine(oldDir, "library.db");
        var newDb = Path.Combine(newDir, "library.db");
        if (!File.Exists(oldDb) || File.Exists(newDb))
        {
            return null;
        }

        // 0.16.3: moved before (the note is left behind): a library deleted in Settings must not come back from the old copy
        if (File.Exists(Path.Combine(oldDir, "MOVED TO ROSA.txt")))
        {
            return null;
        }

        if (OldAppIsOpen(oldDb))
        {
            return new Outcome(true, "Your library was not moved yet",
                $"Photo Location Identifier (the earlier name of ROSA) is still open, so its library in {oldDir} is used as it is for now. " +
                "Close it and start ROSA again to move the library to " + newDir + ".", UseOldFolder: true);
        }

        try
        {
            var photos = CountAndCheckpoint(oldDb);
            Directory.CreateDirectory(newDir);
            foreach (var file in Directory.EnumerateFiles(oldDir))
            {
                File.Copy(file, Path.Combine(newDir, Path.GetFileName(file)), overwrite: true);
            }

            foreach (var dir in Directory.EnumerateDirectories(oldDir))
            {
                var name = Path.GetFileName(dir);
                if (!MovedFolders.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    CopyFolder(dir, Path.Combine(newDir, name));
                }
            }

            var copied = CountAndCheckpoint(newDb, checkIntegrity: true);
            if (copied != photos)
            {
                throw new InvalidDataException($"the copy has {copied} photos, the original {photos}");
            }

            FixSettings(Path.Combine(newDir, "settings.json"), oldDir, newDir);

            var notMoved = new List<string>();
            foreach (var name in MovedFolders)
            {
                var from = Path.Combine(oldDir, name);
                var to = Path.Combine(newDir, name);
                if (!Directory.Exists(from) || Directory.Exists(to))
                {
                    continue;
                }

                try
                {
                    Directory.Move(from, to);
                }
                catch (Exception)
                {
                    notMoved.Add(name); // caches are rebuilt; the AI pack can be installed again
                }
            }

            WriteNote(oldDir, newDir, photos);
            var extra = notMoved.Contains("models", StringComparer.OrdinalIgnoreCase)
                ? " The AI pack could not be moved: install it again in Settings > AI pack."
                : "";
            return new Outcome(false, "Photo Location Identifier is now ROSA",
                $"Your library ({photos} photos), settings and studies were copied to {newDir} and checked. " +
                $"The old folder {oldDir} is kept as a backup; delete it when ROSA works for you." + extra);
        }
        catch (Exception ex)
        {
            // Nothing is lost: the old library stays where it was and is used for this run.
            TryDelete(newDb);
            return new Outcome(true, "Your library could not be moved",
                $"ROSA uses it where it is ({oldDir}) for now. Reason: {ex.Message}", UseOldFolder: true);
        }
    }

    /// <summary>The 0.9.x app holds a named mutex per library: "Local\PhotoLocator-" and the first 8 bytes of the path's SHA-256.</summary>
    public static bool OldAppIsOpen(string oldDb)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(oldDb).ToLowerInvariant()));
        var name = @"Local\PhotoLocator-" + Convert.ToHexString(hash, 0, 8);
        try
        {
            if (Mutex.TryOpenExisting(name, out var m))
            {
                m.Dispose();
                return true;
            }
        }
        catch (Exception)
        {
            // no named mutexes on this platform: assume closed
        }

        return false;
    }

    public static long CountAndCheckpoint(string db, bool checkIntegrity = false)
    {
        var cs = new SqliteConnectionStringBuilder { DataSource = db, Mode = SqliteOpenMode.ReadWrite, Pooling = false }.ToString();
        using var c = new SqliteConnection(cs);
        c.Open();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
            cmd.ExecuteNonQuery();
        }

        if (checkIntegrity)
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = "PRAGMA integrity_check;";
            var r = cmd.ExecuteScalar() as string;
            if (!string.Equals(r, "ok", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("the copied library failed its integrity check: " + r);
            }
        }

        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = 'photos';";
            if (Convert.ToInt64(cmd.ExecuteScalar()) == 0)
            {
                return 0;
            }

            cmd.CommandText = "SELECT count(*) FROM photos;";
            return Convert.ToInt64(cmd.ExecuteScalar());
        }
    }

    private static void CopyFolder(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.EnumerateFiles(from))
        {
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)), overwrite: true);
        }

        foreach (var dir in Directory.EnumerateDirectories(from))
        {
            CopyFolder(dir, Path.Combine(to, Path.GetFileName(dir)));
        }
    }

    /// <summary>Library paths that pointed into the old folder now point into the new one.</summary>
    public static void FixSettings(string settingsPath, string oldDir, string newDir)
    {
        if (!File.Exists(settingsPath))
        {
            return;
        }

        var s = AppSettings.Load(settingsPath);
        string Fix(string p) => p.StartsWith(oldDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            ? newDir + p[oldDir.Length..]
            : p;
        if (s.LibraryPath is { } lp)
        {
            s.LibraryPath = Fix(lp);
        }

        s.RecentLibraries = s.RecentLibraries.Select(Fix).ToList();
        s.Save(settingsPath);
    }

    private static void WriteNote(string oldDir, string newDir, long photos)
    {
        try
        {
            File.WriteAllText(Path.Combine(oldDir, "MOVED TO ROSA.txt"),
                $"On {DateTime.Now:yyyy-MM-dd HH:mm} ROSA {AppPaths.Version} copied this library ({photos} photos) to{Environment.NewLine}" +
                $"{newDir}{Environment.NewLine}and checked the copy. Map tiles, thumbnails and the AI pack were moved there.{Environment.NewLine}" +
                $"This folder is the backup from Photo Location Identifier 0.9.x. You can delete it once ROSA works for you.{Environment.NewLine}");
        }
        catch (Exception)
        {
            // the note is a courtesy
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception)
        {
        }
    }
}
