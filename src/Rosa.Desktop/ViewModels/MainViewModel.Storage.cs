using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rosa.Desktop.Services;

namespace Rosa.Desktop.ViewModels;

/// <summary>One part of ROSA's storage in Settings, with its size and a Delete button.</summary>
public sealed class StorageRow
{
    public StorageRow(StoragePart part, IAsyncRelayCommand delete)
    {
        Part = part;
        DeleteCommand = delete;
    }

    public StoragePart Part { get; }
    public string Name => Part.Name;
    public string What => Part.What;
    public string SizeText => Storage.SizeText(Part.Bytes);
    public bool CanDelete => Part.Exists;
    public IAsyncRelayCommand DeleteCommand { get; }
    public string DeleteName => $"Delete from this PC: {Name} ({SizeText})";
    public string AccessibleText => $"{Name}, {SizeText}: {What}";
}

/// <summary>
/// 0.16.3: Settings, Storage on this PC: what ROSA keeps in its own folders, each part with its size and a Delete
/// button, and Delete everything ROSA stored. Caches and leftovers go at once; parts in use go after ROSA closes,
/// and ROSA starts again by itself (Delete everything: it stays closed, like before it was first started).
/// </summary>
public sealed partial class MainViewModel
{
    public ObservableCollection<StorageRow> StorageParts { get; } = new();

    [ObservableProperty]
    private string _storageText = "";

    [ObservableProperty]
    private bool _isMeasuringStorage;

    /// <summary>Raised when ROSA must close without starting again (Delete everything).</summary>
    public event Action? QuitRequested;

    private List<string> FieldDayFolders() => Repository.GetFieldDays().Select(d => d.Folder).Where(f => f.Length > 0).ToList();

    public async Task RefreshStorageAsync()
    {
        IsMeasuringStorage = true;
        StorageText = "Measuring...";
        OnPropertyChanged(nameof(LibrarySummary));
        OnPropertyChanged(nameof(RecentLibraries));
        try
        {
            var root = FieldDays.FieldDaysRoot;
            var folders = FieldDayFolders();
            var db = Repository.DatabasePath;
            var parts = await Task.Run(() => Storage.Measure(root, folders, db));
            StorageParts.Clear();
            foreach (var p in parts.Where(p => p.Kind is not (StorageKind.OldFolder or StorageKind.RestoredLibraries) || p.Exists))
            {
                StorageParts.Add(new StorageRow(p, new AsyncRelayCommand(() => DeleteStoragePartAsync(p))));
            }

            StorageText = $"ROSA keeps {Storage.SizeText(Storage.Total(parts))} on this PC, in {Storage.DataFolder}. Your photo files elsewhere are never deleted here.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            StorageText = "The storage could not be measured: " + ex.Message;
        }
        finally
        {
            IsMeasuringStorage = false;
        }
    }

    private async Task DeleteStoragePartAsync(StoragePart part)
    {
        var restart = part.NeedsRestart ? " ROSA closes, deletes it and starts again." : "";
        if (!await Ui.ConfirmAsync($"Delete from this PC: {part.Name}",
                $"{part.What} {Storage.SizeText(part.Bytes)}.\n{part.AfterDelete}{restart}", "Delete"))
        {
            return;
        }

        if (!part.NeedsRestart)
        {
            var left = await Task.Run(() =>
            {
                var l = Storage.DeleteNow(part.Paths);
                if (part.Kind is StorageKind.Tiles or StorageKind.Thumbnails)
                {
                    foreach (var dir in part.Paths)
                    {
                        Directory.CreateDirectory(dir); // the caches fill it again
                    }
                }

                return l;
            });
            await RefreshStorageAsync();
            if (left.Count == 0)
            {
                ShowInfo($"Deleted from this PC: {part.Name}", $"{Storage.SizeText(part.Bytes)} freed.");
            }
            else
            {
                ShowMessage("Part of it is in use and stays.", string.Join("\n", left), warning: true);
            }

            return;
        }

        var plan = new StoragePlan { Paths = part.Paths.ToList(), StartAgain = true };
        if (part.Kind == StorageKind.FieldDayCopies)
        {
            plan.ForgetFieldDaysIn = Repository.DatabasePath;
            plan.FieldDaysFolder = FieldDays.FieldDaysRoot;
        }

        FieldDays.Screen.Close();
        Storage.RunAfterExit(plan);
        QuitRequested?.Invoke();
    }

    /// <summary>Where Start over saves its backup first.</summary>
    public static string BackupFolder => BackupFolderOverride ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "ROSA backups");

    /// <summary>For tests.</summary>
    public static string? BackupFolderOverride { get; set; }

    /// <summary>
    /// 0.16.4: Start over with an empty library: a backup zip in Documents\ROSA backups first, then (after ROSA closes)
    /// the library, the field day copies and the thumbnails go, and ROSA starts again, empty.
    /// </summary>
    [RelayCommand]
    private async Task StartOverAsync()
    {
        var backup = Path.Combine(BackupFolder, $"ROSA library before starting over {DateTime.Now:yyyy-MM-dd HHmm}.zip");
        if (!await Ui.ConfirmAsync("Start over with an empty library?",
                $"Photos, field days, studies, records and figures leave ROSA ({LibrarySummary.Replace(" · ", ", ")}). " +
                $"The photos ROSA copied for field days are deleted too.\nA backup is saved first to {backup}; Restore a backup brings it all back.\n" +
                "Your own photo files are not touched. ROSA closes and starts again, empty.", "Start over"))
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(BackupFolder);
            await Task.Run(() => LibraryBackup.Backup(Repository, backup));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowMessage("The backup could not be saved, so nothing was deleted.", ex.Message, warning: true);
            return;
        }

        var db = Repository.DatabasePath;
        var plan = new StoragePlan { StartAgain = true };
        plan.Paths.AddRange(new[] { db, db + "-wal", db + "-shm", Path.Combine(Storage.DataFolder, "thumbs") });
        plan.Paths.AddRange(FieldDayFolders());
        if (Storage.IsInside(FieldDays.FieldDaysRoot, Storage.DataFolder))
        {
            plan.Paths.Add(FieldDays.FieldDaysRoot);
        }

        Settings.LastFieldDayId = null;
        FieldDays.Screen.Close();
        Storage.RunAfterExit(plan);
        QuitRequested?.Invoke();
    }

    [RelayCommand]
    private async Task DeleteAllStorageAsync()
    {
        var parts = StorageParts.Select(r => r.Part).ToList();
        var total = Storage.Total(parts);
        var outside = FieldDayFolders().Where(f => !Storage.IsInside(f, Storage.DataFolder)).ToList();
        if (!await Ui.ConfirmAsync("Delete everything ROSA stored on this PC?",
                $"The library (photos' checks, places, species, tags, studies, records and figures), field day copies, settings, the plant list, the AI pack and the caches: {Storage.SizeText(total)}. " +
                "This cannot be undone. Make a library backup first if you may need it.\n" +
                "Your photo files elsewhere are not touched. ROSA closes; the next start is like the first one." +
                (Settings.LibraryPath is { Length: > 0 } lib ? $"\nThe library you opened from {lib} stays: it is your file." : ""),
                "Delete everything"))
        {
            return;
        }

        var plan = new StoragePlan { StartAgain = false };
        plan.Paths.Add(Storage.DataFolder);
        plan.Paths.Add(Storage.LegacyFolder);
        plan.Paths.AddRange(outside);
        FieldDays.Screen.Close();
        Storage.RunAfterExit(plan);
        QuitRequested?.Invoke();
    }
}
