using PhotoLocator.Core.Util;

namespace PhotoLocator.Desktop.Services;

/// <summary>
/// Watches folders for new photos (for example a phone sync folder) and reports them in batches,
/// a few seconds after the last change, so a copy of 200 photos becomes one import.
/// </summary>
public sealed class FolderWatcher : IDisposable
{
    private readonly List<FileSystemWatcher> _watchers = new();
    private readonly HashSet<string> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();
    private readonly Timer _timer;
    private readonly TimeSpan _quiet;

    public FolderWatcher(TimeSpan? quiet = null)
    {
        _quiet = quiet ?? TimeSpan.FromSeconds(3);
        _timer = new Timer(_ => Flush(), null, Timeout.Infinite, Timeout.Infinite);
    }

    /// <summary>New or renamed photo files, after the folder has been quiet for a moment.</summary>
    public event Action<IReadOnlyList<string>>? FilesArrived;

    public IReadOnlyList<string> Folders => _watchers.Select(w => w.Path).ToList();

    public void Watch(IEnumerable<string> folders)
    {
        foreach (var w in _watchers)
        {
            w.Dispose();
        }

        _watchers.Clear();
        foreach (var f in folders.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var w = new FileSystemWatcher(f)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                InternalBufferSize = 64 * 1024,
            };
            w.Created += (_, e) => Add(e.FullPath);
            w.Changed += (_, e) => Add(e.FullPath);
            w.Renamed += (_, e) => Add(e.FullPath);
            w.EnableRaisingEvents = true;
            _watchers.Add(w);
        }
    }

    private void Add(string path)
    {
        if (!SupportedFiles.IsSupported(path))
        {
            return;
        }

        lock (_lock)
        {
            _pending.Add(path);
        }

        _timer.Change(_quiet, Timeout.InfiniteTimeSpan);
    }

    private void Flush()
    {
        List<string> files;
        lock (_lock)
        {
            files = _pending.Where(File.Exists).ToList();
            _pending.Clear();
        }

        // a file still being copied is locked: try it again later
        var ready = new List<string>();
        foreach (var f in files)
        {
            try
            {
                using var _ = File.Open(f, FileMode.Open, FileAccess.Read, FileShare.Read);
                ready.Add(f);
            }
            catch (IOException)
            {
                Add(f);
            }
        }

        if (ready.Count > 0)
        {
            FilesArrived?.Invoke(ready);
        }
    }

    /// <summary>Photo files in the folders that are not in the library yet (the check made at start).</summary>
    public static List<string> NotYetAdded(IEnumerable<string> folders, IReadOnlySet<string> knownPaths) =>
        SupportedFiles.Expand(folders.Where(Directory.Exists).ToList())
            .Where(f => !knownPaths.Contains(Path.GetFullPath(f)))
            .ToList();

    public void Dispose()
    {
        _timer.Dispose();
        foreach (var w in _watchers)
        {
            w.Dispose();
        }
    }
}
