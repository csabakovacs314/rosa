using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhotoLocator.Core.Figures;
using PhotoLocator.Desktop.Figures;
using SkiaSharp;

namespace PhotoLocator.Desktop.ViewModels;

/// <summary>
/// Make a map for a document in three steps: what to show, how it looks, save. For someone who makes a map now and
/// then; nothing is kept unless they ask for it.
/// </summary>
public sealed partial class FigureWizardViewModel : ObservableObject, IFigureCanvas
{
    private readonly MainViewModel _main;
    private readonly FiguresViewModel _figures;
    private List<StudyRecord> _records = new();
    private List<StudyRecord> _tableRecords = new();
    private List<GroupStyle> _styles = new();
    private List<FigurePoint> _points = new();
    private List<PhotoItemViewModel> _startPhotos = new();

    public FigureWizardViewModel(MainViewModel main, FiguresViewModel figures)
    {
        _main = main;
        _figures = figures;
        Preview = new PreviewEngine(() => Step >= 2 ? new FigureInput { Spec = Spec.Spec, Points = _points, Groups = _styles } : null);
        Spec = new FigureSpecViewModel(new FigureSpec(), SpecChanged);
        Import = new TableImportViewModel(AddTable);
    }

    public PreviewEngine Preview { get; }
    public TableImportViewModel Import { get; }

    [ObservableProperty]
    private FigureSpecViewModel _spec;

    public FigureSpec? CurrentSpec => Spec.Spec;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStep1), nameof(IsStep2), nameof(IsStep3), nameof(NextText), nameof(CanGoBack))]
    private int _step = 1;

    public bool IsStep1 => Step == 1;
    public bool IsStep2 => Step == 2;
    public bool IsStep3 => Step == 3;
    public bool CanGoBack => Step > 1;
    public string NextText => Step == 3 ? "Done" : Step == 2 ? "Next: save" : "Next: how it looks";

    // ----- Step 1: what to show -----

    /// <summary>Fixed names: a list that changes makes its drop-down lose the choice. The counts are in CountText.</summary>
    public IReadOnlyList<string> SourceNames { get; } = new[]
    {
        "Photos you choose (from the library or this PC)",
        "Photos with a tag",
        "Photos in an album",
        "All photos with a location",
        "The records of a study",
        "Only a table of records",
    };

    private int _sourceIndex;

    /// <summary>A list that is replaced makes its drop-down send -1: that is not a choice, so it is ignored.</summary>
    public int SourceIndex
    {
        get => _sourceIndex;
        set
        {
            if (value < 0 || value == _sourceIndex)
            {
                OnPropertyChanged();
                return;
            }

            _sourceIndex = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(NeedsChoice));
            OnPropertyChanged(nameof(NeedsTag));
            OnPropertyChanged(nameof(NeedsAlbum));
            OnPropertyChanged(nameof(NeedsStudy));
            Recount();
        }
    }

    public bool NeedsChoice => SourceIndex == 0;
    public bool NeedsTag => SourceIndex == 1;
    public bool NeedsAlbum => SourceIndex == 2;
    public bool NeedsStudy => SourceIndex == 4;

    public IReadOnlyList<string> Tags => _main.AllTags.ToList();

    [ObservableProperty]
    private string? _tag;

    public IReadOnlyList<AlbumNavItem> Albums => _main.AlbumNav.Select(a => new AlbumNavItem(a.AlbumId, a.Title)).ToList();

    [ObservableProperty]
    private AlbumNavItem? _album;

    public IReadOnlyList<Study> Studies => _main.Repository.GetStudies();

    [ObservableProperty]
    private Study? _study;

    public IReadOnlyList<string> GroupByNames { get; } = new[] { "Tag (one per species)", "Album", "Camera", "Year taken", "All the same" };

    [ObservableProperty]
    private int _groupByIndex;

    partial void OnTagChanged(string? value) => Recount();
    partial void OnAlbumChanged(AlbumNavItem? value) => Recount();
    partial void OnStudyChanged(Study? value) => Recount();
    partial void OnGroupByIndexChanged(int value) => Recount();

    [ObservableProperty]
    private string _countText = "";

    public bool HasTable => _tableRecords.Count > 0;
    public string TableText => _tableRecords.Count == 0 ? "" : $"Plus {_tableRecords.Count} records from a table.";

    public void Start(IEnumerable<PhotoItemViewModel>? photos)
    {
        _startPhotos = photos?.ToList() ?? _main.SelectedItems.ToList();
        _tableRecords.Clear();
        OnPropertyChanged(nameof(ChosenText));
        Spec = new FigureSpecViewModel(new FigureSpec(), SpecChanged);
        Step = 1;
        OnPropertyChanged(nameof(Tags));
        OnPropertyChanged(nameof(Albums));
        OnPropertyChanged(nameof(Studies));
        _sourceIndex = -1;
        SourceIndex = _startPhotos.Count > 0 ? 0 : _main.AllTags.Count > 0 ? 1 : 3;
        Tag ??= _main.AllTags.FirstOrDefault();
        Study ??= Studies.FirstOrDefault();
        OnPropertyChanged(nameof(HasTable));
        OnPropertyChanged(nameof(TableText));
        Recount();
        IsOpen = true;
    }

    [RelayCommand]
    private void StartAgain() => Start(null);

    [RelayCommand]
    private void SetStyle(string index) => Spec.StyleIndex = int.Parse(index, System.Globalization.CultureInfo.InvariantCulture);

    [RelayCommand]
    private void SetFormat(string index) => FormatIndex = int.Parse(index, System.Globalization.CultureInfo.InvariantCulture);

    private void Recount()
    {
        Collect();
        var groups = _records.Select(r => r.Group).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        var withoutPlace = SourcePhotos().Count(p => !p.HasLocation);
        CountText = _records.Count == 0
            ? "Nothing to show yet: choose photos that have a location, or add a table."
            : $"{(_records.Count == 1 ? "1 record" : $"{_records.Count} records")} in {groups} {(groups == 1 ? "group" : "groups")}." + (withoutPlace == 1 ? " 1 photo without a location is left out." : withoutPlace > 1 ? $" {withoutPlace} photos without a location are left out." : "");
    }

    private IEnumerable<PhotoItemViewModel> SourcePhotos() => SourceIndex switch
    {
        0 => _startPhotos,
        1 => Tag == null ? Enumerable.Empty<PhotoItemViewModel>() : _main.AllPhotos.Where(p => p.Record.Tags.Contains(Tag, StringComparer.OrdinalIgnoreCase)),
        2 => Album == null ? Enumerable.Empty<PhotoItemViewModel>() : _main.AllPhotos.Where(p => p.Record.AlbumIds.Contains(Album.Id)),
        3 => _main.AllPhotos,
        _ => Enumerable.Empty<PhotoItemViewModel>(),
    };

    private string GroupOf(PhotoItemViewModel p) => GroupByIndex switch
    {
        0 => SourceIndex == 1 && Tag != null ? Tag : p.Record.Tags.FirstOrDefault() ?? "No tag",
        1 => p.Record.AlbumIds.Select(id => _main.AlbumNav.FirstOrDefault(a => a.AlbumId == id)?.Title).FirstOrDefault(t => t != null) ?? "No album",
        2 => p.CameraText,
        3 => p.Record.TakenLocal?.Year.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "Date unknown",
        _ => "Records",
    };

    private void Collect()
    {
        var list = new List<StudyRecord>();
        long id = 1;
        if (SourceIndex == 4 && Study != null)
        {
            var photos = _main.AllPhotos.ToDictionary(p => p.Id);
            list.AddRange(FigureData.Resolve(_main.Repository.GetRecords(Study.Id), pid => photos.TryGetValue(pid, out var p) && p.HasLocation
                ? (p.Record.Latitude!.Value, p.Record.Longitude!.Value, p.Record.TakenLocal) : null));
            _styles = _main.Repository.EnsureGroupStyles(Study.Id);
        }
        else
        {
            foreach (var p in SourcePhotos().Where(p => p.HasLocation))
            {
                list.Add(new StudyRecord
                {
                    Id = id++, PhotoId = p.Id, Group = GroupOf(p), Latitude = p.Record.Latitude!.Value, Longitude = p.Record.Longitude!.Value,
                    Date = p.Record.TakenLocal, Source = "Photo: " + p.FileName, UncertaintyM = p.Record.AccuracyM,
                });
            }

            _styles = new List<GroupStyle>();
        }

        foreach (var t in _tableRecords)
        {
            t.Id = id++;
            list.Add(t);
        }

        _records = list;
        // symbols: the ones of the current study where the names match, so figures look alike
        var known = _figures.CurrentStudy != null ? _main.Repository.GetGroupStyles(_figures.CurrentStudy.Id) : new List<GroupStyle>();
        foreach (var name in _records.Select(r => r.Group).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (_styles.Any(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var k = known.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
            _styles.Add(k != null ? new GroupStyle { Name = name, Shape = k.Shape, Colour = k.Colour, Italic = k.Italic, Sort = _styles.Count } : GroupDefaults.For(name, _styles.Count));
        }
    }

    [RelayCommand]
    private async Task AddTableAsync()
    {
        var path = await _main.Ui.PickFileAsync("Open a table of records (CSV or Excel)", "csv;xlsx;txt;tsv", "Table");
        if (path != null)
        {
            Import.Load(path);
        }
    }

    private int AddTable(IEnumerable<ImportedRow> rows, string source)
    {
        var add = rows.Where(r => r.Latitude != null).Select(r => new StudyRecord
        {
            Group = r.Group, Latitude = r.Latitude!.Value, Longitude = r.Longitude!.Value, Date = r.Date, Note = r.Note,
            Source = "Table: " + source, OriginalPosition = r.OriginalPosition, UncertaintyM = r.UncertaintyM,
        }).ToList();
        _tableRecords.AddRange(add);
        if (SourceIndex == 0 && _startPhotos.Count == 0)
        {
            SourceIndex = 5;
        }

        OnPropertyChanged(nameof(HasTable));
        OnPropertyChanged(nameof(TableText));
        Recount();
        return add.Count;
    }

    // ----- Step 2: how it looks -----

    private void SpecChanged()
    {
        if (Spec.Spec.AutoArea)
        {
            Fit();
        }

        _points = FigureData.Points(_records, Spec.Spec, _styles);
        Preview.Refresh();
    }

    private void Fit()
    {
        var s = Spec.Spec;
        var pts = FigureData.Points(_records, s, _styles);
        var aspect = s.Panels == SmallMultiples.None ? s.HeightCm / s.WidthCm : 1.2;
        (s.CentreLat, s.CentreLon, s.WidthKm) = FigureData.FitArea(pts.Select(p => (p.Latitude, p.Longitude)).ToList(), aspect);
        Spec.AreaChanged();
    }

    public void AreaChanged()
    {
        Spec.AreaChanged();
        Preview.Refresh();
    }

    public string PointerHint => "Drag to move the map, wheel to zoom. Drag the legend or the other parts to another corner.";

    public void ClickAt(SKPoint pt)
    {
    }

    [RelayCommand]
    private void FitToRecords()
    {
        Spec.Spec.AutoArea = true;
        Fit();
        Preview.Refresh();
    }

    [RelayCommand]
    private void ZoomIn() => FigureCanvas.ZoomAt(this, 1.5, null);

    [RelayCommand]
    private void ZoomOut() => FigureCanvas.ZoomAt(this, 1 / 1.5, null);

    // ----- Step 3: save -----

    public IReadOnlyList<string> FormatNames { get; } = new[]
    {
        "PNG picture: for Word and Google Docs",
        "PDF: for printing, sharp at any size",
        "SVG drawing: to edit in Inkscape or Illustrator",
    };

    [ObservableProperty]
    private int _formatIndex;

    [ObservableProperty]
    private bool _alsoTable = true;

    [ObservableProperty]
    private bool _keep;

    public bool CanCopyPicture => FigureExport.CanCopyPicture;

    public string Caption => string.IsNullOrWhiteSpace(Spec.Spec.Caption)
        ? FigureData.DefaultCaption(_points, Spec.Spec, TileFetcher.Credit(Spec.Spec.BaseMap))
        : Spec.Spec.Caption!;

    public FigureInput Input => new() { Spec = Spec.Spec, Points = _points, Groups = _styles };

    [RelayCommand]
    private async Task SaveAsync()
    {
        var ext = FormatIndex switch { 1 => "pdf", 2 => "svg", _ => "png" };
        var path = await _main.Ui.PickSaveFileAsync("Save the map", $"Map {DateTime.Now:yyyy-MM-dd}.{ext}", ext, ext.ToUpperInvariant());
        if (path == null)
        {
            return;
        }

        await SaveToAsync(path);
    }

    public async Task SaveToAsync(string path)
    {
        await _figures.SavePictureToAsync(Input, path, Path.GetFileNameWithoutExtension(path));
        if (AlsoTable)
        {
            var table = Path.ChangeExtension(path, null) + " records.xlsx";
            try
            {
                FigureExport.SaveTable(_points, table, Caption);
            }
            catch (IOException)
            {
                // the picture is what matters; the message above already says where it went
            }
        }

        if (Keep)
        {
            KeepAsStudy();
        }
    }

    [RelayCommand]
    private async Task CopyPictureAsync()
    {
        var ok = await FigureExport.CopyPictureAsync(Input);
        _main.ShowMessage(ok ? "Copied the map." : "Could not copy the map.", ok ? "Paste it into Word or Google Docs (Ctrl+V)." : "Save it as a PNG instead.", warning: !ok);
    }

    [RelayCommand]
    private async Task CopyCaptionAsync()
    {
        await _main.Ui.CopyTextAsync(Caption);
        _main.ShowMessage("Copied the caption.", Caption, warning: false);
    }

    /// <summary>Keeps the records and the figure as a new study, so the studio or study view can change it later.</summary>
    private Study KeepAsStudy()
    {
        var repo = _main.Repository;
        var study = repo.CreateStudy($"Map {DateTime.Now:yyyy-MM-dd HH.mm}");
        foreach (var g in _styles)
        {
            repo.SaveGroupStyle(study.Id, g);
        }

        repo.SaveRecords(_records.Select(r => new StudyRecord
        {
            StudyId = study.Id, PhotoId = r.PhotoId, Group = r.Group, Latitude = r.Latitude, Longitude = r.Longitude, Date = r.Date, Note = r.Note,
            Source = r.Source, OriginalPosition = r.OriginalPosition, UncertaintyM = r.UncertaintyM, Visible = r.Visible,
        }).ToList());
        repo.SaveFigure(new Figure { StudyId = study.Id, Name = "Figure 1", Spec = Spec.Spec.Clone() });
        _main.ShowMessage($"Kept as the study \"{study.Name}\".", "Change it later in Figures with the Studio or Study layout.", warning: false);
        return study;
    }

    // ----- Step 1: photos chosen from the library or added from this PC -----

    public string ChosenText => _startPhotos.Count switch
    {
        0 => "No photos chosen yet.",
        1 => "1 photo chosen.",
        var n => $"{n} photos chosen.",
    };

    private void UseChosen(IEnumerable<PhotoItemViewModel> photos)
    {
        _startPhotos = photos.DistinctBy(p => p.Id).ToList();
        OnPropertyChanged(nameof(ChosenText));
        if (SourceIndex == 0)
        {
            Recount();
        }
        else
        {
            SourceIndex = 0;
        }
    }

    [RelayCommand]
    private void ChoosePhotos()
    {
        _figures.Picker.Open((photos, _) => UseChosen(photos), asksSpecies: false, Array.Empty<string>());
    }

    [RelayCommand]
    private async Task AddPhotoFilesAsync()
    {
        var files = await _main.Ui.PickPhotosAsync();
        if (files.Count > 0)
        {
            await AddFilesAsync(files);
        }
    }

    /// <summary>Photo files from this PC: into the library, and chosen for this map (with the ones chosen before).</summary>
    public async Task AddFilesAsync(IReadOnlyList<string> files)
    {
        var photos = await _figures.ImportFilesAsync(files);
        if (photos != null)
        {
            UseChosen(_startPhotos.Concat(photos));
        }
    }

    // ----- Switching layout from inside the wizard: what was chosen comes along -----

    [RelayCommand]
    private void SwitchLayout(string layout)
    {
        if (layout == "Wizard")
        {
            return;
        }

        Collect();
        IsOpen = false;
        if (_records.Count > 0)
        {
            var study = KeepAsStudy();
            _figures.ShowStudy(study.Id);
        }

        _figures.Layout = layout;
    }

    // ----- Moving between steps -----

    [RelayCommand]
    private void Next()
    {
        if (Step == 1)
        {
            Collect();
            if (_records.Count == 0)
            {
                CountText = "Nothing to show yet: choose photos that have a location, or add a table.";
                return;
            }

            Spec.Spec.AutoArea = true;
            Step = 2;
            SpecChanged();
            Spec.RaiseAll();
        }
        else if (Step == 2)
        {
            Step = 3;
            OnPropertyChanged(nameof(Caption));
        }
        else
        {
            Close();
        }
    }

    [RelayCommand]
    private void Back()
    {
        if (Step > 1)
        {
            Step--;
            if (Step == 2)
            {
                Preview.Refresh();
            }
        }
    }

    [RelayCommand]
    private void Close() => IsOpen = false;
}

public sealed record AlbumNavItem(long Id, string Title)
{
    public override string ToString() => Title;
}
