using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rosa.Core.Figures;
using Rosa.Core.Places;
using Rosa.Core.Species;
using Rosa.Desktop.Figures;
using SkiaSharp;

namespace Rosa.Desktop.ViewModels;

/// <summary>What the preview view needs from the screen it sits on (studio, study, wizard).</summary>
public interface IFigureCanvas
{
    PreviewEngine Preview { get; }
    FigureSpec? CurrentSpec { get; }
    string PointerHint { get; }
    void AreaChanged();
    void ClickAt(SKPoint pt);
}

/// <summary>Moving and zooming the map of a figure, and moving its legend, scale bar, north arrow and inset.</summary>
public static class FigureCanvas
{
    public static void Pan(IFigureCanvas c, double dxPt, double dyPt)
    {
        if (c.CurrentSpec is not { } s || c.Preview.Layout?.Panels.FirstOrDefault() is not { } p)
        {
            return;
        }

        var (lat, lon) = Mercator.ToLatLon(p.CentreX - dxPt * p.MetresPerPt, p.CentreY + dyPt * p.MetresPerPt);
        s.CentreLat = Math.Clamp(lat, -84, 84);
        s.CentreLon = lon;
        s.AutoArea = false;
        c.AreaChanged();
    }

    /// <summary>Where the map was when a drag began: every move of the drag is measured from here.</summary>
    public readonly record struct PanStart(double CentreX, double CentreY, double MetresPerPt, double Lat, double Lon, bool Auto);

    public static PanStart? BeginPan(IFigureCanvas c) =>
        c.CurrentSpec is { } s && c.Preview.Layout?.Panels.FirstOrDefault() is { } p
            ? new PanStart(p.CentreX, p.CentreY, p.MetresPerPt, s.CentreLat, s.CentreLon, s.AutoArea)
            : null;

    /// <summary>
    /// The map moved by a distance from where the drag began. While the mouse is down only the preview is drawn
    /// again (the map follows the pointer inside its frame; legend, scale bar and page stay put); letting go saves.
    /// </summary>
    public static void PanTo(IFigureCanvas c, PanStart from, double dxPt, double dyPt, bool final)
    {
        if (c.CurrentSpec is not { } s)
        {
            return;
        }

        var (lat, lon) = Mercator.ToLatLon(from.CentreX - dxPt * from.MetresPerPt, from.CentreY + dyPt * from.MetresPerPt);
        s.CentreLat = Math.Clamp(lat, -84, 84);
        s.CentreLon = lon;
        s.AutoArea = false;
        if (final)
        {
            c.AreaChanged();
        }
        else
        {
            c.Preview.Refresh();
        }
    }

    /// <summary>The drag was lost (another window took the mouse): the map goes back to where it was.</summary>
    public static void CancelPan(IFigureCanvas c, PanStart from)
    {
        if (c.CurrentSpec is not { } s)
        {
            return;
        }

        (s.CentreLat, s.CentreLon, s.AutoArea) = (from.Lat, from.Lon, from.Auto);
        c.Preview.Refresh();
    }

    /// <summary>Zoom keeping the point under the pointer where it is. factor above 1 zooms in.</summary>
    public static void ZoomAt(IFigureCanvas c, double factor, SKPoint? at)
    {
        if (c.CurrentSpec is not { } s)
        {
            return;
        }

        var newWidth = Math.Clamp(s.WidthKm / factor, 0.2, 20000);
        factor = s.WidthKm / newWidth;
        if (at is { } pt && c.Preview.Layout?.Panels.FirstOrDefault(x => x.Rect.Contains(pt)) is { } p)
        {
            var (ax, ay) = (p.CentreX + (pt.X - p.Rect.MidX) * p.MetresPerPt, p.CentreY - (pt.Y - p.Rect.MidY) * p.MetresPerPt);
            var (lat, lon) = Mercator.ToLatLon(ax + (p.CentreX - ax) / factor, ay + (p.CentreY - ay) / factor);
            s.CentreLat = Math.Clamp(lat, -84, 84);
            s.CentreLon = lon;
        }

        s.WidthKm = newWidth;
        s.AutoArea = false;
        c.AreaChanged();
    }

    /// <summary>The map item under a point: "legend", "scale", "north" or "inset".</summary>
    public static string? ItemAt(IFigureCanvas c, SKPoint pt) =>
        c.Preview.Layout?.Items.FirstOrDefault(i => i.Value.Contains(pt)).Key;

    /// <summary>Drops an item in the corner nearest to where it was let go.</summary>
    public static bool DropItem(IFigureCanvas c, string key, SKPoint pt)
    {
        if (c.CurrentSpec is not { } s || c.Preview.Layout?.Panels.FirstOrDefault() is not { } p)
        {
            return false;
        }

        var right = pt.X > p.Rect.MidX;
        var bottom = pt.Y > p.Rect.MidY;
        var corner = (right, bottom) switch
        {
            (false, false) => Corner.TopLeft,
            (true, false) => Corner.TopRight,
            (false, true) => Corner.BottomLeft,
            _ => Corner.BottomRight,
        };
        switch (key)
        {
            case "legend": s.LegendCorner = corner; break;
            case "scale": s.ScaleCorner = corner; break;
            case "north": s.NorthCorner = corner; break;
            case "inset": s.InsetCorner = corner; break;
            default: return false;
        }

        c.AreaChanged();
        return true;
    }
}

public sealed partial class FigureItem : ObservableObject
{
    public FigureItem(Figure f) => Figure = f;

    public Figure Figure { get; }

    public string Name
    {
        get => Figure.Name;
        set
        {
            if (!string.IsNullOrWhiteSpace(value) && value != Figure.Name)
            {
                Figure.Name = value.Trim();
                OnPropertyChanged();
                Renamed?.Invoke(this);
            }
        }
    }

    public event Action<FigureItem>? Renamed;

    public string Detail => Figure.Spec.Panels switch
    {
        SmallMultiples.ByYear => "One map per year",
        SmallMultiples.ByGroup => "One map per species",
        _ => Figure.Spec.GridSquareKm > 0 ? $"{Figure.Spec.GridSquareKm} km squares" : "Points",
    } + string.Create(CultureInfo.InvariantCulture, $", {Figure.Spec.WidthCm:0.#} × {Figure.Spec.HeightCm:0.#} cm");

    [ObservableProperty]
    private Bitmap? _thumbnail;

    public void Refresh() => OnPropertyChanged(nameof(Detail));
}

public sealed partial class GroupItem : ObservableObject
{
    private readonly FiguresViewModel _owner;

    public GroupItem(FiguresViewModel owner, GroupStyle style, int index, int count)
    {
        _owner = owner;
        Style = style;
        Index = index;
        Count = count;
    }

    public GroupStyle Style { get; }
    public int Index { get; }
    public int Count { get; }
    public string Name => Style.Name;
    public bool IsItalic => Style.IsItalic;
    public string CountText => Count == 1 ? "1 record" : $"{Count} records";

    public bool Visible
    {
        get => _owner.Spec?.Spec.HiddenGroups.Contains(Name, StringComparer.OrdinalIgnoreCase) != true;
        set => _owner.SetGroupVisible(this, value);
    }

    public Bitmap? Symbol => Img(FigureRenderer.Symbol(Style, Index, _owner.Spec?.Spec.BlackAndWhite == true, 40));

    internal static Bitmap Img(SKBitmap bmp)
    {
        using (bmp)
        using (var img = SKImage.FromBitmap(bmp))
        using (var data = img.Encode(SKEncodedImageFormat.Png, 100))
        using (var ms = new MemoryStream(data.ToArray()))
        {
            return new Bitmap(ms);
        }
    }

    [RelayCommand]
    private void SetShape(MarkerShape shape) => _owner.SetGroupStyle(this, shape, null);

    [RelayCommand]
    private void SetColour(string colour) => _owner.SetGroupStyle(this, null, colour);

    [ObservableProperty]
    private string _newName = "";

    [RelayCommand]
    private void Rename() => _owner.RenameGroup(this, NewName);

    // ----- 0.10.0: name check against the plant list, introduced and invasive lists for the records' countries -----

    public NameCheck? Check { get; private set; }
    public IReadOnlyList<SpeciesStatus> Statuses { get; private set; } = Array.Empty<SpeciesStatus>();

    public string NameStatus => Check?.Summary ?? "";
    public bool HasNameStatus => NameStatus.Length > 0;

    /// <summary>Synonyms and names not in the list are shown as needing a look (rule V1: icon + text, not colour alone).</summary>
    public bool NameNeedsAttention => Check?.Match is NameMatch.NotFound or NameMatch.Synonym;

    public string? BetterName => Check switch
    {
        { Match: NameMatch.Synonym, Accepted: { } a } => a.Display,
        { Match: NameMatch.NotFound, Suggestions.Count: > 0 } c => c.Suggestions[0],
        _ => null,
    };

    public bool HasBetterName => BetterName != null;

    /// <summary>Short, so it fits the narrow panel; the name itself is in the line above and in the tooltip.</summary>
    public string BetterNameText => Check?.Match == NameMatch.Synonym ? "Use the accepted name" : "Use the suggested name";

    public string BetterNameTooltip => $"Renames this species to {BetterName} on every record of the study (rename it back to undo)";

    public string NameTooltip => Check switch
    {
        { Match: NameMatch.Accepted or NameMatch.Synonym, Accepted: { } a } =>
            $"{a.WithAuthor}{(a.Family is { } f ? ", " + f : "")}. GBIF taxon {a.Id}. Source: GBIF Backbone Taxonomy.",
        { Match: NameMatch.NotFound } =>
            "Not a plant name in the GBIF Backbone Taxonomy: a typo, a common name, an animal or fungus, or a very new name. The records keep the name as you wrote it.",
        { Match: NameMatch.OtherOrganism } =>
            "Only plant names are checked. This name is on the invasive species lists as an animal, fungus or alga, so its lists are shown.",
        _ => "",
    };

    public bool IsListed => Statuses.Count > 0;
    public bool IsInvasive => Statuses.Any(s => s.Invasive);
    public bool IsIntroducedOnly => IsListed && !IsInvasive;
    public string StatusText => SpeciesIndex.ShortStatus(Statuses);

    public string StatusTooltip => IsListed
        ? string.Join(Environment.NewLine, Statuses.Select(s => s.Text(PlaceIndex.Shared.CountryName))) + Environment.NewLine +
          "The country comes from the nearest town of each record; island areas (Canaries, Madeira, Galápagos...) from where it is."
        : "";

    /// <summary>0.14.1: the name is not a species (photos added without one, a tag, a typo): offer to find it.</summary>
    public bool CanNameSpecies => Check?.Match == NameMatch.NotFound || Name is "No species" or "Unnamed";

    public string NameSpeciesTooltip => $"Opens a window with the {CountText} called \"{Name}\": search the plant list, ask Pl@ntNet about a photo, or look a name up at GBIF";

    [RelayCommand]
    private void NameSpecies() => _owner.OpenNaming(this);

    [RelayCommand]
    private void UseBetterName()
    {
        if (BetterName is { } b)
        {
            _owner.RenameGroup(this, b);
        }
    }

    /// <summary>Autocomplete for the new name (the flyout is outside the page, so it asks the group).</summary>
    public Func<string?, CancellationToken, Task<IEnumerable<object>>> SpeciesPopulator => _owner.SpeciesPopulator;

    internal void SetSpecies(NameCheck? check, IReadOnlyList<SpeciesStatus> statuses)
    {
        Check = check;
        Statuses = statuses;
        OnPropertyChanged(string.Empty);
    }

    public IReadOnlyList<MarkerShape> Shapes { get; } = Enum.GetValues<MarkerShape>();

    public IReadOnlyList<string> Colours { get; } = GroupDefaults.Cycle.Select(c => c.Colour).Concat(new[] { "#7F7F7F", "#B3261E" }).Distinct().ToList();
}

/// <summary>A row of the records table.</summary>
public sealed partial class RecordItem : ObservableObject
{
    private readonly FiguresViewModel _owner;

    public RecordItem(FiguresViewModel owner, StudyRecord record, StudyRecord resolved)
    {
        _owner = owner;
        Record = record;
        Resolved = resolved;
    }

    public StudyRecord Record { get; }
    public StudyRecord Resolved { get; private set; }

    [ObservableProperty]
    private int _number;

    public string NumberText => Number > 0 ? Number.ToString(CultureInfo.InvariantCulture) : "";

    partial void OnNumberChanged(int value) => OnPropertyChanged(nameof(NumberText));

    public string Group
    {
        get => Record.Group;
        set
        {
            if (!string.IsNullOrWhiteSpace(value) && value.Trim() != Record.Group)
            {
                Record.Group = value.Trim();
                _owner.RecordEdited(this, groupsChanged: true);
            }
        }
    }

    public string DateText
    {
        get => Resolved.Date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
        set
        {
            var d = TableImport.ParseDate(value);
            if (d != Record.Date && (d != null || string.IsNullOrWhiteSpace(value)))
            {
                Record.Date = d;
                Resolved.Date = d;
                _owner.RecordEdited(this, groupsChanged: false);
            }

            OnPropertyChanged();
        }
    }

    public string Note
    {
        get => Record.Note ?? "";
        set
        {
            var v = string.IsNullOrWhiteSpace(value) ? null : value;
            if (v != Record.Note)
            {
                Record.Note = v;
                _owner.RecordEdited(this, groupsChanged: false);
            }
        }
    }

    public bool Visible
    {
        get => Record.Visible;
        set
        {
            if (value != Record.Visible)
            {
                Record.Visible = value;
                _owner.RecordEdited(this, groupsChanged: false);
            }
        }
    }

    private string? Text(string? current, string? value, Action<string?> set)
    {
        var v = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        if (v != current)
        {
            set(v);
            _owner.RecordEdited(this, groupsChanged: false);
        }

        return v;
    }

    public string Recorder
    {
        get => Record.Recorder ?? "";
        set => Text(Record.Recorder, value, v => Record.Recorder = Resolved.Recorder = v);
    }

    public string Determiner
    {
        get => Record.Determiner ?? "";
        set => Text(Record.Determiner, value, v => Record.Determiner = Resolved.Determiner = v);
    }

    public string Abundance
    {
        get => Record.Abundance ?? "";
        set => Text(Record.Abundance, value, v => Record.Abundance = Resolved.Abundance = v);
    }

    public string Habitat
    {
        get => Record.Habitat ?? "";
        set => Text(Record.Habitat, value, v => Record.Habitat = Resolved.Habitat = v);
    }

    /// <summary>"Invasive (EU list, GRIIS)" for the country this record is in; empty when not listed or the lists are not ready.</summary>
    public string StatusText
    {
        get
        {
            if (SpeciesIndex.Shared is not { IsReady: true } ix)
            {
                return "";
            }

            return SpeciesIndex.ShortStatus(ix.StatusAt(Record.Group, Resolved.Latitude, Resolved.Longitude));
        }
    }

    internal void SpeciesChanged() => OnPropertyChanged(nameof(StatusText));

    // ----- 0.14.0: monitoring status, the stand and its visits, the nearest published record -----

    public IReadOnlyList<string> StatusNames => SiteStatusText.Names;

    /// <summary>0 present, 1 treated, 2 no longer found.</summary>
    public int StatusIndex
    {
        get => (int)Record.Status;
        set
        {
            if (value is >= 0 and <= 2 && value != (int)Record.Status)
            {
                Record.Status = (SiteStatus)value;
                _owner.RecordEdited(this, groupsChanged: false);
                StatusChanged();
            }
        }
    }

    public string FoundText => SiteStatusText.Name(Record.Status);

    internal void StatusChanged()
    {
        OnPropertyChanged(nameof(StatusIndex));
        OnPropertyChanged(nameof(FoundText));
    }

    /// <summary>"Stand 3, visit 2 of 3"; "Stand 3" when it was visited once.</summary>
    public string SiteText
    {
        get
        {
            var s = _owner.SiteOf(Record.Id);
            return s.Site == 0 ? "" : s.Visits > 1 ? $"Stand {s.Site}, visit {s.Visit} of {s.Visits}" : $"Stand {s.Site}";
        }
    }

    internal void SiteChanged() => OnPropertyChanged(nameof(SiteText));

    /// <summary>Distance to the nearest published record of the species (GBIF), or "none within 10 km".</summary>
    public string NearestKnownText => _owner.NoveltyOf(Resolved);

    internal void KnownChanged() => OnPropertyChanged(nameof(NearestKnownText));

    public string PositionText => string.Create(CultureInfo.InvariantCulture, $"{Resolved.Latitude:0.00000}, {Resolved.Longitude:0.00000}");
    public string GridRefText => Record.OriginalPosition ?? GridRef.Format(Resolved.Latitude, Resolved.Longitude, 8) ?? "";
    public string PlaceText => PlaceIndex.Shared.Nearest(Resolved.Latitude, Resolved.Longitude)?.Display ?? "";
    public string Source => Record.Source;

    internal void Moved(StudyRecord resolved)
    {
        Resolved = resolved;
        OnPropertyChanged(nameof(PositionText));
        OnPropertyChanged(nameof(GridRefText));
        OnPropertyChanged(nameof(PlaceText));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(NearestKnownText));
        OnPropertyChanged(nameof(SiteText));
    }
}

/// <summary>
/// Maps for papers: studies, their records (photos and colleagues' tables), the symbol of each species and the figures.
/// The studio and the study layout are two arrangements of this one model; the wizard has its own.
/// </summary>
public sealed partial class FiguresViewModel : ObservableObject, IFigureCanvas
{
    private readonly MainViewModel _main;
    private List<StudyRecord> _records = new();
    private List<StudyRecord> _resolved = new();
    private List<GroupStyle> _styles = new();
    private List<FigurePoint> _points = new();
    private CancellationTokenSource? _saveCts;

    public FiguresViewModel(MainViewModel main)
    {
        _main = main;
        Preview = new PreviewEngine(BuildInput);
        Preview.Drawn += OnPreviewDrawn;
        Wizard = new FigureWizardViewModel(main, this);
        Import = new TableImportViewModel(this);
        Picker = new LibraryPickerViewModel(main);
    }

    public PreviewEngine Preview { get; }
    public FigureWizardViewModel Wizard { get; }
    public TableImportViewModel Import { get; }
    public LibraryPickerViewModel Picker { get; }
    internal MainViewModel Main => _main;

    // ----- Layout: studio, wizard or study -----

    public IReadOnlyList<string> LayoutNames { get; } = new[] { "Studio", "Wizard", "Study" };

    public string Layout
    {
        get => _main.Settings.FigureLayout is "Studio" or "Wizard" or "Study" ? _main.Settings.FigureLayout : "Studio";
        set
        {
            if (value == Layout || value is not ("Studio" or "Wizard" or "Study"))
            {
                return;
            }

            _main.Settings.FigureLayout = value;
            OnPropertyChanged(string.Empty);
            _main.FigureLayoutWasChanged();
            if (value == "Wizard" && _main.IsFiguresOpen)
            {
                Wizard.Start(null);
            }
        }
    }

    /// <summary>The layout was changed in Settings.</summary>
    public void LayoutChanged() => OnPropertyChanged(string.Empty);

    public bool IsStudio => Layout == "Studio";
    public bool IsStudy => Layout == "Study";
    public bool IsWizardLayout => Layout == "Wizard";

    [RelayCommand]
    private void SetLayout(string layout) => Layout = layout;

    // ----- Studies -----

    public ObservableCollection<Study> Studies { get; } = new();

    [ObservableProperty]
    private Study? _currentStudy;

    partial void OnCurrentStudyChanged(Study? value)
    {
        if (value != null)
        {
            _main.Settings.FigureStudyId = value.Id;
            LoadStudy();
        }
    }

    [ObservableProperty]
    private string _newStudyName = "";

    /// <summary>Opens the workspace: reads the studies (making "My figures" the first time).</summary>
    public void Open()
    {
        var repo = _main.Repository;
        var keep = CurrentStudy?.Id ?? _main.Settings.FigureStudyId;
        Studies.Clear();
        repo.DefaultStudy();
        foreach (var s in repo.GetStudies())
        {
            Studies.Add(s);
        }

        var pick = Studies.FirstOrDefault(s => s.Id == keep) ?? Studies[0];
        if (CurrentStudy?.Id == pick.Id)
        {
            LoadStudy();
        }
        else
        {
            CurrentStudy = pick;
        }
    }

    /// <summary>Shows a study that was just made elsewhere (the wizard keeping its map).</summary>
    internal void ShowStudy(long id)
    {
        _main.Settings.FigureStudyId = id;
        Studies.Clear();
        foreach (var s in _main.Repository.GetStudies())
        {
            Studies.Add(s);
        }

        CurrentStudy = Studies.FirstOrDefault(s => s.Id == id) ?? Studies.FirstOrDefault();
    }

    [RelayCommand]
    private void NewStudy()
    {
        var name = string.IsNullOrWhiteSpace(NewStudyName) ? $"Study {Studies.Count + 1}" : NewStudyName.Trim();
        var s = _main.Repository.CreateStudy(name);
        Studies.Add(s);
        NewStudyName = "";
        CurrentStudy = s;
        _main.ShowMessage($"Made the study \"{name}\".", "Add photos or a table of records, then make its figures.", warning: false);
    }

    [RelayCommand]
    private void RenameStudy()
    {
        if (CurrentStudy is not { } s || string.IsNullOrWhiteSpace(NewStudyName))
        {
            return;
        }

        s.Name = NewStudyName.Trim();
        _main.Repository.RenameStudy(s.Id, s.Name);
        NewStudyName = "";
        var i = Studies.IndexOf(s);
        Studies[i] = s;
        CurrentStudy = s;
    }

    [RelayCommand]
    private async Task DeleteStudyAsync()
    {
        if (CurrentStudy is not { } s)
        {
            return;
        }

        if (Studies.Count == 1)
        {
            _main.ShowMessage("The last study stays.", "Make another one first, or remove its records and figures instead.", warning: true);
            return;
        }

        if (!await _main.Ui.ConfirmAsync("Delete the study", $"\"{s.Name}\" with its {_records.Count} records and {Figures.Count} figures will be deleted. Photos stay in the library.", "Delete"))
        {
            return;
        }

        _main.Repository.DeleteStudy(s.Id);
        Studies.Remove(s);
        CurrentStudy = Studies[0];
    }

    [RelayCommand]
    private async Task ShareStudyAsync()
    {
        if (CurrentStudy is not { } s)
        {
            return;
        }

        var path = await _main.Ui.PickSaveFileAsync("Save the study for a colleague", s.Name + StudyFile.Extension, StudyFile.Extension.TrimStart('.'), "ROSA study");
        if (path == null)
        {
            return;
        }

        try
        {
            await Task.Run(() => StudyFile.Write(path, s, _styles, _resolved, Figures.Select(f => f.Figure).ToList(), Thumb));
            _main.ShowMessage("Saved the study file.", $"{path}{Environment.NewLine}Your colleague opens it with Open a study file and gets the same records, symbols and figures.", warning: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _main.ShowMessage("Could not save the study.", ex.Message, warning: true);
        }
    }

    private byte[]? Thumb(long photoId)
    {
        var p = _main.AllPhotos.FirstOrDefault(x => x.Id == photoId);
        if (p == null)
        {
            return null;
        }

        var tmp = Path.Combine(Path.GetTempPath(), $"pl-study-{Guid.NewGuid():N}.jpg");
        try
        {
            return Services.ThumbnailRenderer.Render(p.FilePath, tmp, 320) == null ? File.ReadAllBytes(tmp) : null;
        }
        finally
        {
            File.Delete(tmp);
        }
    }

    [RelayCommand]
    private async Task OpenStudyFileAsync()
    {
        var path = await _main.Ui.PickFileAsync("Open a study file from a colleague", StudyFile.Extension.TrimStart('.') + ";" + StudyFile.LegacyExtension.TrimStart('.'), "ROSA study");
        if (path != null)
        {
            OpenStudyFile(path);
        }
    }

    public void OpenStudyFile(string path)
    {
        try
        {
            var s = StudyFile.Import(path, _main.Repository);
            Studies.Add(s);
            CurrentStudy = s;
            _main.ShowMessage($"Opened the study \"{s.Name}\".", $"{_records.Count} records and {Figures.Count} figures.", warning: false);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            _main.ShowMessage("Could not open the study file.", ex.Message, warning: true);
        }
    }

    // ----- Figures -----

    public ObservableCollection<FigureItem> Figures { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFigure), nameof(CurrentSpec))]
    private FigureItem? _currentFigure;

    [ObservableProperty]
    private FigureSpecViewModel? _spec;

    public bool HasFigure => CurrentFigure != null;
    public FigureSpec? CurrentSpec => CurrentFigure?.Figure.Spec;

    partial void OnCurrentFigureChanged(FigureItem? value)
    {
        Spec = value == null ? null : new FigureSpecViewModel(value.Figure.Spec, SpecChanged);
        if (value != null && value.Figure.Spec.AutoArea)
        {
            FitArea(value.Figure.Spec);
        }

        RebuildPoints();
        RefreshGroups();
        Preview.Refresh();
    }

    private void LoadStudy()
    {
        if (CurrentStudy is not { } s)
        {
            return;
        }

        var repo = _main.Repository;
        _records = repo.GetRecords(s.Id);
        _styles = repo.EnsureGroupStyles(s.Id);
        Resolve();
        StopPlaying();
        LoadKnown();
        Figures.Clear();
        var figs = repo.GetFigures(s.Id);
        if (figs.Count == 0)
        {
            var f = new Figure { StudyId = s.Id, Name = "Figure 1" };
            repo.SaveFigure(f);
            figs.Add(f);
        }

        foreach (var f in figs)
        {
            Figures.Add(Item(f));
        }

        CurrentFigure = Figures[0];
        RebuildRecords();
        OnPropertyChanged(nameof(RecordCountText));
        OnPropertyChanged(nameof(HasRecords));
    }

    private FigureItem Item(Figure f)
    {
        var item = new FigureItem(f);
        item.Renamed += i => _main.Repository.SaveFigure(i.Figure);
        return item;
    }

    [RelayCommand]
    private void NewFigure()
    {
        if (CurrentStudy is not { } s)
        {
            return;
        }

        var spec = CurrentSpec?.Clone() ?? new FigureSpec();
        spec.HiddenGroups.Clear();
        spec.Panels = SmallMultiples.None;
        spec.Caption = null;
        var f = new Figure { StudyId = s.Id, Name = $"Figure {Figures.Count + 1}", Sort = Figures.Count, Spec = spec };
        _main.Repository.SaveFigure(f);
        var item = Item(f);
        Figures.Add(item);
        CurrentFigure = item;
    }

    [RelayCommand]
    private void DuplicateFigure()
    {
        if (CurrentFigure is not { } cur || CurrentStudy is not { } s)
        {
            return;
        }

        var f = new Figure { StudyId = s.Id, Name = cur.Name + " (copy)", Sort = Figures.Count, Spec = cur.Figure.Spec.Clone() };
        _main.Repository.SaveFigure(f);
        var item = Item(f);
        Figures.Add(item);
        CurrentFigure = item;
    }

    [RelayCommand]
    private async Task DeleteFigureAsync()
    {
        if (CurrentFigure is not { } cur)
        {
            return;
        }

        if (Figures.Count == 1)
        {
            _main.ShowMessage("The last figure stays.", "A study always has one figure to work on.", warning: true);
            return;
        }

        if (!await _main.Ui.ConfirmAsync("Delete the figure", $"\"{cur.Name}\" will be deleted. The records stay.", "Delete"))
        {
            return;
        }

        _main.Repository.DeleteFigure(cur.Figure.Id);
        var i = Figures.IndexOf(cur);
        Figures.Remove(cur);
        CurrentFigure = Figures[Math.Min(i, Figures.Count - 1)];
    }

    private void SpecChanged()
    {
        if (CurrentFigure is { } f)
        {
            if (f.Figure.Spec.AutoArea && Spec != null)
            {
                FitArea(f.Figure.Spec);
            }

            f.Refresh();
            ScheduleSave(f);
        }

        RebuildPoints();
        RefreshGroups();
        Preview.Refresh();
    }

    public void AreaChanged()
    {
        Spec?.AreaChanged();
        if (CurrentFigure is { } f)
        {
            ScheduleSave(f);
        }

        Preview.Refresh();
    }

    private void ScheduleSave(FigureItem f)
    {
        _saveCts?.Cancel();
        var cts = _saveCts = new CancellationTokenSource();
        _ = Task.Delay(400, cts.Token).ContinueWith(t =>
        {
            if (!t.IsCanceled)
            {
                _main.Repository.SaveFigure(f.Figure);
            }
        }, TaskScheduler.Default);
    }

    /// <summary>Saves now (closing the workspace, tests).</summary>
    public void Flush()
    {
        _saveCts?.Cancel();
        if (CurrentFigure is { } f)
        {
            _main.Repository.SaveFigure(f.Figure);
        }
    }

    [RelayCommand]
    private void FitToRecords()
    {
        if (CurrentSpec is not { } s)
        {
            return;
        }

        s.AutoArea = true;
        FitArea(s);
        AreaChanged();
    }

    private void FitArea(FigureSpec s)
    {
        // the area holds the records of every year up to the last: the year slider and the animation then show the
        // same map filling up, instead of a map that jumps
        var all = s.ToYear == null && !s.LatestPerSite ? s : s.Clone();
        all.ToYear = null;
        all.LatestPerSite = false;
        var pts = FigureData.Points(_resolved, all, _styles);
        var (lat, lon, w) = FigureData.FitArea(pts.Select(p => (p.Latitude, p.Longitude)).ToList(), PanelAspect(s));
        (s.CentreLat, s.CentreLon, s.WidthKm) = (lat, lon, w);
        Spec?.AreaChanged();
    }

    /// <summary>Height over width of one map panel, roughly, so "fit" fills it.</summary>
    private static double PanelAspect(FigureSpec s) => s.Panels == SmallMultiples.None ? s.HeightCm / s.WidthCm : Math.Min(1.4, s.HeightCm / (s.WidthCm / 3) * 0.8);

    [RelayCommand]
    private void ZoomIn() => FigureCanvas.ZoomAt(this, 1.5, null);

    [RelayCommand]
    private void ZoomOut() => FigureCanvas.ZoomAt(this, 1 / 1.5, null);

    // ----- Records and groups -----

    public ObservableCollection<RecordItem> Records { get; } = new();
    public ObservableCollection<GroupItem> Groups { get; } = new();

    [ObservableProperty]
    private RecordItem? _selectedRecord;

    public bool HasRecords => _records.Count > 0;

    public string RecordCountText => _records.Count switch
    {
        0 => "No records yet",
        1 => "1 record",
        var n => $"{n} records, {_styles.Count(st => _records.Any(r => string.Equals(r.Group, st.Name, StringComparison.OrdinalIgnoreCase)))} species",
    };

    public IReadOnlyList<string> GroupNames => _styles.Select(s => s.Name).ToList();

    private void Resolve()
    {
        _resolvedVersion++;
        var photos = _main.AllPhotos.ToDictionary(p => p.Id);
        _resolved = FigureData.Resolve(_records, id => photos.TryGetValue(id, out var p) && p.HasLocation
            ? (p.Record.Latitude!.Value, p.Record.Longitude!.Value, p.Record.TakenLocal)
            : null);
    }

    private void RebuildPoints()
    {
        _points = CurrentSpec == null ? new List<FigurePoint>() : FigureData.Points(_resolved, CurrentSpec, _styles);
        RebuildSites();
        RebuildYears();
        OnPropertyChanged(nameof(NoveltyText));
        OnPropertyChanged(nameof(HasNovelty));
        var numbers = _points.ToDictionary(p => p.RecordId, p => p.Number);
        foreach (var r in Records)
        {
            r.Number = numbers.TryGetValue(r.Record.Id, out var n) ? n : 0;
        }

        OnPropertyChanged(nameof(PointsText));
        OnPropertyChanged(nameof(DefaultCaption));
        OnPropertyChanged(nameof(CaptionText));
    }

    /// <summary>0.16.0: the language of figures and captions changed in Settings: draw again.</summary>
    public void LanguageChanged()
    {
        OnPropertyChanged(nameof(DefaultCaption));
        OnPropertyChanged(nameof(CaptionText));
        Preview.Refresh();
    }

    public string PointsText => _points.Count == _records.Count ? $"{_points.Count} on this figure" : $"{_points.Count} of {_records.Count} on this figure";

    private void RebuildRecords()
    {
        Records.Clear();
        for (var i = 0; i < _records.Count; i++)
        {
            Records.Add(new RecordItem(this, _records[i], _resolved[i]));
        }

        RebuildPoints();
    }

    private void RefreshGroups()
    {
        Groups.Clear();
        var counts = _records.GroupBy(r => r.Group, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < _styles.Count; i++)
        {
            if (counts.TryGetValue(_styles[i].Name, out var n))
            {
                var item = new GroupItem(this, _styles[i], i, n);
                CheckSpecies(item);
                Groups.Add(item);
            }
        }

        OnPropertyChanged(nameof(GroupNames));
        if (string.IsNullOrWhiteSpace(NewPointGroup) && Groups.Count > 0)
        {
            NewPointGroup = Groups[0].Name;
        }
    }

    /// <summary>The name check and the lists for every country this species was recorded in.</summary>
    private void CheckSpecies(GroupItem item)
    {
        if (SpeciesIndex.Shared is not { } ix)
        {
            return;
        }

        if (!ix.IsReady)
        {
            item.SetSpecies(ix.Check(item.Name), Array.Empty<SpeciesStatus>());
            return;
        }

        // every list area of every record of this species: countries, the EU, island areas, the island of Ireland
        var regions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < _records.Count && i < _resolved.Count; i++)
        {
            if (string.Equals(_records[i].Group, item.Name, StringComparison.OrdinalIgnoreCase))
            {
                regions.UnionWith(SpeciesIndex.RegionsOf(_resolved[i].Latitude, _resolved[i].Longitude));
            }
        }

        var statuses = ix.StatusIn(item.Name, regions.ToList());
        item.SetSpecies(ix.Check(item.Name), statuses);
    }

    /// <summary>Called when the plant list has been prepared (first start) to show names and lists.</summary>
    public void SpeciesReady()
    {
        SpeciesIndex.Shared?.RematchUserLists();
        RefreshGroups();
        foreach (var r in Records)
        {
            r.SpeciesChanged();
        }
    }

    /// <summary>Autocomplete for species names: the study's own names first, then plant names from the list.</summary>
    public Func<string?, CancellationToken, Task<IEnumerable<object>>> SpeciesPopulator => async (text, ct) =>
    {
        var typed = text?.Trim() ?? "";
        var own = GroupNames.Where(g => g.StartsWith(typed, StringComparison.OrdinalIgnoreCase)).ToList();
        IReadOnlyList<string> plants = SpeciesIndex.Shared is { IsReady: true } ix
            ? await Task.Run(() => ix.Suggest(typed), ct).ConfigureAwait(false)
            : Array.Empty<string>();
        return own.Concat(plants).Distinct(StringComparer.OrdinalIgnoreCase).Take(15).Cast<object>().ToList();
    };

    internal void SetGroupVisible(GroupItem g, bool visible)
    {
        if (CurrentSpec is not { } s)
        {
            return;
        }

        s.HiddenGroups.RemoveAll(x => string.Equals(x, g.Name, StringComparison.OrdinalIgnoreCase));
        if (!visible)
        {
            s.HiddenGroups.Add(g.Name);
        }

        SpecChanged();
    }

    internal void SetGroupStyle(GroupItem g, MarkerShape? shape, string? colour)
    {
        if (CurrentStudy is not { } study)
        {
            return;
        }

        if (shape is { } sh)
        {
            g.Style.Shape = sh;
        }

        if (colour != null)
        {
            g.Style.Colour = colour;
        }

        _main.Repository.SaveGroupStyle(study.Id, g.Style);
        RefreshGroups();
        Preview.Refresh();
    }

    internal void RenameGroup(GroupItem g, string name)
    {
        if (CurrentStudy is not { } study || string.IsNullOrWhiteSpace(name) || name.Trim() == g.Name)
        {
            return;
        }

        name = name.Trim();
        foreach (var r in _records.Where(r => string.Equals(r.Group, g.Name, StringComparison.OrdinalIgnoreCase)))
        {
            r.Group = name;
        }

        _main.Repository.SaveRecords(_records.Where(r => r.Group == name).ToList());
        if (!_styles.Any(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            var style = new GroupStyle { Name = name, Shape = g.Style.Shape, Colour = g.Style.Colour, Italic = g.Style.Italic, Sort = g.Style.Sort };
            _main.Repository.SaveGroupStyle(study.Id, style);
        }

        Reload();
    }

    internal void RecordEdited(RecordItem item, bool groupsChanged)
    {
        _main.Repository.SaveRecords(new[] { item.Record });
        if (groupsChanged)
        {
            _styles = _main.Repository.EnsureGroupStyles(item.Record.StudyId);
            Resolve();
            RefreshGroups();
        }
        else
        {
            Resolve();
        }

        RebuildPoints();
        OnPropertyChanged(nameof(RecordCountText));
        Preview.Refresh();
    }

    /// <summary>Reads the study's records again (after adding or removing).</summary>
    internal void Reload()
    {
        if (CurrentStudy is not { } s)
        {
            return;
        }

        _records = _main.Repository.GetRecords(s.Id);
        _styles = _main.Repository.EnsureGroupStyles(s.Id);
        Resolve();
        RebuildRecords();
        RefreshGroups();
        if (CurrentSpec is { AutoArea: true } spec)
        {
            FitArea(spec);
        }

        OnPropertyChanged(nameof(RecordCountText));
        OnPropertyChanged(nameof(HasRecords));
        Preview.Refresh();
    }

    /// <summary>Adds photos with a location as records. The group is the photo's species (or first tag), else the one chosen for new points.</summary>
    public int AddPhotos(IEnumerable<PhotoItemViewModel> photos, string? group = null)
    {
        if (CurrentStudy is not { } s)
        {
            return 0;
        }

        var have = _records.Where(r => r.PhotoId != null).Select(r => r.PhotoId!.Value).ToHashSet();
        var add = photos.Where(p => p.HasLocation && !have.Contains(p.Id)).Select(p => new StudyRecord
        {
            StudyId = s.Id,
            PhotoId = p.Id,
            Group = group ?? p.Record.SpeciesOrFirstTag ?? (string.IsNullOrWhiteSpace(NewPointGroup) ? "Unnamed" : NewPointGroup),
            Latitude = p.Record.Latitude!.Value,
            Longitude = p.Record.Longitude!.Value,
            Date = p.Record.TakenLocal,
            Source = "Photo: " + p.FileName,
            UncertaintyM = p.Record.AccuracyM,
        }).ToList();
        _main.Repository.SaveRecords(add);
        Reload();
        return add.Count;
    }

    [RelayCommand]
    private void AddSelectedPhotos()
    {
        var chosen = _main.SelectedItems.Count > 0 ? _main.SelectedItems.ToList() : _main.SelectedPhoto is { } p ? new List<PhotoItemViewModel> { p } : new();
        if (chosen.Count == 0)
        {
            _main.ShowMessage("No photos are selected.", "Select photos in the library first, or add all photos with a tag.", warning: true);
            return;
        }

        var n = AddPhotos(chosen);
        var skipped = chosen.Count - n;
        _main.ShowMessage(n == 1 ? "Added 1 photo." : $"Added {n} photos.",
            skipped > 0 ? $"{skipped} left out: no location, or already in the study." : "Their species comes from the Species of each photo (or its first tag).", warning: n == 0);
    }

    public IReadOnlyList<string> PhotoTags => _main.AllTags.ToList();
    public bool HasPhotoTags => _main.AllTags.Count > 0;

    [RelayCommand]
    private void AddPhotosWithTag(string tag)
    {
        var photos = _main.AllPhotos.Where(p => p.Record.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase)).ToList();
        var n = AddPhotos(photos, tag);
        _main.ShowMessage($"Added {n} photos tagged \"{tag}\".",
            photos.Count > n ? $"{photos.Count - n} left out: no location, or already in the study." : null, warning: n == 0);
    }

    // ----- Adding photos: from the library (picker) or from files on this PC -----

    [RelayCommand]
    private void ChooseFromLibrary()
    {
        if (_main.AllPhotos.Count == 0)
        {
            _main.ShowMessage("The library is empty.", "Add photo files from this PC instead: they go into the library and onto the figure.", warning: true);
            return;
        }

        Picker.Open((photos, species) => Report(AddPhotos(photos, species), photos), asksSpecies: true, GroupNames);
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

    [RelayCommand]
    private async Task AddPhotoFolderAsync()
    {
        var folder = await _main.Ui.PickFolderAsync("Add the photos in a folder (subfolders too)");
        if (folder != null)
        {
            await AddFilesAsync(new[] { folder });
        }
    }

    /// <summary>Photo files from this PC: they go into the library (checked like any other) and onto the figure.</summary>
    public async Task<int> AddFilesAsync(IReadOnlyList<string> paths, string? group = null)
    {
        var photos = await ImportFilesAsync(paths);
        if (photos == null)
        {
            return 0;
        }

        var n = AddPhotos(photos, group);
        Report(n, photos);
        return n;
    }

    /// <summary>Imports files into the library and returns them as library photos (null: busy or nothing found).</summary>
    public async Task<IReadOnlyList<PhotoItemViewModel>?> ImportFilesAsync(IReadOnlyList<string> paths)
    {
        if (_main.IsImporting)
        {
            _main.ShowMessage("Photos are being added already.", "Wait until that has finished, then try again.", warning: true);
            return null;
        }

        var files = await Task.Run(() => Rosa.Core.Util.SupportedFiles.Expand(paths).ToList());
        if (files.Count == 0)
        {
            _main.ShowMessage("No photos found there.", "JPEG, HEIC, PNG, WebP, TIFF and camera raw files can be added.", warning: true);
            return null;
        }

        await _main.ImportAsync(files);

        // the same photo can already be in the library under another name: match by content too
        var byPath = _main.AllPhotos.GroupBy(p => Path.GetFullPath(p.FilePath), StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var bySha = _main.AllPhotos.Where(p => !string.IsNullOrEmpty(p.Record.Sha256)).GroupBy(p => p.Record.Sha256).ToDictionary(g => g.Key, g => g.First());
        var found = new List<PhotoItemViewModel>();
        foreach (var f in files)
        {
            if (byPath.TryGetValue(f, out var p))
            {
                found.Add(p);
                continue;
            }

            try
            {
                var sha = await Rosa.Core.Util.Hashing.Sha256Async(f);
                if (bySha.TryGetValue(sha, out var q))
                {
                    found.Add(q);
                }
            }
            catch (IOException)
            {
                // unreadable: the import summary already said so
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        return found.DistinctBy(p => p.Id).ToList();
    }

    private void Report(int added, IReadOnlyCollection<PhotoItemViewModel> photos)
    {
        var noPlace = photos.Count(p => !p.HasLocation);
        var already = photos.Count - noPlace - added;
        var parts = new List<string>();
        if (noPlace > 0)
        {
            parts.Add(noPlace == 1
                ? "1 photo has no location: place it on the map in the library (Place on the map by hand), then add it again."
                : $"{noPlace} photos have no location: place them on the map in the library (Place on the map by hand), then add them again.");
        }

        if (already > 0)
        {
            parts.Add(already == 1 ? "1 was on the figure already." : $"{already} were on the figure already.");
        }

        if (added > 0 && parts.Count == 0)
        {
            parts.Add("The species comes from the name you chose, or else from the Species of each photo (or its first tag).");
        }

        _main.ShowMessage(added == 1 ? $"Added 1 photo to \"{CurrentStudy?.Name}\"." : $"Added {added} photos to \"{CurrentStudy?.Name}\".",
            string.Join(" ", parts), warning: added == 0);
    }

    [RelayCommand]
    private async Task ImportTableAsync()
    {
        var path = await _main.Ui.PickFileAsync("Open a table of records (CSV or Excel)", "csv;xlsx;txt;tsv", "Table");
        if (path != null)
        {
            Import.Load(path);
        }
    }

    /// <summary>Called by the import dialog.</summary>
    internal int AddImported(IEnumerable<ImportedRow> rows, string source)
    {
        if (CurrentStudy is not { } s)
        {
            return 0;
        }

        var add = rows.Where(r => r.Latitude != null).Select(r => r.ToRecord(source, s.Id)).ToList();
        _main.Repository.SaveRecords(add);
        Reload();
        return add.Count;
    }

    [RelayCommand]
    private async Task DeleteSelectedRecordsAsync(System.Collections.IList? items)
    {
        var chosen = items?.OfType<RecordItem>().ToList() ?? (SelectedRecord != null ? new List<RecordItem> { SelectedRecord } : new());
        if (chosen.Count == 0)
        {
            return;
        }

        if (!await _main.Ui.ConfirmAsync("Remove records", chosen.Count == 1 ? "Remove this record from the study? Its photo stays in the library." : $"Remove {chosen.Count} records from the study? Photos stay in the library.", "Remove"))
        {
            return;
        }

        _main.Repository.DeleteRecords(chosen.Select(c => c.Record.Id));
        Reload();
    }

    // ----- Clicking on the preview: add or move a point -----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PointerHint))]
    private bool _isAddingPoints;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PointerHint))]
    private bool _isMovingRecord;

    [ObservableProperty]
    private string _newPointGroup = "";

    partial void OnIsAddingPointsChanged(bool value)
    {
        if (value)
        {
            IsMovingRecord = false;
        }
    }

    partial void OnIsMovingRecordChanged(bool value)
    {
        if (value)
        {
            IsAddingPoints = false;
        }
    }

    public string PointerHint => IsAddingPoints ? $"Click on the map to add a record of {(string.IsNullOrWhiteSpace(NewPointGroup) ? "the species above" : NewPointGroup)}. Esc stops."
        : IsMovingRecord ? "Click where the selected record belongs. Esc stops."
        : "Drag to move the map, wheel to zoom. Drag the legend, scale bar, north arrow or inset to another corner.";

    partial void OnNewPointGroupChanged(string value) => OnPropertyChanged(nameof(PointerHint));

    public void ClickAt(SKPoint pt)
    {
        if (Preview.Layout?.Panels.FirstOrDefault(p => p.Rect.Contains(pt)) is not { } panel || CurrentStudy is not { } s)
        {
            return;
        }

        var (lat, lon) = panel.ToLatLon(pt.X, pt.Y);
        if (IsAddingPoints)
        {
            var group = string.IsNullOrWhiteSpace(NewPointGroup) ? "Unnamed" : NewPointGroup.Trim();
            var rec = new StudyRecord { StudyId = s.Id, Group = group, Latitude = lat, Longitude = lon, Date = DateTime.Today, Source = "Map" };
            _main.Repository.SaveRecords(new[] { rec });
            Reload();
            SelectedRecord = Records.FirstOrDefault(r => r.Record.Id == rec.Id);
            return;
        }

        if (IsMovingRecord && SelectedRecord is { } sel)
        {
            if (sel.Record.PhotoId != null)
            {
                _main.ShowMessage("This record is a photo.", "Move the photo on the library map instead; the figure follows it.", warning: true);
                IsMovingRecord = false;
                return;
            }

            sel.Record.Latitude = lat;
            sel.Record.Longitude = lon;
            sel.Record.OriginalPosition = null;
            _main.Repository.SaveRecords(new[] { sel.Record });
            IsMovingRecord = false;
            Resolve();
            sel.Moved(_resolved[_records.IndexOf(sel.Record)]);
            RebuildPoints();
            Preview.Refresh();
            return;
        }

        // a plain click on a marker selects its record in the table
        if (Preview.Layout.Markers.FirstOrDefault(m => { var r = m.Rect; r.Inflate(3, 3); return r.Contains(pt); }) is { Point: { } p })
        {
            SelectedRecord = Records.FirstOrDefault(r => r.Record.Id == p.RecordId);
        }
    }

    [RelayCommand]
    private void StopPointer()
    {
        IsAddingPoints = false;
        IsMovingRecord = false;
    }

    // ----- Drawing -----

    private FigureInput? BuildInput()
    {
        if (CurrentSpec is not { } s)
        {
            return null;
        }

        var (marks, note) = InvasiveMarks(s);
        return new FigureInput { Spec = s, Points = _points, Groups = _styles, Marks = marks, MarkNote = note, Known = _known };
    }

    /// <summary>
    /// 0.11.0: with "Mark invasive species" on, an asterisk after each species that a list has as invasive where its
    /// records are, and a footnote naming the lists and areas ("* Invasive in Ireland: EU list, GRIIS, Ireland 2013").
    /// </summary>
    internal (IReadOnlyDictionary<string, string>? Marks, string? Note) InvasiveMarks(FigureSpec s)
    {
        if (!s.MarkInvasive || SpeciesIndex.Shared is not { IsReady: true })
        {
            return (null, null);
        }

        var marked = Groups.Where(g => g.IsInvasive).ToList();
        if (marked.Count == 0)
        {
            return (null, null);
        }

        // short enough for a legend: the places once ("Ireland", not also "the island of Ireland"), at most two lists named
        var lists = marked.SelectMany(g => g.Statuses).Where(x => x.Invasive).ToList();
        var areas = lists.Where(x => !x.IsEuList)
            .Select(x => x.Region == "IE-ISLAND" ? "Ireland" : SpeciesIndex.RegionName(x.Region, PlaceIndex.Shared.CountryName))
            .Distinct().ToList();
        var where = areas.Count == 0 ? "the EU" : string.Join(", ", areas.Take(2)) + (areas.Count > 2 ? " and other places" : "");
        var names = lists.Select(x => x.ShortName).Distinct().ToList();
        var listText = string.Join(", ", names.Take(2)) + (names.Count > 2 ? $" and {names.Count - 2} more" : "");
        var note = $"* Invasive in {where} ({listText})";
        return (marked.ToDictionary(g => g.Name, _ => "*", StringComparer.OrdinalIgnoreCase), note);
    }

    /// <summary>The figure as it will be exported (tests and the wizard use it).</summary>
    public FigureInput? CurrentInput => BuildInput();

    public string DefaultCaption => CurrentSpec is { } s
        ? Rosa.Core.Text.L.X(FigureData.DefaultCaption(_points, s, TileFetcher.Credit(s.BaseMap)) + (InvasiveMarks(s).Note is { } n ? " " + n + "." : "") + KnownCaption(s) + SpreadCaption(s))
        : "";

    /// <summary>0.16.6: the sentence the caption needs when symbols were moved apart on the map.</summary>
    private string SpreadCaption(FigureSpec s) =>
        s.SpreadOverlaps && Preview.Layout?.Spread > 0 ? " Symbols that would overlap are drawn apart, with a thin line to each true position." : "";

    private bool _lastSpread;

    private void OnPreviewDrawn()
    {
        var spread = Preview.Layout?.Spread > 0;
        if (spread != _lastSpread)
        {
            _lastSpread = spread;
            OnPropertyChanged(nameof(DefaultCaption));
            OnPropertyChanged(nameof(CaptionText));
        }
    }

    public string CaptionText => string.IsNullOrWhiteSpace(CurrentSpec?.Caption) ? DefaultCaption : CurrentSpec!.Caption!;

    // ----- Export -----

    [RelayCommand]
    private async Task SavePictureAsync(string format)
    {
        if (BuildInput() is not { } input || CurrentFigure is not { } f)
        {
            return;
        }

        var (ext, type) = format switch
        {
            "pdf" => ("pdf", "PDF"),
            "svg" => ("svg", "SVG drawing"),
            _ => ("png", "PNG picture"),
        };
        var path = await _main.Ui.PickSaveFileAsync("Save the figure", $"{Safe(CurrentStudy?.Name)} {Safe(f.Name)}.{ext}", ext, type);
        if (path == null)
        {
            return;
        }

        await SavePictureToAsync(input, path, f.Name);
    }

    public async Task SavePictureToAsync(FigureInput input, string path, string title)
    {
        try
        {
            _main.ShowMessage("Saving the figure...", null, warning: false);
            await FigureExport.SaveAsync(input, path, title);
            _main.LastOutput = path;
            _main.ShowMessage($"Saved {Path.GetFileName(path)}.",
                $"{FigureExport.SizeText(input.Spec)}. In Word: Insert > Pictures. In Google Docs: Insert > Image > Upload from computer. Caption: {CaptionText}",
                warning: false, "Open", _main.OpenLastOutputCommand);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _main.ShowMessage("Could not save the figure.", ex.Message, warning: true);
        }
    }

    private static string Safe(string? s) => string.Concat((s ?? "Figure").Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();

    public bool CanCopyPicture => FigureExport.CanCopyPicture;

    [RelayCommand]
    private async Task CopyPictureAsync()
    {
        if (BuildInput() is not { } input)
        {
            return;
        }

        var ok = await FigureExport.CopyPictureAsync(input);
        _main.ShowMessage(ok ? "Copied the figure." : "Could not copy the figure.",
            ok ? "Paste it into Word or Google Docs (Ctrl+V). It keeps its size: " + FigureExport.SizeText(input.Spec) + "." : "Save it as a PNG instead.", warning: !ok);
    }

    [RelayCommand]
    private async Task CopyCaptionAsync()
    {
        await _main.Ui.CopyTextAsync(CaptionText);
        _main.ShowMessage("Copied the caption.", CaptionText, warning: false);
    }

    [RelayCommand]
    private async Task SaveTableAsync(string format)
    {
        var dwc = format == "dwc";
        var path = await _main.Ui.PickSaveFileAsync(dwc ? "Save the records for GBIF or a biodiversity data centre (Darwin Core)" : "Save the table of records",
            $"{Safe(CurrentStudy?.Name)} {Safe(CurrentFigure?.Name)} records.{(dwc ? "csv" : "xlsx")}", dwc ? "csv" : "xlsx", dwc ? "Darwin Core CSV" : "Excel workbook");
        if (path == null)
        {
            return;
        }

        try
        {
            FigureExport.SaveTable(_points, path, CaptionText,
                HasKnown && !dwc ? p => Novelty.Text(p.Latitude, p.Longitude, p.Group, _known, _knownFetches, CurrentSpec?.NoveltyKm ?? 10) : null);
            _main.LastOutput = path;
            _main.ShowMessage($"Saved {Path.GetFileName(path)}.", dwc ? "Darwin Core columns: occurrenceID, scientificName, eventDate, decimalLatitude, decimalLongitude and more." : "The numbers match the numbers on the map (turn on Numbers).",
                warning: false, "Open", _main.OpenLastOutputCommand);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _main.ShowMessage("Could not save the table.", ex.Message, warning: true);
        }
    }
}
