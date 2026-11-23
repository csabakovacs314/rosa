using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhotoLocator.Core.Checks;
using PhotoLocator.Core.Export;
using PhotoLocator.Core.Import;
using PhotoLocator.Core.Models;
using PhotoLocator.Core.Storage;
using PhotoLocator.Core.Util;
using PhotoLocator.Desktop.Services;

namespace PhotoLocator.Desktop.ViewModels;

public enum LibraryFilter
{
    All,
    WithLocation,
    NoLocation,
    NeedsAttention,
    CameraPhotos,
    ScreenshotsAndGraphics,
    NoCameraData,
}

public sealed partial class NavItem : ObservableObject
{
    public NavItem(LibraryFilter filter, string title, string? header = null)
    {
        Filter = filter;
        Title = title;
        Header = header;
    }

    public LibraryFilter Filter { get; }
    public string Title { get; }

    /// <summary>Section title shown above this entry (the first entry of a section).</summary>
    public string? Header { get; }
    public bool HasHeader => Header != null;

    [ObservableProperty]
    private int _count;

    public string AccessibleName => $"{Title}, {Count} photos";

    partial void OnCountChanged(int value) => OnPropertyChanged(nameof(AccessibleName));
}

public sealed partial class MainViewModel : ObservableObject
{
    private readonly PhotoRepository _repository;
    private readonly ImportService _import;
    private readonly IUiServices _ui;
    private readonly List<PhotoItemViewModel> _all = new();
    private CancellationTokenSource? _importCts;

    public MainViewModel(PhotoRepository repository, IUiServices ui)
    {
        _repository = repository;
        _import = new ImportService(repository, new MagickPixelAnalyzer());
        _ui = ui;
        NavItems = new ObservableCollection<NavItem>
        {
            new(LibraryFilter.All, "All photos"),
            new(LibraryFilter.WithLocation, "With location"),
            new(LibraryFilter.NoLocation, "No location"),
            new(LibraryFilter.NeedsAttention, "Needs attention"),
            new(LibraryFilter.CameraPhotos, "Camera photos", "Source"),
            new(LibraryFilter.ScreenshotsAndGraphics, "Screenshots and graphics"),
            new(LibraryFilter.NoCameraData, "No camera data"),
        };
        _selectedNav = NavItems[0];
        LibraryNav = new ObservableCollection<NavItem>(NavItems.Take(4));
        SourceNav = new ObservableCollection<NavItem>(NavItems.Skip(4));
        _selectedLibraryNav = NavItems[0];
    }

    /// <summary>The two menu sections. Exactly one entry across both is selected.</summary>
    public ObservableCollection<NavItem> LibraryNav { get; }
    public ObservableCollection<NavItem> SourceNav { get; }

    [ObservableProperty]
    private NavItem? _selectedLibraryNav;

    [ObservableProperty]
    private NavItem? _selectedSourceNav;

    partial void OnSelectedLibraryNavChanged(NavItem? value)
    {
        if (value != null)
        {
            SelectedSourceNav = null;
            SelectedNav = value;
        }
    }

    partial void OnSelectedSourceNavChanged(NavItem? value)
    {
        if (value != null)
        {
            SelectedLibraryNav = null;
            SelectedNav = value;
        }
    }

    public string WindowTitle => $"Photo Location Identifier {AppPaths.Version}";
    public ObservableCollection<NavItem> NavItems { get; }
    public ObservableCollection<PhotoItemViewModel> Photos { get; } = new();
    public IReadOnlyList<PhotoItemViewModel> AllPhotos => _all;
    public string DatabaseText => $"Library: {_repository.DatabasePath}{(AppPaths.IsPortable ? " (portable)" : "")} · stays on this PC";

    /// <summary>Raised when the set of photos on the map must be redrawn.</summary>
    public event EventHandler? PhotosChanged;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ListTitle))]
    private NavItem _selectedNav;

    [ObservableProperty]
    private string _searchText = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(HasNoSelection))]
    private PhotoItemViewModel? _selectedPhoto;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsListView))]
    private bool _isMapView;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(AddPhotosCommand), nameof(AddFolderCommand), nameof(ExportCommand),
        nameof(ExportWithoutLocationCommand), nameof(CancelImportCommand), nameof(ImportPathsCommand),
        nameof(RecheckCommand), nameof(RecheckOutdatedCommand))]
    private bool _isImporting;

    [ObservableProperty]
    private double _importDone;

    [ObservableProperty]
    private double _importTotal = 1;

    [ObservableProperty]
    private string _importText = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    private string? _message;

    [ObservableProperty]
    private string? _messageDetail;

    [ObservableProperty]
    private bool _messageIsWarning;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessageAction))]
    private string? _messageActionText;

    [ObservableProperty]
    private IRelayCommand? _messageAction;

    public bool HasMessageAction => MessageActionText != null;

    // ----- Inspector (concept D) -----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowLibraryContent), nameof(InspectorPositionText))]
    [NotifyCanExecuteChangedFor(nameof(NextPhotoCommand), nameof(PreviousPhotoCommand), nameof(CloseInspectorCommand))]
    private bool _isInspectorOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InspectorShowsPhoto), nameof(InspectorShowsEla), nameof(InspectorShowsPreview))]
    private string _inspectorMode = "photo";

    public bool InspectorShowsPhoto => InspectorMode == "photo";
    public bool InspectorShowsEla => InspectorMode == "ela";
    public bool InspectorShowsPreview => InspectorMode == "preview";
    public bool ShowLibraryContent => LibraryCount > 0 && !IsInspectorOpen;

    public string InspectorPositionText =>
        SelectedPhoto != null && Photos.IndexOf(SelectedPhoto) is >= 0 and var i ? $"{i + 1} of {Photos.Count}" : "";

    /// <summary>The photo card over the map.</summary>
    public MapPopupViewModel MapPopup { get; } = new();

    public int OutdatedCount => _all.Count(p => p.Record.EngineVersion != AuthenticityEngine.Version);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmptyState), nameof(ShowLibrary), nameof(ShowLibraryContent))]
    private int _libraryCount;

    [ObservableProperty]
    private string _statusText = "";

    public bool IsListView => !IsMapView;
    public bool IsIdle => !IsImporting;
    public bool HasSelection => SelectedPhoto != null;
    public bool HasNoSelection => SelectedPhoto == null;
    public bool HasMessage => !string.IsNullOrEmpty(Message);
    public bool ShowEmptyState => LibraryCount == 0;
    public bool ShowLibrary => LibraryCount > 0;
    public string ListTitle => SelectedNav?.Title ?? "All photos";
    public string ListCountText => Photos.Count == 1 ? "1 photo" : $"{Photos.Count} photos";

    public int OnMapCount => Photos.Count(p => p.HasLocation);
    public string ListTabText => $"List  {Photos.Count}";
    public string MapTabText => $"Map  {OnMapCount}";
    public int MapMissingCount => Photos.Count - OnMapCount;
    public bool HasMapMissing => MapMissingCount > 0;

    public string MapMissingText => MapMissingCount == 1
        ? "1 photo in this list has no location and is not on the map."
        : $"{MapMissingCount} photos in this list have no location and are not on the map.";

    public void Load()
    {
        var keepId = SelectedPhoto?.Id;
        _all.Clear();
        _all.AddRange(_repository.GetAll().Select(r => new PhotoItemViewModel(r)));
        LibraryCount = _all.Count;
        SelectedPhoto = null;
        ApplyFilter();
        if (keepId is { } id && Photos.FirstOrDefault(p => p.Id == id) is { } again)
        {
            SelectedPhoto = again;
        }

        OnPropertyChanged(nameof(OutdatedCount));
        if (OutdatedCount > 0 && !HasMessage)
        {
            ShowMessage($"{OutdatedCount} photos were checked by an older version of the checks.",
                "Check them again to add the new checks: embedded preview, compression, double save, pasted-in areas, image size and Content Credentials.",
                warning: false, "Check again", RecheckOutdatedCommand);
        }
    }

    /// <summary>A library entry always opens its list (also when the map was showing).</summary>
    partial void OnSelectedNavChanged(NavItem value)
    {
        if (LibraryNav.Contains(value))
        {
            SelectedLibraryNav = value;
        }
        else if (SourceNav.Contains(value))
        {
            SelectedSourceNav = value;
        }

        ApplyFilter();
        IsMapView = false;
    }

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    partial void OnSelectedPhotoChanged(PhotoItemViewModel? value)
    {
        OnPropertyChanged(nameof(InspectorPositionText));
        NextPhotoCommand.NotifyCanExecuteChanged();
        PreviousPhotoCommand.NotifyCanExecuteChanged();
        if (value != null && value.RawTags.Count == 0)
        {
            foreach (var t in _repository.GetRawTags(value.Id))
            {
                value.RawTags.Add(t);
            }
        }
    }

    private void ApplyFilter()
    {
        MapPopup.Close();
        var keep = SelectedPhoto;
        var filter = SelectedNav?.Filter ?? LibraryFilter.All;
        var items = _all.Where(p => filter switch
            {
                LibraryFilter.WithLocation => p.HasLocation,
                LibraryFilter.NoLocation => !p.HasLocation,
                LibraryFilter.NeedsAttention => p.Record.NeedsAttention,
                LibraryFilter.CameraPhotos => p.Record.HasCameraData,
                LibraryFilter.ScreenshotsAndGraphics => p.Record.Verdict == Verdict.ScreenshotOrGraphic,
                LibraryFilter.NoCameraData => p.Record.Verdict == Verdict.MetadataRemoved,
                _ => true,
            })
            .Where(p => p.Matches(SearchText))
            .ToList();

        Photos.Clear();
        foreach (var p in items)
        {
            Photos.Add(p);
        }

        SelectedPhoto = keep != null && items.Contains(keep) ? keep : items.FirstOrDefault();
        UpdateCounts();
        OnPropertyChanged(nameof(ListCountText));
        OnPropertyChanged(nameof(OnMapCount));
        OnPropertyChanged(nameof(ListTabText));
        OnPropertyChanged(nameof(MapTabText));
        OnPropertyChanged(nameof(MapMissingCount));
        OnPropertyChanged(nameof(HasMapMissing));
        OnPropertyChanged(nameof(MapMissingText));
        PhotosChanged?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateCounts()
    {
        NavItems[0].Count = _all.Count;
        NavItems[1].Count = _all.Count(p => p.HasLocation);
        NavItems[2].Count = _all.Count(p => !p.HasLocation);
        NavItems[3].Count = _all.Count(p => p.Record.NeedsAttention);
        NavItems[4].Count = _all.Count(p => p.Record.HasCameraData);
        NavItems[5].Count = _all.Count(p => p.Record.Verdict == Verdict.ScreenshotOrGraphic);
        NavItems[6].Count = _all.Count(p => p.Record.Verdict == Verdict.MetadataRemoved);
        StatusText = $"{_all.Count} photos · {NavItems[1].Count} with location · {NavItems[3].Count} need attention";
    }

    public void SelectById(long id)
    {
        var item = Photos.FirstOrDefault(p => p.Id == id) ?? _all.FirstOrDefault(p => p.Id == id);
        if (item == null)
        {
            return;
        }

        if (!Photos.Contains(item))
        {
            SearchText = "";
            SelectedNav = NavItems[0];
        }

        SelectedPhoto = item;
    }

    // ----- Commands -----

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task AddPhotosAsync()
    {
        var files = await _ui.PickPhotosAsync();
        if (files.Count > 0)
        {
            await ImportAsync(files);
        }
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task AddFolderAsync()
    {
        var folder = await _ui.PickFolderAsync();
        if (folder != null)
        {
            await ImportAsync(new[] { folder });
        }
    }

    /// <summary>Used by drag and drop.</summary>
    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task ImportPathsAsync(IReadOnlyList<string> paths) => ImportAsync(paths);

    private async Task ImportAsync(IReadOnlyCollection<string> paths)
    {
        _importCts = new CancellationTokenSource();
        IsImporting = true;
        Message = null;
        ImportDone = 0;
        ImportTotal = 1;
        ImportText = "Looking for photos...";
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var progress = new Progress<ImportProgress>(p =>
        {
            ImportTotal = Math.Max(1, p.Total);
            ImportDone = p.Done;
            ImportText = p.Total == 0
                ? "No photos found"
                : $"Checking {p.Done} of {p.Total}{TimeLeft(clock.Elapsed, p.Done, p.Total)}{(p.CurrentFile != null ? $": {p.CurrentFile}" : "")}";
        });

        try
        {
            var s = await _import.ImportAsync(paths, progress, _importCts.Token);
            Load();
            ShowImportSummary(s);
            if (IsMapView)
            {
                _ui.ZoomMapToAll();
            }
        }
        catch (Exception ex)
        {
            ShowMessage("The import stopped because of an error.", ex.Message, warning: true);
        }
        finally
        {
            IsImporting = false;
            _importCts.Dispose();
            _importCts = null;
        }
    }

    /// <summary>" · about 2 min left", once there is enough to estimate from.</summary>
    public static string TimeLeft(TimeSpan elapsed, int done, int total)
    {
        if (done < 3 || done >= total || elapsed < TimeSpan.FromSeconds(2))
        {
            return "";
        }

        var left = TimeSpan.FromTicks(elapsed.Ticks / done * (total - done));
        return left < TimeSpan.FromSeconds(10) ? " · a few seconds left" : $" · about {Humanize.Duration(left)} left";
    }

    private void ShowImportSummary(ImportSummary s)
    {
        if (s.Found == 0)
        {
            ShowMessage("No photos found.",
                "Supported: JPEG, HEIC, PNG, WebP, TIFF and common raw formats (DNG, CR2, CR3, NEF, ARW, ORF, RW2, RAF).",
                warning: true);
            return;
        }

        var parts = new List<string> { s.Added == 1 ? "Added 1 photo" : $"Added {s.Added} photos" };
        if (s.Duplicates > 0)
        {
            parts.Add($"{s.Duplicates} already in the library");
        }

        if (s.Failed > 0)
        {
            parts.Add($"{s.Failed} could not be read");
        }

        var title = string.Join(", ", parts) + (s.Cancelled ? ". Import cancelled." : ".");
        var detail = s.Errors.Count > 0
            ? string.Join(Environment.NewLine, s.Errors.Take(5)) + (s.Errors.Count > 5 ? $"{Environment.NewLine}and {s.Errors.Count - 5} more" : "")
            : $"Finished in {Humanize.Duration(s.Elapsed)}. Nothing was uploaded.";
        ShowMessage(title, detail, warning: s.Failed > 0 || s.Cancelled);
    }

    public void ShowInfo(string title, string? detail) => ShowMessage(title, detail, warning: false);

    private void ShowMessage(string title, string? detail, bool warning, string? actionText = null, IRelayCommand? action = null)
    {
        Message = title;
        MessageDetail = detail;
        MessageIsWarning = warning;
        MessageActionText = actionText;
        MessageAction = action;
    }

    [RelayCommand]
    private void RunMessageAction()
    {
        var action = MessageAction;
        Message = null;
        MessageActionText = null;
        MessageAction = null;
        action?.Execute(null);
    }

    // ----- Check again -----

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task RecheckAsync() => RecheckCoreAsync(Photos.Select(p => p.Record).ToList(), "the photos in the list");

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task RecheckOutdatedAsync() =>
        RecheckCoreAsync(_all.Where(p => p.Record.EngineVersion != AuthenticityEngine.Version).Select(p => p.Record).ToList(), "older results");

    private async Task RecheckCoreAsync(IReadOnlyList<PhotoRecord> photos, string what)
    {
        if (photos.Count == 0)
        {
            ShowMessage("There is nothing to check.", "Add photos, or clear the search and filters.", warning: true);
            return;
        }

        _importCts = new CancellationTokenSource();
        IsImporting = true;
        Message = null;
        ImportDone = 0;
        ImportTotal = photos.Count;
        ImportText = "Checking again...";
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var progress = new Progress<ImportProgress>(p =>
        {
            ImportTotal = Math.Max(1, p.Total);
            ImportDone = p.Done;
            ImportText = $"Checking again {p.Done} of {p.Total}{TimeLeft(clock.Elapsed, p.Done, p.Total)}{(p.CurrentFile != null ? $": {p.CurrentFile}" : "")}";
        });

        try
        {
            var s = await _import.RecheckAsync(photos, progress, _importCts.Token);
            Load();
            var parts = new List<string> { $"Checked {s.Checked} photos again" };
            if (s.Missing > 0)
            {
                parts.Add($"{s.Missing} files are no longer where they were added from");
            }

            if (s.Changed > 0)
            {
                parts.Add($"{s.Changed} files changed since they were added (add them again to check the new version)");
            }

            if (s.Failed > 0)
            {
                parts.Add($"{s.Failed} could not be checked");
            }

            ShowMessage(string.Join(", ", parts) + (s.Cancelled ? ". Stopped." : "."),
                s.Errors.Count > 0 ? string.Join(Environment.NewLine, s.Errors.Take(5)) : $"Finished in {Humanize.Duration(s.Elapsed)}.",
                warning: s.Missing + s.Changed + s.Failed > 0 || s.Cancelled);
        }
        catch (Exception ex)
        {
            ShowMessage($"Checking {what} again stopped because of an error.", ex.Message, warning: true);
        }
        finally
        {
            IsImporting = false;
            _importCts.Dispose();
            _importCts = null;
        }
    }

    // ----- Inspector commands -----

    [RelayCommand]
    private void OpenInspector()
    {
        if (SelectedPhoto != null)
        {
            InspectorMode = "photo";
            IsInspectorOpen = true;
        }
    }

    [RelayCommand(CanExecute = nameof(IsInspectorOpen))]
    private void CloseInspector() => IsInspectorOpen = false;

    [RelayCommand]
    private void ShowInspectorMode(string mode) => InspectorMode = mode;

    private bool CanGoNext() => IsInspectorOpen && SelectedPhoto != null && Photos.IndexOf(SelectedPhoto) < Photos.Count - 1;

    private bool CanGoPrevious() => IsInspectorOpen && SelectedPhoto != null && Photos.IndexOf(SelectedPhoto) > 0;

    [RelayCommand(CanExecute = nameof(CanGoNext))]
    private void NextPhoto() => SelectedPhoto = Photos[Photos.IndexOf(SelectedPhoto!) + 1];

    [RelayCommand(CanExecute = nameof(CanGoPrevious))]
    private void PreviousPhoto() => SelectedPhoto = Photos[Photos.IndexOf(SelectedPhoto!) - 1];

    /// <summary>Esc: leave the inspector, or else stop an import.</summary>
    [RelayCommand]
    private void ShowMissingLocations()
    {
        SelectedNav = NavItems.First(n => n.Filter == LibraryFilter.NoLocation);
        IsMapView = false;
    }

    [RelayCommand]
    private void ShowInListFromPopup()
    {
        if (MapPopup.Photo is { } p)
        {
            SelectById(p.Id);
            MapPopup.Close();
            IsMapView = false;
        }
    }

    public void SelectFilter(string? name)
    {
        if (name != null && Enum.TryParse<LibraryFilter>(name, out var f) && NavItems.FirstOrDefault(n => n.Filter == f) is { } nav)
        {
            SelectedNav = nav;
        }
    }

    [RelayCommand]
    private void InspectFromPopup()
    {
        if (MapPopup.Photo is { } p)
        {
            SelectById(p.Id);
            MapPopup.Close();
            OpenInspector();
        }
    }

    [RelayCommand]
    private void OpenFromPopup()
    {
        if (MapPopup.Photo is { } p)
        {
            SelectById(p.Id);
            OpenPhoto();
        }
    }

    partial void OnIsMapViewChanged(bool value)
    {
        if (!value)
        {
            MapPopup.Close();
        }
    }

    [RelayCommand]
    private void Escape()
    {
        if (MapPopup.IsOpen)
        {
            MapPopup.Close();
        }
        else if (IsInspectorOpen)
        {
            IsInspectorOpen = false;
        }
        else if (IsImporting)
        {
            _importCts?.Cancel();
        }
    }

    [RelayCommand]
    private void DismissMessage() => Message = null;

    [RelayCommand(CanExecute = nameof(IsImporting))]
    private void CancelImport() => _importCts?.Cancel();

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task ExportAsync() => ExportCoreAsync(includeLocation: true);

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task ExportWithoutLocationAsync() => ExportCoreAsync(includeLocation: false);

    private async Task ExportCoreAsync(bool includeLocation)
    {
        var photos = Photos.Select(p => p.Record).ToList();
        if (photos.Count == 0)
        {
            ShowMessage("There is nothing to export.", "Add photos, or clear the search and filters.", warning: true);
            return;
        }

        var name = $"Photos {DateTime.Now:yyyy-MM-dd HHmm}.xlsx";
        var path = await _ui.PickExcelSavePathAsync(name);
        if (path == null)
        {
            return;
        }

        try
        {
            await Task.Run(() => new ExcelExporter().Export(photos, path, new ExcelExportOptions(includeLocation)));
            ShowMessage($"Exported {photos.Count} photos to Excel{(includeLocation ? "" : " without location columns")}.",
                path, warning: false);
        }
        catch (IOException ex)
        {
            ShowMessage("Could not save the Excel file. Is it open in Excel?", ex.Message, warning: true);
        }
        catch (Exception ex)
        {
            ShowMessage("Could not save the Excel file.", ex.Message, warning: true);
        }
    }

    [RelayCommand]
    private async Task CopyCoordinatesAsync()
    {
        if (SelectedPhoto is { HasLocation: true } p)
        {
            await _ui.CopyTextAsync(p.CoordinatesFull);
            ShowMessage("Coordinates copied.", p.CoordinatesFull, warning: false);
        }
    }

    [RelayCommand]
    private async Task CopyHashAsync()
    {
        if (SelectedPhoto is { } p)
        {
            await _ui.CopyTextAsync(p.Sha256);
            ShowMessage("SHA-256 copied.", p.Sha256, warning: false);
        }
    }

    [RelayCommand]
    private void OpenInBrowser()
    {
        if (SelectedPhoto?.Record is { Latitude: { } lat, Longitude: { } lon })
        {
            _ui.OpenUrl(Geo.OpenStreetMapUrl(lat, lon));
        }
    }

    [RelayCommand]
    private void OpenPhoto()
    {
        if (SelectedPhoto is not { } p)
        {
            return;
        }

        if (File.Exists(p.FilePath))
        {
            _ui.OpenFile(p.FilePath);
        }
        else
        {
            ShowMessage("The original file is no longer there.", p.FilePath, warning: true);
        }
    }

    [RelayCommand]
    private void ShowInFolder()
    {
        if (SelectedPhoto is not { } p)
        {
            return;
        }

        if (File.Exists(p.FilePath))
        {
            _ui.ShowInFolder(p.FilePath);
        }
        else
        {
            ShowMessage("The original file is no longer there.", p.FilePath, warning: true);
        }
    }

    [RelayCommand]
    private void ShowSelectedOnMap()
    {
        if (SelectedPhoto is { HasLocation: true } p)
        {
            IsMapView = true;
            _ui.ShowOnMap(p.Id);
        }
    }

    [RelayCommand]
    private void ShowList() => IsMapView = false;

    [RelayCommand]
    private void ShowMap()
    {
        var first = !IsMapView;
        IsMapView = true;
        if (first)
        {
            if (SelectedPhoto is { HasLocation: true } p)
            {
                _ui.ShowOnMap(p.Id);
            }
            else
            {
                _ui.ZoomMapToAll();
            }
        }
    }

    [RelayCommand]
    private void FocusSearch() => _ui.FocusSearch();

    [RelayCommand]
    private void ToggleReviewed()
    {
        if (SelectedPhoto is not { } p)
        {
            return;
        }

        p.Reviewed = !p.Reviewed;
        p.Record.Reviewed = p.Reviewed;
        _repository.SetReviewed(p.Id, p.Reviewed);
        UpdateCounts();
        if (SelectedNav.Filter == LibraryFilter.NeedsAttention)
        {
            ApplyFilter();
        }
    }

    [RelayCommand]
    private async Task RemoveFromLibraryAsync()
    {
        if (SelectedPhoto is not { } p || IsImporting)
        {
            return;
        }

        var ok = await _ui.ConfirmAsync(
            "Remove this photo from the library?",
            $"{p.FileName} will be removed from the library. The file on your disk stays where it is.",
            "Remove from library");
        if (!ok)
        {
            return;
        }

        var index = Photos.IndexOf(p);
        _repository.Remove(new[] { p.Id });
        _all.Remove(p);
        LibraryCount = _all.Count;
        ApplyFilter();
        if (Photos.Count > 0)
        {
            SelectedPhoto = Photos[Math.Clamp(index, 0, Photos.Count - 1)];
        }

        ShowMessage($"Removed {p.FileName} from the library.", "The file on disk was not changed.", warning: false);
    }
}
