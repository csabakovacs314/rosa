using System.Collections.ObjectModel;
using Avalonia.Layout;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rosa.Core.Import;

namespace Rosa.Desktop.ViewModels;

public sealed record TourStep(string Title, string Text, HorizontalAlignment Horizontal, VerticalAlignment Vertical);

public sealed record ThemeOption(string Key, string Text);

/// <summary>Settings, theme, first-run tour, watched folders, narrow windows and the upgrade of older libraries.</summary>
public sealed partial class MainViewModel
{
    private readonly Queue<IReadOnlyList<string>> _queued = new();

    public IReadOnlyList<ThemeOption> ThemeOptions { get; } = new[]
    {
        new ThemeOption("System", "Use the Windows setting"),
        new ThemeOption("Light", "Light"),
        new ThemeOption("Dark", "Dark"),
    };

    [ObservableProperty]
    private ThemeOption _selectedTheme = null!;

    partial void OnSelectedThemeChanged(ThemeOption value)
    {
        Settings.Theme = value.Key;
        Ui.ApplyTheme(value.Key);
    }

    /// <summary>The app's colours changed: badges ask for their colours again.</summary>
    public void RefreshTheme()
    {
        foreach (var p in _all)
        {
            p.RefreshTheme();
        }
    }

    private void InitShell()
    {
        RefreshSpeciesLists();
        InitPlantNetFloras();
#pragma warning disable MVVMTK0034 // set without running the change handler: Load() fills Home's numbers
        _isHomeOpen = Settings.StartOnHome;
#pragma warning restore MVVMTK0034
#pragma warning disable MVVMTK0034 // default organ without running the change handler
        _selectedOrgan = PlantOrgans[0];
#pragma warning restore MVVMTK0034
        Map.MapController.MapTilerKey = Settings.MapTilerKey;
#pragma warning disable MVVMTK0034 // set without running the change handler: the window applies the theme itself at start
        _selectedTheme = ThemeOptions.FirstOrDefault(t => t.Key == Settings.Theme) ?? ThemeOptions[0];
#pragma warning restore MVVMTK0034
        foreach (var f in Settings.WatchedFolders)
        {
            WatchedFolders.Add(f);
        }

#pragma warning disable MVVMTK0034 // restore the saved state without running the change handlers
        _stackSimilar = Settings.StackSimilar;
#pragma warning restore MVVMTK0034
        BuildFavourites();

        TourSteps = new[]
        {
            new TourStep("Home and field days",
                "ROSA opens on Home. Field days brings in the photos of a day in the field from Google Drive, a folder, a zip or a phone, copies them for offline work and helps you name each plant. The five steps below lead from photos to a map. Alt+Home comes back here.",
                HorizontalAlignment.Center, VerticalAlignment.Top),
            new TourStep("Add photos",
                "Drag photos or folders onto the window, or use Add photos and Add folder. Nothing is uploaded and your original files are never changed.",
                HorizontalAlignment.Left, VerticalAlignment.Top),
            new TourStep("Filters on the left",
                "Library, Source and Folders each open a list. Needs attention shows photos with edit signs you have not marked as reviewed. You can hide screenshots everywhere at once.",
                HorizontalAlignment.Left, VerticalAlignment.Center),
            new TourStep("List, grid or map",
                "Switch views at the top right. On the map, point at a pin to see the photo, click to keep its card open. Ctrl+1, Ctrl+2 and Ctrl+3 switch too.",
                HorizontalAlignment.Right, VerticalAlignment.Top),
            new TourStep("Details and evidence",
                "The right side shows where and when a photo was taken and what the checks found. Each check has a ? button that explains it. Inspect shows all the evidence, side by side with similar files.",
                HorizontalAlignment.Right, VerticalAlignment.Center),
            new TourStep("Photos without a location",
                "Place them on the map by hand, or fill them in from a Google Maps Timeline export, Google Takeout or a GPX file with Find locations. Ctrl+Z undoes it.",
                HorizontalAlignment.Center, VerticalAlignment.Center),
        };
    }

    // ----- Narrow windows (rule R: the layout follows the window) -----

    /// <summary>Below about 1060 px the filters fold away behind a button.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNav), nameof(ShowNavToggle))]
    private bool _isCompact;

    /// <summary>The filters button of a narrow window: only where there are filters (not on Home).</summary>
    public bool ShowNavToggle => IsCompact && !ShowHome;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNav))]
    private bool _isNavOpen;

    public bool ShowNav => !IsCompact || IsNavOpen;

    [RelayCommand]
    private void ToggleNav() => IsNavOpen = !IsNavOpen;

    // ----- Settings -----

    [ObservableProperty]
    private bool _isSettingsOpen;

    public ObservableCollection<string> WatchedFolders { get; } = new();

    public bool HasWatchedFolders => WatchedFolders.Count > 0;

    public string AboutText =>
        $"ROSA {AppPaths.Version} (Real Observations, Spatially Arranged; in Spanish: Registro de Observaciones Situadas y Auténticas). Idea by Csaba Kovacs. Free for research, teaching and non-profit use. " +
        $"Checks version {Core.Checks.AuthenticityEngine.Version}. " + Core.Species.SpeciesIndex.Credits + " " +
        "Published records on figures: GBIF.org occurrence search, fetched only when you ask for them (the species and a map area are sent; no account is needed). " +
        "Place names: GeoNames (CC BY 4.0). Maps: OpenStreetMap contributors (ODbL), OpenTopoMap (CC BY-SA), " +
        "Sentinel-2 cloudless by EOX (CC BY-NC-SA 4.0, contains modified Copernicus data). Icons: Material Design Icons (Apache 2.0). " +
        "Plant recognition: the image-based plant species identification service used is based on the Pl@ntNet recognition API, " +
        "regularly updated and accessible through the site https://my.plantnet.org/ (used with your own key). " +
        "PDF: QuestPDF (Community licence). Images: ImageMagick. Metadata: MetadataExtractor. " +
        "Content Credentials: c2pa-rs and c2pa.net (MIT / Apache 2.0) with the C2PA trust list. AI pack: OpenAI CLIP and GeoCLIP (MIT) on ONNX Runtime (MIT). " +
        "Ideas from Sherloq (forensic views), Immich (search by content, albums, stacks) and geotagging tools (film strip, clock offset).";

    // ----- 0.10.0: licence (honour system) and the user's own keys for online services -----

    public bool ResearchUseConfirmed
    {
        get => Settings.ResearchUseConfirmed;
        set
        {
            if (value != Settings.ResearchUseConfirmed)
            {
                Settings.ResearchUseConfirmed = value;
                OnPropertyChanged();
            }
        }
    }

    public string MapTilerKey
    {
        get => Settings.MapTilerKey ?? "";
        set
        {
            var v = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            if (v != Settings.MapTilerKey)
            {
                Settings.MapTilerKey = v;
                Map.MapController.MapTilerKey = v;
                OnPropertyChanged();
                OnPropertyChanged(nameof(AttributionText));
                OnPropertyChanged(nameof(AttributionUrl));
            }
        }
    }

    public string PlantNetKey
    {
        get => Settings.PlantNetKey ?? "";
        set
        {
            var v = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            if (v != Settings.PlantNetKey)
            {
                Settings.PlantNetKey = v;
                OnPropertyChanged();
                if (v != null && Message?.StartsWith("Plant recognition needs", StringComparison.Ordinal) == true)
                {
                    Message = null; // the advice was followed
                }

                OnPropertyChanged(nameof(HasPlantNetKey));
                OnPropertyChanged(nameof(NeedsPlantNetKey));
            }
        }
    }

    /// <summary>Shown at start until confirmed: no dialog in the way, no data sent anywhere (rule H3: the user stays in control).</summary>
    public void ShowResearchNotice() =>
        ShowMessage("ROSA is free for research, teaching and non-profit work",
            "Using it for paid or commercial work will need a paid plan in a later version. Nothing is checked or sent: this is on trust.",
            warning: false, "I use it for research or non-profit work", ConfirmResearchUseCommand);

    [RelayCommand]
    private void ConfirmResearchUse()
    {
        ResearchUseConfirmed = true;
        ShowInfo("Thank you", "You can read this again in Settings, Licence and online services.");
    }

    [RelayCommand]
    private void OpenSettings()
    {
        IsSettingsOpen = true;
        _ = RefreshStorageAsync();
    }

    [RelayCommand]
    private void CloseSettings() => IsSettingsOpen = false;

    [RelayCommand]
    private async Task AddWatchedFolderAsync()
    {
        var folder = await Ui.PickFolderAsync("Choose a folder to watch for new photos");
        if (folder != null)
        {
            AddWatchedFolder(folder);
        }
    }

    public void AddWatchedFolder(string folder)
    {
        if (WatchedFolders.Any(f => string.Equals(f, folder, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        WatchedFolders.Add(folder);
        SaveWatched();
        // Photos already in the folder are added now; new ones as they arrive
        var known = _all.Select(p => Path.GetFullPath(p.FilePath)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missing = Services.FolderWatcher.NotYetAdded(new[] { folder }, known);
        if (missing.Count > 0)
        {
            QueueImport(missing);
        }
    }

    [RelayCommand]
    private void RemoveWatchedFolder(string folder)
    {
        WatchedFolders.Remove(folder);
        SaveWatched();
    }

    private void SaveWatched()
    {
        Settings.WatchedFolders = WatchedFolders.ToList();
        Ui.WatchFolders(Settings.WatchedFolders);
        OnPropertyChanged(nameof(HasWatchedFolders));
    }

    /// <summary>At start: photos that arrived in watched folders while the app was closed.</summary>
    public void CatchUpWatchedFolders()
    {
        Ui.WatchFolders(Settings.WatchedFolders);
        var known = _all.Select(p => Path.GetFullPath(p.FilePath)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missing = Services.FolderWatcher.NotYetAdded(Settings.WatchedFolders, known);
        if (missing.Count > 0)
        {
            QueueImport(missing);
        }
    }

    /// <summary>New files from a watched folder: added quietly now, or after the current import.</summary>
    public void QueueImport(IReadOnlyList<string> paths)
    {
        _queued.Enqueue(paths);
        _ = RunQueuedImportAsync();
    }

    private async Task RunQueuedImportAsync()
    {
        if (IsImporting || _queued.Count == 0)
        {
            return;
        }

        var all = new List<string>();
        while (_queued.Count > 0)
        {
            all.AddRange(_queued.Dequeue());
        }

        await ImportAsync(all.Distinct(StringComparer.OrdinalIgnoreCase).ToList(), quiet: true);
    }

    // ----- First-run tour (Nielsen H10) -----

    public IReadOnlyList<TourStep> TourSteps { get; private set; } = Array.Empty<TourStep>();

    [ObservableProperty]
    private bool _isTourOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CurrentTourStep), nameof(TourPositionText), nameof(TourNextText), nameof(TourHasBack))]
    private int _tourIndex;

    public TourStep CurrentTourStep => TourSteps[Math.Clamp(TourIndex, 0, TourSteps.Count - 1)];
    public string TourPositionText => $"{TourIndex + 1} of {TourSteps.Count}";
    public string TourNextText => TourIndex >= TourSteps.Count - 1 ? "Done" : "Next";
    public bool TourHasBack => TourIndex > 0;

    [RelayCommand]
    private void StartTour()
    {
        IsSettingsOpen = false;
        TourIndex = 0;
        IsTourOpen = true;
    }

    [RelayCommand]
    private void TourNext()
    {
        if (TourIndex >= TourSteps.Count - 1)
        {
            CloseTour();
        }
        else
        {
            TourIndex++;
        }
    }

    [RelayCommand]
    private void TourBack()
    {
        if (TourIndex > 0)
        {
            TourIndex--;
        }
    }

    [RelayCommand]
    private void CloseTour()
    {
        IsTourOpen = false;
        Settings.TourDone = true;
    }

    // ----- Libraries made by an older version -----

    [ObservableProperty]
    private bool _isUpgrading;

    /// <summary>
    /// Adds what this version knows to photos added before: place names, source labels and perceptual hashes.
    /// Runs in the background; the checks themselves are only run again when the user asks (Check again).
    /// </summary>
    public async Task UpgradeLibraryAsync()
    {
        var records = _all.Select(p => p.Record).ToList();
        if (IsUpgrading)
        {
            return;
        }

        IsUpgrading = true;
        var keepStatus = StatusText;
        var progress = new Progress<ImportProgress>(p =>
            StatusText = $"Updating {p.Done} of {p.Total} photos for this version: place names and similar files...");
        try
        {
            var changed = await Importer.UpgradeAsync(records, progress);
            if (changed > 0 && !IsImporting)
            {
                var current = SelectedPhoto?.Id;
                Load();
                if (current is { } id)
                {
                    SelectById(id);
                }
            }
        }
        finally
        {
            IsUpgrading = false;
            if (StatusText.StartsWith("Updating", StringComparison.Ordinal))
            {
                StatusText = keepStatus;
                UpdateCounts();
            }

            StartAnalysis(); // text and picture analysis after the upgrade, in the background
        }
    }

    /// <summary>
    /// First start of 0.10.0: unpacks the plant name list and the invasive species lists (about 20 seconds, once).
    /// The app works meanwhile; species names are checked as soon as it is done.
    /// </summary>
    public async Task PrepareSpeciesAsync()
    {
        if (Core.Species.SpeciesIndex.Shared is not { } ix)
        {
            return;
        }

        if (!ix.IsReady)
        {
            var keep = StatusText;
            StatusText = "Preparing the plant name list and invasive species lists (first start of this version only)...";
            try
            {
                await ix.EnsureReadyAsync();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
            {
                ShowMessage("The plant name list could not be prepared", ex.Message + " Species names are not checked in this session.", warning: true);
                return;
            }
            finally
            {
                if (StatusText.StartsWith("Preparing the plant", StringComparison.Ordinal))
                {
                    StatusText = keep;
                    UpdateCounts();
                }
            }
        }

        RefreshSpeciesLists();
        Figures.SpeciesReady();
        FillSpeciesFromTags();
        RefreshPlantPanel();
    }
}
