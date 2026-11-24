using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Rosa.Desktop.ViewModels;

/// <summary>One photo in the library picker, with a tick.</summary>
public sealed partial class PickItem : ObservableObject
{
    private readonly LibraryPickerViewModel _owner;

    public PickItem(PhotoItemViewModel photo, LibraryPickerViewModel owner)
    {
        Photo = photo;
        _owner = owner;
    }

    public PhotoItemViewModel Photo { get; }

    [ObservableProperty]
    private bool _isChosen;

    partial void OnIsChosenChanged(bool value) => _owner.ChoiceChanged();

    public string TagText => Photo.HasSpecies
        ? Photo.Record.Species + (Photo.Record.Tags.Count > 0 ? " · " + string.Join(", ", Photo.Record.Tags) : "")
        : Photo.Record.Tags.Count == 0 ? "No species or tag" : string.Join(", ", Photo.Record.Tags);
    public string DateText => Photo.Taken?.ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture) ?? "Date unknown";
    public string AccessibleName => $"{Photo.FileName}, {Photo.PlaceText}, {TagText}, {DateText}{(IsChosen ? ", chosen" : "")}";
}

/// <summary>
/// Choose photos from the library for a figure: search, a tag, only those with a location, tick, add.
/// Used by the studio, the study and step 1 of the wizard.
/// </summary>
public sealed partial class LibraryPickerViewModel : ObservableObject
{
    public const string AnyTag = "Any tag";

    private readonly MainViewModel _main;
    private List<PickItem> _all = new();
    private Action<IReadOnlyList<PhotoItemViewModel>, string?>? _onAdd;

    public LibraryPickerViewModel(MainViewModel main) => _main = main;

    [ObservableProperty]
    private bool _isOpen;

    /// <summary>The studio and the study ask which species; the wizard groups by its own rule.</summary>
    [ObservableProperty]
    private bool _asksSpecies = true;

    [ObservableProperty]
    private string _searchText = "";

    [ObservableProperty]
    private string _tagFilter = AnyTag;

    [ObservableProperty]
    private bool _onlyWithLocation = true;

    /// <summary>Empty: each photo's species (or first tag).</summary>
    [ObservableProperty]
    private string _species = "";

    [ObservableProperty]
    private PickItem? _focused;

    public ObservableCollection<PickItem> Shown { get; } = new();
    public IReadOnlyList<string> TagChoices { get; private set; } = new[] { AnyTag };
    public IReadOnlyList<string> SpeciesChoices { get; private set; } = Array.Empty<string>();

    public int ChosenCount => _all.Count(i => i.IsChosen);
    public bool HasChosen => ChosenCount > 0;
    public string AddText => ChosenCount switch { 0 => "Add photos", 1 => "Add 1 photo", var n => $"Add {n} photos" };

    public string CountText
    {
        get
        {
            var chosen = _all.Where(i => i.IsChosen).ToList();
            var noPlace = chosen.Count(i => !i.Photo.HasLocation);
            var text = $"{Shown.Count} of {_all.Count} photos shown · {chosen.Count} chosen";
            return noPlace == 0 ? text : text + $" ({noPlace} without a location will be left out)";
        }
    }

    public bool IsEmpty => Shown.Count == 0;

    /// <summary>Opens the picker. The photos selected in the library start ticked.</summary>
    public void Open(Action<IReadOnlyList<PhotoItemViewModel>, string?> onAdd, bool asksSpecies, IEnumerable<string> species)
    {
        _onAdd = onAdd;
        AsksSpecies = asksSpecies;
        var selected = _main.SelectedItems.Select(p => p.Id).ToHashSet();
        _all = _main.AllPhotos.Select(p => new PickItem(p, this) { IsChosen = selected.Contains(p.Id) }).ToList();
        TagChoices = new[] { AnyTag }.Concat(_main.AllTags.OrderBy(t => t, StringComparer.CurrentCultureIgnoreCase)).ToList();
        SpeciesChoices = species.Concat(_main.AllPhotos.Where(p => p.HasSpecies).Select(p => p.Record.Species!)).Concat(_main.AllTags)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        OnPropertyChanged(nameof(TagChoices));
        OnPropertyChanged(nameof(SpeciesChoices));
        _searchText = "";
        _tagFilter = AnyTag;
        _onlyWithLocation = true;
        Species = "";
        OnPropertyChanged(nameof(SearchText));
        OnPropertyChanged(nameof(TagFilter));
        OnPropertyChanged(nameof(OnlyWithLocation));
        Filter();
        IsOpen = true;
    }

    partial void OnSearchTextChanged(string value) => Filter();

    partial void OnTagFilterChanged(string value)
    {
        // a tag usually is the species: offer it as the name, unless one was typed
        if (AsksSpecies && value != AnyTag && !string.IsNullOrEmpty(value) && string.IsNullOrWhiteSpace(Species))
        {
            Species = value;
        }

        Filter();
    }

    partial void OnOnlyWithLocationChanged(bool value) => Filter();

    private void Filter()
    {
        var words = SearchText.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var tag = TagFilter is { Length: > 0 } t && t != AnyTag ? t : null;
        Shown.Clear();
        foreach (var i in _all)
        {
            var p = i.Photo;
            if (OnlyWithLocation && !p.HasLocation)
            {
                continue;
            }

            if (tag != null && !p.Record.Tags.Contains(tag, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            if (words.Length > 0)
            {
                var hay = $"{p.FileName} {p.PlaceText} {p.Record.Species} {string.Join(' ', p.Record.Tags)} {p.Folder}";
                if (!words.All(w => hay.Contains(w, StringComparison.CurrentCultureIgnoreCase)))
                {
                    continue;
                }
            }

            Shown.Add(i);
        }

        Focused = Shown.FirstOrDefault();
        RaiseCounts();
    }

    internal void ChoiceChanged() => RaiseCounts();

    private void RaiseCounts()
    {
        OnPropertyChanged(nameof(ChosenCount));
        OnPropertyChanged(nameof(HasChosen));
        OnPropertyChanged(nameof(AddText));
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(IsEmpty));
        AddCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void ChooseAllShown()
    {
        foreach (var i in Shown)
        {
            i.IsChosen = true;
        }
    }

    [RelayCommand]
    private void ClearChoice()
    {
        foreach (var i in _all)
        {
            i.IsChosen = false;
        }
    }

    /// <summary>Space in the list ticks or unticks the photo with the focus.</summary>
    public void ToggleFocused()
    {
        if (Focused is { } f)
        {
            f.IsChosen = !f.IsChosen;
        }
    }

    [RelayCommand(CanExecute = nameof(HasChosen))]
    private void Add()
    {
        var chosen = _all.Where(i => i.IsChosen).Select(i => i.Photo).ToList();
        var species = AsksSpecies && !string.IsNullOrWhiteSpace(Species) ? Species.Trim() : null;
        IsOpen = false;
        _onAdd?.Invoke(chosen, species);
        _onAdd = null;
    }

    [RelayCommand]
    private void Cancel()
    {
        IsOpen = false;
        _onAdd = null;
    }
}
