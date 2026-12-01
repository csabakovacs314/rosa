using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rosa.Core.Export;
using Rosa.Core.Files;
using Rosa.Core.Places;
using Rosa.Desktop.Services;

namespace Rosa.Desktop.ViewModels;

public sealed record RenameRow(string OldName, string NewName, bool Changes);

public sealed record PlaceResult(Place Place, IRelayCommand Go)
{
    public string Text => Place.Population > 0 ? $"{Place.Name}, {Place.Country}" : $"{Place.Name}, {Place.Country}";
    public string Detail => Place.Population > 0 ? $"{Place.Population:N0} people" : "";
}

public sealed record FavouriteItem(FavouritePlace Place, IRelayCommand Go, IRelayCommand Remove)
{
    public string Name => Place.Name;
}

/// <summary>Files (rename, write GPS, evidence, map export), library backup and switching, place search and favourites.</summary>
public sealed partial class MainViewModel
{
    // ----- Rename by pattern -----

    [ObservableProperty]
    private bool _isRenameOpen;

    [ObservableProperty]
    private string _renamePattern = Core.Files.RenamePattern.Default;

    public ObservableCollection<RenameRow> RenamePreview { get; } = new();

    [ObservableProperty]
    private string _renameSummary = "";

    private List<RenamePlan> _renamePlans = new();

    [RelayCommand]
    private void OpenRename()
    {
        if (Targets.Count == 0)
        {
            return;
        }

        IsRenameOpen = true;
        UpdateRenamePreview();
    }

    partial void OnRenamePatternChanged(string value) => UpdateRenamePreview();

    private void UpdateRenamePreview()
    {
        if (!IsRenameOpen)
        {
            return;
        }

        _renamePlans = Core.Files.RenamePattern.Plan(Targets.Select(p => p.Record).ToList(), RenamePattern);
        RenamePreview.Clear();
        foreach (var plan in _renamePlans.Take(200))
        {
            RenamePreview.Add(new RenameRow(Path.GetFileName(plan.OldPath), Path.GetFileName(plan.NewPath), plan.Changes));
        }

        var n = _renamePlans.Count(p => p.Changes);
        RenameSummary = n == 1 ? "1 file gets a new name. Ctrl+Z undoes it." : $"{n} files get a new name. Ctrl+Z undoes it.";
        ApplyRenameCommand.NotifyCanExecuteChanged();
    }

    private bool CanApplyRename() => _renamePlans.Any(p => p.Changes);

    /// <summary>Renames the files on disk (same folder) and in the library; undo renames them back.</summary>
    [RelayCommand(CanExecute = nameof(CanApplyRename))]
    private void ApplyRename()
    {
        var plans = _renamePlans.Where(p => p.Changes).ToList();
        IsRenameOpen = false;
        var done = new List<RenamePlan>();
        var errors = new List<string>();
        // two steps through temporary names, so A -> B and B -> A both work
        var temp = new List<(RenamePlan Plan, string Tmp)>();
        foreach (var plan in plans)
        {
            try
            {
                var tmp = plan.OldPath + ".pl-rename";
                File.Move(plan.OldPath, tmp);
                temp.Add((plan, tmp));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                errors.Add($"{Path.GetFileName(plan.OldPath)}: {ex.Message}");
            }
        }

        foreach (var (plan, tmp) in temp)
        {
            try
            {
                File.Move(tmp, plan.NewPath);
                Repository.UpdatePath(plan.Photo.Id, plan.NewPath);
                done.Add(plan);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                File.Move(tmp, plan.OldPath);
                errors.Add($"{Path.GetFileName(plan.OldPath)}: {ex.Message}");
            }
        }

        Load();
        PushUndo(done.Count == 1 ? "rename 1 file" : $"rename {done.Count} files", () =>
        {
            foreach (var plan in done)
            {
                try
                {
                    File.Move(plan.NewPath, plan.OldPath);
                    Repository.UpdatePath(plan.Photo.Id, plan.OldPath);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // leave it with the new name; the message below lists the rest
                }
            }

            Load();
        });
        ShowMessage(done.Count == 1 ? "Renamed 1 file." : $"Renamed {done.Count} files.",
            errors.Count > 0 ? string.Join(Environment.NewLine, errors.Take(5)) : "Ctrl+Z gives them their old names back.",
            warning: errors.Count > 0, "Undo", UndoCommand);
    }

    [RelayCommand]
    private void CancelRename() => IsRenameOpen = false;

    // ----- Copies with location, evidence, map export -----

    [RelayCommand]
    private async Task LocationCopyAsync()
    {
        var targets = Targets.Where(p => p.HasLocation).Select(p => p.Record).ToList();
        if (targets.Count == 0)
        {
            ShowMessage("None of the selected photos has a location to write.", "Place them on the map first.", warning: true);
            return;
        }

        var folder = await Ui.PickFolderAsync("Choose where to save the copies with location");
        if (folder != null)
        {
            await MakeLocationCopiesAsync(folder);
        }
    }

    public async Task MakeLocationCopiesAsync(string folder)
    {
        var targets = Targets.Where(p => p.HasLocation).Select(p => p.Record).ToList();
        var results = await Task.Run(() => targets.Select(r => GpsWriter.MakeCopy(r, folder)).ToList());
        var ok = results.Count(r => r.Copy != null);
        _lastOutput = folder;
        ShowMessage(ok == 1 ? "Saved 1 copy with its location." : $"Saved {ok} copies with their locations.",
            string.Join(Environment.NewLine, results.Where(r => r.Error != null).Take(4).Select(r => $"{Path.GetFileName(r.Source)}: {r.Error}")
                .DefaultIfEmpty("Other programs (Windows Photos, Google Photos, Lightroom) now see the position. Your originals were not changed.")),
            warning: ok < results.Count, "Open folder", OpenLastOutputCommand);
    }

    [RelayCommand]
    private async Task EvidencePackageAsync()
    {
        if (SelectedPhoto is not { } p)
        {
            return;
        }

        var path = await Ui.PickSaveFileAsync("Save an evidence package", $"Evidence {Path.GetFileNameWithoutExtension(p.FileName)}.zip", "zip", "Zip archive");
        if (path != null)
        {
            await WriteEvidenceAsync(p, path);
        }
    }

    public async Task WriteEvidenceAsync(PhotoItemViewModel p, string path)
    {
        try
        {
            var library = _all.Select(x => x.Record).ToList();
            await Task.Run(() => EvidencePackage.Write(p, library, path));
            _lastOutput = path;
            ShowMessage("Saved the evidence package.", $"{path}{Environment.NewLine}The original file, the PDF report, hashes, all checks and the forensic pictures.",
                warning: false, "Open", OpenLastOutputCommand);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ShowMessage("Could not make the evidence package.", ex.Message, warning: true);
        }
    }

    [RelayCommand]
    private async Task ExportMapAsync(string format)
    {
        var photos = Photos.Where(p => p.HasLocation).Select(p => p.Record).ToList();
        if (photos.Count == 0)
        {
            ShowMessage("No photo in this list has a location.", null, warning: true);
            return;
        }

        var (ext, type) = format switch
        {
            "kml" => ("kml", "Google Earth KML"),
            "html" => ("html", "Web page"),
            _ => ("kmz", "Google Earth KMZ (with pictures)"),
        };
        var path = await Ui.PickSaveFileAsync("Export the map", $"Photo map {DateTime.Now:yyyy-MM-dd}.{ext}", ext, type);
        if (path != null)
        {
            await WriteMapAsync(ext, path);
        }
    }

    public async Task WriteMapAsync(string ext, string path)
    {
        var photos = Photos.Where(p => p.HasLocation).Select(p => p.Record).ToList();
        try
        {
            static byte[]? Thumb(Core.Models.PhotoRecord r, int size)
            {
                var tmp = Path.Combine(Path.GetTempPath(), $"pl-map-{Guid.NewGuid():N}.jpg");
                try
                {
                    return ThumbnailRenderer.Render(r.FilePath, tmp, size) == null ? File.ReadAllBytes(tmp) : null;
                }
                finally
                {
                    File.Delete(tmp);
                }
            }

            await Task.Run(() =>
            {
                switch (ext)
                {
                    case "kml":
                        File.WriteAllText(path, MapExporter.Kml(photos));
                        break;
                    case "html":
                        File.WriteAllText(path, MapExporter.Html(photos, r => Thumb(r, 240)));
                        break;
                    default:
                        MapExporter.Kmz(photos, path, r => Thumb(r, 480));
                        break;
                }
            });
            _lastOutput = path;
            ShowMessage($"Exported {photos.Count} places to {Path.GetFileName(path)}.", path, warning: false, "Open", OpenLastOutputCommand);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowMessage("Could not export the map.", ex.Message, warning: true);
        }
    }

    // ----- Library backup and switching -----

    public string LibraryPathText => Repository.DatabasePath;

    /// <summary>0.16.4: what the library holds, in words (the file path is under More library options).</summary>
    public string LibrarySummary
    {
        get
        {
            var photos = LibraryCount == 1 ? "1 photo" : $"{LibraryCount} photos";
            var days = Repository.GetFieldDays().Count;
            var studies = Repository.GetStudies().Count;
            return $"{photos} · {(days == 1 ? "1 field day" : $"{days} field days")} · {(studies == 1 ? "1 study" : $"{studies} studies")}";
        }
    }
    public IReadOnlyList<string> RecentLibraries => Settings.RecentLibraries.Where(File.Exists).ToList();

    [RelayCommand]
    private async Task BackupLibraryAsync()
    {
        var path = await Ui.PickSaveFileAsync("Back up the library", $"ROSA library {DateTime.Now:yyyy-MM-dd}.zip", "zip", "Zip archive");
        if (path != null)
        {
            await BackupToAsync(path);
        }
    }

    public async Task BackupToAsync(string path)
    {
        try
        {
            await Task.Run(() => LibraryBackup.Backup(Repository, path));
            _lastOutput = path;
            ShowMessage("Backed up the library.", $"{path}{Environment.NewLine}Photos themselves are not in the backup, only what the app knows about them.", warning: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowMessage("Could not back up the library.", ex.Message, warning: true);
        }
    }

    /// <summary>Raised when the app must start again with another library.</summary>
    public event Action? RestartRequested;

    [RelayCommand]
    private async Task RestoreLibraryAsync()
    {
        var zip = await Ui.PickFileAsync("Choose a library backup", "zip", "Library backup");
        if (zip == null)
        {
            return;
        }

        try
        {
            var target = Path.Combine(AppPaths.DataFolder, $"library-restored-{DateTime.Now:yyyyMMdd-HHmmss}.db");
            await Task.Run(() => LibraryBackup.Restore(zip, target));
            if (await Ui.ConfirmAsync("Open the restored library", "The backup was restored as a separate library; your current library stays as it is. Open the restored one now? The app starts again.", "Open it"))
            {
                SwitchLibrary(target);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
        {
            ShowMessage("Could not restore the backup.", ex.Message, warning: true);
        }
    }

    [RelayCommand]
    private async Task OpenLibraryAsync()
    {
        var file = await Ui.PickFileAsync("Open a library", "db", "ROSA library");
        if (file != null)
        {
            SwitchLibrary(file);
        }
    }

    [RelayCommand]
    private async Task NewLibraryAsync()
    {
        var file = await Ui.PickSaveFileAsync("Make a new, empty library", "Library.db", "db", "ROSA library");
        if (file == null)
        {
            return;
        }

        if (string.Equals(Path.GetFullPath(file), Path.GetFullPath(Repository.DatabasePath), StringComparison.OrdinalIgnoreCase))
        {
            ShowMessage("That is the library in use.", "To empty it, use Start over with an empty library.", warning: true);
            return;
        }

        // 0.16.4: the Save box asked "Replace?": a new library really starts empty
        try
        {
            foreach (var f in new[] { file, file + "-wal", file + "-shm" })
            {
                if (File.Exists(f))
                {
                    File.Delete(f);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowMessage("That file is in use.", ex.Message, warning: true);
            return;
        }

        SwitchLibrary(file);
    }

    [RelayCommand]
    private void OpenDefaultLibrary() => SwitchLibrary(null);

    [RelayCommand]
    private void OpenRecentLibrary(string path) => SwitchLibrary(path);

    private void SwitchLibrary(string? path)
    {
        if (Settings.LibraryPath is { } current && !Settings.RecentLibraries.Contains(current, StringComparer.OrdinalIgnoreCase))
        {
            Settings.RecentLibraries.Insert(0, current);
        }

        if (path != null && !Settings.RecentLibraries.Contains(path, StringComparer.OrdinalIgnoreCase))
        {
            Settings.RecentLibraries.Insert(0, path);
        }

        Settings.RecentLibraries = Settings.RecentLibraries.Take(8).ToList();
        Settings.LibraryPath = path;
        RestartRequested?.Invoke();
    }

    // ----- Place search and favourite places on the map -----

    [ObservableProperty]
    private string _placeSearchText = "";

    public ObservableCollection<PlaceResult> PlaceResults { get; } = new();
    public bool HasPlaceResults => PlaceResults.Count > 0;

    public ObservableCollection<FavouriteItem> FavouritePlaces { get; } = new();
    public bool HasFavouritePlaces => FavouritePlaces.Count > 0;

    partial void OnPlaceSearchTextChanged(string value)
    {
        PlaceResults.Clear();
        foreach (var p in PlaceIndex.Shared.Search(value))
        {
            var place = p;
            PlaceResults.Add(new PlaceResult(place, new RelayCommand(() => GoToPlace(place.Latitude, place.Longitude, 20))));
        }

        OnPropertyChanged(nameof(HasPlaceResults));
    }

    /// <summary>Raised to move the map: latitude, longitude and resolution (metres per pixel).</summary>
    public event Action<double, double, double>? MapGoTo;

    public void GoToPlace(double lat, double lon, double resolution)
    {
        IsMapView = true;
        PlaceResults.Clear();
        OnPropertyChanged(nameof(HasPlaceResults));
        MapGoTo?.Invoke(lat, lon, resolution);
    }

    [RelayCommand]
    private void GoToFirstPlace()
    {
        if (PlaceResults.FirstOrDefault() is { } r)
        {
            r.Go.Execute(null);
        }
    }

    /// <summary>Set by the map: the current centre and resolution, for saving a favourite.</summary>
    public Func<(double Lat, double Lon, double Resolution)>? MapCentre { get; set; }

    [ObservableProperty]
    private string _newFavouriteName = "";

    [RelayCommand]
    private void SaveFavouritePlace()
    {
        if (MapCentre?.Invoke() is not { } c)
        {
            return;
        }

        var name = NewFavouriteName.Trim();
        if (name.Length == 0)
        {
            name = PlaceIndex.Shared.Nearest(c.Lat, c.Lon)?.Name ?? "Favourite place";
        }

        Settings.FavouritePlaces.RemoveAll(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));
        Settings.FavouritePlaces.Add(new FavouritePlace { Name = name, Latitude = c.Lat, Longitude = c.Lon, Resolution = c.Resolution });
        NewFavouriteName = "";
        BuildFavourites();
        ShowMessage($"Saved \"{name}\" as a favourite place.", "Pick it from the star menu on the map to jump there.", warning: false);
    }

    private void BuildFavourites()
    {
        FavouritePlaces.Clear();
        foreach (var f in Settings.FavouritePlaces.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
        {
            var fav = f;
            FavouritePlaces.Add(new FavouriteItem(fav,
                new RelayCommand(() => GoToPlace(fav.Latitude, fav.Longitude, fav.Resolution)),
                new RelayCommand(() =>
                {
                    Settings.FavouritePlaces.Remove(fav);
                    BuildFavourites();
                })));
        }

        OnPropertyChanged(nameof(HasFavouritePlaces));
    }

    // ----- Photos without a location, as a strip on the map to drag from -----

    [ObservableProperty]
    private bool _showUnplacedStrip = true;

    public IReadOnlyList<PhotoItemViewModel> UnplacedPhotos => Photos.Where(p => !p.HasLocation).Take(300).ToList();
    public bool HasUnplaced => IsMapView && ShowUnplacedStrip && Photos.Any(p => !p.HasLocation);

    public string UnplacedText
    {
        get
        {
            var n = Photos.Count(p => !p.HasLocation);
            return n == 1 ? "1 photo without a location: drag it onto the map" : $"{n} photos without a location: drag one onto the map";
        }
    }

    [RelayCommand]
    private void HideUnplaced() => ShowUnplacedStrip = false;

    partial void OnShowUnplacedStripChanged(bool value) => UnplacedChanged();

    /// <summary>The note about photos without location shows when the strip does not.</summary>
    public bool ShowMissingNote => HasMapMissing && !HasUnplaced;

    internal void UnplacedChanged()
    {
        OnPropertyChanged(nameof(ShowMissingNote));
        OnPropertyChanged(nameof(UnplacedPhotos));
        OnPropertyChanged(nameof(HasUnplaced));
        OnPropertyChanged(nameof(UnplacedText));
    }

    /// <summary>A photo was dropped on the map: place it (and the other selected photos without location) there.</summary>
    public void DropOnMap(long photoId, double lat, double lon)
    {
        var item = _all.FirstOrDefault(p => p.Id == photoId);
        if (item == null)
        {
            return;
        }

        var group = SelectedItems.Contains(item) && SelectedItems.Count > 1 ? SelectedItems.ToList() : new List<PhotoItemViewModel> { item };
        SetSelection(group, item);
        SetLocations(group.Select(p => (p, (double?)lat, (double?)lon)).ToList(), Core.Models.LocationSource.Manual,
            group.Count == 1 ? $"place {item.FileName}" : $"place {group.Count} photos");
        ShowMessage(group.Count == 1 ? $"Placed {item.FileName}{(item.Record.Place != null ? $" in {item.Record.Place}" : "")}." : $"Placed {group.Count} photos.",
            "Saved as placed by hand. Ctrl+Z undoes it.", warning: false, "Undo", UndoCommand);
    }
}
