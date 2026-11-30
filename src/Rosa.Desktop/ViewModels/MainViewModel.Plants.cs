using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rosa.Core.Models;
using Rosa.Core.Places;
using Rosa.Core.Species;
using Rosa.Desktop.Services;

namespace Rosa.Desktop.ViewModels;

/// <summary>"The picture shows": what Pl@ntNet is told about each picture.</summary>
public sealed record OrganChoice(string Value, string Label)
{
    public override string ToString() => Rosa.Core.Text.L.T(Label);
}

/// <summary>One Pl@ntNet suggestion in the photo details.</summary>
public sealed class PlantSuggestionItem
{
    public PlantSuggestionItem(PlantSuggestion s, bool inUse, IRelayCommand use)
    {
        Suggestion = s;
        IsInUse = inUse;
        UseCommand = use;
    }

    public PlantSuggestion Suggestion { get; }
    public string Name => Suggestion.Name;
    public string PercentText => $"{Suggestion.Percent} %";

    /// <summary>"Balsaminaceae · Himalayan balsam, Indian balsam".</summary>
    public string Detail => string.Join(" · ", new[] { Suggestion.Family, Suggestion.CommonNames.Count > 0 ? string.Join(", ", Suggestion.CommonNames.Take(3)) : null }
        .Where(x => !string.IsNullOrWhiteSpace(x)));

    public bool HasDetail => Detail.Length > 0;
    public bool IsInUse { get; }
    public bool CanUse => !IsInUse;
    public IRelayCommand UseCommand { get; }
    public string UseName => $"Use {Name} as the species ({PercentText})";
    public string AccessibleText => $"{Name}, {PercentText}{(HasDetail ? ", " + Detail : "")}{(IsInUse ? ", in use" : "")}";
}

/// <summary>
/// 0.12.0: the species of each photo (searched in the GBIF plant list) and plant recognition with Pl@ntNet.
/// Pl@ntNet only suggests; the species is set when the user picks a suggestion (rule: the botanist decides).
/// </summary>
public sealed partial class MainViewModel
{
    private CancellationTokenSource? _plantCts;
    private (List<PhotoItemViewModel> Photos, bool Together)? _lastPlantRequest;

    public IReadOnlyList<OrganChoice> PlantOrgans { get; } = new[]
    {
        new OrganChoice("auto", "Let Pl@ntNet decide"),
        new OrganChoice("leaf", "Leaf"),
        new OrganChoice("flower", "Flower"),
        new OrganChoice("fruit", "Fruit"),
        new OrganChoice("bark", "Bark"),
    };

    [ObservableProperty]
    private OrganChoice? _selectedOrgan;

    [ObservableProperty]
    private string _speciesEdit = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanIdentify), nameof(CanIdentifySelection), nameof(CanIdentifyTogether))]
    [NotifyCanExecuteChangedFor(nameof(IdentifyCommand), nameof(IdentifySelectionTogetherCommand), nameof(IdentifySelectionEachCommand), nameof(TryAnywayCommand))]
    private bool _isIdentifying;

    [ObservableProperty]
    private string _identifyText = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPlantIdError))]
    private string? _plantIdError;

    public bool HasPlantIdError => PlantIdError != null;

    public ObservableCollection<PlantSuggestionItem> PlantSuggestions { get; } = new();

    public bool HasPlantSuggestions => PlantSuggestions.Count > 0;

    /// <summary>The last identification of the selected photo found no plant.</summary>
    public bool PlantIdFoundNothing => SelectedPhoto?.Record.PlantId is { Suggestions.Count: 0 };

    public bool CanTryAnyway => PlantIdFoundNothing && SelectedPhoto?.Record.PlantId is { NoReject: false } && !IsIdentifying;

    public bool HasPlantNetKey => !string.IsNullOrWhiteSpace(Settings.PlantNetKey);
    public bool NeedsPlantNetKey => !HasPlantNetKey;
    public bool CanIdentify => !IsIdentifying && SelectedPhoto != null;
    public bool CanIdentifySelection => !IsIdentifying && SelectedItems.Count > 1;
    public bool CanIdentifyTogether => CanIdentifySelection && SelectedItems.Count <= PlantNetClient.MaxImages;

    public string IdentifyTogetherTooltip => SelectedItems.Count > PlantNetClient.MaxImages
        ? $"Pl@ntNet takes up to {PlantNetClient.MaxImages} pictures of the same plant at once: select fewer"
        : "Several pictures of the same plant (for example leaf and flower) in one request: one identification for all of them";

    /// <summary>"Pl@ntNet, 24 Nov 2026 13:05 · All floras · saw a flower · 412 left today".</summary>
    public string PlantIdSummary
    {
        get
        {
            if (SelectedPhoto?.Record.PlantId is not { } id)
            {
                return "";
            }

            var parts = new List<string> { "Pl@ntNet, " + id.WhenUtc.ToLocalTime().ToString("d MMM yyyy HH:mm", Rosa.Core.Text.L.UiCulture) };
            parts.Add(id.Project == "all" ? "all floras" : FloraTitle(id.Project));
            if (id.PhotosTogether > 1)
            {
                parts.Add($"{id.PhotosTogether} photos together");
            }

            if (id.PredictedOrgan is { } o)
            {
                parts.Add("saw " + OrganWord(o));
            }

            if (id.NoReject)
            {
                parts.Add("plant check off");
            }

            return string.Join(" · ", parts);
        }
    }

    public string PlantNetRemainingText =>
        Settings.PlantNetRemaining is { } n && Settings.PlantNetRemainingDay == DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            ? $"{n} identifications left today on your key"
            : "";

    public bool HasPlantNetRemaining => PlantNetRemainingText.Length > 0;

    private static string OrganWord(string organ) => organ switch
    {
        "leaf" => "a leaf",
        "flower" => "a flower",
        "fruit" => "a fruit",
        "bark" => "bark",
        "habit" => "the whole plant",
        _ => organ,
    };

    private string FloraTitle(string id) =>
        PlantNetFloras.FirstOrDefault(f => f.Id == id)?.Title ?? (id == Settings.PlantNetFlora ? Settings.PlantNetFloraTitle : null) ?? id;

    // ----- Species of the selected photo: name check and lists -----

    public NameCheck? SpeciesCheck { get; private set; }
    public IReadOnlyList<SpeciesStatus> SpeciesStatuses { get; private set; } = Array.Empty<SpeciesStatus>();

    public string SpeciesNameStatus => SpeciesCheck?.Summary ?? "";
    public bool HasSpeciesNameStatus => SpeciesNameStatus.Length > 0 && SelectedPhoto?.HasSpecies == true;
    public bool SpeciesNeedsAttention => SpeciesCheck?.Match is NameMatch.NotFound or NameMatch.Synonym;
    public bool SpeciesNameOk => HasSpeciesNameStatus && !SpeciesNeedsAttention;

    public string? SpeciesBetterName => SpeciesCheck switch
    {
        { Match: NameMatch.Synonym, Accepted: { } a } => a.Display,
        { Match: NameMatch.NotFound, Suggestions.Count: > 0 } c => c.Suggestions[0],
        _ => null,
    };

    public bool HasSpeciesBetterName => SpeciesBetterName != null && SelectedPhoto?.HasSpecies == true;
    public string SpeciesBetterNameText => SpeciesCheck?.Match == NameMatch.Synonym ? "Use the accepted name" : "Use the suggested name";
    public string SpeciesBetterNameTooltip => $"Changes the species of this photo to {SpeciesBetterName}";

    public string SpeciesNameTooltip => SpeciesCheck switch
    {
        { Match: NameMatch.Accepted or NameMatch.Synonym, Accepted: { } a } =>
            $"{a.WithAuthor}{(a.Family is { } f ? ", " + f : "")}. GBIF taxon {a.Id}. Source: GBIF Backbone Taxonomy.",
        { Match: NameMatch.NotFound } =>
            "Not a plant name in the GBIF Backbone Taxonomy: a typo, a common name, an animal or fungus, or a very new name. The photo keeps the name as you wrote it.",
        { Match: NameMatch.NotReady } => "The plant name list is still being prepared.",
        _ => "",
    };

    public bool SpeciesIsInvasive => SpeciesStatuses.Any(s => s.Invasive);
    public bool SpeciesIsIntroducedOnly => SpeciesStatuses.Count > 0 && !SpeciesIsInvasive;
    public string SpeciesListText => SpeciesIndex.ShortStatus(SpeciesStatuses) + " here";

    public string SpeciesListTooltip => SpeciesStatuses.Count > 0
        ? string.Join(Environment.NewLine, SpeciesStatuses.Select(s => s.Text(PlaceIndex.Shared.CountryName))) + Environment.NewLine +
          "From where the photo was taken: country (nearest town), EU, island of Ireland and island areas."
        : "";

    /// <summary>Lists depend on the place: without a location they cannot be looked up.</summary>
    public bool SpeciesNeedsLocation => SelectedPhoto is { HasSpecies: true, HasLocation: false };

    /// <summary>Plant list suggestions for the species box: species already used in the library first.</summary>
    public Func<string?, CancellationToken, Task<IEnumerable<object>>> PhotoSpeciesPopulator => async (text, ct) =>
    {
        var typed = text?.Trim() ?? "";
        var own = _all.Where(p => p.HasSpecies).Select(p => p.Record.Species!)
            .Where(s => s.StartsWith(typed, StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).Take(5).ToList();
        IReadOnlyList<string> plants = SpeciesIndex.Shared is { IsReady: true } ix
            ? await Task.Run(() => ix.Suggest(typed), ct).ConfigureAwait(false)
            : Array.Empty<string>();
        return own.Concat(plants).Distinct(StringComparer.OrdinalIgnoreCase).Take(15).Cast<object>().ToList();
    };

    /// <summary>Called when the selection or the species changes: name check, lists at the place, Pl@ntNet answer.</summary>
    public void RefreshPlantPanel()
    {
        var p = SelectedPhoto;
        SpeciesEdit = p?.SpeciesText ?? "";
        SpeciesCheck = null;
        SpeciesStatuses = Array.Empty<SpeciesStatus>();
        if (p is { HasSpecies: true } && SpeciesIndex.Shared is { IsReady: true } ix)
        {
            try
            {
                SpeciesCheck = ix.Check(p.Record.Species);
                if (p.Record.Latitude is { } lat && p.Record.Longitude is { } lon)
                {
                    SpeciesStatuses = ix.StatusAt(p.Record.Species, lat, lon);
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or Microsoft.Data.Sqlite.SqliteException)
            {
                // the list is being rebuilt: no status this time
            }
        }

        PlantSuggestions.Clear();
        if (p?.Record.PlantId is { } id)
        {
            foreach (var s in id.Suggestions)
            {
                var inUse = p.HasSpecies && string.Equals(p.Record.Species, s.Name, StringComparison.OrdinalIgnoreCase);
                var suggestion = s;
                PlantSuggestions.Add(new PlantSuggestionItem(s, inUse, new RelayCommand(() => UsePlantSuggestion(suggestion))));
            }
        }

        if (!IsIdentifying)
        {
            PlantIdError = null;
        }

        foreach (var n in new[]
                 {
                     nameof(SpeciesNameStatus), nameof(HasSpeciesNameStatus), nameof(SpeciesNeedsAttention), nameof(SpeciesNameOk), nameof(SpeciesBetterName),
                     nameof(HasSpeciesBetterName), nameof(SpeciesBetterNameText), nameof(SpeciesBetterNameTooltip), nameof(SpeciesNameTooltip),
                     nameof(SpeciesIsInvasive), nameof(SpeciesIsIntroducedOnly), nameof(SpeciesListText), nameof(SpeciesListTooltip), nameof(SpeciesNeedsLocation),
                     nameof(HasPlantSuggestions), nameof(PlantIdFoundNothing), nameof(CanTryAnyway), nameof(PlantIdSummary), nameof(CanIdentify),
                     nameof(CanIdentifySelection), nameof(CanIdentifyTogether), nameof(IdentifyTogetherTooltip), nameof(SelectionSpeciesText),
                 })
        {
            OnPropertyChanged(n);
        }

        IdentifyCommand.NotifyCanExecuteChanged();
        IdentifySelectionTogetherCommand.NotifyCanExecuteChanged();
        IdentifySelectionEachCommand.NotifyCanExecuteChanged();
        TryAnywayCommand.NotifyCanExecuteChanged();
    }

    /// <summary>For several selected photos: "3 with a species, 2 with a suggestion to review".</summary>
    public string SelectionSpeciesText
    {
        get
        {
            var s = SelectedItems;
            if (s.Count < 2)
            {
                return "";
            }

            var set = s.Count(p => p.HasSpecies);
            var species = s.Where(p => p.HasSpecies).Select(p => p.Record.Species!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var parts = new List<string>
            {
                species.Count switch
                {
                    0 => "No species set yet",
                    1 when set == s.Count => $"All are {species[0]}",
                    1 => $"{set} of {s.Count} are {species[0]}, the others have none",
                    _ => $"{species.Count} different species on {set} of {s.Count}",
                },
            };
            var waiting = s.Count(p => p.HasSuggestionWaiting);
            if (waiting > 0)
            {
                parts.Add($"{waiting} with a Pl@ntNet suggestion to review");
            }

            return string.Join(" · ", parts);
        }
    }

    // ----- Setting the species -----

    [RelayCommand]
    private void SaveSpecies()
    {
        var name = SpeciesEdit.Trim();
        if (name.Length > 120)
        {
            ShowMessage("That species name is too long.", "Use the scientific name, for example Impatiens glandulifera.", warning: true);
            return;
        }

        SetSpecies(Targets, name.Length == 0 ? null : name, SpeciesSource.You, null);
    }

    [RelayCommand]
    private void ClearSpecies() => SetSpecies(Targets, null, SpeciesSource.None, null);

    [RelayCommand]
    private void UseSpeciesBetterName()
    {
        if (SpeciesBetterName is { } b && SelectedPhoto is { } p)
        {
            SetSpecies(new[] { p }, b, p.Record.SpeciesSource == SpeciesSource.None ? SpeciesSource.You : p.Record.SpeciesSource, p.Record.SpeciesScore);
        }
    }

    /// <summary>"Use" on a suggestion: this photo, and the other photos sent together with it.</summary>
    private void UsePlantSuggestion(PlantSuggestion s)
    {
        if (SelectedPhoto is not { Record.PlantId: { } id } p)
        {
            return;
        }

        var targets = id.Group is { } g
            ? _all.Where(x => x.Record.PlantId?.Group == g).ToList()
            : new List<PhotoItemViewModel> { p };
        SetSpecies(targets, s.Name, SpeciesSource.PlantNet, s.Score);
        if (targets.Count > 1)
        {
            ShowInfo($"{s.Name} set on the {targets.Count} photos sent together", "Change it on any photo in the Species box.");
        }
    }

    public void SetSpecies(IReadOnlyList<PhotoItemViewModel> targets, string? name, SpeciesSource source, double? score)
    {
        if (targets.Count == 0)
        {
            return;
        }

        foreach (var p in targets)
        {
            p.Record.Species = name;
            p.Record.SpeciesSource = name == null ? SpeciesSource.None : source;
            p.Record.SpeciesScore = name != null && source == SpeciesSource.PlantNet ? score : null;
            p.SpeciesChanged();
        }

        Repository.SaveSpecies(targets.Select(p => p.Record).ToList());
        BuildSpeciesNav();
        UpdateCounts();
        RefreshPlantPanel();
        if (targets.Count > 1)
        {
            ShowInfo(name == null ? $"Species cleared on {targets.Count} photos" : $"{name} set on {targets.Count} photos", null);
        }

        if (SelectedNav.Filter is LibraryFilter.Species or LibraryFilter.SpeciesWaiting or LibraryFilter.NoSpecies)
        {
            ApplyFilter();
        }
    }

    // ----- Plant recognition -----

    [RelayCommand(CanExecute = nameof(CanIdentify))]
    private Task Identify() => SelectedPhoto is { } p ? IdentifyCoreAsync(new List<PhotoItemViewModel> { p }, together: true, noReject: false) : Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(CanIdentifyTogether))]
    private Task IdentifySelectionTogether() => IdentifyCoreAsync(SelectedItems.ToList(), together: true, noReject: false);

    [RelayCommand(CanExecute = nameof(CanIdentifySelection))]
    private Task IdentifySelectionEach() => IdentifyCoreAsync(SelectedItems.ToList(), together: false, noReject: false);

    /// <summary>Asks again with the "not a plant" check off (Pl@ntNet's advice for research use). Costs one more identification.</summary>
    [RelayCommand(CanExecute = nameof(CanTryAnyway))]
    private Task TryAnyway()
    {
        if (SelectedPhoto is not { Record.PlantId: { } id } p)
        {
            return Task.CompletedTask;
        }

        var photos = id.Group is { } g ? _all.Where(x => x.Record.PlantId?.Group == g).ToList() : new List<PhotoItemViewModel> { p };
        return IdentifyCoreAsync(photos, together: true, noReject: true);
    }

    [RelayCommand]
    private void CancelIdentify() => _plantCts?.Cancel();

    [RelayCommand]
    private void OpenPlantNet() => Ui.OpenUrl(PlantNetClient.SignUpUrl);

    internal async Task<bool> EnsurePlantNetConsentAsync()
    {
        if (Settings.PlantNetConsented)
        {
            return true;
        }

        var ok = await Ui.ConfirmAsync("Send pictures to Pl@ntNet?",
            "To suggest the species, ROSA sends a smaller copy of each picture to Pl@ntNet (a research project of Cirad, INRAE, Inria and IRD, servers in Europe). " +
            "The copy has no location, date or camera data, and your original file is not changed. Pl@ntNet says pictures are only kept in memory while they are identified. " +
            "Each request uses 1 of the 500 free identifications a day on your key.\n\nROSA will not ask again. You can turn this question back on in Settings.",
            "Send", "Cancel");
        if (ok)
        {
            Settings.PlantNetConsented = true;
            OnPropertyChanged(nameof(AskBeforePlantNet));
        }

        return ok;
    }

    /// <summary>
    /// 0.15.0, field days: up to 5 photos of one plant in one request, each with the organ it shows, with Pl@ntNet's
    /// reference pictures. The answer is kept on each photo (one group). Returns a message when there is nothing to show.
    /// </summary>
    internal async Task<string?> IdentifyPlantAsync(IReadOnlyList<(PhotoItemViewModel Photo, string Organ)> photos, CancellationToken ct)
    {
        var flora = string.IsNullOrWhiteSpace(Settings.PlantNetFlora) ? "all" : Settings.PlantNetFlora;
        var group = photos.Take(PlantNetClient.MaxImages).ToList();
        if (group.Count == 0)
        {
            return "This plant has no photo.";
        }

        string? message = null;
        try
        {
            using var client = new PlantNetClient(Settings.PlantNetKey!);
            var images = await Task.Run(() => group.Select(g => new PlantNetImage(PlantNetPictures.Prepare(g.Photo.FilePath).Jpeg, g.Organ)).ToList(), ct);
            var groupId = group.Count > 1 ? Guid.NewGuid().ToString("N") : null;
            var organ = group.Select(g => g.Organ).Distinct().Count() == 1 ? group[0].Organ : "mixed";
            PlantIdentification id;
            try
            {
                var answer = await client.IdentifyAsync(images, flora, false, "en", 5, ct, relatedImages: true);
                id = new PlantIdentification
                {
                    WhenUtc = DateTime.UtcNow, Project = flora, Organ = organ, PredictedOrgan = answer.PredictedOrgan, Engine = answer.Engine,
                    PhotosTogether = group.Count, Group = groupId, Suggestions = answer.Suggestions.ToList(),
                };
                if (answer.Remaining is { } r)
                {
                    Settings.PlantNetRemaining = r;
                    Settings.PlantNetRemainingDay = DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                }

                if (answer.Suggestions.Count == 0)
                {
                    message = "Pl@ntNet has no suggestion for these pictures.";
                }
            }
            catch (PlantNetException ex) when (ex.Problem == PlantNetProblem.NoPlantFound)
            {
                id = new PlantIdentification { WhenUtc = DateTime.UtcNow, Project = flora, Organ = organ, PhotosTogether = group.Count, Group = groupId };
                message = "Pl@ntNet found no plant in these pictures. A closer picture of a leaf or flower works best.";
            }

            foreach (var g in group)
            {
                g.Photo.Record.PlantId = id;
                g.Photo.SpeciesChanged();
            }

            Repository.SaveSpecies(group.Select(g => g.Photo.Record).ToList());
        }
        catch (PlantNetException ex)
        {
            message = ex.Message;
            if (ex.Problem == PlantNetProblem.DailyLimit)
            {
                Settings.PlantNetRemaining = 0;
                Settings.PlantNetRemainingDay = DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }
        }
        catch (OperationCanceledException)
        {
            message = "Stopped.";
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ImageMagick.MagickException)
        {
            message = $"A picture could not be read: {ex.Message}";
        }

        OnPropertyChanged(nameof(PlantNetRemainingText));
        OnPropertyChanged(nameof(HasPlantNetRemaining));
        return message;
    }

    /// <summary>
    /// 0.14.1: one photo asked from another place than the photo details (the "Name the species" dialog of Maps for
    /// papers). The suggestions are kept on the photo as always. Returns a message when there is nothing to show.
    /// </summary>
    internal async Task<string?> IdentifyOneAsync(PhotoItemViewModel p, string organ, CancellationToken ct)
    {
        var flora = string.IsNullOrWhiteSpace(Settings.PlantNetFlora) ? "all" : Settings.PlantNetFlora;
        string? message = null;
        try
        {
            using var client = new PlantNetClient(Settings.PlantNetKey!);
            var images = await Task.Run(() => new List<PlantNetImage> { new(PlantNetPictures.Prepare(p.FilePath).Jpeg, organ) }, ct);
            PlantIdentification id;
            try
            {
                var answer = await client.IdentifyAsync(images, flora, false, "en", 5, ct);
                id = new PlantIdentification
                {
                    WhenUtc = DateTime.UtcNow, Project = flora, Organ = organ, PredictedOrgan = answer.PredictedOrgan, Engine = answer.Engine,
                    PhotosTogether = 1, Suggestions = answer.Suggestions.ToList(),
                };
                if (answer.Remaining is { } r)
                {
                    Settings.PlantNetRemaining = r;
                    Settings.PlantNetRemainingDay = DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                }

                if (answer.Suggestions.Count == 0)
                {
                    message = "Pl@ntNet has no suggestion for this picture.";
                }
            }
            catch (PlantNetException ex) when (ex.Problem == PlantNetProblem.NoPlantFound)
            {
                id = new PlantIdentification { WhenUtc = DateTime.UtcNow, Project = flora, Organ = organ, PhotosTogether = 1 };
                message = "Pl@ntNet found no plant in this picture. A closer picture of a leaf or flower works best.";
            }

            p.Record.PlantId = id;
            p.SpeciesChanged();
            Repository.SaveSpecies(new[] { p.Record });
        }
        catch (PlantNetException ex)
        {
            message = ex.Message;
            if (ex.Problem == PlantNetProblem.DailyLimit)
            {
                Settings.PlantNetRemaining = 0;
                Settings.PlantNetRemainingDay = DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }
        }
        catch (OperationCanceledException)
        {
            message = "Stopped.";
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ImageMagick.MagickException)
        {
            message = $"The picture could not be read: {ex.Message}";
        }

        OnPropertyChanged(nameof(PlantNetRemainingText));
        OnPropertyChanged(nameof(HasPlantNetRemaining));
        BuildSpeciesNav();
        UpdateCounts();
        RefreshPlantPanel();
        return message;
    }

    private async Task IdentifyCoreAsync(List<PhotoItemViewModel> photos, bool together, bool noReject)
    {
        if (photos.Count == 0 || IsIdentifying)
        {
            return;
        }

        if (!HasPlantNetKey)
        {
            ShowMessage("Plant recognition needs your own free Pl@ntNet key",
                "Create a free account at my.plantnet.org (500 identifications a day), then paste the key in Settings, Licence and online services.",
                warning: true, "Open Settings", OpenSettingsCommand);
            return;
        }

        if (together && photos.Count > PlantNetClient.MaxImages)
        {
            ShowMessage($"Pl@ntNet takes up to {PlantNetClient.MaxImages} pictures of the same plant at once.", "Select fewer photos, or identify each on its own.", warning: true);
            return;
        }

        var requests = together ? 1 : photos.Count;
        if (requests > 1)
        {
            var left = HasPlantNetRemaining ? $" Your key has {Settings.PlantNetRemaining} left today." : "";
            if (!await Ui.ConfirmAsync($"Identify {photos.Count} photos one by one?",
                    $"This sends {photos.Count} requests to Pl@ntNet and uses {photos.Count} of your daily identifications.{left} " +
                    "The suggestions are kept on each photo; you choose the species yourself.", $"Identify {photos.Count}"))
            {
                return;
            }
        }

        if (!await EnsurePlantNetConsentAsync())
        {
            return;
        }

        _lastPlantRequest = (photos, together);
        IsIdentifying = true;
        PlantIdError = null;
        _plantCts = new CancellationTokenSource();
        var ct = _plantCts.Token;
        var organ = SelectedOrgan?.Value ?? "auto";
        var flora = string.IsNullOrWhiteSpace(Settings.PlantNetFlora) ? "all" : Settings.PlantNetFlora;
        var groups = together ? new List<List<PhotoItemViewModel>> { photos } : photos.Select(p => new List<PhotoItemViewModel> { p }).ToList();
        int done = 0, found = 0, none = 0, unreadable = 0;
        string? stopped = null;
        try
        {
            using var client = new PlantNetClient(Settings.PlantNetKey!);
            foreach (var group in groups)
            {
                ct.ThrowIfCancellationRequested();
                IdentifyText = groups.Count > 1
                    ? $"Asking Pl@ntNet: {done + 1} of {groups.Count}, {group[0].FileName}..."
                    : group.Count > 1 ? $"Asking Pl@ntNet about {group.Count} pictures of one plant..." : "Asking Pl@ntNet...";
                List<PlantNetImage> images;
                try
                {
                    images = await Task.Run(() => group.Select(p => new PlantNetImage(PlantNetPictures.Prepare(p.FilePath).Jpeg, organ)).ToList(), ct);
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ImageMagick.MagickException)
                {
                    unreadable++;
                    done++;
                    if (groups.Count == 1)
                    {
                        PlantIdError = $"The picture could not be read: {ex.Message}";
                    }

                    continue;
                }

                PlantIdentification id;
                var groupId = group.Count > 1 ? Guid.NewGuid().ToString("N") : null;
                try
                {
                    var answer = await client.IdentifyAsync(images, flora, noReject, "en", 5, ct);
                    id = new PlantIdentification
                    {
                        WhenUtc = DateTime.UtcNow, Project = flora, Organ = organ, PredictedOrgan = answer.PredictedOrgan, Engine = answer.Engine,
                        PhotosTogether = group.Count, NoReject = noReject, Group = groupId, Suggestions = answer.Suggestions.ToList(),
                    };
                    if (answer.Remaining is { } r)
                    {
                        Settings.PlantNetRemaining = r;
                        Settings.PlantNetRemainingDay = DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    }

                    found += answer.Suggestions.Count > 0 ? 1 : 0;
                    none += answer.Suggestions.Count == 0 ? 1 : 0;
                }
                catch (PlantNetException ex) when (ex.Problem == PlantNetProblem.NoPlantFound)
                {
                    id = new PlantIdentification
                    {
                        WhenUtc = DateTime.UtcNow, Project = flora, Organ = organ, PhotosTogether = group.Count, NoReject = noReject, Group = groupId,
                    };
                    none++;
                }

                foreach (var p in group)
                {
                    p.Record.PlantId = id;
                    p.SpeciesChanged();
                }

                Repository.SaveSpecies(group.Select(p => p.Record).ToList());
                done++;
                if (group.Contains(SelectedPhoto!))
                {
                    RefreshPlantPanel();
                }
            }
        }
        catch (PlantNetException ex)
        {
            stopped = ex.Message;
            if (ex.Problem == PlantNetProblem.DailyLimit)
            {
                Settings.PlantNetRemaining = 0;
                Settings.PlantNetRemainingDay = DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }
        }
        catch (OperationCanceledException)
        {
            stopped = "Stopped.";
        }
        finally
        {
            IsIdentifying = false;
            IdentifyText = "";
            _plantCts.Dispose();
            _plantCts = null;
            OnPropertyChanged(nameof(PlantNetRemainingText));
            OnPropertyChanged(nameof(HasPlantNetRemaining));
            BuildSpeciesNav();
            UpdateCounts();
            RefreshPlantPanel();
        }

        if (groups.Count == 1)
        {
            if (stopped != null)
            {
                PlantIdError = stopped;
            }

            return;
        }

        var parts = new List<string> { $"{found} with suggestions" };
        if (none > 0)
        {
            parts.Add($"{none} where Pl@ntNet found no plant");
        }

        if (unreadable > 0)
        {
            parts.Add($"{unreadable} could not be read");
        }

        ShowMessage($"Pl@ntNet looked at {done} of {groups.Count} photos: {string.Join(", ", parts)}.",
            (stopped != null ? stopped + " " : "") + "Open each photo to choose the species, or see them all under Species, Suggestion to review.",
            warning: stopped != null || unreadable > 0, found > 0 ? "Show them" : null, found > 0 ? ShowSuggestionsWaitingCommand : null);
    }

    [RelayCommand]
    private void ShowSuggestionsWaiting()
    {
        if (SpeciesNav.FirstOrDefault(n => n.Filter == LibraryFilter.SpeciesWaiting) is { } nav)
        {
            SelectedNav = nav;
        }
    }

    // ----- Settings: key, flora, asking first -----

    public ObservableCollection<PlantNetFlora> PlantNetFloras { get; } = new();

    [ObservableProperty]
    private PlantNetFlora? _selectedPlantNetFlora;

    partial void OnSelectedPlantNetFloraChanged(PlantNetFlora? value)
    {
        if (value != null)
        {
            Settings.PlantNetFlora = value.Id;
            Settings.PlantNetFloraTitle = value.Title;
        }
    }

    [ObservableProperty]
    private string _floraStatus = "";

    [ObservableProperty]
    private bool _isLoadingFloras;

    /// <summary>Settings checkbox: on until the user agreed once (then ROSA no longer asks).</summary>
    public bool AskBeforePlantNet
    {
        get => !Settings.PlantNetConsented;
        set
        {
            if (value == Settings.PlantNetConsented)
            {
                Settings.PlantNetConsented = !value;
                OnPropertyChanged();
            }
        }
    }

    internal void InitPlantNetFloras()
    {
        PlantNetFloras.Clear();
        PlantNetFloras.Add(PlantNetClient.AllFloras);
        if (Settings.PlantNetFlora is { Length: > 0 } id && id != "all")
        {
            PlantNetFloras.Add(new PlantNetFlora(id, Settings.PlantNetFloraTitle ?? id, null));
        }

        SelectedPlantNetFlora = PlantNetFloras.FirstOrDefault(f => f.Id == Settings.PlantNetFlora) ?? PlantNetFloras[0];
    }

    /// <summary>Loads the floras Pl@ntNet offers (this does not use the daily identifications), sorted for the selected photo's place.</summary>
    [RelayCommand]
    private async Task LoadFloras()
    {
        if (!HasPlantNetKey)
        {
            FloraStatus = "Paste your Pl@ntNet key first.";
            return;
        }

        IsLoadingFloras = true;
        FloraStatus = "Loading the floras...";
        try
        {
            using var client = new PlantNetClient(Settings.PlantNetKey!);
            var here = SelectedPhoto?.Record;
            var list = await client.FlorasAsync(here?.Latitude, here?.Longitude);
            var keep = Settings.PlantNetFlora;
            PlantNetFloras.Clear();
            PlantNetFloras.Add(PlantNetClient.AllFloras);
            foreach (var f in list.Where(f => f.Id != "all"))
            {
                PlantNetFloras.Add(f);
            }

            SelectedPlantNetFlora = PlantNetFloras.FirstOrDefault(f => f.Id == keep) ?? PlantNetFloras[0];
            FloraStatus = here?.HasLocation == true
                ? $"{list.Count} floras, the best fits for where the selected photo was taken first."
                : $"{list.Count} floras. Select a photo with a location first to sort them by place.";
        }
        catch (PlantNetException ex)
        {
            FloraStatus = ex.Message;
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or HttpRequestException)
        {
            FloraStatus = "The list of floras could not be read: " + ex.Message;
        }
        finally
        {
            IsLoadingFloras = false;
        }
    }

    // ----- Library section "Species" -----

    public ObservableCollection<NavItem> SpeciesNav { get; } = new();
    public bool HasSpeciesNav => SpeciesNav.Count > 0;

    private void BuildSpeciesNav()
    {
        var keep = SelectedSpeciesNav is { } k ? (k.Filter, k.FolderPath) : default((LibraryFilter, string?)?);
        SpeciesNav.Clear();
        var waiting = _all.Count(p => p.HasSuggestionWaiting);
        if (waiting > 0)
        {
            SpeciesNav.Add(new NavItem(LibraryFilter.SpeciesWaiting, "Suggestion to review", "Species", hint: "Photos with a Pl@ntNet suggestion and no species yet") { Count = waiting });
        }

        foreach (var g in _all.Where(p => p.HasSpecies).GroupBy(p => p.Record.Species!, StringComparer.OrdinalIgnoreCase)
                     .Select(g => (Name: g.Key, Count: g.Count())).OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase))
        {
            SpeciesNav.Add(new NavItem(LibraryFilter.Species, g.Name, SpeciesNav.Count == 0 ? "Species" : null, g.Name, $"Photos of {g.Name}") { Count = g.Count });
        }

        if (SpeciesNav.Count > 0)
        {
            var noSpecies = _all.Count(p => !p.HasSpecies);
            if (noSpecies > 0)
            {
                SpeciesNav.Add(new NavItem(LibraryFilter.NoSpecies, "No species yet", null, hint: "Photos without a species") { Count = noSpecies });
            }
        }

        OnPropertyChanged(nameof(HasSpeciesNav));
        if (keep is { } kk && SpeciesNav.FirstOrDefault(n => n.Filter == kk.Item1 && string.Equals(n.FolderPath, kk.Item2, StringComparison.OrdinalIgnoreCase)) is { } again)
        {
            SelectedSpeciesNav = again;
        }
        else if (SelectedNav.Filter is LibraryFilter.Species or LibraryFilter.SpeciesWaiting or LibraryFilter.NoSpecies)
        {
            SelectedNav = NavItems[0];
        }
    }

    private void UpdateSpeciesCounts()
    {
        foreach (var n in SpeciesNav)
        {
            n.Count = n.Filter switch
            {
                LibraryFilter.SpeciesWaiting => _all.Count(p => p.HasSuggestionWaiting),
                LibraryFilter.NoSpecies => _all.Count(p => !p.HasSpecies),
                _ => _all.Count(p => string.Equals(p.Record.Species, n.FolderPath, StringComparison.OrdinalIgnoreCase)),
            };
        }
    }

    /// <summary>
    /// Once, when 0.12 first starts: a photo without a species gets the first of its tags that is a plant name
    /// (before 0.12 the species of a map came from the first tag). The tags themselves stay.
    /// </summary>
    public void FillSpeciesFromTags()
    {
        if (Settings.SpeciesFromTagsDone || SpeciesIndex.Shared is not { IsReady: true } ix)
        {
            return;
        }

        var changed = new List<PhotoItemViewModel>();
        foreach (var p in _all.Where(p => !p.HasSpecies && p.Record.Tags.Count > 0))
        {
            var tag = p.Record.Tags.FirstOrDefault(t => ix.Check(t).Match is NameMatch.Accepted or NameMatch.Synonym);
            if (tag != null)
            {
                p.Record.Species = tag;
                p.Record.SpeciesSource = SpeciesSource.Tag;
                p.SpeciesChanged();
                changed.Add(p);
            }
        }

        Settings.SpeciesFromTagsDone = true;
        if (changed.Count == 0)
        {
            return;
        }

        Repository.SaveSpecies(changed.Select(p => p.Record).ToList());
        BuildSpeciesNav();
        UpdateCounts();
        RefreshPlantPanel();
        ShowInfo($"Species filled in from your tags on {changed.Count} photos",
            "Photos now have their own Species field. Tags that are plant names were copied into it; the tags themselves are unchanged.");
    }
}
