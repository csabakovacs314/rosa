using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rosa.Core.Field;
using Rosa.Core.Figures;
using Rosa.Core.Models;
using Rosa.Core.Species;
using Rosa.Core.Storage;
using Rosa.Desktop.Figures;
using Rosa.Desktop.Services;

namespace Rosa.Desktop.ViewModels;

/// <summary>A photo of a plant, with the organ it shows (helps Pl@ntNet).</summary>
public sealed partial class FieldPhotoItem : ObservableObject
{
    private readonly FieldDayViewModel _owner;

    public FieldPhotoItem(FieldDayViewModel owner, PhotoItemViewModel photo, OrganChoice organ)
    {
        _owner = owner;
        Photo = photo;
        _organ = organ;
    }

    public PhotoItemViewModel Photo { get; }
    public string FileName => Photo.FileName;
    public string TimeText => Photo.Record.TakenLocal?.ToString("HH:mm:ss", CultureInfo.InvariantCulture) ?? "no time";
    public bool HasLocation => Photo.HasLocation;
    public string OrganName => $"{FileName} shows";

    /// <summary>The choices, here so the box has them as soon as it is made (a list found later made it write back nothing).</summary>
    public IReadOnlyList<OrganChoice> Organs => _owner.Organs;

    private OrganChoice _organ;

    public OrganChoice Organ
    {
        get => _organ;
        set
        {
            // a box being built or taken down sets nothing: the organ stays
            if (value is null || ReferenceEquals(value, _organ))
            {
                return;
            }

            _organ = value;
            OnPropertyChanged();
            _owner.OrganChanged(this);
        }
    }
}

/// <summary>One plant of a field day: its photos and what was decided.</summary>
public sealed partial class PlantItem : ObservableObject
{
    public PlantItem(int plant, List<FieldPhotoItem> photos, FieldPlant state)
    {
        Plant = plant;
        Photos = photos;
        State = state;
    }

    /// <summary>The plant's number as stored (stays the same when others are split or joined).</summary>
    public int Plant { get; }

    public List<FieldPhotoItem> Photos { get; }
    public FieldPlant State { get; }

    /// <summary>1, 2, 3 in time order, as shown.</summary>
    [ObservableProperty]
    private int _index;

    [ObservableProperty]
    private int _stop;

    [ObservableProperty]
    private bool _isFirstInStop;

    [ObservableProperty]
    private string _stopText = "";

    /// <summary>The first photo: the list binds to its thumbnail, which loads when first asked for.</summary>
    public PhotoItemViewModel? Cover => Photos.Count > 0 ? Photos[0].Photo : null;
    public DateTime? Start => Photos.Select(p => p.Photo.Record.TakenLocal).Where(t => t != null).Min();
    public bool HasLocation => Photos.Any(p => p.HasLocation);

    public (double Lat, double Lon)? Centre => FieldHelp.Centre(Photos.Select(p => p.Photo.Record));

    public string Title => State.Species is { Length: > 0 } s ? (State.Uncertain ? "cf. " + s : s) : $"Plant {Index}";
    public bool IsItalic => State.Species is { Length: > 0 };

    public string Detail => $"{(Photos.Count == 1 ? "1 photo" : $"{Photos.Count} photos")} · {Start?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "no time"}" +
                            (HasLocation ? "" : " · no location");

    public bool IsNamed => State.Species is { Length: > 0 } && !State.Skipped;
    public bool IsUncertain => IsNamed && State.Uncertain;
    public bool IsSkipped => State.Skipped;
    public bool IsAdded => State.StudyId != null;
    public bool NoName => !IsNamed && !IsSkipped;

    public string StatusText => IsAdded ? "Added to a study" : IsSkipped ? "Not a record" : IsUncertain ? "Uncertain (cf.), to check" : IsNamed ? "Named" : "No name yet";

    public string AccessibleText => $"Plant {Index}, {Title}, {Detail}, {StatusText}";

    public void Changed()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(IsItalic));
        OnPropertyChanged(nameof(Detail));
        OnPropertyChanged(nameof(IsNamed));
        OnPropertyChanged(nameof(IsUncertain));
        OnPropertyChanged(nameof(IsSkipped));
        OnPropertyChanged(nameof(IsAdded));
        OnPropertyChanged(nameof(NoName));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(AccessibleText));
        OnPropertyChanged(nameof(Cover));
    }

    partial void OnIndexChanged(int value) => Changed();
}

/// <summary>A Pl@ntNet suggestion on the field day screen, with what the other sources say about it.</summary>
public sealed partial class HelpSuggestion : ObservableObject
{
    public HelpSuggestion(PlantSuggestion s, int key, string? nearby, string? listed, bool invasive, IRelayCommand use)
    {
        Suggestion = s;
        Key = key;
        NearbyText = nearby ?? "";
        ListedText = listed ?? "";
        IsInvasive = invasive;
        UseCommand = use;
    }

    public PlantSuggestion Suggestion { get; }
    public int Key { get; }
    public string Name => Suggestion.Name;
    public string PercentText => $"{Suggestion.Percent} %";
    public string Detail => string.Join(" · ", new[] { Suggestion.Family, Suggestion.CommonNames.Count > 0 ? string.Join(", ", Suggestion.CommonNames.Take(2)) : null }
        .Where(x => !string.IsNullOrWhiteSpace(x)));

    public bool HasDetail => Detail.Length > 0;
    public string NearbyText { get; }
    public bool HasNearby => NearbyText.Length > 0;
    public string ListedText { get; }
    public bool HasListed => ListedText.Length > 0;
    public bool IsInvasive { get; }
    public string KeyText => Key <= 9 ? Key.ToString(CultureInfo.InvariantCulture) : "";
    public IRelayCommand UseCommand { get; }
    public string UseName => $"Use {Name} ({PercentText})";
    public string AccessibleText => $"{Key}: {Name}, {PercentText}{(HasDetail ? ", " + Detail : "")}{(HasNearby ? ", " + NearbyText : "")}{(HasListed ? ", " + ListedText : "")}";

    /// <summary>Pl@ntNet's reference pictures, loaded when shown.</summary>
    public ObservableCollection<Bitmap> Pictures { get; } = new();

    public bool HasPictures => Pictures.Count > 0;
    public string PicturesCredit => Suggestion.Images.Count > 0 ? "Reference pictures: Pl@ntNet" + (Suggestion.Images[0].Credit is { Length: > 0 } c ? ", " + c : "") : "";

    public void PicturesChanged() => OnPropertyChanged(nameof(HasPictures));

    /// <summary>0.16.1: bigger reference pictures for the Identify window, with the organ each shows.</summary>
    public ObservableCollection<RefPicture> Large { get; } = new();

    public bool HasLarge => Large.Count > 0;
    internal bool LargeAsked { get; set; }

    public void LargeChanged() => OnPropertyChanged(nameof(HasLarge));

    /// <summary>The species page on GBIF, when Pl@ntNet gave its GBIF number.</summary>
    public string? GbifUrl => Suggestion.GbifId is { } id ? $"https://www.gbif.org/species/{id}" : null;

    public bool HasGbif => GbifUrl != null;

    /// <summary>0.16.1: "Seen here before: 2 of your records" when one of your records near the plant has this name.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSeen))]
    private string _seenText = "";

    public bool HasSeen => SeenText.Length > 0;
    public IRelayCommand? OpenGbifCommand { get; set; }
    public string GbifName => $"Open the GBIF page of {Name}";
}

/// <summary>0.16.1: a reference picture of a Pl@ntNet suggestion, shown in the Identify window.</summary>
public sealed class RefPicture
{
    public RefPicture(Bitmap image, string suggestion, string? organ, string? credit)
    {
        Image = image;
        Suggestion = suggestion;
        Organ = organ ?? "";
        Credit = credit ?? "";
    }

    public Bitmap Image { get; }
    public string Suggestion { get; }
    public string Organ { get; }
    public string Credit { get; }
    public string Caption => Organ.Length > 0 ? $"{Suggestion}, {Organ}" : Suggestion;
    public string CreditText => Credit.Length > 0 ? $"Pl@ntNet, {Credit}" : "Pl@ntNet";
    public string AccessibleName => $"Reference picture of {Suggestion}{(Organ.Length > 0 ? ", " + Organ : "")}: compare with your photo";
}

/// <summary>A species from the user's own records or from GBIF, for the helper.</summary>
public sealed class HelpSpecies
{
    public HelpSpecies(string name, string detail, IRelayCommand use)
    {
        Name = name;
        Detail = detail;
        UseCommand = use;
    }

    public string Name { get; }
    public string Detail { get; }
    public IRelayCommand UseCommand { get; }
    public string UseName => $"Use {Name}";
    public string AccessibleText => $"{Name}, {Detail}";
}

/// <summary>
/// 0.15.0, the field day screen: the plants of a field day in time order (grouped into stops), the map of the day,
/// the photos of the selected plant with the organ each shows, and the identification helper: Pl@ntNet with all
/// photos of the plant at once, species of the user's own records here, species GBIF has published records of
/// nearby, and the invasive lists of the place. The botanist decides; names go onto the photos, and named plants
/// become records of a study with one button.
/// </summary>
public sealed partial class FieldDayViewModel : ObservableObject
{
    private static readonly HttpClient PictureHttp = CreatePictureClient();
    private readonly MainViewModel _main;
    private readonly FieldDaysViewModel _owner;
    private List<(string Species, double Lat, double Lon, long? PhotoId)> _known = new();
    private CancellationTokenSource? _cts;
    private CancellationTokenSource _life = new();
    private readonly List<Task> _background = new();
    private int _mapVersion;
    private (PlantItem Plant, FieldPlant Before, List<(PhotoItemViewModel Photo, string? Species, SpeciesSource Source, double? Score)> Photos)? _undoState;

    /// <summary>The last decision, for Undo (one step). 0.15.1: a button of its own, not only Ctrl+Z and the message bar.</summary>
    private (PlantItem Plant, FieldPlant Before, List<(PhotoItemViewModel Photo, string? Species, SpeciesSource Source, double? Score)> Photos)? _undo
    {
        get => _undoState;
        set
        {
            _undoState = value;
            OnPropertyChanged(nameof(CanUndo));
            OnPropertyChanged(nameof(UndoTip));
            UndoCommand.NotifyCanExecuteChanged();
        }
    }

    public bool CanUndo => _undoState != null;

    public string UndoTip => _undoState is { } u
        ? $"Puts plant {u.Plant.Index} back as it was before the last decision (Ctrl+Z)"
        : "Nothing to undo yet (Ctrl+Z)";

    public FieldDayViewModel(MainViewModel main, FieldDaysViewModel owner)
    {
        _main = main;
        _owner = owner;
    }

    private static HttpClient CreatePictureClient()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        h.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", Rosa.Desktop.Map.MapController.UserAgent);
        return h;
    }

    /// <summary>For tests: no reference pictures are downloaded.</summary>
    public static bool NoPictures { get; set; }

    /// <summary>
    /// Finishes when the map drawing and the offline preparation started so far have ended (tests wait for this
    /// before closing, so no work of one test runs into the next).
    /// </summary>
    public Task WhenIdle()
    {
        lock (_background)
        {
            _background.RemoveAll(t => t.IsCompleted);
            return Task.WhenAll(_background.ToArray());
        }
    }

    private void Track(Task t)
    {
        lock (_background)
        {
            _background.RemoveAll(x => x.IsCompleted);
            _background.Add(t);
        }
    }

    public ObservableCollection<PlantItem> Plants { get; } = new();
    public ObservableCollection<FieldPhotoItem> PlantPhotos { get; } = new();
    public ObservableCollection<HelpSuggestion> Suggestions { get; } = new();
    public ObservableCollection<HelpSpecies> SeenHere { get; } = new();
    public ObservableCollection<HelpSpecies> Nearby { get; } = new();
    public ObservableCollection<Study> Studies { get; } = new();
    public IReadOnlyList<OrganChoice> Organs => _main.PlantOrgans;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Name), nameof(SubText))]
    private FieldDay? _day;

    public string Name => Day?.Name ?? "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelected), nameof(SelectedTitle), nameof(CanSplit), nameof(CanJoin))]
    [NotifyCanExecuteChangedFor(nameof(UseCommand), nameof(UncertainCommand), nameof(SameAsBeforeCommand), nameof(SkipCommand), nameof(IdentifyCommand),
        nameof(JoinWithBeforeCommand), nameof(SplitHereCommand), nameof(OpenIdentifyCommand), nameof(RemovePlantCommand))]
    private PlantItem? _selected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBigPhoto), nameof(BigPhoto), nameof(BigPictureName), nameof(CanSplit))]
    [NotifyCanExecuteChangedFor(nameof(SplitHereCommand), nameof(RemovePhotoCommand))]
    private FieldPhotoItem? _selectedPhoto;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UseCommand), nameof(UncertainCommand))]
    private string _species = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCheck))]
    private string _checkText = "";

    [ObservableProperty]
    private bool _checkNeedsAttention;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasListed))]
    private string _listedText = "";

    [ObservableProperty]
    private bool _listedInvasive;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(IdentifyCommand))]
    [NotifyPropertyChangedFor(nameof(CanIdentify))]
    private bool _isIdentifying;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNote))]
    private string _note = "";

    [ObservableProperty]
    private Bitmap? _mapImage;

    [ObservableProperty]
    private bool _mapOnPlant;

    [ObservableProperty]
    private string _mapText = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOffline))]
    private string _offlineText = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AddText), nameof(AddHint), nameof(HasAddHint))]
    [NotifyCanExecuteChangedFor(nameof(AddToStudyCommand))]
    private Study? _study;

    /// <summary>0.16.6: photos that records of the chosen study came from, so a plant is added once per study (and can go to another study too).</summary>
    private HashSet<long> _inStudy = new();

    partial void OnStudyChanged(Study? value) => RefreshInStudy(value);

    private void RefreshInStudy(Study? value)
    {
        _inStudy = value == null ? new HashSet<long>() : _main.Repository.GetRecords(value.Id).Where(r => r.PhotoId != null).Select(r => r.PhotoId!.Value).ToHashSet();
        OnPropertyChanged(nameof(AddText));
        OnPropertyChanged(nameof(AddHint));
        OnPropertyChanged(nameof(HasAddHint));
        AddToStudyCommand.NotifyCanExecuteChanged();
    }

    private bool InStudy(PlantItem p) => p.Photos.Any(x => _inStudy.Contains(x.Photo.Id));

    [ObservableProperty]
    private bool _isChecking;

    public bool HasSelected => Selected != null;
    public bool HasBigPhoto => SelectedPhoto != null;
    public PhotoItemViewModel? BigPhoto => SelectedPhoto?.Photo;
    public string BigPictureName => SelectedPhoto is { } p ? $"Photo {p.FileName}, taken {p.TimeText}" : "";
    public string SelectedTitle => Selected is { } p ? $"Plant {p.Index}: {(p.IsNamed ? p.Title : "no name yet")}" : "";
    public bool HasCheck => CheckText.Length > 0;
    public bool HasListed => ListedText.Length > 0;
    public bool HasNote => Note.Length > 0;
    public bool HasOffline => OfflineText.Length > 0;
    public bool HasSuggestions => Suggestions.Count > 0;
    public bool HasSeenHere => SeenHere.Count > 0;
    public bool HasNearby => Nearby.Count > 0;
    public bool NoSeenHere => SeenHere.Count == 0;
    public bool HasKey => _main.HasPlantNetKey;
    public bool NeedsKey => !_main.HasPlantNetKey;
    public bool CanIdentify => HasKey && !IsIdentifying && Selected != null;
    public string RemainingText => _main.PlantNetRemainingText;
    public bool CanSplit => Selected is { Photos.Count: > 1 } p && SelectedPhoto != null && p.Photos.IndexOf(SelectedPhoto) > 0;
    public bool CanJoin => Selected != null && Plants.IndexOf(Selected) > 0;
    public bool CanCheckForNew => Day is { SourceKind: FieldSourceKind.Library } ||
                                  (Day is { SourceKind: FieldSourceKind.Folder } d && !d.SourcePath.Split('|', StringSplitOptions.RemoveEmptyEntries).All(Rosa.Core.Util.SupportedFiles.IsSupported));
    public bool HasFolder => Day is { Folder.Length: > 0 };

    public int Total => Plants.Count;
    public int Named => Plants.Count(p => p.IsNamed);
    public int Waiting => Plants.Count(p => p.NoName);
    public int Unlocated => Plants.SelectMany(p => p.Photos).Count(p => !p.HasLocation);
    public bool HasUnlocated => Unlocated > 0;

    public string UnlocatedText => Unlocated == 1
        ? "1 photo has no location. Why? tells what happened; a phone timeline or GPX track of the day can place it."
        : $"{Unlocated} photos have no location. Why? tells what happened; a phone timeline or GPX track of the day can place them.";

    /// <summary>0.16.1: what the file of the first photo without a location says (camera off, or removed on upload).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWhy))]
    private string _whyHeadline = "";

    [ObservableProperty]
    private string _whyDetail = "";

    public bool HasWhy => WhyHeadline.Length > 0;

    [RelayCommand]
    private async Task WhyNoLocationAsync()
    {
        var first = Plants.SelectMany(p => p.Photos).FirstOrDefault(p => !p.HasLocation);
        if (first?.Photo.Record.FilePath is not { Length: > 0 } path || !File.Exists(path))
        {
            WhyHeadline = "The photo file is not on this PC.";
            WhyDetail = "ROSA needs the photo file to see what the camera saved. Check for new photos, or open the folder of the field day.";
            return;
        }

        try
        {
            var rec = await Task.Run(() => new Rosa.Core.Metadata.PhotoMetadataReader().Read(path));
            var r = UploadCheck.Evaluate(rec);
            WhyHeadline = r.Headline;
            WhyDetail = r.Detail;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            WhyHeadline = "The photo file could not be read.";
            WhyDetail = ex.Message;
        }
    }

    [RelayCommand]
    private void CloseWhy()
    {
        WhyHeadline = "";
        WhyDetail = "";
    }

    public string SubText => Day is not { } d ? "" :
        $"{Plants.Count} {(Plants.Count == 1 ? "plant" : "plants")} at {Plants.Select(p => p.Stop).Distinct().Count()} {(Plants.Select(p => p.Stop).Distinct().Count() == 1 ? "stop" : "stops")} · " +
        $"{Named} named, {Waiting} without a name · from {d.SourceLabel}";

    /// <summary>
    /// Plants that can become records of the chosen study: named, not set aside, with a location, not in that study yet
    /// (0.16.6: before, a plant added to any study could never go to another one, so a new figure got nothing).
    /// </summary>
    private List<PlantItem> Addable => Plants.Where(p => p.IsNamed && p.HasLocation && !InStudy(p)).ToList();

    public string AddText
    {
        get
        {
            var n = Addable.Count;
            return n == 0 ? "Add named plants to a study" : n == 1 ? "Add 1 plant to the study" : $"Add {n} plants to the study";
        }
    }

    /// <summary>Why nothing can be added, when that is so (the button alone only went grey).</summary>
    public string AddHint
    {
        get
        {
            if (Day == null || Plants.Count == 0 || Addable.Count > 0)
            {
                return "";
            }

            if (Study == null)
            {
                return "Choose a study at the top to add the named plants to.";
            }

            var named = Plants.Where(p => p.IsNamed).ToList();
            if (named.Count == 0)
            {
                return "Only named plants become records: give a plant its name first (Use, or a Pl@ntNet suggestion).";
            }

            if (named.All(InStudy))
            {
                return $"All named plants are in \"{Study.Name}\" already. Choose another study at the top to add them there too, or name the other plants.";
            }

            return "The named plants have no location, so they cannot be put on a map. Place them with Find locations, or a GPX track.";
        }
    }

    public bool HasAddHint => AddHint.Length > 0;

    public Func<string?, CancellationToken, Task<IEnumerable<object>>> SpeciesPopulator => async (text, ct) =>
    {
        var found = await _main.Figures.SpeciesPopulator(text, ct);
        return string.Equals(text?.Trim() ?? "", Species.Trim(), StringComparison.Ordinal) ? found : Array.Empty<object>();
    };

    /// <summary>The name box was set from here: the view clears what the box remembers and puts the keyboard there.</summary>
    public event Action? NameReset;

    // ======================================================================

    public void Open(FieldDay day)
    {
        _cts?.Cancel();
        if (_life.IsCancellationRequested)
        {
            _life = new CancellationTokenSource();
        }

        Day = day;
        _main.Settings.LastFieldDayId = day.Id;
        Studies.Clear();
        _main.Repository.DefaultStudy();
        foreach (var s in _main.Repository.GetStudies())
        {
            Studies.Add(s);
        }

        // 0.16.6: opened from Maps for papers, the plants go to the study of the figure on screen
        var figureStudy = _main.IsFiguresOpen ? _main.Figures.CurrentStudy?.Id : null;
        Study = Studies.FirstOrDefault(s => s.Id == (figureStudy ?? _main.Settings.FigureStudyId)) ?? Studies.FirstOrDefault();
        RefreshInStudy(Study);   // also when the same study is chosen again: its records may have changed
        Build();
        LoadKnown();
        ShowNearby();
        Note = "";
        _undo = null;
        WhyHeadline = "";
        WhyDetail = "";
        IdentifyOpen = false;
        IsOpen = true;
        Selected = Plants.FirstOrDefault(p => p.NoName) ?? Plants.FirstOrDefault();
        RenderMap();
        Track(PrepareOfflineAsync());
    }

    /// <summary>Plants from the stored photos and decisions; stops as in the 0.14 inbox (45 minutes or 500 m).</summary>
    private void Build()
    {
        var keep = Selected?.Plant;
        Plants.Clear();
        if (Day is not { } day)
        {
            return;
        }

        var byId = _main.AllPhotos.ToDictionary(p => p.Id);
        var links = _main.Repository.GetFieldPhotos(day.Id).Where(l => byId.ContainsKey(l.PhotoId)).ToList();
        var states = _main.Repository.GetFieldPlants(day.Id).ToDictionary(s => s.Plant);
        var organs = Organs.ToDictionary(o => o.Value);
        foreach (var g in links.GroupBy(l => l.Plant))
        {
            var photos = g.Select(l => new FieldPhotoItem(this, byId[l.PhotoId], l.Organ is { } o && organs.TryGetValue(o, out var oc) ? oc : Organs[0]))
                .OrderBy(p => p.Photo.Record.TakenLocal ?? DateTime.MaxValue).ThenBy(p => p.FileName, StringComparer.OrdinalIgnoreCase).ToList();
            var state = states.TryGetValue(g.Key, out var s) ? s : new FieldPlant { Plant = g.Key };
            if (state.Species == null && !state.Skipped && photos.Select(p => p.Photo.Record.Species).Distinct(StringComparer.OrdinalIgnoreCase).ToList() is [{ Length: > 0 } named])
            {
                // the photos were named in the library already
                state.Species = named;
                state.How = "Named in the library";
            }

            Plants.Add(new PlantItem(g.Key, photos, state));
        }

        var ordered = Plants.OrderBy(p => p.Start ?? DateTime.MaxValue).ThenBy(p => p.Plant).ToList();
        Plants.Clear();
        var visits = VisitGrouper.Group(ordered.SelectMany(p => p.Photos).Select(p => p.Photo.Record)).OrderBy(v => v.Start).ToList();
        var stopOf = new Dictionary<long, int>();
        for (var i = 0; i < visits.Count; i++)
        {
            foreach (var p in visits[i].Photos)
            {
                stopOf[p.Id] = i + 1;
            }
        }

        var lastStop = -1;
        var index = 0;
        foreach (var p in ordered)
        {
            p.Index = ++index;
            p.Stop = p.Photos.Select(x => stopOf.TryGetValue(x.Photo.Id, out var st) ? st : 0).DefaultIfEmpty(0).Min();
            p.IsFirstInStop = p.Stop != lastStop;
            if (p.IsFirstInStop)
            {
                var visit = p.Stop > 0 && p.Stop <= visits.Count ? visits[p.Stop - 1] : null;
                p.StopText = visit == null ? "Without a capture time"
                    : $"Stop {p.Stop} · {visit.Start.ToString("HH:mm", CultureInfo.InvariantCulture)}{(visit.PlaceText.Length > 0 ? " · " + visit.PlaceText : "")}";
            }

            lastStop = p.Stop;
            Plants.Add(p);
        }

        if (keep is { } k && Plants.FirstOrDefault(p => p.Plant == k) is { } again)
        {
            Selected = again;
        }

        Counts();
    }

    private void Counts()
    {
        OnPropertyChanged(nameof(Total));
        OnPropertyChanged(nameof(Named));
        OnPropertyChanged(nameof(Waiting));
        OnPropertyChanged(nameof(SubText));
        OnPropertyChanged(nameof(AddText));
        OnPropertyChanged(nameof(AddHint));
        OnPropertyChanged(nameof(HasAddHint));
        OnPropertyChanged(nameof(Unlocated));
        OnPropertyChanged(nameof(HasUnlocated));
        OnPropertyChanged(nameof(UnlocatedText));
        OnPropertyChanged(nameof(CanJoin));
        OnPropertyChanged(nameof(CanCheckForNew));
        OnPropertyChanged(nameof(HasFolder));
        AddToStudyCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Species of the user's own named photos and study records, for "Seen here before".</summary>
    private void LoadKnown()
    {
        var list = new List<(string, double, double, long?)>();
        foreach (var p in _main.AllPhotos)
        {
            if (p.HasLocation && p.Record.Species is { Length: > 0 } s)
            {
                list.Add((s, p.Record.Latitude!.Value, p.Record.Longitude!.Value, p.Id));
            }
        }

        foreach (var st in _main.Repository.GetStudies())
        {
            foreach (var r in _main.Repository.GetRecords(st.Id))
            {
                if (r.PhotoId == null && r.Group.Length > 0)
                {
                    list.Add((r.Group, r.Latitude, r.Longitude, null));
                }
            }
        }

        _known = list;
    }

    // ----- selection -----

    partial void OnSelectedChanged(PlantItem? value)
    {
        _cts?.Cancel();
        IdentifyPlantChanged();
        PlantPhotos.Clear();
        if (value != null)
        {
            foreach (var p in value.Photos)
            {
                PlantPhotos.Add(p);
            }
        }

        SelectedPhoto = PlantPhotos.FirstOrDefault();
        Species = value?.State.Species ?? "";
        NameReset?.Invoke();
        ShowSuggestions();
        ShowSeenHere();
        MarkSeen();
        UpdateListed();
        OnPropertyChanged(nameof(CanIdentify));
        if (MapOnPlant)
        {
            RenderMap();
        }
        else
        {
            RenderMap(delayMs: 60);
        }
    }

    [RelayCommand]
    private void Next() => Move(+1);

    [RelayCommand]
    private void Previous() => Move(-1);

    private void Move(int step)
    {
        if (Plants.Count == 0)
        {
            return;
        }

        var i = Selected == null ? -1 : Plants.IndexOf(Selected);
        Selected = Plants[Math.Clamp(i + step, 0, Plants.Count - 1)];
    }

    internal void OrganChanged(FieldPhotoItem p)
    {
        if (Day is not { } day || Selected is not { } plant || !plant.Photos.Contains(p))
        {
            return;
        }

        _main.Repository.SaveFieldPhotos(day.Id, new[] { new FieldPhoto(p.Photo.Id, plant.Plant, p.Organ.Value == "auto" ? null : p.Organ.Value) });
    }

    // ----- what the helper shows -----

    partial void OnSpeciesChanged(string value)
    {
        var name = value.Trim();
        if (name.Length < 3 || SpeciesIndex.Shared is not { IsReady: true } ix)
        {
            CheckText = "";
            CheckNeedsAttention = false;
        }
        else
        {
            var check = ix.Check(name);
            CheckText = check?.Summary ?? "";
            CheckNeedsAttention = check?.Match is NameMatch.NotFound or NameMatch.Synonym;
        }

        UpdateListed();
    }

    /// <summary>The invasive lists of this place for the name in the box.</summary>
    private void UpdateListed()
    {
        ListedText = "";
        ListedInvasive = false;
        var name = Species.Trim();
        if (name.Length < 3 || Selected?.Centre is not { } c || SpeciesIndex.Shared is not { IsReady: true } ix)
        {
            return;
        }

        try
        {
            var st = ix.StatusAt(name, c.Lat, c.Lon);
            if (st.Count > 0)
            {
                ListedInvasive = st.Any(s => s.Invasive);
                ListedText = (ListedInvasive ? "Invasive here: " : "Introduced here: ") + SpeciesIndex.ShortStatus(st);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
        {
            // the list is being rebuilt
        }
    }

    /// <summary>Pl@ntNet's last answer for this plant (kept on its photos), with what GBIF and the lists say about each suggestion.</summary>
    private void ShowSuggestions()
    {
        Suggestions.Clear();
        var id = Selected?.Photos.Select(p => p.Photo.Record.PlantId).Where(x => x != null)
            .OrderByDescending(x => x!.PhotosTogether).ThenByDescending(x => x!.WhenUtc).FirstOrDefault();
        if (id != null && Selected is { } plant)
        {
            var nearby = (Day?.Nearby ?? new()).ToDictionary(n => n.Key);
            var nearbyByName = (Day?.Nearby ?? new()).GroupBy(n => n.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            var centre = plant.Centre;
            var key = 0;
            foreach (var s in id.Suggestions)
            {
                var suggestion = s;
                NearbySpecies? near = s.GbifId is { } gid && nearby.TryGetValue(gid, out var n) ? n : nearbyByName.TryGetValue(s.Name, out var m) ? m : null;
                string? listed = null;
                var invasive = false;
                if (centre is { } c && SpeciesIndex.Shared is { IsReady: true } ix)
                {
                    try
                    {
                        var st = ix.StatusAt(s.Name, c.Lat, c.Lon);
                        if (st.Count > 0)
                        {
                            invasive = st.Any(x => x.Invasive);
                            listed = (invasive ? "Invasive here: " : "Introduced here: ") + SpeciesIndex.ShortStatus(st);
                        }
                    }
                    catch (Exception ex) when (ex is InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
                    {
                        // the list is being rebuilt
                    }
                }

                var nearText = near == null ? null : near.Records == 1 ? $"1 published record within {FieldHelp.NearbyKm:0} km" : $"{near.Records} published records within {FieldHelp.NearbyKm:0} km";
                var item = new HelpSuggestion(s, ++key, nearText, listed, invasive,
                    new RelayCommand(() => Decide(suggestion.Name, $"Pl@ntNet {suggestion.Percent} %", uncertain: false, SpeciesSource.PlantNet, suggestion.Score)));
                if (item.GbifUrl is { } url)
                {
                    item.OpenGbifCommand = new RelayCommand(() => _main.Ui.OpenUrl(url));
                }

                Suggestions.Add(item);
                if (key <= 3)
                {
                    Track(LoadPicturesAsync(item));
                }

                if (IdentifyOpen && key <= 5)
                {
                    Track(LoadLargeAsync(item));
                }
            }
        }

        OnPropertyChanged(nameof(HasSuggestions));
        OnPropertyChanged(nameof(RemainingText));
        OnPropertyChanged(nameof(HasKey));
        OnPropertyChanged(nameof(NeedsKey));
    }

    private static async Task LoadPicturesAsync(HelpSuggestion item)
    {
        if (NoPictures)
        {
            return;
        }

        foreach (var im in item.Suggestion.Images.Take(3))
        {
            try
            {
                var bytes = await PictureHttp.GetByteArrayAsync(im.Small).ConfigureAwait(false);
                await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() =>
                {
                    using var ms = new MemoryStream(bytes);
                    item.Pictures.Add(Bitmap.DecodeToWidth(ms, 160));
                    item.PicturesChanged();
                });
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or ArgumentException or InvalidOperationException)
            {
                return; // offline: the names are enough
            }
        }
    }

    private void ShowSeenHere()
    {
        SeenHere.Clear();
        if (Selected is { Centre: { } c } plant)
        {
            var own = plant.Photos.Select(p => p.Photo.Id).ToHashSet();
            var known = _known.Where(k => k.PhotoId is not { } id || !own.Contains(id)).Select(k => (k.Species, k.Lat, k.Lon));
            foreach (var s in FieldHelp.SeenHere(known, c.Lat, c.Lon).Take(6))
            {
                var name = s.Name;
                var detail = (s.AtStand ? "this stand, " : "") + s.DistanceText + (s.Records > 1 ? $" · {s.Records} records" : "");
                SeenHere.Add(new HelpSpecies(name, detail, new RelayCommand(() => Decide(name, s.AtStand ? "Seen here before" : "Seen nearby before", false, SpeciesSource.You, null))));
            }
        }

        OnPropertyChanged(nameof(HasSeenHere));
        OnPropertyChanged(nameof(NoSeenHere));
    }

    private void ShowNearby()
    {
        Nearby.Clear();
        foreach (var n in (Day?.Nearby ?? new()).OrderByDescending(n => n.Records).Take(12))
        {
            var name = n.Name;
            Nearby.Add(new HelpSpecies(name, $"{(n.Family is { Length: > 0 } f ? f + " · " : "")}{n.Records} {(n.Records == 1 ? "record" : "records")}",
                new RelayCommand(() => Decide(name, "Recorded nearby (GBIF), checked", false, SpeciesSource.You, null))));
        }

        OnPropertyChanged(nameof(HasNearby));
    }

    // ----- Pl@ntNet -----

    [RelayCommand(CanExecute = nameof(CanIdentify))]
    private async Task IdentifyAsync()
    {
        if (Selected is not { } plant || !await _main.EnsurePlantNetConsentAsync())
        {
            return;
        }

        // the photos with a named organ first: Pl@ntNet takes 5 at most
        var photos = plant.Photos.OrderBy(p => p.Organ.Value == "auto" ? 1 : 0).Take(Rosa.Core.Species.PlantNetClient.MaxImages)
            .Select(p => (p.Photo, p.Organ.Value)).ToList();
        IsIdentifying = true;
        Note = photos.Count == 1 ? "Asking Pl@ntNet..." : $"Asking Pl@ntNet about {photos.Count} pictures of this plant together...";
        _cts = new CancellationTokenSource();
        try
        {
            var message = await _main.IdentifyPlantAsync(photos, _cts.Token);
            if (Selected == plant)
            {
                Note = message ?? (Suggestions.Count == 0 ? "" : "");
                ShowSuggestions();
                MarkSeen();
                if (message == null && Suggestions.Count > 0)
                {
                    Note = $"Pl@ntNet looked at {photos.Count} {(photos.Count == 1 ? "picture" : "pictures")} together. Press 1 to {Math.Min(9, Suggestions.Count)} to use a suggestion.";
                }
            }
        }
        finally
        {
            IsIdentifying = false;
            _cts.Dispose();
            _cts = null;
        }
    }

    [RelayCommand]
    private void OpenSettings()
    {
        IsOpen = false;
        _main.OpenSettingsCommand.Execute(null);
    }

    // ----- decisions -----

    private bool HasName => Selected != null && Species.Trim().Length is > 0 and <= 120;

    /// <summary>Use the name in the box.</summary>
    [RelayCommand(CanExecute = nameof(HasName))]
    private void Use()
    {
        var name = Species.Trim();
        var fromSuggestion = Suggestions.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
        if (fromSuggestion != null)
        {
            Decide(name, $"Pl@ntNet {fromSuggestion.Suggestion.Percent} %, checked", false, SpeciesSource.PlantNet, fromSuggestion.Suggestion.Score);
        }
        else
        {
            Decide(name, "Typed", false, SpeciesSource.You, null);
        }
    }

    /// <summary>The name is a best guess: kept as cf. and listed to check.</summary>
    [RelayCommand(CanExecute = nameof(HasName))]
    private void Uncertain()
    {
        var name = Species.Trim();
        var s = Suggestions.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
        Decide(name, s != null ? $"Pl@ntNet {s.Suggestion.Percent} %, not sure" : "Typed, not sure", true,
            s != null ? SpeciesSource.PlantNet : SpeciesSource.You, s?.Suggestion.Score);
    }

    /// <summary>Uses the n-th Pl@ntNet suggestion (keys 1 to 9).</summary>
    public bool UseSuggestion(int n)
    {
        if (n < 1 || n > Suggestions.Count)
        {
            return false;
        }

        Suggestions[n - 1].UseCommand.Execute(null);
        return true;
    }

    private bool CanSame => Selected != null && Plants.IndexOf(Selected) > 0 && Plants.Take(Plants.IndexOf(Selected)).Any(p => p.IsNamed);

    /// <summary>The same species as the nearest named plant before this one (several plants of one stand).</summary>
    [RelayCommand(CanExecute = nameof(CanSame))]
    private void SameAsBefore()
    {
        if (Selected is not { } plant)
        {
            return;
        }

        var before = Plants.Take(Plants.IndexOf(plant)).LastOrDefault(p => p.IsNamed);
        if (before != null)
        {
            Decide(before.State.Species!, $"Same as plant {before.Index}", before.State.Uncertain, SpeciesSource.You, null);
        }
    }

    /// <summary>Not a record (a habitat picture, a blurred one); pressed again, it is one again.</summary>
    [RelayCommand(CanExecute = nameof(HasSelected))]
    private void Skip()
    {
        if (Selected is not { } plant || Day is not { } day)
        {
            return;
        }

        Remember(plant);
        plant.State.Skipped = !plant.State.Skipped;
        _main.Repository.SaveFieldPlants(day.Id, new[] { plant.State });
        plant.Changed();
        Counts();
        RenderMap();
        Note = plant.State.Skipped ? $"Plant {plant.Index} is not a record. Press Not a record again to undo." : $"Plant {plant.Index} is a record again.";
        if (plant.State.Skipped)
        {
            NextWaiting(plant);
        }
    }

    private void Decide(string name, string how, bool uncertain, SpeciesSource source, double? score)
    {
        if (Selected is not { } plant || Day is not { } day || name.Trim().Length == 0)
        {
            return;
        }

        Remember(plant);
        plant.State.Species = name.Trim();
        plant.State.How = how;
        plant.State.Uncertain = uncertain;
        plant.State.Skipped = false;
        _main.Repository.SaveFieldPlants(day.Id, new[] { plant.State });
        _main.SetSpecies(plant.Photos.Select(p => p.Photo).ToList(), plant.State.Species, source, score);

        // an added record follows the new name
        if (plant.State.StudyId is { } sid)
        {
            var ids = plant.Photos.Select(p => p.Photo.Id).ToHashSet();
            var recs = _main.Repository.GetRecords(sid).Where(r => r.PhotoId is { } pid && ids.Contains(pid)).ToList();
            foreach (var r in recs)
            {
                r.Group = plant.State.Species;
                r.Qualifier = uncertain ? "cf." : null;
                r.IdRemarks = how;
            }

            _main.Repository.SaveRecords(recs);
            if (_main.Figures.CurrentStudy?.Id == sid)
            {
                _main.Figures.Reload();
            }
        }

        _known.RemoveAll(k => k.PhotoId is { } pid && plant.Photos.Any(p => p.Photo.Id == pid));
        foreach (var p in plant.Photos.Where(p => p.HasLocation))
        {
            _known.Add((plant.State.Species, p.Photo.Record.Latitude!.Value, p.Photo.Record.Longitude!.Value, p.Photo.Id));
        }

        plant.Changed();
        Counts();
        Note = $"Plant {plant.Index}: {(uncertain ? "cf. " : "")}{plant.State.Species} ({how}).";
        _main.ShowMessage($"Plant {plant.Index} named {(uncertain ? "cf. " : "")}{plant.State.Species}.", null, warning: false, "Undo", UndoCommand);
        RenderMap();
        NextWaiting(plant);
    }

    /// <summary>On to the next plant without a name (after this one, else from the start); stays when all are done.</summary>
    private void NextWaiting(PlantItem from)
    {
        var i = Plants.IndexOf(from);
        var next = Plants.Skip(i + 1).FirstOrDefault(p => p.NoName) ?? Plants.Take(i).FirstOrDefault(p => p.NoName);
        if (next != null)
        {
            Selected = next;
        }
        else
        {
            // all done: the helper stays on this plant, showing its name
            Species = from.State.Species ?? "";
            NameReset?.Invoke();
            Note = Plants.Count(p => p.IsNamed) == Plants.Count ? "Every plant has a name now. Add them to a study with the button at the top." : Note;
        }
    }

    private void Remember(PlantItem plant)
    {
        var before = new FieldPlant
        {
            Plant = plant.State.Plant, Species = plant.State.Species, Uncertain = plant.State.Uncertain, Skipped = plant.State.Skipped,
            How = plant.State.How, StudyId = plant.State.StudyId,
        };
        _undo = (plant, before, plant.Photos.Select(p => (p.Photo, p.Photo.Record.Species, p.Photo.Record.SpeciesSource, p.Photo.Record.SpeciesScore)).ToList());
    }

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo()
    {
        if (_undo is not { } u || Day is not { } day)
        {
            return;
        }

        _undo = null;
        var s = u.Plant.State;
        (s.Species, s.Uncertain, s.Skipped, s.How, s.StudyId) = (u.Before.Species, u.Before.Uncertain, u.Before.Skipped, u.Before.How, u.Before.StudyId);
        if (s.Plant == 0)
        {
            s.Plant = u.Plant.Plant;
        }

        _main.Repository.SaveFieldPlants(day.Id, new[] { s });
        foreach (var g in u.Photos.GroupBy(x => (x.Species, x.Source, x.Score)))
        {
            _main.SetSpecies(g.Select(x => x.Photo).ToList(), g.Key.Species, g.Key.Source, g.Key.Score);
        }

        u.Plant.Changed();
        Counts();
        Selected = u.Plant;
        Species = s.Species ?? "";
        NameReset?.Invoke();
        RenderMap();
        Note = $"Plant {u.Plant.Index} is as it was.";
        _main.ShowInfo("Undone.", null);
    }

    // ----- splitting and joining plants -----

    /// <summary>The selected photo and the ones after it become a plant of their own.</summary>
    [RelayCommand(CanExecute = nameof(CanSplit))]
    private void SplitHere()
    {
        if (Selected is not { } plant || SelectedPhoto is not { } photo || Day is not { } day)
        {
            return;
        }

        var at = plant.Photos.IndexOf(photo);
        if (at <= 0)
        {
            return;
        }

        var next = _main.Repository.GetFieldPhotos(day.Id).Select(p => p.Plant).DefaultIfEmpty(0).Max() + 1;
        _main.Repository.SaveFieldPhotos(day.Id, plant.Photos.Skip(at).Select(p => new FieldPhoto(p.Photo.Id, next, p.Organ.Value == "auto" ? null : p.Organ.Value)));
        Build();
        Selected = Plants.FirstOrDefault(p => p.Plant == next);
        RenderMap();
        Note = $"Split: the {(plant.Photos.Count - at == 1 ? "last photo is" : $"last {plant.Photos.Count - at} photos are")} a plant of their own now.";
    }

    /// <summary>This plant's photos join the plant before (two pictures of one plant taken apart).</summary>
    [RelayCommand(CanExecute = nameof(CanJoin))]
    private void JoinWithBefore()
    {
        if (Selected is not { } plant || Day is not { } day)
        {
            return;
        }

        var i = Plants.IndexOf(plant);
        if (i <= 0)
        {
            return;
        }

        var before = Plants[i - 1];
        _main.Repository.SaveFieldPhotos(day.Id, plant.Photos.Select(p => new FieldPhoto(p.Photo.Id, before.Plant, p.Organ.Value == "auto" ? null : p.Organ.Value)));
        if (!before.IsNamed && plant.IsNamed)
        {
            before.State.Species = plant.State.Species;
            before.State.How = plant.State.How;
            before.State.Uncertain = plant.State.Uncertain;
            before.State.Plant = before.Plant;
            _main.Repository.SaveFieldPlants(day.Id, new[] { before.State });
        }

        _main.Repository.DeleteFieldPlants(day.Id, new[] { plant.Plant });
        Build();
        Selected = Plants.FirstOrDefault(p => p.Plant == before.Plant);
        RenderMap();
        Note = $"Joined: plant {Selected?.Index} has {Selected?.Photos.Count} photos now.";
    }

    // ----- removing photos added by mistake (0.16.6) -----

    private bool CanRemovePhoto => SelectedPhoto != null && Day != null;

    /// <summary>Remove photo...: the selected photo leaves this field day (Delete on the photos of the plant).</summary>
    [RelayCommand(CanExecute = nameof(CanRemovePhoto))]
    private async Task RemovePhotoAsync()
    {
        if (SelectedPhoto is { } photo && Selected is { } plant)
        {
            await RemoveFromDayAsync(new[] { photo }, plant.Photos.Count == 1 ? plant : null);
        }
    }

    /// <summary>Remove plant...: all the photos of the selected plant leave this field day (Delete in the list of plants).</summary>
    [RelayCommand(CanExecute = nameof(HasSelected))]
    private async Task RemovePlantAsync()
    {
        if (Selected is { } plant)
        {
            await RemoveFromDayAsync(plant.Photos, plant);
        }
    }

    /// <summary>
    /// Photos leave the field day. A photo ROSA copied for this field day (its file is in the day's folder) also leaves ROSA,
    /// and its file goes to the Recycle Bin; a photo that was in the library before stays there. Check for new photos does
    /// not bring them back; Add photos... does, when they are chosen again. Records already added to a study stay.
    /// </summary>
    public async Task<bool> RemoveFromDayAsync(IReadOnlyList<FieldPhotoItem> photos, PlantItem? wholePlant)
    {
        if (Day is not { } day || photos.Count == 0)
        {
            return false;
        }

        var folder = day.Folder.Length > 0 ? Path.GetFullPath(day.Folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar : null;
        // a copy is only deleted when no other field day uses the same photo
        var elsewhere = _main.Repository.GetFieldDays().Where(d => d.Id != day.Id)
            .SelectMany(d => _main.Repository.GetFieldPhotos(d.Id)).Select(p => p.PhotoId).ToHashSet();
        var copies = folder == null ? new List<FieldPhotoItem>() : photos.Where(p =>
            p.Photo.Record.FilePath is { Length: > 0 } f && Path.GetFullPath(f).StartsWith(folder, StringComparison.OrdinalIgnoreCase) && !elsewhere.Contains(p.Photo.Id)).ToList();
        var kept = photos.Count - copies.Count;
        var one = photos.Count == 1;
        var title = wholePlant != null && !one
            ? $"Remove {wholePlant.Title} from this field day?"
            : $"Remove the photo {photos[0].FileName} from this field day?";
        var what = (copies.Count, kept) switch
        {
            (1, 0) when one => "ROSA copied it for this field day: it leaves ROSA, and its file goes to the Recycle Bin.",
            (0, 1) => "It was in the library before and stays there; only this field day forgets it.",
            (_, 0) => $"ROSA copied the {copies.Count} photos for this field day: they leave ROSA, and their files go to the Recycle Bin.",
            (0, _) => $"The {kept} photos were in the library before and stay there; only this field day forgets them.",
            _ => $"{copies.Count} copied for this field day leave ROSA (their files go to the Recycle Bin); {kept} that were in the library before stay there.",
        };
        var message = what + (wholePlant is { IsAdded: true } ? "\n" + "Records already added to a study stay." : "") + "\n" +
                      (one ? "Check for new photos will not bring it back." : "Check for new photos will not bring them back.") +
                      " " + "The photos on the phone or in Google Drive are not touched.";
        if (!await _main.Ui.ConfirmAsync(title, message, "Remove"))
        {
            return false;
        }

        var at = Selected != null ? Plants.IndexOf(Selected) : 0;
        var keepPlant = wholePlant == null ? Selected?.Plant : null;
        _main.Repository.RemoveFieldPhotos(day.Id, photos.Select(p => (p.Photo.Id, PhotoRepository.LeftOutKey(p.Photo.Record.Sha256, p.Photo.Record.FilePath))).ToList());
        _main.RemovePhotosQuietly(copies.Select(p => p.Photo.Id).ToList());
        var left = copies.Count == 0 ? new List<string>() : await Task.Run(() => RecycleBin.Send(copies.Select(p => p.Photo.Record.FilePath)));
        Build();
        Selected = keepPlant is { } k && Plants.FirstOrDefault(p => p.Plant == k) is { } same ? same
            : Plants.Count == 0 ? null : Plants[Math.Clamp(at, 0, Plants.Count - 1)];
        RenderMap();
        Note = (one ? $"Removed {photos[0].FileName} from the field day." : $"Removed {photos.Count} photos from the field day.") +
               (left.Count > 0 ? " Some files are in use and stay: " + string.Join(", ", left.Select(Path.GetFileName)) + "." : "");
        return true;
    }

    // ----- records -----

    private bool CanAdd => Study != null && Addable.Count > 0;

    /// <summary>One record for each named plant with a location (its first located photo), in the chosen study.</summary>
    [RelayCommand(CanExecute = nameof(CanAdd))]
    private void AddToStudy()
    {
        if (Study is not { } study || Day is not { } day)
        {
            return;
        }

        var plants = Addable;
        var records = new List<StudyRecord>();
        foreach (var p in plants)
        {
            var photo = p.Photos.First(x => x.HasLocation).Photo;
            records.Add(new StudyRecord
            {
                StudyId = study.Id,
                PhotoId = photo.Id,
                Group = p.State.Species!,
                Latitude = photo.Record.Latitude!.Value,
                Longitude = photo.Record.Longitude!.Value,
                Date = photo.Record.TakenLocal,
                Source = "Photo: " + photo.FileName,
                UncertaintyM = photo.Record.AccuracyM,
                Recorder = day.Recorder,
                Determiner = day.Recorder,
                Qualifier = p.State.Uncertain ? "cf." : null,
                IdRemarks = p.State.How,
                Note = p.Photos.Count > 1 ? $"{p.Photos.Count} photos on the field day \"{day.Name}\"" : $"Field day \"{day.Name}\"",
            });
        }

        _main.Repository.SaveRecords(records);
        _inStudy.UnionWith(records.Where(r => r.PhotoId != null).Select(r => r.PhotoId!.Value));
        foreach (var p in plants)
        {
            p.State.StudyId = study.Id;
            p.State.Plant = p.Plant;
            p.Changed();
        }

        _main.Repository.SaveFieldPlants(day.Id, plants.Select(p => p.State));
        if (_main.Figures.CurrentStudy?.Id == study.Id)
        {
            _main.Figures.Reload();
        }

        Counts();
        RenderMap();
        var unnamed = Plants.Count(p => p.NoName);
        var noPlace = Plants.Count(p => p.IsNamed && !InStudy(p) && !p.HasLocation);
        var left = new List<string>();
        if (unnamed > 0)
        {
            left.Add(unnamed == 1 ? "1 plant still has no name" : $"{unnamed} plants still have no name");
        }

        if (noPlace > 0)
        {
            left.Add(noPlace == 1 ? "1 named plant has no location" : $"{noPlace} named plants have no location");
        }

        var cf = plants.Count(p => p.State.Uncertain);
        _main.ShowMessage(records.Count == 1 ? $"Added 1 record to \"{study.Name}\"." : $"Added {records.Count} records to \"{study.Name}\".",
            (cf > 0 ? $"{cf} of them marked cf. (to check). " : "") + (left.Count > 0 ? string.Join("; ", left) + "." : "One record per plant, with its photo, the recorder and how the name was found."),
            warning: false, "Open the study", OpenStudyCommand);
    }

    [RelayCommand]
    private void OpenStudy()
    {
        if (Study is not { } s)
        {
            return;
        }

        IsOpen = false;
        _main.OpenStudy(s.Id);
    }

    // ----- more photos, places, the folder -----

    /// <summary>Looks at the source again for photos of the same field work that came in later (uploaded afterwards).</summary>
    [RelayCommand]
    private async Task CheckForNewAsync()
    {
        if (Day is not { } day || IsChecking)
        {
            return;
        }

        IsChecking = true;
        Note = "Looking for new photos...";
        try
        {
            var have = _main.Repository.GetFieldPhotos(day.Id).Select(p => p.PhotoId).ToHashSet();
            var leftOut = _main.Repository.GetFieldLeftOut(day.Id);
            List<PhotoItemViewModel> added;
            if (day.SourceKind == FieldSourceKind.Library)
            {
                var f = day.Filter;
                added = _main.AllPhotos.Where(p => !have.Contains(p.Id) && !leftOut.Contains(PhotoRepository.LeftOutKey(p.Record.Sha256, p.Record.FilePath)) && p.Record.TakenLocal != null && p.Record.Source != SourceKind.ScreenshotOrGraphic &&
                                                   f.InDates(p.Record.TakenLocal) && (f.Area is not { } a || !p.HasLocation || a.Contains(p.Record.Latitude!.Value, p.Record.Longitude!.Value)))
                    .ToList();
            }
            else
            {
                var paths = day.SourcePath.Split('|', StringSplitOptions.RemoveEmptyEntries);
                if (paths.Length == 0 || !paths.All(Directory.Exists))
                {
                    Note = "The source folder is not there any more (a card taken out, or Drive not running). Photos already copied are all here.";
                    return;
                }

                var bySha = _main.AllPhotos.Where(p => !string.IsNullOrEmpty(p.Record.Sha256)).GroupBy(p => p.Record.Sha256).ToDictionary(g => g.Key, g => g.First().Id);
                var folder = day.Folder.Length > 0 ? day.Folder : Path.Combine(_owner.FieldDaysRoot, FieldDay.FolderName(day.From, day.AreaLabel));
                using var reader = new FieldSourceReader(FieldSourceKind.Folder, paths);
                var (result, made) = await Task.Run(() =>
                {
                    var list = reader.List();
                    var r = FieldScanner.Select(reader, list, day.Filter, sha => bySha.TryGetValue(sha, out var id) ? id : null);
                    r.Chosen.RemoveAll(c => c.ExistingPhotoId is { } id && have.Contains(id));
                    // 0.16.6: photos removed from this field day by hand stay out
                    r.Chosen.RemoveAll(c => c.Sha256 is { } sha && leftOut.Contains(sha));
                    return (r, r.ToCopy.Any() ? FieldScanner.Copy(reader, r, folder) : new List<string>());
                });
                if (made.Count > 0)
                {
                    await _main.ImportAsync(made, quiet: true, silent: true);
                    if (day.Folder.Length == 0)
                    {
                        day.Folder = folder;
                    }
                }

                added = _owner.PhotosOf(result).Where(p => !have.Contains(p.Id) && !leftOut.Contains(PhotoRepository.LeftOutKey(p.Record.Sha256, p.Record.FilePath))).ToList();
            }

            day.LastScanUtc = DateTime.UtcNow;
            _main.Repository.SaveFieldDay(day);
            if (added.Count == 0)
            {
                Note = "No new photos of this field work.";
                return;
            }

            var start = _main.Repository.GetFieldPhotos(day.Id).Select(p => p.Plant).DefaultIfEmpty(0).Max();
            var groups = PlantGrouper.Group(added.Select(p => p.Record));
            _main.Repository.SaveFieldPhotos(day.Id, added.Select(p => new FieldPhoto(p.Id, start + (groups.TryGetValue(p.Id, out var n) ? n : 0), null)));
            Build();
            RenderMap();
            Note = added.Count == 1 ? "1 new photo added to the field day." : $"{added.Count} new photos added to the field day.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Note = $"The source could not be read: {ex.Message}";
        }
        finally
        {
            IsChecking = false;
        }
    }

    /// <summary>0.16.4: Delete field day... on the screen: the same question as in the Field days list.</summary>
    [RelayCommand]
    private async Task DeleteDayAsync()
    {
        if (Day is { } day)
        {
            await _owner.DeleteDayAsync(day);
        }
    }

    /// <summary>
    /// 0.16.3: Add photos... on the field day screen: files chosen by hand (one photo copied from the phone later, a few
    /// from a colleague) are copied into the field day's folder unchanged, added to the library and grouped into plants
    /// after the ones there. Photos already in the library are not copied again.
    /// </summary>
    [RelayCommand]
    private async Task AddPhotosAsync()
    {
        var files = await _main.Ui.PickPhotosAsync();
        if (files.Count > 0)
        {
            await AddPhotoFilesAsync(files);
        }
    }

    public async Task AddPhotoFilesAsync(IReadOnlyList<string> files)
    {
        if (Day is not { } day || IsChecking)
        {
            return;
        }

        IsChecking = true;
        Note = files.Count == 1 ? "Adding the photo..." : $"Adding {files.Count} photos...";
        try
        {
            var have = _main.Repository.GetFieldPhotos(day.Id).Select(p => p.PhotoId).ToHashSet();
            var bySha = _main.AllPhotos.Where(p => !string.IsNullOrEmpty(p.Record.Sha256)).GroupBy(p => p.Record.Sha256).ToDictionary(g => g.Key, g => g.First());
            var folder = day.Folder.Length > 0 ? day.Folder : Path.Combine(_owner.FieldDaysRoot, FieldDay.FolderName(day.From, day.AreaLabel));
            var shas = new List<string>();
            var made = await Task.Run(() =>
            {
                var copies = new List<string>();
                foreach (var f in files.Where(Rosa.Core.Util.SupportedFiles.IsSupported).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    string sha;
                    using (var s = File.OpenRead(f))
                    {
                        sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(s));
                    }

                    shas.Add(sha);
                    if (bySha.ContainsKey(sha))
                    {
                        continue; // in the library already: used as it is
                    }

                    Directory.CreateDirectory(folder);
                    var dest = Path.Combine(folder, Path.GetFileName(f));
                    for (var i = 2; File.Exists(dest); i++)
                    {
                        dest = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(f)} ({i}){Path.GetExtension(f)}");
                    }

                    File.Copy(f, dest);
                    copies.Add(dest);
                }

                return copies;
            });
            if (made.Count > 0)
            {
                await _main.ImportAsync(made, quiet: true, silent: true);
                if (day.Folder.Length == 0)
                {
                    day.Folder = folder;
                }
            }

            var wanted = shas.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var added = _main.AllPhotos.Where(p => wanted.Contains(p.Record.Sha256 ?? "") && !have.Contains(p.Id))
                .GroupBy(p => p.Record.Sha256).Select(g => g.First()).ToList();
            _main.Repository.ForgetFieldLeftOut(day.Id, added.Select(p => PhotoRepository.LeftOutKey(p.Record.Sha256, p.Record.FilePath)));
            _main.Repository.SaveFieldDay(day);
            if (added.Count == 0)
            {
                Note = shas.Count == 0 ? "None of these files is a photo ROSA can read." : "These photos are in this field day already.";
                return;
            }

            // grouped with the photos already there: a photo taken at a plant of the day joins that plant
            var existing = _main.Repository.GetFieldPhotos(day.Id).ToDictionary(p => p.PhotoId, p => p.Plant);
            var start = existing.Values.DefaultIfEmpty(0).Max();
            var records = _main.AllPhotos.Where(p => existing.ContainsKey(p.Id)).Select(p => p.Record).Concat(added.Select(p => p.Record)).ToList();
            var groups = PlantGrouper.Group(records);
            var plantOfGroup = new Dictionary<int, int>();
            foreach (var (id, plant) in existing)
            {
                if (groups.TryGetValue(id, out var g))
                {
                    plantOfGroup.TryAdd(g, plant);
                }
            }

            var next = start;
            var saved = new List<FieldPhoto>();
            foreach (var p in added.OrderBy(p => p.Record.TakenLocal ?? DateTime.MaxValue))
            {
                int plant;
                if (groups.TryGetValue(p.Id, out var g))
                {
                    if (!plantOfGroup.TryGetValue(g, out plant))
                    {
                        plant = ++next;
                        plantOfGroup[g] = plant;
                    }
                }
                else
                {
                    plant = ++next; // no capture time: a plant of its own
                }

                saved.Add(new FieldPhoto(p.Id, plant, null));
            }

            _main.Repository.SaveFieldPhotos(day.Id, saved);
            Build();
            RenderMap();
            var first = added[0];
            Selected = Plants.FirstOrDefault(p => p.Photos.Any(x => x.Photo.Id == first.Id)) ?? Selected;
            Note = added.Count == 1 ? "1 photo added to the field day." : $"{added.Count} photos added to the field day.";
            if (day.Nearby.Count == 0)
            {
                Track(PrepareOfflineAsync());
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Note = $"The photo could not be added: {ex.Message}";
        }
        finally
        {
            IsChecking = false;
        }
    }

    /// <summary>Photos without a location: selected in the library, where Find locations reads a timeline or GPX track.</summary>
    [RelayCommand]
    private void PlaceUnlocated()
    {
        var photos = Plants.SelectMany(p => p.Photos).Where(p => !p.HasLocation).Select(p => p.Photo).ToList();
        if (photos.Count == 0)
        {
            return;
        }

        IsOpen = false;
        _main.ShowPhotosInLibrary(photos);
        _main.ShowInfo(photos.Count == 1 ? "The photo without a location is selected" : $"The {photos.Count} photos without a location are selected",
            "Find locations (in the command bar) reads a phone timeline or GPX track of the day and places them. Home > Field days brings you back.");
    }

    [RelayCommand]
    private void OpenFolder()
    {
        if (Day is { Folder.Length: > 0 } d && Directory.Exists(d.Folder))
        {
            _main.Ui.OpenFile(d.Folder);
        }
    }

    [RelayCommand]
    private void NewFieldDay()
    {
        IsOpen = false;
        _owner.ShowDialog();
    }

    [RelayCommand]
    public void Close()
    {
        _cts?.Cancel();
        _life.Cancel();
        _mapVersion++;
        IsOpen = false;
        _main.RefreshHome();
    }

    // ----- the map of the day -----

    [RelayCommand]
    private void ToggleMapZoom()
    {
        MapOnPlant = !MapOnPlant;
        RenderMap();
    }

    /// <summary>The input of the map: the whole day, or 300 m around the selected plant.</summary>
    public FigureInput? MapInput(bool onPlant, BaseMapKind baseMap = BaseMapKind.Street, PlantItem? at = null)
    {
        var located = Plants.Where(p => p.Centre != null && !p.IsSkipped).ToList();
        if (located.Count == 0)
        {
            return null;
        }

        var sel = at ?? Selected;
        var spec = new FigureSpec
        {
            WidthCm = 16, HeightCm = 10.5, BaseMap = baseMap, Legend = false, ScaleBar = true, NorthArrow = false, Inset = false, Frame = false,
            PlaceLabels = baseMap == BaseMapKind.Plain, MarkerSizePt = 10, FontSizePt = 12, AutoArea = false,
        };
        if (onPlant && sel?.Centre is { } c)
        {
            (spec.CentreLat, spec.CentreLon, spec.WidthKm) = (c.Lat, c.Lon, 0.3);
        }
        else
        {
            // the plants of the day, with a margin; at least 300 m across so a single stop shows its surroundings
            var (lat, lon, w) = FigureData.FitArea(located.Select(p => p.Centre!.Value).ToList(), spec.HeightCm / spec.WidthCm);
            (spec.CentreLat, spec.CentreLon, spec.WidthKm) = (lat, lon, Math.Max(0.3, w));
        }

        var groups = new[]
        {
            new GroupStyle { Name = "No name yet", Shape = MarkerShape.Circle, Colour = "#8A8A8A", Sort = 0, Italic = false },
            new GroupStyle { Name = "Named", Shape = MarkerShape.Square, Colour = "#0F6E56", Sort = 1, Italic = false },
            new GroupStyle { Name = "This plant", Shape = MarkerShape.Triangle, Colour = "#D55E00", Sort = 2, Italic = false },
        };
        var points = located.Select(p =>
        {
            var (lat, lon) = p.Centre!.Value;
            var g = p == sel ? "This plant" : p.IsNamed ? "Named" : "No name yet";
            return new FigurePoint(p.Index, g, lat, lon, p.Start, null, "", null, null, p.Plant);
        }).OrderBy(p => p.Group == "This plant" ? 1 : 0).ToList();
        // 0.16.6: each plant's name beside its mark (species in italics, "Plant 2" for one without a name yet)
        var labels = located.ToDictionary(p => p.Index, p => (p.Title, p.IsItalic));
        return new FigureInput { Spec = spec, Groups = groups, Points = points, PointLabels = labels };
    }

    private void RenderMap(int delayMs = 0)
    {
        var v = ++_mapVersion;
        var input = MapInput(MapOnPlant);
        MapText = MapOnPlant ? "300 m around this plant" : "The whole field day";
        if (input == null)
        {
            MapImage = null;
            MapText = "No plant of this field day has a location yet.";
            return;
        }

        var life = _life.Token;
        Track(Task.Run(async () =>
        {
            if (delayMs > 0)
            {
                await Task.Delay(delayMs).ConfigureAwait(false);
            }

            for (var attempt = 0; attempt < 2 && v == _mapVersion && !life.IsCancellationRequested; attempt++)
            {
                var (bmp, layout) = FigureRenderer.Raster(input, 2f);
                byte[] bytes;
                using (bmp)
                using (var img = SkiaSharp.SKImage.FromBitmap(bmp))
                using (var data = img.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100))
                {
                    bytes = data.ToArray();
                }

                if (life.IsCancellationRequested || v != _mapVersion)
                {
                    return;
                }

                await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (v == _mapVersion && !life.IsCancellationRequested)
                    {
                        using var ms = new MemoryStream(bytes);
                        MapImage = new Bitmap(ms);
                    }
                });
                if (layout.MissingTiles == 0)
                {
                    return;
                }

                var failed = await TileFetcher.Shared.EnsureAsync(input.Spec.BaseMap, layout.Tiles.ToList(), null, life).ConfigureAwait(false);
                if (failed == layout.Tiles.Count)
                {
                    input.Spec.BaseMap = BaseMapKind.Plain;
                    input.Spec.PlaceLabels = true;
                }
            }
        }));
    }

    /// <summary>
    /// Keeps what the screen needs offline: the street map of the day and of each plant, and the species GBIF has
    /// published records of nearby (one request; only the place is sent).
    /// </summary>
    public async Task PrepareOfflineAsync()
    {
        if (Day is not { } day)
        {
            return;
        }

        var life = _life.Token;
        var tilesOk = true;
        var tiles = new HashSet<(int, int, int)>();
        try
        {
            var inputs = new List<FigureInput?> { MapInput(false) };
            inputs.AddRange(Plants.Where(p => p.Centre != null).Select(p => MapInput(true, at: p)));
            await Task.Run(() =>
            {
                foreach (var input in inputs.OfType<FigureInput>())
                {
                    using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(8, 8));
                    var layout = FigureRenderer.Draw(surface.Canvas, input);
                    foreach (var t in layout.Tiles)
                    {
                        tiles.Add(t);
                    }
                }
            });
            if (tiles.Count > 0)
            {
                var failed = await TileFetcher.Shared.EnsureAsync(BaseMapKind.Street, tiles.ToList(), null, life);
                tilesOk = failed == 0;
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or OperationCanceledException)
        {
            tilesOk = false;
        }

        if (life.IsCancellationRequested)
        {
            return;
        }

        var nearbyOk = day.Nearby.Count > 0;
        var place = FieldHelp.Centre(Plants.SelectMany(p => p.Photos).Select(p => p.Photo.Record));
        if (!nearbyOk && place is { } c)
        {
            try
            {
                using var gbif = new GbifClient();
                var found = await gbif.NearbySpeciesAsync(c.Lat, c.Lon, FieldHelp.NearbyKm, ct: life);
                var names = new List<NearbySpecies>();
                if (SpeciesIndex.Shared is { IsReady: true } ix)
                {
                    foreach (var (key, n) in found)
                    {
                        if (ix.NameOf(key) is { } name)
                        {
                            names.Add(new NearbySpecies(key, name.Name, name.Family, n));
                        }
                    }
                }

                day.Nearby = names;
                day.NearbyUtc = DateTime.UtcNow;
                _main.Repository.SaveFieldDay(day);
                nearbyOk = true;
                if (Day == day)
                {
                    ShowNearby();
                    ShowSuggestions();
                    MarkSeen();
                }
            }
            catch (GbifException)
            {
                nearbyOk = false;
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }

        if (Day == day && place == null && !nearbyOk)
        {
            // 0.16.1: no photo has a location, so there is nothing to fetch: not an internet problem
            OfflineText = tilesOk
                ? "The species recorded nearby need a location, and no photo of this field day has one yet."
                : "The species recorded nearby need a location, and no photo of this field day has one yet. Part of the street map could not be fetched; the plain offline map stands in.";
            return;
        }

        if (Day == day)
        {
            OfflineText = tilesOk && nearbyOk
                ? $"Ready offline: the map of the day and of each plant{(day.Nearby.Count > 0 ? $", and {day.Nearby.Count} species recorded nearby" : "")} are kept on this PC."
                : !tilesOk && !nearbyOk
                    ? "No internet: the map shows the plain offline map, and the species recorded nearby are fetched next time."
                    : !tilesOk ? "Part of the street map could not be fetched; the plain offline map stands in." : "The species recorded nearby could not be fetched (no internet); next time.";
        }
    }
}
