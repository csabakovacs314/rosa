using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rosa.Core.Checks;
using Rosa.Core.Export;
using Rosa.Core.Import;
using Rosa.Core.Models;
using Rosa.Core.Similar;
using Rosa.Core.Storage;
using Rosa.Core.Util;
using Rosa.Desktop.Services;

namespace Rosa.Desktop.ViewModels;

public enum LibraryFilter
{
    All,
    WithLocation,
    NoLocation,
    NeedsAttention,
    CameraPhotos,
    ScreenshotsAndGraphics,
    NoCameraData,
    HasSimilar,
    MessengerCopies,
    Downloads,
    Folder,
    Favourites,
    OnThisDay,
    Confirmed,
    Album,
    Country,
    Species,
    SpeciesWaiting,
    NoSpecies,
}

public sealed partial class NavItem : ObservableObject
{
    public NavItem(LibraryFilter filter, string title, string? header = null, string? folderPath = null, string? hint = null)
    {
        Filter = filter;
        Title = title;
        Header = header;
        FolderPath = folderPath;
        Hint = hint ?? folderPath ?? title;
    }

    public LibraryFilter Filter { get; }
    public string Title { get; }

    /// <summary>Section title shown above this entry (the first entry of a section).</summary>
    public string? Header { get; }
    public bool HasHeader => Header != null;

    /// <summary>For folder entries: the full path.</summary>
    public string? FolderPath { get; }

    /// <summary>For album entries: the album id. For country entries: the country code (in FolderPath).</summary>
    public long AlbumId { get; init; }

    /// <summary>Tooltip: what the entry shows.</summary>
    public string Hint { get; }

    [ObservableProperty]
    private int _count;

    public string AccessibleName => $"{Title}, {Count} photos";

    partial void OnCountChanged(int value) => OnPropertyChanged(nameof(AccessibleName));
}

/// <summary>One month in the date filter: a bar as high as its photo count.</summary>
public sealed partial class MonthBucket : ObservableObject
{
    public MonthBucket(int year, int month, int count, double barHeight)
    {
        Year = year;
        Month = month;
        Count = count;
        BarHeight = barHeight;
    }

    public int Year { get; }
    public int Month { get; }
    public int Count { get; }
    public double BarHeight { get; }
    public DateTime Start => new(Year, Month, 1);
    public string Label => Start.ToString("MMM yyyy", Rosa.Core.Text.L.UiCulture);
    public string YearLabel => Month == 1 || IsFirst ? Year.ToString(System.Globalization.CultureInfo.InvariantCulture) : "";
    public bool IsFirst { get; init; }

    /// <summary>The command a click on the bar runs (set by the library).</summary>
    public CommunityToolkit.Mvvm.Input.IRelayCommand? Select { get; init; }
    public string AccessibleName => $"{Label}, {Count} photos{(IsInRange ? ", in the date filter" : "")}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    private bool _isInRange;
}

public sealed partial class MainViewModel : ObservableObject
{
    private readonly PhotoRepository _repository;
    private readonly ImportService _import;
    private readonly IUiServices _ui;
    private readonly List<PhotoItemViewModel> _all = new();
    private CancellationTokenSource? _importCts;
    private bool _syncingSelection;

    public MainViewModel(PhotoRepository repository, IUiServices ui, AppSettings? settings = null)
    {
        _repository = repository;
        _import = new ImportService(repository, new MagickPixelAnalyzer(), hasher: new MagickImageHasher()) { Provenance = new C2paVerifier() };
        _ui = ui;
        Settings = settings ?? new AppSettings();
        NavItems = new ObservableCollection<NavItem>
        {
            new(LibraryFilter.All, "All photos"),
            new(LibraryFilter.WithLocation, "With location"),
            new(LibraryFilter.NoLocation, "No location"),
            new(LibraryFilter.NeedsAttention, "Needs attention", hint: "Edit signs or warnings you have not marked as reviewed"),
            new(LibraryFilter.HasSimilar, "Has similar copies", hint: "Photos with another file in the library that shows the same picture (edited or re-saved copies)"),
            new(LibraryFilter.Favourites, "Favourites", hint: "Photos you marked with the heart"),
            new(LibraryFilter.OnThisDay, "On this day", hint: "Photos taken on today's date in earlier years"),
            new(LibraryFilter.Confirmed, "Confirmed by you", hint: "Photos you marked as original or as edited"),
            new(LibraryFilter.CameraPhotos, "Camera or phone", "Source", hint: "Photos with camera data"),
            new(LibraryFilter.MessengerCopies, "Messenger and social", hint: "Copies saved from WhatsApp, Telegram, Messenger, Facebook, Signal and similar apps"),
            new(LibraryFilter.Downloads, "Downloaded", hint: "Pictures saved from the web"),
            new(LibraryFilter.ScreenshotsAndGraphics, "Screenshots and graphics"),
            new(LibraryFilter.NoCameraData, "Other, no camera data", hint: "No camera data and no clue where the file came from"),
        };
        _selectedNav = NavItems[0];
        LibraryNav = new ObservableCollection<NavItem>(NavItems.Take(8));
        SourceNav = new ObservableCollection<NavItem>(NavItems.Skip(8));
        _selectedLibraryNav = NavItems[0];
        _hideScreenshots = Settings.HideScreenshots;
        _mapLayer = Settings.MapLayer is "Terrain" or "Satellite" ? Settings.MapLayer : "Street";
        _showRoute = Settings.ShowRoute;
        Match = new MatchViewModel(this);
        Figures = new FiguresViewModel(this);
        InitShell();
    }

    public AppSettings Settings { get; }

    /// <summary>The three menu sections. Exactly one entry across them is selected.</summary>
    public ObservableCollection<NavItem> LibraryNav { get; }
    public ObservableCollection<NavItem> SourceNav { get; }
    public ObservableCollection<NavItem> FolderNav { get; } = new();
    public bool HasFolders => FolderNav.Count > 1;

    [ObservableProperty]
    private NavItem? _selectedLibraryNav;

    [ObservableProperty]
    private NavItem? _selectedSourceNav;

    [ObservableProperty]
    private NavItem? _selectedFolderNav;

    [ObservableProperty]
    private NavItem? _selectedAlbumNav;

    [ObservableProperty]
    private NavItem? _selectedCountryNav;

    [ObservableProperty]
    private NavItem? _selectedSpeciesNav;

    private bool _clearingSections;

    /// <summary>One entry across all sections is selected: choosing one clears the others.</summary>
    private void SectionChosen(NavItem? value)
    {
        if (value == null || _clearingSections)
        {
            return;
        }

        _clearingSections = true;
        if (SelectedLibraryNav != value) SelectedLibraryNav = null;
        if (SelectedSourceNav != value) SelectedSourceNav = null;
        if (SelectedFolderNav != value) SelectedFolderNav = null;
        if (SelectedAlbumNav != value) SelectedAlbumNav = null;
        if (SelectedCountryNav != value) SelectedCountryNav = null;
        if (SelectedSpeciesNav != value) SelectedSpeciesNav = null;
        _clearingSections = false;
        SelectedNav = value;
    }

    partial void OnSelectedLibraryNavChanged(NavItem? value) => SectionChosen(value);
    partial void OnSelectedSourceNavChanged(NavItem? value) => SectionChosen(value);
    partial void OnSelectedFolderNavChanged(NavItem? value) => SectionChosen(value);
    partial void OnSelectedAlbumNavChanged(NavItem? value) => SectionChosen(value);
    partial void OnSelectedCountryNavChanged(NavItem? value) => SectionChosen(value);
    partial void OnSelectedSpeciesNavChanged(NavItem? value) => SectionChosen(value);

    public string WindowTitle => $"ROSA {AppPaths.Version}";
    public ObservableCollection<NavItem> NavItems { get; }
    public ObservableCollection<PhotoItemViewModel> Photos { get; } = new();
    public IReadOnlyList<PhotoItemViewModel> AllPhotos => _all;
    public string DatabaseText => $"Library: {_repository.DatabasePath}{(AppPaths.IsPortable ? " (portable)" : "")} · stays on this PC";
    internal PhotoRepository Repository => _repository;
    internal ImportService Importer => _import;
    internal IUiServices Ui => _ui;

    /// <summary>Raised when the set of photos on the map must be redrawn.</summary>
    public event EventHandler? PhotosChanged;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ListTitle))]
    private NavItem _selectedNav;

    [ObservableProperty]
    private string _searchText = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(HasNoSelection), nameof(ShowSingleDetails))]
    private PhotoItemViewModel? _selectedPhoto;

    /// <summary>All selected photos (Ctrl or Shift click). The current photo is <see cref="SelectedPhoto"/>.</summary>
    public ObservableCollection<PhotoItemViewModel> SelectedItems { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsListView))]
    private bool _isMapView;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsListView))]
    private bool _isGridView;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(AddPhotosCommand), nameof(AddFolderCommand), nameof(ExportCommand),
        nameof(ExportWithoutLocationCommand), nameof(CancelImportCommand), nameof(ImportPathsCommand),
        nameof(RecheckCommand), nameof(RecheckOutdatedCommand), nameof(RecheckSelectionCommand))]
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
    [NotifyPropertyChangedFor(nameof(ShowLibraryContent), nameof(InspectorPositionText), nameof(ShowEmptyState), nameof(ShowHome), nameof(ShowNavToggle))]
    [NotifyCanExecuteChangedFor(nameof(NextPhotoCommand), nameof(PreviousPhotoCommand), nameof(CloseInspectorCommand))]
    private bool _isInspectorOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InspectorShowsPhoto), nameof(InspectorShowsEla), nameof(InspectorShowsPreview), nameof(InspectorShowsSimilar))]
    private string _inspectorMode = "photo";

    public bool InspectorShowsPhoto => InspectorMode == "photo";
    public bool InspectorShowsEla => InspectorMode == "ela";
    public bool InspectorShowsPreview => InspectorMode == "preview";
    public bool InspectorShowsSimilar => InspectorMode == "similar";
    public bool InspectorShowsNoise => InspectorMode == "noise";
    public bool InspectorShowsResample => InspectorMode == "resample";
    public bool InspectorShowsClone => InspectorMode == "clone";
    public bool InspectorShowsJpeg => InspectorMode == "jpeg";
    public bool InspectorShowsMap => InspectorMode is "noise" or "resample" or "clone";

    partial void OnInspectorModeChanged(string value)
    {
        foreach (var n in new[] { nameof(InspectorShowsNoise), nameof(InspectorShowsResample), nameof(InspectorShowsClone), nameof(InspectorShowsJpeg), nameof(InspectorShowsMap) })
        {
            OnPropertyChanged(n);
        }
    }
    public bool ShowLibraryContent => LibraryCount > 0 && !IsInspectorOpen && !IsFiguresOpen && !IsHomeOpen;

    public string InspectorPositionText =>
        SelectedPhoto != null && Photos.IndexOf(SelectedPhoto) is >= 0 and var i ? $"{i + 1} of {Photos.Count}" : "";

    /// <summary>The photo card over the map.</summary>
    public MapPopupViewModel MapPopup { get; } = new();

    /// <summary>"Add locations from a location history".</summary>
    public MatchViewModel Match { get; }

    public int OutdatedCount => _all.Count(p => p.Record.EngineVersion != AuthenticityEngine.Version);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmptyState), nameof(ShowLibrary), nameof(ShowLibraryContent))]
    private int _libraryCount;

    [ObservableProperty]
    private string _statusText = "";

    public bool IsListView => !IsMapView && !IsGridView;
    public bool IsIdle => !IsImporting;
    public bool HasSelection => SelectedPhoto != null;
    public bool HasNoSelection => SelectedPhoto == null;
    public bool HasMultiSelection => SelectedItems.Count > 1;
    public bool ShowSingleDetails => SelectedPhoto != null && SelectedItems.Count <= 1;
    public bool HasMessage => !string.IsNullOrEmpty(Message);
    public bool ShowEmptyState => LibraryCount == 0 && !IsFiguresOpen && !IsHomeOpen;
    public bool ShowLibrary => LibraryCount > 0;
    public string ListTitle => SelectedNav?.Title ?? "All photos";
    public string ListCountText => Photos.Count == 1 ? "1 photo" : $"{Photos.Count} photos";

    public int OnMapCount => Photos.Count(p => p.HasLocation);
    public string ListTabText => $"List  {Photos.Count}";
    public string GridTabText => "Grid";
    public string MapTabText => $"Map  {OnMapCount}";
    public int MapMissingCount => Photos.Count - OnMapCount;
    public bool HasMapMissing => MapMissingCount > 0 && !IsPlacing;

    public string MapMissingText => MapMissingCount == 1
        ? "1 photo in this list has no location and is not on the map."
        : $"{MapMissingCount} photos in this list have no location and are not on the map.";

    // ----- Hide screenshots -----

    [ObservableProperty]
    private bool _hideScreenshots;

    partial void OnHideScreenshotsChanged(bool value)
    {
        Settings.HideScreenshots = value;
        ApplyFilter();
    }

    public int HiddenCount { get; private set; }
    public bool HasHidden => HiddenCount > 0;
    public string HiddenText => HiddenCount == 1 ? "1 screenshot or graphic hidden" : $"{HiddenCount} screenshots and graphics hidden";

    public void Load()
    {
        var keepId = SelectedPhoto?.Id;
        _all.Clear();
        foreach (var r in _repository.GetAll())
        {
            if (r.Source == SourceKind.Unknown)
            {
                r.Source = SourceClassifier.Classify(r); // added by an older version: label from what is stored
            }

            _all.Add(new PhotoItemViewModel(r));
        }

        RecountSimilar();
        LibraryCount = _all.Count;
        BuildFolders();
        BuildAlbums();
        BuildCountries();
        BuildSpeciesNav();
        BuildMonths();
        RecountStacks();
        _syncingSelection = true;
        SelectedPhoto = null;
        _syncingSelection = false;
        ApplyFilter();
        if (keepId is { } id && Photos.FirstOrDefault(p => p.Id == id) is { } again)
        {
            SelectedPhoto = again;
        }

        OnPropertyChanged(nameof(OutdatedCount));
        if (OutdatedCount > 0 && !HasMessage)
        {
            ShowMessage($"{OutdatedCount} photos were checked by an older version of the checks.",
                "Check them again to add the newest checks. Your notes, reviewed marks and hand-placed locations are kept.",
                warning: false, "Check again", RecheckOutdatedCommand);
        }
    }

    private void RecountSimilar()
    {
        var counts = Similarity.CountAll(_all.Select(p => p.Record).ToList());
        foreach (var p in _all)
        {
            p.SimilarCount = counts.GetValueOrDefault(p.Id);
        }
    }

    private void BuildFolders()
    {
        var keep = SelectedFolderNav?.FolderPath;
        var groups = _all.GroupBy(p => p.Folder, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();
        FolderNav.Clear();
        foreach (var g in groups)
        {
            var name = Path.GetFileName(g.Key.TrimEnd('\\', '/'));
            FolderNav.Add(new NavItem(LibraryFilter.Folder, string.IsNullOrEmpty(name) ? g.Key : name,
                FolderNav.Count == 0 ? "Folders" : null, g.Key) { Count = g.Count() });
        }

        OnPropertyChanged(nameof(HasFolders));
        if (keep != null && FolderNav.FirstOrDefault(f => string.Equals(f.FolderPath, keep, StringComparison.OrdinalIgnoreCase)) is { } again)
        {
            SelectedFolderNav = again;
        }
        else if (SelectedNav.Filter == LibraryFilter.Folder)
        {
            SelectedNav = NavItems[0];
        }
    }

    /// <summary>A library entry always opens its list (also when the map was showing).</summary>
    partial void OnSelectedNavChanged(NavItem value)
    {
        OnPropertyChanged(nameof(InAlbum));
        _clearingSections = true;
        SelectedLibraryNav = LibraryNav.Contains(value) ? value : null;
        SelectedSourceNav = SourceNav.Contains(value) ? value : null;
        SelectedFolderNav = FolderNav.Contains(value) ? value : null;
        SelectedAlbumNav = AlbumNav.Contains(value) ? value : null;
        SelectedCountryNav = CountryNav.Contains(value) ? value : null;
        SelectedSpeciesNav = SpeciesNav.Contains(value) ? value : null;
        _clearingSections = false;

        ApplyFilter();
        IsMapView = false;
        IsNavOpen = false;
    }

    partial void OnSearchTextChanged(string value)
    {
        if (!string.IsNullOrWhiteSpace(value) && IsHomeOpen)
        {
            // a search started on Home looks in all photos, not in the list that was open last
            if (SelectedNav != NavItems[0])
            {
                SelectedNav = NavItems[0];
            }

            LeaveHome();
        }

        if (SearchByContent)
        {
            _ = RunContentSearchAsync();
        }
        else
        {
            ApplyFilter();
        }
    }

    partial void OnSelectedPhotoChanged(PhotoItemViewModel? value)
    {
        OnPropertyChanged(nameof(InspectorPositionText));
        RenderDetailsMap();
        NextPhotoCommand.NotifyCanExecuteChanged();
        PreviousPhotoCommand.NotifyCanExecuteChanged();
        if (!_syncingSelection)
        {
            SetSelection(value == null ? Array.Empty<PhotoItemViewModel>() : new[] { value }, value);
        }

        if (value != null && value.RawTags.Count == 0)
        {
            foreach (var t in _repository.GetRawTags(value.Id))
            {
                value.RawTags.Add(t);
            }
        }

        UpdateSimilar();
        ViewerPhotoChanged();
        RefreshPlantPanel();
    }

    private bool PassesFilter(PhotoItemViewModel p, LibraryFilter filter) => filter switch
    {
        LibraryFilter.WithLocation => p.HasLocation,
        LibraryFilter.NoLocation => !p.HasLocation,
        LibraryFilter.NeedsAttention => p.Record.NeedsAttention,
        LibraryFilter.HasSimilar => p.HasSimilar,
        LibraryFilter.CameraPhotos => p.Record.Source == SourceKind.Camera,
        LibraryFilter.MessengerCopies => p.Record.Source == SourceKind.MessengerCopy,
        LibraryFilter.Downloads => p.Record.Source == SourceKind.Download,
        LibraryFilter.ScreenshotsAndGraphics => p.Record.Source == SourceKind.ScreenshotOrGraphic,
        LibraryFilter.NoCameraData => p.Record.Source == SourceKind.Unknown,
        LibraryFilter.Folder => string.Equals(p.Folder, SelectedNav.FolderPath, StringComparison.OrdinalIgnoreCase),
        LibraryFilter.Favourites => p.Favourite,
        LibraryFilter.OnThisDay => p.Taken is { } t && t.Month == DateTime.Today.Month && t.Day == DateTime.Today.Day && t.Year < DateTime.Today.Year,
        LibraryFilter.Confirmed => p.Label != UserLabel.None,
        LibraryFilter.Album => p.Record.AlbumIds.Contains(SelectedNav.AlbumId),
        LibraryFilter.Country => string.Equals(p.Record.CountryCode, SelectedNav.FolderPath, StringComparison.OrdinalIgnoreCase),
        LibraryFilter.Species => string.Equals(p.Record.Species, SelectedNav.FolderPath, StringComparison.OrdinalIgnoreCase),
        LibraryFilter.SpeciesWaiting => p.HasSuggestionWaiting,
        LibraryFilter.NoSpecies => !p.HasSpecies,
        _ => true,
    };

    private bool Hidden(PhotoItemViewModel p, LibraryFilter filter) =>
        HideScreenshots && filter != LibraryFilter.ScreenshotsAndGraphics && p.Record.Source == SourceKind.ScreenshotOrGraphic;

    private bool PassesDate(PhotoItemViewModel p) =>
        DateFrom is not { } from || (p.Taken is { } t && t >= from && t < DateTo!.Value);

    internal void ApplyFilter()
    {
        MapPopup.Close();
        var keep = SelectedPhoto;
        var keepSelection = SelectedItems.ToList();
        var filter = SelectedNav?.Filter ?? LibraryFilter.All;
        var hidden = 0;
        var items = new List<PhotoItemViewModel>();
        var contentSearch = ContentScores;
        foreach (var p in _all)
        {
            if (!PassesFilter(p, filter) || !PassesDate(p))
            {
                continue;
            }

            if (contentSearch != null ? !contentSearch.ContainsKey(p.Id) : !p.Matches(SearchText))
            {
                continue;
            }

            if (Hidden(p, filter) || (StackSimilar && filter != LibraryFilter.HasSimilar && IsStackedAway(p)))
            {
                hidden++;
                continue;
            }

            items.Add(p);
        }

        if (contentSearch != null)
        {
            foreach (var p in items)
            {
                p.MatchScore = contentSearch[p.Id];
            }

            items = items.OrderByDescending(p => p.MatchScore).ToList();
        }

        Photos.Clear();
        foreach (var p in items)
        {
            Photos.Add(p);
        }

        HiddenCount = hidden;
        OnPropertyChanged(nameof(HiddenCount));
        OnPropertyChanged(nameof(HasHidden));
        OnPropertyChanged(nameof(HiddenText));
        var stillSelected = keepSelection.Where(items.Contains).ToList();
        var current = keep != null && items.Contains(keep) ? keep : stillSelected.FirstOrDefault() ?? items.FirstOrDefault();
        SetSelection(stillSelected.Count > 1 ? stillSelected : current == null ? Array.Empty<PhotoItemViewModel>() : new[] { current }, current);
        UpdateCounts();
        foreach (var n in new[] { nameof(ListCountText), nameof(OnMapCount), nameof(ListTabText), nameof(MapTabText),
                     nameof(MapMissingCount), nameof(HasMapMissing), nameof(MapMissingText) })
        {
            OnPropertyChanged(n);
        }

        PhotosChanged?.Invoke(this, EventArgs.Empty);
        UnplacedChanged();
    }

    private void UpdateCounts()
    {
        if (IsHomeOpen)
        {
            RefreshHome();
        }

        foreach (var nav in NavItems)
        {
            nav.Count = _all.Count(p => PassesFilter(p, nav.Filter) && !Hidden(p, nav.Filter));
        }

        foreach (var f in FolderNav)
        {
            f.Count = _all.Count(p => string.Equals(p.Folder, f.FolderPath, StringComparison.OrdinalIgnoreCase) && !Hidden(p, LibraryFilter.Folder));
        }

        foreach (var a in AlbumNav)
        {
            a.Count = _all.Count(p => p.Record.AlbumIds.Contains(a.AlbumId));
        }

        foreach (var c in CountryNav)
        {
            c.Count = _all.Count(p => string.Equals(p.Record.CountryCode, c.FolderPath, StringComparison.OrdinalIgnoreCase));
        }

        UpdateSpeciesCounts();

        var located = _all.Count(p => p.HasLocation);
        var attention = _all.Count(p => p.Record.NeedsAttention);
        StatusText = $"{_all.Count} photos · {located} with location · {attention} need attention";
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
            DateFrom = null;
            DateTo = null;
            if (Hidden(item, LibraryFilter.All))
            {
                HideScreenshots = false;
            }

            SelectedNav = NavItems[0];
        }

        SelectedPhoto = item;
    }

    // ----- Selection (rule E3: act on many photos at once) -----

    /// <summary>Replaces the selection. The current photo is the last one clicked, or the first selected.</summary>
    public void SetSelection(IEnumerable<PhotoItemViewModel> items, PhotoItemViewModel? current = null)
    {
        var list = items.Distinct().ToList();
        foreach (var p in SelectedItems.Except(list).ToList())
        {
            p.IsSelected = false;
        }

        SelectedItems.Clear();
        foreach (var p in list)
        {
            p.IsSelected = true;
            SelectedItems.Add(p);
        }

        current ??= list.FirstOrDefault();
        if (current != SelectedPhoto)
        {
            _syncingSelection = true;
            SelectedPhoto = current;
            _syncingSelection = false;
        }

        SelectionChanged?.Invoke(this, EventArgs.Empty);
        foreach (var n in new[] { nameof(HasMultiSelection), nameof(ShowSingleDetails), nameof(SelectionTitle), nameof(SelectionSummary),
                     nameof(SelectionHasNoLocation), nameof(SelectionCanClearLocation), nameof(SelectionSpeciesText), nameof(CanIdentifySelection),
                     nameof(CanIdentifyTogether), nameof(IdentifyTogetherTooltip) })
        {
            OnPropertyChanged(n);
        }

        IdentifySelectionTogetherCommand.NotifyCanExecuteChanged();
        IdentifySelectionEachCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Raised when the selection changes, so a list control can show it.</summary>
    public event EventHandler? SelectionChanged;

    /// <summary>Ctrl+click: add or remove one photo.</summary>
    public void ToggleSelected(PhotoItemViewModel item)
    {
        var list = SelectedItems.ToList();
        if (!list.Remove(item))
        {
            list.Add(item);
            SetSelection(list, item);
        }
        else
        {
            SetSelection(list, list.Count > 0 ? (SelectedPhoto == item ? list[^1] : SelectedPhoto) : null);
        }
    }

    /// <summary>Shift+click: everything between the current photo and this one.</summary>
    public void SelectRangeTo(PhotoItemViewModel item)
    {
        var a = SelectedPhoto != null ? Photos.IndexOf(SelectedPhoto) : -1;
        var b = Photos.IndexOf(item);
        if (a < 0 || b < 0)
        {
            SetSelection(new[] { item }, item);
            return;
        }

        var (lo, hi) = a < b ? (a, b) : (b, a);
        SetSelection(Photos.Skip(lo).Take(hi - lo + 1), SelectedPhoto);
    }

    [RelayCommand]
    private void SelectAll() => SetSelection(Photos, SelectedPhoto);

    /// <summary>The photos a command works on: the selection, or the current photo.</summary>
    public IReadOnlyList<PhotoItemViewModel> Targets =>
        SelectedItems.Count > 0 ? SelectedItems.ToList() : SelectedPhoto != null ? new[] { SelectedPhoto } : Array.Empty<PhotoItemViewModel>();

    public string SelectionTitle => $"{SelectedItems.Count} photos selected";

    public string SelectionSummary
    {
        get
        {
            var s = SelectedItems;
            if (s.Count < 2)
            {
                return "";
            }

            var parts = new List<string>
            {
                $"{s.Count(p => p.HasLocation)} with location",
                $"{s.Count(p => p.Record.Verdict == Verdict.EditSigns)} with edit signs",
                $"{s.Count(p => p.Reviewed)} reviewed",
            };
            var dated = s.Where(p => p.Taken != null).Select(p => p.Taken!.Value).ToList();
            if (dated.Count > 0)
            {
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                var from = dated.Min().ToString("dd MMM yyyy", Rosa.Core.Text.L.UiCulture);
                var to = dated.Max().ToString("dd MMM yyyy", Rosa.Core.Text.L.UiCulture);
                parts.Add(from == to ? $"taken {from}" : $"taken {from} to {to}");
            }

            return string.Join(" · ", parts);
        }
    }

    public bool SelectionHasNoLocation => Targets.Any(p => !p.HasLocation);
    public bool SelectionCanClearLocation => Targets.Any(p => p.CanClearLocation);

    // ----- Commands: adding photos -----

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task AddPhotosAsync()
    {
        // in Figures (studio or study), new photo files go into the library and onto the figure
        if (IsFiguresOpen && !Figures.IsWizardLayout)
        {
            await Figures.AddPhotoFilesCommand.ExecuteAsync(null);
            return;
        }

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

    /// <summary>Used by drag and drop, Send to and the command line.</summary>
    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task ImportPathsAsync(IReadOnlyList<string> paths) => ImportAsync(paths);

    internal async Task ImportAsync(IReadOnlyCollection<string> paths, bool quiet = false, bool silent = false)
    {
        _importCts = new CancellationTokenSource();
        IsImporting = true;
        if (!quiet)
        {
            Message = null;
        }

        ImportDone = 0;
        ImportTotal = 1;
        ImportText = silent ? "Adding the field day's photos..." : quiet ? "Adding new photos from a watched folder..." : "Looking for photos...";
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
            if (silent)
            {
                // the caller says what happened (field days open their own screen)
            }
            else if (quiet)
            {
                if (s.Added > 0)
                {
                    ShowMessage(s.Added == 1 ? "Added 1 new photo from a watched folder." : $"Added {s.Added} new photos from watched folders.",
                        string.Join(Environment.NewLine, paths.Take(3).Select(Path.GetFileName)) + (paths.Count > 3 ? $"{Environment.NewLine}and {paths.Count - 3} more" : ""),
                        warning: false);
                }
            }
            else
            {
                ShowImportSummary(s);
            }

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
            _ = RunQueuedImportAsync();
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
        var unlocated = _all.Count(p => !p.HasLocation && p.Record.Source == SourceKind.Camera);
        if (s.Failed == 0 && !s.Cancelled && unlocated > 0 && s.Added > 0)
        {
            ShowMessage(title, detail + $" {unlocated} camera photos have no location: a location history can fill them in.",
                warning: false, "Find locations", OpenMatchCommand);
            return;
        }

        ShowMessage(title, detail, warning: s.Failed > 0 || s.Cancelled);
    }

    public void ShowInfo(string title, string? detail) => ShowMessage(title, detail, warning: false);

    internal void ShowMessage(string title, string? detail, bool warning, string? actionText = null, IRelayCommand? action = null)
    {
        Message = title;
        MessageDetail = detail;
        MessageIsWarning = warning;
        MessageActionText = actionText;
        MessageAction = action;
        MessageHistory.Insert(0, new HistoryEntry(DateTime.Now, title, detail, warning));
        while (MessageHistory.Count > 100)
        {
            MessageHistory.RemoveAt(MessageHistory.Count - 1);
        }

        OnPropertyChanged(nameof(HasHistory));
    }

    /// <summary>Everything the message bar said in this session, newest first (rule V: feedback that can be looked up again).</summary>
    public ObservableCollection<HistoryEntry> MessageHistory { get; } = new();

    public bool HasHistory => MessageHistory.Count > 0;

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
    private Task RecheckSelectionAsync() => RecheckCoreAsync(Targets.Select(p => p.Record).ToList(), "the selected photos");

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
        if (name != null && Enum.TryParse<LibraryFilter>(name, out var f) && f != LibraryFilter.Folder &&
            NavItems.FirstOrDefault(n => n.Filter == f) is { } nav)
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
        UnplacedChanged();
        if (!value)
        {
            MapPopup.Close();
            IsPlacing = false;
        }
        else
        {
            IsGridView = false;
        }
    }

    partial void OnIsGridViewChanged(bool value)
    {
        if (value)
        {
            IsMapView = false;
        }
    }

    /// <summary>Esc closes the innermost thing that is open.</summary>
    [RelayCommand]
    private void Escape()
    {
        if (IsPaletteOpen)
        {
            IsPaletteOpen = false;
        }
        else if (Figures.Picker.IsOpen)
        {
            Figures.Picker.IsOpen = false;
        }
        else if (Figures.Naming.IsOpen)
        {
            Figures.Naming.Close();
        }
        else if (_fieldDays is { IsOpen: true })
        {
            _fieldDays.CancelCommand.Execute(null);
        }
        else if (_fieldDays is { Screen.IsOpen: true })
        {
            _fieldDays.Screen.Close();
        }
        else if (Figures.Import.IsOpen)
        {
            Figures.Import.IsOpen = false;
        }
        else if (Figures.Wizard.Import.IsOpen)
        {
            Figures.Wizard.Import.IsOpen = false;
        }
        else if (Figures.Wizard.IsOpen)
        {
            Figures.Wizard.IsOpen = false;
        }
        else if (IsFiguresOpen && (Figures.IsAddingPoints || Figures.IsMovingRecord))
        {
            Figures.StopPointerCommand.Execute(null);
        }
        else if (IsHistoryOpen)
        {
            IsHistoryOpen = false;
        }
        else if (IsRenameOpen)
        {
            IsRenameOpen = false;
        }
        else if (IsViewerOpen)
        {
            CloseViewer();
        }
        else if (IsTourOpen)
        {
            CloseTour();
        }
        else if (IsSettingsOpen)
        {
            IsSettingsOpen = false;
        }
        else if (Match.IsOpen)
        {
            Match.IsOpen = false;
        }
        else if (IsPlacing)
        {
            CancelPlacing();
        }
        else if (MapPopup.IsOpen)
        {
            MapPopup.Close();
        }
        else if (IsInspectorOpen)
        {
            IsInspectorOpen = false;
        }
        else if (IsFiguresOpen)
        {
            CloseFigures();
        }
        else if (IsNavOpen)
        {
            IsNavOpen = false;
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
    private Task ExportAsync() => ExportCoreAsync(Photos.Select(p => p.Record).ToList(), includeLocation: true);

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task ExportWithoutLocationAsync() => ExportCoreAsync(Photos.Select(p => p.Record).ToList(), includeLocation: false);

    [RelayCommand]
    private Task ExportSelectionAsync() => ExportCoreAsync(Targets.Select(p => p.Record).ToList(), includeLocation: true);

    private async Task ExportCoreAsync(IReadOnlyList<PhotoRecord> photos, bool includeLocation)
    {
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
            _lastOutput = path;
            ShowMessage($"Exported {photos.Count} photos to Excel{(includeLocation ? "" : " without location columns")}.",
                path, warning: false, "Open file", OpenLastOutputCommand);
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

    private string? _lastOutput;

    /// <summary>The last file saved, for the Open button of the message.</summary>
    public string? LastOutput
    {
        get => _lastOutput;
        set => _lastOutput = value;
    }

    [RelayCommand]
    private void OpenLastOutput()
    {
        if (_lastOutput != null && File.Exists(_lastOutput))
        {
            _ui.OpenFile(_lastOutput);
        }
        else if (_lastOutput != null && Directory.Exists(_lastOutput))
        {
            _ui.OpenFile(_lastOutput);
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
        LeaveHome();
        if (SelectedPhoto is { HasLocation: true } p)
        {
            IsMapView = true;
            _ui.ShowOnMap(p.Id);
        }
    }

    [RelayCommand]
    private void ShowList()
    {
        LeaveHome();
        IsMapView = false;
        IsGridView = false;
    }

    [RelayCommand]
    private void ShowGrid()
    {
        LeaveHome();
        IsGridView = true;
    }

    [RelayCommand]
    private void ShowMap()
    {
        LeaveHome();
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

    /// <summary>Reviewed on or off. With several photos selected, all get the state the current photo does not have.</summary>
    [RelayCommand]
    private void ToggleReviewed()
    {
        var targets = Targets;
        if (targets.Count == 0)
        {
            return;
        }

        var value = !(SelectedPhoto ?? targets[0]).Reviewed;
        SetReviewed(targets, value);
    }

    [RelayCommand]
    private void MarkReviewed() => SetReviewed(Targets, true);

    [RelayCommand]
    private void MarkNotReviewed() => SetReviewed(Targets, false);

    private void SetReviewed(IReadOnlyList<PhotoItemViewModel> targets, bool value)
    {
        foreach (var p in targets)
        {
            p.Reviewed = value;
            p.Record.Reviewed = value;
            _repository.SetReviewed(p.Id, value);
        }

        UpdateCounts();
        OnPropertyChanged(nameof(SelectionSummary));
        if (SelectedNav.Filter == LibraryFilter.NeedsAttention)
        {
            ApplyFilter();
        }

        if (targets.Count > 1)
        {
            ShowMessage($"Marked {targets.Count} photos as {(value ? "reviewed" : "not reviewed")}.", null, warning: false);
        }
    }

    // ----- Remove, with undo instead of a confirmation (Microsoft guidance: prefer undo for reversible actions) -----

    private readonly Stack<(string Text, Action Undo)> _undo = new();

    public bool CanUndo => _undo.Count > 0;

    internal void PushUndo(string text, Action undo)
    {
        _undo.Push((text, undo));
        OnPropertyChanged(nameof(CanUndo));
        UndoCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo()
    {
        if (_undo.Count == 0)
        {
            return;
        }

        var (text, undo) = _undo.Pop();
        undo();
        OnPropertyChanged(nameof(CanUndo));
        UndoCommand.NotifyCanExecuteChanged();
        ShowMessage($"Undone: {text}", null, warning: false);
    }

    /// <summary>0.16.4: photos leave the library without undo (a deleted field day's copies, whose files are in the Recycle Bin).</summary>
    public void RemovePhotosQuietly(IReadOnlyCollection<long> ids)
    {
        if (ids.Count == 0)
        {
            return;
        }

        var set = ids.ToHashSet();
        _repository.Remove(set);
        foreach (var p in _all.Where(p => set.Contains(p.Id)).ToList())
        {
            _all.Remove(p);
        }

        LibraryCount = _all.Count;
        _syncingSelection = true;
        SetSelection(Array.Empty<PhotoItemViewModel>());
        _syncingSelection = false;
        RecountSimilar();
        RecountStacks();
        BuildFolders();
        BuildAlbums();
        BuildCountries();
        BuildSpeciesNav();
        BuildMonths();
        ApplyFilter();
    }

    [RelayCommand]
    private void RemoveFromLibrary()
    {
        var targets = Targets;
        if (targets.Count == 0 || IsImporting)
        {
            return;
        }

        var index = Photos.IndexOf(SelectedPhoto ?? targets[0]);
        var records = targets.Select(p =>
        {
            p.Record.RawTags = _repository.GetRawTags(p.Id);
            return p.Record;
        }).ToList();
        _repository.Remove(records.Select(r => r.Id));
        foreach (var p in targets)
        {
            _all.Remove(p);
        }

        var name = targets.Count == 1 ? targets[0].FileName : $"{targets.Count} photos";
        LibraryCount = _all.Count;
        _syncingSelection = true;
        SetSelection(Array.Empty<PhotoItemViewModel>());
        _syncingSelection = false;
        RecountSimilar();
        RecountStacks();
        BuildFolders();
        BuildAlbums();
        BuildCountries();
        BuildSpeciesNav();
        BuildMonths();
        ApplyFilter();
        if (Photos.Count > 0)
        {
            SelectedPhoto = Photos[Math.Clamp(index, 0, Photos.Count - 1)];
        }

        PushUndo($"remove {name}", () =>
        {
            _repository.Restore(records);
            Load();
            SelectById(records[0].Id);
        });
        ShowMessage($"Removed {name} from ROSA.", "The files on disk were not changed. Undo with Ctrl+Z.",
            warning: false, "Undo", UndoCommand);
    }
}
