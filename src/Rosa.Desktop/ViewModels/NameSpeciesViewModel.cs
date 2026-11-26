using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rosa.Core.Figures;
using Rosa.Core.Models;
using Rosa.Core.Species;

namespace Rosa.Desktop.ViewModels;

/// <summary>One record of the group that is being named.</summary>
public sealed partial class NameRow : ObservableObject
{
    public NameRow(RecordItem item, PhotoItemViewModel? photo, string oldName)
    {
        RecordId = item.Record.Id;
        Photo = photo;
        OldName = oldName;
        Title = photo?.FileName ?? (item.Record.Source == "Table" ? "Row of an imported table" : "Point without a photo");
        var date = item.DateText;
        var place = item.PlaceText;
        Where = string.Join(" · ", new[] { date, place }.Where(x => !string.IsNullOrWhiteSpace(x)));
        if (Where.Length == 0)
        {
            Where = item.PositionText;
        }
    }

    public long RecordId { get; }
    public PhotoItemViewModel? Photo { get; }
    public string OldName { get; }
    public string Title { get; }
    public string Where { get; }
    public bool HasPhoto => Photo != null;
    public Bitmap? Thumbnail => Photo?.Thumbnail;

    /// <summary>The name given in this dialog; null while the record still waits.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDone))]
    [NotifyPropertyChangedFor(nameof(StateText))]
    [NotifyPropertyChangedFor(nameof(AccessibleText))]
    private string? _newName;

    public bool IsDone => NewName != null;
    public string StateText => NewName ?? "No name yet";
    public string AccessibleText => $"{Title}, {Where}, {(IsDone ? "named " + NewName : "no name yet")}";
}

/// <summary>
/// 0.14.1, Maps for papers: "Name the species". The records of a group whose name is not a species (photos added
/// without one, a tag, a typo) are named one by one or all at once: by searching the plant list, by asking Pl@ntNet
/// about the photo, or by looking a name up at GBIF when it is not a plant. The botanist decides; nothing is set
/// until Use is pressed.
/// </summary>
public sealed partial class NameSpeciesViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private readonly FiguresViewModel _figures;
    private CancellationTokenSource? _cts;

    public NameSpeciesViewModel(MainViewModel main, FiguresViewModel figures)
    {
        _main = main;
        _figures = figures;
    }

    public ObservableCollection<NameRow> Rows { get; } = new();
    public ObservableCollection<PlantSuggestionItem> Suggestions { get; } = new();
    public IReadOnlyList<OrganChoice> Organs => _main.PlantOrgans;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _groupName = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelected))]
    [NotifyPropertyChangedFor(nameof(HasPhoto))]
    [NotifyPropertyChangedFor(nameof(NoPhoto))]
    [NotifyPropertyChangedFor(nameof(Picture))]
    [NotifyPropertyChangedFor(nameof(PictureName))]
    [NotifyPropertyChangedFor(nameof(CanIdentify))]
    [NotifyPropertyChangedFor(nameof(UseThisText))]
    [NotifyCanExecuteChangedFor(nameof(IdentifyCommand))]
    [NotifyCanExecuteChangedFor(nameof(UseForThisCommand))]
    private NameRow? _selected;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UseForThisCommand))]
    [NotifyCanExecuteChangedFor(nameof(UseForAllCommand))]
    [NotifyCanExecuteChangedFor(nameof(LookUpCommand))]
    private string _species = "";

    [ObservableProperty]
    private OrganChoice? _organ;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCheck))]
    private string _checkText = "";

    [ObservableProperty]
    private bool _checkNeedsAttention;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanIdentify))]
    [NotifyCanExecuteChangedFor(nameof(IdentifyCommand))]
    private bool _isIdentifying;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNote))]
    private string _note = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLookUp))]
    private string _lookUpText = "";

    [ObservableProperty]
    private bool _isLookingUp;

    public bool HasSelected => Selected != null;
    public bool HasPhoto => Selected?.Photo != null;
    public bool NoPhoto => Selected is { Photo: null };
    public Bitmap? Picture => Selected?.Photo?.Preview ?? Selected?.Photo?.Thumbnail;
    public string PictureName => Selected is { } s ? $"Photo {s.Title}" : "";
    public bool HasCheck => CheckText.Length > 0;
    public bool HasNote => Note.Length > 0;
    public bool HasLookUp => LookUpText.Length > 0;
    public bool HasSuggestions => Suggestions.Count > 0;
    public bool HasKey => _main.HasPlantNetKey;
    public bool NeedsKey => !_main.HasPlantNetKey;
    public bool CanIdentify => HasPhoto && HasKey && !IsIdentifying;
    public string RemainingText => _main.PlantNetRemainingText;

    public int Waiting => Rows.Count(r => !r.IsDone);
    public bool AllDone => Rows.Count > 0 && Waiting == 0;
    public bool SomeWaiting => Waiting > 0;

    public string Summary => Rows.Count == 0 ? ""
        : AllDone ? (Rows.Count == 1 ? "The record has a name now." : $"All {Rows.Count} records have a name now.")
        : Rows.Count == 1 ? $"1 record is called \"{GroupName}\", which is not in the plant list."
        : Waiting == Rows.Count ? $"{Rows.Count} records are called \"{GroupName}\", which is not in the plant list. They can be different species: name them one by one, or all at once."
        : $"{Waiting} of {Rows.Count} records still to name.";

    public string UseThisText => Selected is { IsDone: true } ? "Change this record" : "Use for this record";
    public string UseAllText => Waiting == Rows.Count ? $"Use for all {Rows.Count}" : $"Use for the {Waiting} without a name";
    public bool ShowUseAll => Waiting > 1;
    public string CloseText => AllDone ? "Done" : "Close";

    /// <summary>
    /// The plant list for the name box. An answer that arrives after the box was emptied (the record was named and
    /// the next one is up) is dropped: the box would take its first entry as the new text.
    /// </summary>
    public Func<string?, CancellationToken, Task<IEnumerable<object>>> SpeciesPopulator => async (text, ct) =>
    {
        var found = await _figures.SpeciesPopulator(text, ct);
        return string.Equals(text?.Trim() ?? "", Species.Trim(), StringComparison.Ordinal) ? found : Array.Empty<object>();
    };

    /// <summary>The name box was set from here, not typed: the view clears what the box remembers of the last choice.</summary>
    public event Action? NameReset;

    internal void Open(string groupName, IReadOnlyList<RecordItem> records)
    {
        var photos = _main.AllPhotos.ToDictionary(p => p.Id);
        Rows.Clear();
        foreach (var r in records)
        {
            Rows.Add(new NameRow(r, r.Record.PhotoId is { } id && photos.TryGetValue(id, out var p) ? p : null, groupName));
        }

        GroupName = groupName;
        Organ ??= Organs.FirstOrDefault();
        Species = "";
        Note = "";
        Selected = Rows.FirstOrDefault();
        Changed();
        IsOpen = Rows.Count > 0;
    }

    [RelayCommand]
    public void Close()
    {
        _cts?.Cancel();
        IsOpen = false;
    }

    partial void OnSelectedChanged(NameRow? value)
    {
        _cts?.Cancel();
        Note = "";
        LookUpText = "";
        Species = value?.NewName ?? "";
        NameReset?.Invoke();
        ShowSuggestions();
    }

    partial void OnSpeciesChanged(string value)
    {
        LookUpText = "";
        var name = value.Trim();
        if (name.Length < 3 || SpeciesIndex.Shared is not { IsReady: true } ix)
        {
            CheckText = "";
            CheckNeedsAttention = false;
            return;
        }

        var check = ix.Check(name);
        CheckText = check?.Summary ?? "";
        CheckNeedsAttention = check?.Match is NameMatch.NotFound or NameMatch.Synonym;
        if (check is { Match: NameMatch.NotFound })
        {
            CheckText += ". You can still use it as written, or look it up at GBIF (animals, fungi, new names).";
        }
    }

    /// <summary>The suggestions Pl@ntNet gave for the selected photo (kept on the photo, so they are here next time too).</summary>
    private void ShowSuggestions()
    {
        Suggestions.Clear();
        if (Selected?.Photo?.Record.PlantId is { } id)
        {
            foreach (var s in id.Suggestions)
            {
                var suggestion = s;
                Suggestions.Add(new PlantSuggestionItem(s, string.Equals(Selected.NewName, s.Name, StringComparison.OrdinalIgnoreCase),
                    new RelayCommand(() => Apply(new[] { Selected! }, suggestion.Name, SpeciesSource.PlantNet, suggestion.Score))));
            }
        }

        OnPropertyChanged(nameof(HasSuggestions));
        OnPropertyChanged(nameof(RemainingText));
    }

    [RelayCommand(CanExecute = nameof(CanIdentify))]
    private async Task IdentifyAsync()
    {
        if (Selected is not { Photo: { } photo } row || !await _main.EnsurePlantNetConsentAsync())
        {
            return;
        }

        IsIdentifying = true;
        Note = "Asking Pl@ntNet...";
        _cts = new CancellationTokenSource();
        try
        {
            var message = await _main.IdentifyOneAsync(photo, Organ?.Value ?? "auto", _cts.Token);
            if (Selected == row)
            {
                Note = message ?? "";
                ShowSuggestions();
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
        Close();
        _main.OpenSettingsCommand.Execute(null);
    }

    private bool HasName => Species.Trim().Length is > 0 and <= 120;

    [RelayCommand(CanExecute = nameof(CanUseForThis))]
    private void UseForThis() => Apply(new[] { Selected! }, Species.Trim(), SpeciesSource.You, null);

    private bool CanUseForThis => Selected != null && HasName;

    [RelayCommand(CanExecute = nameof(HasName))]
    private void UseForAll() => Apply(Rows.Where(r => !r.IsDone).ToList(), Species.Trim(), SpeciesSource.You, null);

    /// <summary>For names the plant list does not have: asks GBIF (only the name is sent).</summary>
    [RelayCommand(CanExecute = nameof(HasName))]
    private async Task LookUpAsync()
    {
        var name = Species.Trim();
        IsLookingUp = true;
        LookUpText = "Asking GBIF...";
        try
        {
            using var gbif = new GbifClient();
            var match = await gbif.MatchAsync(name);
            if (Species.Trim() != name)
            {
                return;
            }

            if (match == null)
            {
                LookUpText = "GBIF does not know this name as a species either. Check the spelling, or use it as written.";
            }
            else if (string.Equals(match.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                LookUpText = $"GBIF knows {match.Name} (taxon {match.TaxonKey.ToString(CultureInfo.InvariantCulture)}). It is fine to use.";
            }
            else
            {
                Species = match.Name;
                LookUpText = $"GBIF calls it {match.Name}{(match.Exact ? "" : " (closest match, check it)")}. The name above was changed to that.";
            }
        }
        catch (GbifException ex)
        {
            LookUpText = ex.Message;
        }
        finally
        {
            IsLookingUp = false;
        }
    }

    private void Apply(IReadOnlyList<NameRow> rows, string name, SpeciesSource source, double? score)
    {
        if (rows.Count == 0 || name.Length == 0)
        {
            return;
        }

        var photos = _figures.NameRecords(rows.Select(r => r.RecordId).ToHashSet(), name, source, score);
        foreach (var r in rows)
        {
            r.NewName = name;
        }

        var next = Rows.FirstOrDefault(r => !r.IsDone);
        Changed();
        if (next != null)
        {
            Selected = next;
        }
        else
        {
            ShowSuggestions();
            OnPropertyChanged(nameof(UseThisText));
        }

        Note = rows.Count == 1
            ? $"{name} set on {rows[0].Title}{(photos > 0 ? ", and on the photo in the library" : "")}."
            : $"{name} set on {rows.Count} records{(photos > 0 ? $", and on {photos} photos in the library that had no species" : "")}.";
    }

    private void Changed()
    {
        OnPropertyChanged(nameof(Waiting));
        OnPropertyChanged(nameof(AllDone));
        OnPropertyChanged(nameof(SomeWaiting));
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(UseAllText));
        OnPropertyChanged(nameof(ShowUseAll));
        OnPropertyChanged(nameof(CloseText));
        OnPropertyChanged(nameof(HasKey));
        OnPropertyChanged(nameof(NeedsKey));
        OnPropertyChanged(nameof(CanIdentify));
        IdentifyCommand.NotifyCanExecuteChanged();
    }
}
