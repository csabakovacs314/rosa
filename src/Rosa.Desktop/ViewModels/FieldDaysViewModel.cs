using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rosa.Core.Field;
using Rosa.Core.Figures;
using Rosa.Core.Models;
using Rosa.Desktop.Services;

namespace Rosa.Desktop.ViewModels;

/// <summary>A place in "Where are the photos?": a folder found on this PC, a remembered one, or an action.</summary>
public sealed class SourceItem
{
    public SourceItem(string label, string detail, string iconKey, IRelayCommand choose, string? path = null, bool recent = false)
    {
        Label = label;
        Detail = detail;
        Path = path;
        IsRecent = recent;
        Icon = Application.Current?.FindResource(iconKey) as Geometry;
        ChooseCommand = choose;
    }

    public string Label { get; }
    public string Detail { get; }
    public string? Path { get; }
    public bool IsRecent { get; }
    public Geometry? Icon { get; }
    public IRelayCommand ChooseCommand { get; }
    public string AccessibleName => $"{Label}: {Detail}";
}

/// <summary>A day with photos in the chosen source ("Sat 21 Nov · 84"), for picking the day with one click.</summary>
public sealed partial class DayChip : ObservableObject
{
    public DayChip(DateOnly day, int count, IRelayCommand pick)
    {
        Day = day;
        Count = count;
        PickCommand = pick;
    }

    public DateOnly Day { get; }
    public int Count { get; }
    public IRelayCommand PickCommand { get; }
    public string Text => $"{Day.ToString("ddd d MMM", Rosa.Core.Text.L.UiCulture)} · {Count.ToString("N0", CultureInfo.InvariantCulture)}";
    public string AccessibleName => $"{FieldFilter.Day(Day)}: {Count} photos";

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>A saved field day, to open again.</summary>
public sealed class RecentDayItem
{
    public RecentDayItem(FieldDay day, int photos, IRelayCommand open, IRelayCommand delete)
    {
        Day = day;
        Detail = $"{(photos == 1 ? "1 photo" : $"{photos.ToString("N0", CultureInfo.InvariantCulture)} photos")} · {day.SourceLabel}";
        OpenCommand = open;
        DeleteCommand = delete;
    }

    public FieldDay Day { get; }
    public string Title => Day.Name;
    public string Detail { get; }
    public IRelayCommand OpenCommand { get; }
    public IRelayCommand DeleteCommand { get; }
    public string OpenName => $"Open the field day {Day.Name}";
    public string DeleteName => $"Delete the field day {Day.Name}";
}

/// <summary>An area to limit the field work to: a favourite place, the area of a study, an earlier field day.</summary>
public sealed record AreaChoice(string Name, double Latitude, double Longitude, double RadiusM)
{
    public override string ToString() => Rosa.Core.Text.L.T(Name);
}

public enum FieldStep
{
    Where,
    Which,
    Waiting,
    Copying,
}

/// <summary>
/// 0.15.0, field days. The dialog that opens first: where the photos of the field day are (Google Drive for desktop,
/// a folder, a zip downloaded from a cloud's website, an SD card or phone, or the library) and which field work they
/// belong to (a day, dates, an area). A preview says what will happen; then the photos are copied into their own
/// folder (so the field day works offline), added to the library and opened on the field day screen.
/// </summary>
public sealed partial class FieldDaysViewModel : ObservableObject
{
    public const string DriveUrl = "https://drive.google.com/drive/my-drive";
    public const string DriveForDesktopUrl = "https://www.google.com/drive/download/";

    private readonly MainViewModel _main;
    private FieldSourceReader? _reader;
    private List<FieldCandidate> _candidates = new();
    private CancellationTokenSource? _cts;
    private CancellationTokenSource? _previewCts;
    private CancellationTokenSource? _waitCts;
    private FieldScanResult? _result;
    private ZipPickup? _pickup;
    private bool _settingFilter;
    private int _previewVersion;

    public FieldDaysViewModel(MainViewModel main)
    {
        _main = main;
        Screen = new FieldDayViewModel(main, this);
    }

    /// <summary>The field day screen (opens after the dialog).</summary>
    public FieldDayViewModel Screen { get; }

    public ObservableCollection<SourceItem> Places { get; } = new();
    public ObservableCollection<RecentDayItem> Recent { get; } = new();
    public ObservableCollection<DayChip> Days { get; } = new();
    public ObservableCollection<AreaChoice> KnownAreas { get; } = new();
    public IReadOnlyList<string> DateModes { get; } = new[] { "One day", "From and to", "All dates" };
    public IReadOnlyList<double> Radii { get; } = new double[] { 100, 250, 500, 1000, 2000, 5000, 10000 };

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWhere), nameof(IsWhich), nameof(IsWaiting), nameof(IsCopying), nameof(Title), nameof(StepText))]
    private FieldStep _step;

    public bool IsWhere => Step == FieldStep.Where;
    public bool IsWhich => Step == FieldStep.Which;
    public bool IsWaiting => Step == FieldStep.Waiting;
    public bool IsCopying => Step == FieldStep.Copying;
    public bool HasRecent => Recent.Count > 0;

    public string Title => Step switch
    {
        FieldStep.Which => "Which field work?",
        FieldStep.Waiting => "Waiting for the download",
        FieldStep.Copying => "Copying the photos",
        _ => "Where are the photos of this field day?",
    };

    public string StepText => Step switch
    {
        FieldStep.Which => "Step 2 of 2. Choose the day, the dates or the area. Nothing is copied until you say so.",
        FieldStep.Waiting => _fromPhotos
            ? "Download the photos in your browser. ROSA takes the zip from your Downloads folder by itself."
            : "Download the folder in your browser. ROSA takes the zip from your Downloads folder by itself.",
        FieldStep.Copying => "The photos are copied unchanged into their own folder, so the field day also works offline.",
        _ => "Step 1 of 2. ROSA only reads the photos there; it never changes or deletes them.",
    };

    // ----- the chosen source -----

    [ObservableProperty]
    private FieldSourceKind _sourceKind;

    [ObservableProperty]
    private string _sourceLabel = "";

    [ObservableProperty]
    private string _sourcePath = "";

    private IReadOnlyList<string> _sourcePaths = Array.Empty<string>();

    public bool IsFolderSource => SourceKind == FieldSourceKind.Folder;
    public bool IsLibrarySource => SourceKind == FieldSourceKind.Library;

    [ObservableProperty]
    private bool _onlyNotRecords = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasListing))]
    private string _listingText = "";

    public bool HasListing => ListingText.Length > 0;

    [ObservableProperty]
    private bool _isBusy;

    // ----- which field work -----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOneDay), nameof(IsRange))]
    private int _dateMode;

    public bool IsOneDay => DateMode == 0;
    public bool IsRange => DateMode == 1;

    [ObservableProperty]
    private DateTime? _day;

    [ObservableProperty]
    private DateTime? _fromDate;

    [ObservableProperty]
    private DateTime? _toDate;

    [ObservableProperty]
    private bool _useArea;

    [ObservableProperty]
    private AreaChoice? _knownArea;

    [ObservableProperty]
    private string _areaLat = "";

    [ObservableProperty]
    private string _areaLon = "";

    [ObservableProperty]
    private double _areaRadiusM = 1000;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAreaError))]
    private string _areaError = "";

    public bool HasAreaError => AreaError.Length > 0;

    // ----- preview and copying -----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPreview))]
    private string _previewText = "";

    public bool HasPreview => PreviewText.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPreviewWarning))]
    private string _previewWarning = "";

    public bool HasPreviewWarning => PreviewWarning.Length > 0;

    [ObservableProperty]
    private bool _isPreviewing;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CopyAndScanCommand))]
    private bool _canCopy;

    [ObservableProperty]
    private string _copyText = "Copy and scan";

    [ObservableProperty]
    private string _dayName = "";

    [ObservableProperty]
    private string _recorder = "";

    [ObservableProperty]
    private int _progressDone;

    [ObservableProperty]
    private int _progressTotal = 1;

    [ObservableProperty]
    private string _progressText = "";

    [ObservableProperty]
    private string _waitText = "";

    // ----- upload check -----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUploadResult))]
    private string _uploadHeadline = "";

    [ObservableProperty]
    private string _uploadDetail = "";

    [ObservableProperty]
    private bool _uploadOk;

    public bool HasUploadResult => UploadHeadline.Length > 0;

    // ======================================================================

    /// <summary>Opens field days: the last one when the setting says so, else the dialog.</summary>
    public void Open()
    {
        if (_main.Settings.FieldOpenLast && _main.Settings.LastFieldDayId is { } last && _main.Repository.GetFieldDay(last) is { } day)
        {
            Screen.Open(day);
            return;
        }

        ShowDialog();
    }

    /// <summary>The dialog at step 1.</summary>
    public void ShowDialog()
    {
        CancelWork();
        ResetSource();
        Recorder = _main.Settings.FieldRecorder ?? "";
        UploadHeadline = "";
        UploadDetail = "";
        LoadPlaces();
        LoadRecent();
        Step = FieldStep.Where;
        IsOpen = true;
    }

    private void LoadPlaces()
    {
        Places.Clear();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in _main.Settings.FieldSources.OrderByDescending(r => r.UsedUtc).Take(4))
        {
            if (Directory.Exists(r.Path) && seen.Add(r.Path))
            {
                var path = r.Path;
                var label = r.Label;
                Places.Add(new SourceItem(r.Label, $"Used {Ago(r.UsedUtc)} · {path}", IconOf(r.Kind),
                    new AsyncRelayCommand(() => ChooseFolderAsync(path, label)), path, recent: true));
            }
        }

        List<SourcePlace> found;
        try
        {
            found = FieldSources.Find(KnownFolders.Home, Environment.GetEnvironmentVariable, KnownFolders.Drives());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            found = new();
        }

        foreach (var f in found.Where(f => seen.Add(f.Path)))
        {
            var place = f;
            Places.Add(new SourceItem(f.Label, f.Detail, IconOf(f.Kind.ToString()), new AsyncRelayCommand(() => ChooseFolderAsync(place.Path, place.Label)), f.Path));
        }

        OnPropertyChanged(nameof(HasDriveForDesktop));
        OnPropertyChanged(nameof(DriveText));
    }

    private static string IconOf(string kind) => kind switch
    {
        nameof(SourcePlaceKind.Device) => "IconImage",
        nameof(SourcePlaceKind.GoogleDrive) or nameof(SourcePlaceKind.OneDrive) or nameof(SourcePlaceKind.Dropbox) or nameof(SourcePlaceKind.ICloud) => "IconLayers",
        _ => "IconFolder",
    };

    private static string Ago(DateTime utc)
    {
        var d = DateTime.UtcNow - utc;
        return d.TotalHours < 24 ? "today" : d.TotalDays < 2 ? "yesterday" : $"{(int)d.TotalDays} days ago";
    }

    /// <summary>True when Google Drive for desktop was found on this PC.</summary>
    public bool HasDriveForDesktop => Places.Any(p => p.Label == "Google Drive");

    public string DriveText => HasDriveForDesktop
        ? "Google Drive for desktop is on this PC: choose its folder above. Or download a folder from the website:"
        : "Google Drive for desktop is not on this PC. Download the field day's folder from the website instead; ROSA picks up the zip by itself.";

    private void LoadRecent()
    {
        Recent.Clear();
        foreach (var d in _main.Repository.GetFieldDays().Take(6))
        {
            var day = d;
            Recent.Add(new RecentDayItem(d, _main.Repository.GetFieldPhotos(d.Id).Count,
                new RelayCommand(() => OpenSaved(day)), new AsyncRelayCommand(() => DeleteDayAsync(day))));
        }

        OnPropertyChanged(nameof(HasRecent));
    }

    private void OpenSaved(FieldDay day)
    {
        CancelWork();
        IsOpen = false;
        Screen.Open(day);
    }

    /// <summary>
    /// 0.16.4: Delete field day: the field day leaves ROSA, with the photos ROSA copied for it (out of the library, their
    /// files to the Recycle Bin). Photos that were in the library before stay, and so do records added to studies.
    /// </summary>
    public async Task<bool> DeleteDayAsync(FieldDay day)
    {
        var ids = _main.Repository.GetFieldPhotos(day.Id).Select(p => p.PhotoId).ToHashSet();
        var photos = _main.AllPhotos.Where(p => ids.Contains(p.Id)).ToList();
        var folder = day.Folder.Length > 0 ? Path.GetFullPath(day.Folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar : null;
        var copies = folder == null ? new List<PhotoItemViewModel>() : photos.Where(p => Path.GetFullPath(p.Record.FilePath).StartsWith(folder, StringComparison.OrdinalIgnoreCase)).ToList();
        var kept = photos.Count - copies.Count;
        var what = copies.Count switch
        {
            0 => "No photos were copied for it.",
            1 => "The 1 photo copied for it leaves ROSA, and its file goes to the Recycle Bin.",
            _ => $"The {copies.Count} photos copied for it leave ROSA, and their files go to the Recycle Bin.",
        };
        var stays = kept switch
        {
            0 => "Records already added to a study stay.",
            1 => "1 photo that was in the library before stays there. Records already added to a study stay.",
            _ => $"{kept} photos that were in the library before stay there. Records already added to a study stay.",
        };
        if (!await _main.Ui.ConfirmAsync($"Delete the field day \"{day.Name}\"?",
                $"{what}\n{stays}\nThe photos on the phone or in Google Drive are not touched.", "Delete"))
        {
            return false;
        }

        if (Screen.IsOpen && Screen.Day?.Id == day.Id)
        {
            Screen.Close();
        }

        _main.RemovePhotosQuietly(copies.Select(p => p.Id).ToList());
        var left = await Task.Run(() => RecycleBin.Send(copies.Select(p => p.Record.FilePath)));
        _main.Repository.DeleteFieldDay(day.Id);
        if (day.Folder.Length > 0)
        {
            RecycleBin.RemoveIfEmpty(day.Folder);
        }

        if (_main.Settings.LastFieldDayId == day.Id)
        {
            _main.Settings.LastFieldDayId = null;
        }

        LoadRecent();
        if (left.Count == 0)
        {
            _main.ShowInfo($"Deleted the field day \"{day.Name}\".", copies.Count == 0 ? null : "The copied photos are in the Recycle Bin.");
        }
        else
        {
            _main.ShowMessage($"Deleted the field day \"{day.Name}\". Some files are in use and stay:", string.Join("\n", left), warning: true);
        }

        return true;
    }

    // ----- step 1: choosing a source -----

    [RelayCommand]
    private async Task PickFolderAsync()
    {
        var folder = await _main.Ui.PickFolderAsync("Folder with the field day's photos (subfolders too)");
        if (folder != null)
        {
            await ChooseFolderAsync(folder, null);
        }
    }

    /// <summary>0.16.3: one or more photo files (a photo copied from the phone later, a few from a colleague).</summary>
    [RelayCommand]
    private async Task PickPhotoFilesAsync()
    {
        var files = await _main.Ui.PickPhotosAsync();
        if (files.Count > 0)
        {
            await ChoosePhotoFilesAsync(files);
        }
    }

    public Task ChoosePhotoFilesAsync(IReadOnlyList<string> files) =>
        ChooseAsync(FieldSourceKind.Folder, files, files.Count == 1 ? Path.GetFileName(files[0]) : $"{files.Count} photos");

    [RelayCommand]
    private async Task PickZipAsync()
    {
        var zip = await _main.Ui.PickFileAsync("Zip file with the field day's photos", "zip", "Zip files");
        if (zip != null)
        {
            await ChooseZipsAsync(PartsOf(zip), "Zip file");
        }
    }

    /// <summary>All parts of a split download (name-001.zip, name-002.zip) when one of them is chosen.</summary>
    public static IReadOnlyList<string> PartsOf(string zip)
    {
        var dir = Path.GetDirectoryName(zip) ?? ".";
        return ZipPickup.PartPrefix(Path.GetFileName(zip)) is { } prefix
            ? Directory.EnumerateFiles(dir, "*.zip").Where(f => string.Equals(ZipPickup.PartPrefix(Path.GetFileName(f)), prefix, StringComparison.OrdinalIgnoreCase))
                .Order(StringComparer.OrdinalIgnoreCase).ToList()
            : new[] { zip };
    }

    public Task ChooseFolderAsync(string folder, string? label)
    {
        var name = label ?? Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        return ChooseAsync(FieldSourceKind.Folder, new[] { folder }, string.IsNullOrEmpty(name) ? folder : name);
    }

    public Task ChooseZipsAsync(IReadOnlyList<string> zips, string label) => ChooseAsync(FieldSourceKind.Zip, zips, label);

    [RelayCommand]
    private Task ChooseLibrary() => ChooseAsync(FieldSourceKind.Library, Array.Empty<string>(), "Photos already in ROSA");

    private async Task ChooseAsync(FieldSourceKind kind, IReadOnlyList<string> paths, string label)
    {
        CancelWork();
        ResetSource();
        SourceKind = kind;
        _sourcePaths = paths;
        SourceLabel = label;
        SourcePath = kind switch
        {
            FieldSourceKind.Zip => paths.Count == 1 ? paths[0] : $"{paths.Count} zip files: {string.Join(", ", paths.Select(Path.GetFileName))}",
            FieldSourceKind.Library => $"{_main.AllPhotos.Count.ToString("N0", CultureInfo.InvariantCulture)} photos in the library",
            _ when paths.Count > 1 => $"{paths.Count} photos: {string.Join(", ", paths.Take(3).Select(Path.GetFileName))}{(paths.Count > 3 ? ", ..." : "")}",
            _ => paths[0],
        };
        OnPropertyChanged(nameof(IsFolderSource));
        OnPropertyChanged(nameof(IsLibrarySource));
        LoadAreas();
        Step = FieldStep.Which;
        await ListAsync();
    }

    private void ResetSource()
    {
        _reader?.Dispose();
        _reader = null;
        _candidates = new();
        _result = null;
        Days.Clear();
        ListingText = "";
        PreviewText = "";
        PreviewWarning = "";
        CanCopy = false;
        CopyText = "Copy and scan";
        DayName = "";
    }

    private void LoadAreas()
    {
        KnownAreas.Clear();
        foreach (var f in _main.Settings.FavouritePlaces)
        {
            KnownAreas.Add(new AreaChoice($"{f.Name} (favourite place)", f.Latitude, f.Longitude, 1000));
        }

        foreach (var d in _main.Repository.GetFieldDays().Take(10))
        {
            if (d.Filter.Area is { } a)
            {
                KnownAreas.Add(new AreaChoice($"{a.Label ?? d.Name} (field day)", a.Latitude, a.Longitude, a.RadiusM));
            }
        }

        foreach (var s in _main.Repository.GetStudies())
        {
            var recs = _main.Repository.GetRecords(s.Id);
            if (recs.Count > 0)
            {
                var lat = recs.Average(r => r.Latitude);
                var lon = recs.Average(r => r.Longitude);
                var far = recs.Max(r => GeoMath.DistanceM(lat, lon, r.Latitude, r.Longitude));
                KnownAreas.Add(new AreaChoice($"{s.Name} (study)", lat, lon, Radii.FirstOrDefault(x => x >= far + 100, Radii[^1])));
            }
        }
    }

    /// <summary>Lists the source and the days that have photos (cheap: names first, no downloads).</summary>
    private async Task ListAsync()
    {
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        IsBusy = true;
        ListingText = "Looking at the photos there...";
        try
        {
            SortedDictionary<DateOnly, int> days;
            if (SourceKind == FieldSourceKind.Library)
            {
                days = new SortedDictionary<DateOnly, int>();
                foreach (var p in LibraryCandidates())
                {
                    var d = DateOnly.FromDateTime(p.Record.TakenLocal!.Value);
                    days[d] = days.TryGetValue(d, out var n) ? n + 1 : 1;
                }
            }
            else
            {
                _reader = new FieldSourceReader(SourceKind, _sourcePaths);
                var reader = _reader;
                var progress = new Progress<int>(i => ListingText = $"Reading the dates: {i.ToString("N0", CultureInfo.InvariantCulture)} of {_candidates.Count.ToString("N0", CultureInfo.InvariantCulture)}...");
                (_candidates, days) = await Task.Run(() =>
                {
                    var list = reader.List(ct);
                    _candidates = list;
                    return (list, FieldScanner.Days(reader, list, progress, ct));
                }, ct);
            }

            ct.ThrowIfCancellationRequested();
            Days.Clear();
            foreach (var (d, n) in days.Reverse().Take(60))
            {
                var day = d;
                Days.Add(new DayChip(d, n, new RelayCommand(() => PickDay(day))));
            }

            var total = SourceKind == FieldSourceKind.Library ? days.Values.Sum() : _candidates.Count;
            var online = SourceKind == FieldSourceKind.Library ? 0 : _candidates.Count(c => c.Day == null && c.OnlineOnly);
            var noDate = SourceKind == FieldSourceKind.Library ? 0 : _candidates.Count(c => c.Day == null && !c.OnlineOnly);
            string N(int n) => n.ToString("N0", CultureInfo.InvariantCulture);
            ListingText = total == 0
                ? (SourceKind == FieldSourceKind.Library ? "No photos with a capture time are waiting in the library." : "No photos found there. JPEG, HEIC, PNG, WebP, TIFF and camera raw files are read.")
                : $"{N(total)} photos, on {days.Count} {(days.Count == 1 ? "day" : "days")}." +
                  (noDate > 0 ? $" {(noDate == 1 ? "1 has" : $"{N(noDate)} have")} no capture date (screenshots, copies from chat apps)." : "") +
                  (online > 0 ? $" {(online == 1 ? "1 is" : $"{N(online)} are")} online only without a date in the name: downloaded only when it may belong to the field work." : "");

            // the newest day is the usual case: chosen already
            _settingFilter = true;
            DateMode = Days.Count > 0 ? 0 : 2;
            Day = Days.FirstOrDefault()?.Day.ToDateTime(TimeOnly.MinValue);
            FromDate = Days.LastOrDefault()?.Day.ToDateTime(TimeOnly.MinValue);
            ToDate = Days.FirstOrDefault()?.Day.ToDateTime(TimeOnly.MinValue);
            _settingFilter = false;
            MarkDay();
            await PreviewAsync();
        }
        catch (OperationCanceledException)
        {
            ListingText = "Stopped.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            ListingText = $"The source could not be read: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void PickDay(DateOnly day)
    {
        _settingFilter = true;
        DateMode = 0;
        Day = day.ToDateTime(TimeOnly.MinValue);
        _settingFilter = false;
        MarkDay();
        _ = PreviewAsync();
    }

    private void MarkDay()
    {
        foreach (var c in Days)
        {
            c.IsSelected = DateMode == 0 && Day is { } d && DateOnly.FromDateTime(d) == c.Day;
        }
    }

    partial void OnDateModeChanged(int value) => FilterChanged();

    partial void OnDayChanged(DateTime? value) => FilterChanged();

    partial void OnFromDateChanged(DateTime? value) => FilterChanged();

    partial void OnToDateChanged(DateTime? value) => FilterChanged();

    partial void OnUseAreaChanged(bool value) => FilterChanged();

    partial void OnAreaRadiusMChanged(double value) => FilterChanged();

    partial void OnAreaLatChanged(string value) => FilterChanged();

    partial void OnAreaLonChanged(string value) => FilterChanged();

    partial void OnOnlyNotRecordsChanged(bool value) => FilterChanged();

    partial void OnKnownAreaChanged(AreaChoice? value)
    {
        if (value == null)
        {
            return;
        }

        _settingFilter = true;
        AreaLat = value.Latitude.ToString("0.00000", CultureInfo.InvariantCulture);
        AreaLon = value.Longitude.ToString("0.00000", CultureInfo.InvariantCulture);
        AreaRadiusM = value.RadiusM;
        UseArea = true;
        _settingFilter = false;
        FilterChanged();
    }

    /// <summary>The middle of the photos of the chosen day as the area, to narrow a day with several places down to one.</summary>
    [RelayCommand]
    private void AreaFromPhotos()
    {
        var located = _result?.Chosen.Where(c => c.Record?.HasLocation == true).Select(c => c.Record!).ToList();
        if (located is not { Count: > 0 })
        {
            AreaError = "Preview photos with a location first; their middle becomes the area.";
            return;
        }

        _settingFilter = true;
        AreaLat = located.Average(p => p.Latitude!.Value).ToString("0.00000", CultureInfo.InvariantCulture);
        AreaLon = located.Average(p => p.Longitude!.Value).ToString("0.00000", CultureInfo.InvariantCulture);
        UseArea = true;
        _settingFilter = false;
        FilterChanged();
    }

    private void FilterChanged()
    {
        if (_settingFilter || Step != FieldStep.Which)
        {
            return;
        }

        MarkDay();
        _ = PreviewAsync();
    }

    /// <summary>The filter as chosen; null (with AreaError set) when the area is not readable.</summary>
    public FieldFilter? CurrentFilter()
    {
        DateOnly? from = null, to = null;
        switch (DateMode)
        {
            case 0 when Day is { } d:
                from = to = DateOnly.FromDateTime(d);
                break;
            case 1:
                from = FromDate is { } f ? DateOnly.FromDateTime(f) : null;
                to = ToDate is { } t ? DateOnly.FromDateTime(t) : null;
                if (from > to)
                {
                    (from, to) = (to, from);
                }

                break;
        }

        FieldArea? area = null;
        AreaError = "";
        if (UseArea)
        {
            if (!double.TryParse(AreaLat.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var lat) || lat is < -90 or > 90 ||
                !double.TryParse(AreaLon.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var lon) || lon is < -180 or > 180)
            {
                AreaError = "Type the middle of the area as latitude and longitude in degrees (51.8853 and -8.5874), or choose a known place.";
                return null;
            }

            var label = KnownArea is { } k && Math.Abs(k.Latitude - lat) < 1e-5 && Math.Abs(k.Longitude - lon) < 1e-5
                ? k.Name[..(k.Name.LastIndexOf(" (", StringComparison.Ordinal) is var i and > 0 ? i : k.Name.Length)]
                : Rosa.Core.Places.PlaceIndex.Shared.Nearest(lat, lon)?.Name;
            area = new FieldArea(lat, lon, AreaRadiusM, label);
        }

        return new FieldFilter(from, to, area);
    }

    /// <summary>Reads what belongs to the field work and says what will happen (nothing is copied yet).</summary>
    public async Task PreviewAsync()
    {
        _previewCts?.Cancel();
        var cts = _previewCts = new CancellationTokenSource();
        var ct = cts.Token;
        var version = ++_previewVersion;
        CanCopy = false;
        PreviewWarning = "";
        if (CurrentFilter() is not { } filter)
        {
            PreviewText = "";
            return;
        }

        IsPreviewing = true;
        PreviewText = "Looking at the photos of this field work...";
        try
        {
            FieldScanResult result;
            if (SourceKind == FieldSourceKind.Library)
            {
                result = LibraryResult(filter);
            }
            else
            {
                if (_reader is not { } reader)
                {
                    return;
                }

                var bySha = _main.AllPhotos.Where(p => !string.IsNullOrEmpty(p.Record.Sha256)).GroupBy(p => p.Record.Sha256)
                    .ToDictionary(g => g.Key, g => g.First().Id);
                var candidates = _candidates;
                var progress = new Progress<int>(i =>
                {
                    if (version == _previewVersion)
                    {
                        PreviewText = $"Looking at the photos of this field work: {i.ToString("N0", CultureInfo.InvariantCulture)} of {candidates.Count.ToString("N0", CultureInfo.InvariantCulture)}...";
                    }
                });
                result = await Task.Run(() =>
                {
                    lock (reader)
                    {
                        return FieldScanner.Select(reader, candidates, filter, sha => bySha.TryGetValue(sha, out var id) ? id : null, progress, ct);
                    }
                }, ct);
            }

            if (version != _previewVersion)
            {
                return;
            }

            _result = result;
            var what = filter.Text;
            PreviewText = result.Chosen.Count == 0 ? $"{what}: {result.Text}" : $"{FieldFilterText(filter)}: {result.Text}";
            if (result.Chosen.Count > 0 && result.WithoutLocation * 2 > result.Chosen.Count)
            {
                PreviewWarning = $"Most of these photos have no location. The way they were uploaded may remove it, or the camera does not save it. " +
                                 "Use \"Check the newest photo\" to find out, or add a phone timeline or GPX track later on the field day screen.";
            }

            CanCopy = result.Chosen.Count > 0;
            var copy = result.ToCopy.Count();
            CopyText = copy == 0
                ? (result.Chosen.Count == 1 ? "Open 1 photo" : $"Open {result.Chosen.Count.ToString("N0", CultureInfo.InvariantCulture)} photos")
                : $"Copy and scan {result.Chosen.Count.ToString("N0", CultureInfo.InvariantCulture)} {(result.Chosen.Count == 1 ? "photo" : "photos")}";
            DayName = DefaultName(filter, result);
        }
        catch (OperationCanceledException)
        {
            // a newer choice is being previewed
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            if (version == _previewVersion)
            {
                PreviewText = $"The photos could not be read: {ex.Message}";
            }
        }
        finally
        {
            if (version == _previewVersion)
            {
                IsPreviewing = false;
            }
        }
    }

    private static string FieldFilterText(FieldFilter f) => char.ToUpperInvariant(f.Text[0]) + f.Text[1..];

    private string DefaultName(FieldFilter filter, FieldScanResult result)
    {
        var records = result.Chosen.Select(c => c.Record).OfType<PhotoRecord>().ToList();
        var place = filter.Area?.Label ?? FieldHelp.PlaceOf(records);
        var dates = records.Where(r => r.TakenLocal != null).Select(r => DateOnly.FromDateTime(r.TakenLocal!.Value)).ToList();
        var first = filter.From ?? (dates.Count > 0 ? dates.Min() : null);
        var last = filter.To ?? (dates.Count > 0 ? dates.Max() : null);
        var when = first is { } f && last is { } l && f != l
            ? new FieldFilter(f, l, null).Text
            : first is { } one ? FieldFilter.Day(one) : "Field work";
        return place.Length > 0 ? $"{when}, {place}" : when;
    }

    // ----- library as a source (the 0.14 inbox) -----

    private IEnumerable<PhotoItemViewModel> LibraryCandidates()
    {
        var inStudies = OnlyNotRecords ? _main.Repository.PhotoIdsInStudies() : new HashSet<long>();
        return _main.AllPhotos.Where(p => p.Record.TakenLocal != null && p.Record.Source != Rosa.Core.Models.SourceKind.ScreenshotOrGraphic && !inStudies.Contains(p.Id));
    }

    private FieldScanResult LibraryResult(FieldFilter filter)
    {
        var result = new FieldScanResult();
        var list = LibraryCandidates().ToList();
        result.Seen = list.Count;
        var pending = new List<FieldCandidate>();
        foreach (var p in list)
        {
            var c = new FieldCandidate
            {
                Path = p.FilePath, Size = p.Record.FileSize, Record = p.Record, Sha256 = p.Record.Sha256, ExistingPhotoId = p.Id,
                Day = DateOnly.FromDateTime(p.Record.TakenLocal!.Value),
            };
            if (!filter.InDates(c.Day!.Value))
            {
                result.OutsideDates++;
            }
            else if (filter.Area is { } a && p.HasLocation && !a.Contains(p.Record.Latitude!.Value, p.Record.Longitude!.Value))
            {
                result.OutsideArea++;
            }
            else if (filter.Area != null && !p.HasLocation)
            {
                pending.Add(c);
            }
            else
            {
                result.Chosen.Add(c);
            }
        }

        var times = result.Chosen.Select(c => c.Record!.TakenLocal!.Value).ToList();
        result.Chosen.AddRange(pending.Where(c => times.Any(t => Math.Abs((t - c.Record!.TakenLocal!.Value).TotalMinutes) <= FieldScanner.NearInTimeMinutes)));
        result.Chosen.Sort((a, b) => Nullable.Compare(a.Record!.TakenLocal, b.Record!.TakenLocal));
        return result;
    }

    // ----- copying and opening -----

    /// <summary>Where field day copies go: Settings, else "Field days" next to the library.</summary>
    public string FieldDaysRoot => _main.Settings.FieldDaysFolder is { Length: > 0 } f
        ? f
        : Path.Combine(Path.GetDirectoryName(_main.Repository.DatabasePath) ?? AppPaths.DataFolder, "Field days");

    [RelayCommand(CanExecute = nameof(CanCopy))]
    private async Task CopyAndScanAsync()
    {
        if (_result is not { Chosen.Count: > 0 } result || CurrentFilter() is not { } filter)
        {
            return;
        }

        if (_main.IsImporting)
        {
            _main.ShowMessage("Photos are being added already.", "Wait until that has finished, then try again.", warning: true);
            return;
        }

        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        var day = new FieldDay
        {
            Name = DayName.Trim().Length > 0 ? DayName.Trim() : DefaultName(filter, result),
            SourceKind = SourceKind,
            SourcePath = string.Join("|", _sourcePaths),
            SourceLabel = SourceLabel,
            Recorder = Recorder.Trim().Length > 0 ? Recorder.Trim() : null,
            LastScanUtc = DateTime.UtcNow,
        };
        day.SetFilter(filter);
        var toCopy = result.ToCopy.ToList();
        Step = FieldStep.Copying;
        ProgressDone = 0;
        ProgressTotal = Math.Max(1, toCopy.Count);
        ProgressText = toCopy.Count == 0 ? "Opening..." : $"Copying 0 of {toCopy.Count.ToString("N0", CultureInfo.InvariantCulture)}...";
        var made = new List<string>();
        try
        {
            if (toCopy.Count > 0 && _reader is { } reader)
            {
                var first = result.Chosen.Select(c => c.Day).FirstOrDefault(d => d != null) ?? filter.From;
                var folder = UniqueFolder(Path.Combine(FieldDaysRoot, FieldDay.FolderName(first, filter.Area?.Label ?? FieldHelp.PlaceOf(result.Chosen.Select(c => c.Record).OfType<PhotoRecord>()))));
                day.Folder = folder;
                var progress = new Progress<int>(i =>
                {
                    ProgressDone = i;
                    ProgressText = $"Copying {i.ToString("N0", CultureInfo.InvariantCulture)} of {toCopy.Count.ToString("N0", CultureInfo.InvariantCulture)}...";
                });
                made = await Task.Run(() =>
                {
                    lock (reader)
                    {
                        return FieldScanner.Copy(reader, result, folder, progress, ct);
                    }
                }, ct);
                ProgressText = "Adding them to the library...";
                await _main.ImportAsync(made, quiet: true, silent: true);
            }

            var photos = PhotosOf(result);
            if (photos.Count == 0)
            {
                _main.ShowMessage("The photos could not be added to the library.", "They are in " + day.Folder + ".", warning: true);
                Step = FieldStep.Which;
                return;
            }

            _main.Repository.SaveFieldDay(day);
            var plants = PlantGrouper.Group(photos.Select(p => p.Record));
            _main.Repository.SaveFieldPhotos(day.Id, photos.Select(p => new FieldPhoto(p.Id, plants.TryGetValue(p.Id, out var n) ? n : 0, null)));
            Remember(day);
            IsOpen = false;
            Step = FieldStep.Where;
            Screen.Open(day);
            _main.RefreshHome();
        }
        catch (OperationCanceledException)
        {
            _main.ShowMessage("Copying stopped.", made.Count > 0 ? "The photos copied so far were removed again." : null, warning: false);
            Step = FieldStep.Which;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _main.ShowMessage("The photos could not be copied.", ex.Message + " Check that there is free space and that the folder can be written to (Settings, Field days).", warning: true);
            Step = FieldStep.Which;
        }
    }

    /// <summary>The library photos of a scan result: copied ones by their content, earlier ones by their id.</summary>
    internal List<PhotoItemViewModel> PhotosOf(FieldScanResult result)
    {
        var bySha = _main.AllPhotos.Where(p => !string.IsNullOrEmpty(p.Record.Sha256)).GroupBy(p => p.Record.Sha256).ToDictionary(g => g.Key, g => g.First());
        var byId = _main.AllPhotos.ToDictionary(p => p.Id);
        var list = new List<PhotoItemViewModel>();
        foreach (var c in result.Chosen)
        {
            if (c.ExistingPhotoId is { } id && byId.TryGetValue(id, out var p))
            {
                list.Add(p);
            }
            else if (c.Sha256 is { } sha && bySha.TryGetValue(sha, out var q))
            {
                list.Add(q);
            }
        }

        return list.DistinctBy(p => p.Id).ToList();
    }

    private static string UniqueFolder(string folder)
    {
        var f = folder;
        for (var n = 2; Directory.Exists(f) && Directory.EnumerateFileSystemEntries(f).Any(); n++)
        {
            f = $"{folder} ({n.ToString(CultureInfo.InvariantCulture)})";
        }

        return f;
    }

    private void Remember(FieldDay day)
    {
        var s = _main.Settings;
        s.LastFieldDayId = day.Id;
        if (day.Recorder != null)
        {
            s.FieldRecorder = day.Recorder;
        }

        if (day.SourceKind == FieldSourceKind.Folder)
        {
            s.FieldSources.RemoveAll(r => string.Equals(r.Path, day.SourcePath, StringComparison.OrdinalIgnoreCase));
            var kind = Places.FirstOrDefault(p => string.Equals(p.Path, day.SourcePath, StringComparison.OrdinalIgnoreCase)) is { } place && place.Label.Contains("Drive", StringComparison.Ordinal)
                ? nameof(SourcePlaceKind.GoogleDrive) : nameof(SourcePlaceKind.Folder);
            s.FieldSources.Insert(0, new RecentFieldSource { Label = day.SourceLabel, Path = day.SourcePath, Kind = kind, UsedUtc = DateTime.UtcNow });
            if (s.FieldSources.Count > 8)
            {
                s.FieldSources.RemoveRange(8, s.FieldSources.Count - 8);
            }
        }

        s.Save();
    }

    // ----- Download from Drive: the browser saves a zip, ROSA takes it -----

    [RelayCommand]
    private void DownloadFromDrive()
    {
        _main.Ui.OpenUrl(DriveUrl);
        StartWaiting();
    }

    public const string PhotosUrl = "https://photos.google.com";

    /// <summary>
    /// 0.16.5: Google Photos, downloaded in the browser: the files come back unchanged, with their location (only
    /// programs using Google's interface for apps get them without it). Select the day's photos and press Shift+D.
    /// </summary>
    [RelayCommand]
    private void DownloadFromPhotos()
    {
        _main.Ui.OpenUrl(PhotosUrl);
        StartWaiting(fromPhotos: true);
    }

    /// <summary>The field guide on GitHub, in the interface language.</summary>
    [RelayCommand]
    private void OpenFieldGuide() => _main.Ui.OpenUrl(Rosa.Core.Text.L.Ui == Rosa.Core.Text.L.Spanish
        ? "https://github.com/csabakovacs314/rosa/blob/main/docs/guia-de-campo.md#1-una-sola-vez-antes-de-la-primera-jornada-de-campo"
        : "https://github.com/csabakovacs314/rosa/blob/main/docs/field-guide.md#1-once-before-the-first-field-day");

    private bool _fromPhotos;

    /// <summary>Starts watching the Downloads folder (from now on) for the zip.</summary>
    public void StartWaiting(bool fromPhotos = false)
    {
        CancelWork();
        _fromPhotos = fromPhotos;
        _pickup = new ZipPickup(KnownFolders.Downloads, DateTime.UtcNow);
        WaitText = fromPhotos
            ? $"On photos.google.com, select the day's photos (click the first, Shift+click the last) and press Shift+D to download them. Waiting for the zip in {_pickup.Folder}..."
            : $"On drive.google.com, right-click the field day's folder and choose Download. Waiting for the zip in {_pickup.Folder}...";
        Step = FieldStep.Waiting;
        _waitCts = new CancellationTokenSource();
        var ct = _waitCts.Token;
        _ = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(1000, ct).ConfigureAwait(false);
                var found = _pickup?.Check(DateTime.UtcNow);
                if (found != null)
                {
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => _ = TakeDownloadAsync(found));
                    return;
                }
            }
        }, ct);
    }

    /// <summary>One look at the Downloads folder (the background loop does this every second).</summary>
    public async Task<bool> CheckDownloadsAsync(DateTime nowUtc)
    {
        if (_pickup?.Check(nowUtc) is { } found)
        {
            await TakeDownloadAsync(found);
            return true;
        }

        return false;
    }

    private async Task TakeDownloadAsync(List<string> zips)
    {
        if (Step != FieldStep.Waiting)
        {
            return;
        }

        _waitCts?.Cancel();
        _pickup = null;
        var label = zips.Count == 1 ? $"Downloaded zip ({Path.GetFileName(zips[0])})" : $"Downloaded zip ({zips.Count} parts)";
        await ChooseZipsAsync(zips, label);
    }

    [RelayCommand]
    private void OpenDriveForDesktop() => _main.Ui.OpenUrl(DriveForDesktopUrl);

    // ----- upload check -----

    /// <summary>Reads the newest photo of the chosen folder and says whether the location survived the upload.</summary>
    [RelayCommand]
    private async Task CheckNewestAsync()
    {
        if (SourceKind != FieldSourceKind.Folder || _sourcePaths.Count == 0)
        {
            return;
        }

        var folder = _sourcePaths[0];
        var newest = await Task.Run(() => UploadCheck.Newest(folder));
        if (newest == null)
        {
            ShowUpload(new UploadCheck.Result(false, "No photo found there.", "Upload one photo to this folder from the phone, then check again."));
            return;
        }

        await CheckFileAsync(newest);
    }

    /// <summary>The upload check for a photo the user picks.</summary>
    [RelayCommand]
    private async Task CheckPhotoAsync()
    {
        var files = await _main.Ui.PickPhotosAsync();
        if (files.Count > 0)
        {
            await CheckFileAsync(files[0]);
        }
    }

    public async Task CheckFileAsync(string path)
    {
        var rec = await Task.Run(() => new Rosa.Core.Metadata.PhotoMetadataReader().Read(path));
        ShowUpload(UploadCheck.Evaluate(rec));
    }

    private void ShowUpload(UploadCheck.Result r)
    {
        UploadOk = r.Ok;
        UploadDetail = r.Detail;
        UploadHeadline = r.Headline;
    }

    // ----- moving between steps -----

    [RelayCommand]
    private void Back()
    {
        CancelWork();
        ResetSource();
        Step = FieldStep.Where;
        LoadPlaces();
    }

    [RelayCommand]
    private void Cancel()
    {
        if (Step == FieldStep.Copying)
        {
            _cts?.Cancel();
            return;
        }

        if (Step is FieldStep.Waiting or FieldStep.Which)
        {
            Back();
            return;
        }

        Close();
    }

    [RelayCommand]
    public void Close()
    {
        if (Step == FieldStep.Copying)
        {
            _cts?.Cancel();
            return;
        }

        CancelWork();
        ResetSource();
        IsOpen = false;
    }

    /// <summary>Finishes when the listing, the preview and the field day screen's work have ended (for tests).</summary>
    public async Task WhenIdle()
    {
        for (var i = 0; i < 200 && (IsBusy || IsPreviewing); i++)
        {
            await Task.Delay(25);
        }

        await Screen.WhenIdle();
    }

    private void CancelWork()
    {
        _cts?.Cancel();
        _previewCts?.Cancel();
        _waitCts?.Cancel();
        _pickup = null;
    }
}
