using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhotoLocator.Core.Models;
using PhotoLocator.Core.Places;
using PhotoLocator.Core.Similar;

namespace PhotoLocator.Desktop.ViewModels;

public sealed record HistoryEntry(DateTime When, string Title, string? Detail, bool Warning)
{
    public string TimeText => When.ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
}

public sealed record AlbumChoice(long Id, string Name, IRelayCommand Add);

/// <summary>Ratings, favourites, your own verdict, tags, albums, countries and stacks (ideas from Immich).</summary>
public sealed partial class MainViewModel
{
    public ObservableCollection<NavItem> AlbumNav { get; } = new();
    public ObservableCollection<NavItem> CountryNav { get; } = new();
    public bool HasAlbums => AlbumNav.Count > 0;
    public bool HasCountries => CountryNav.Count > 0;

    /// <summary>Albums offered in "Add to album" menus.</summary>
    public ObservableCollection<AlbumChoice> AlbumChoices { get; } = new();

    /// <summary>All tags in the library, for suggestions.</summary>
    public ObservableCollection<string> AllTags { get; } = new();

    private void BuildAlbums()
    {
        var keep = SelectedAlbumNav?.AlbumId;
        AlbumNav.Clear();
        AlbumChoices.Clear();
        foreach (var a in Repository.GetAlbums())
        {
            AlbumNav.Add(new NavItem(LibraryFilter.Album, a.Name, AlbumNav.Count == 0 ? "Albums" : null, hint: $"Album {a.Name}") { AlbumId = a.Id, Count = a.Count });
            var id = a.Id;
            AlbumChoices.Add(new AlbumChoice(a.Id, a.Name, new RelayCommand(() => AddToAlbum(id))));
        }

        AllTags.Clear();
        foreach (var t in _all.SelectMany(p => p.Record.Tags).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))
        {
            AllTags.Add(t);
        }

        OnPropertyChanged(nameof(HasAlbums));
        if (keep is { } k && AlbumNav.FirstOrDefault(a => a.AlbumId == k) is { } again)
        {
            SelectedAlbumNav = again;
        }
        else if (SelectedNav.Filter == LibraryFilter.Album)
        {
            SelectedNav = NavItems[0];
        }
    }

    private void BuildCountries()
    {
        var keep = SelectedCountryNav?.FolderPath;
        CountryNav.Clear();
        foreach (var g in _all.Where(p => p.Record.CountryCode != null).GroupBy(p => p.Record.CountryCode!, StringComparer.OrdinalIgnoreCase)
                     .Select(g => (Code: g.Key, Name: PlaceIndex.Shared.CountryName(g.Key), Count: g.Count()))
                     .OrderByDescending(g => g.Count).ThenBy(g => g.Name))
        {
            CountryNav.Add(new NavItem(LibraryFilter.Country, g.Name, CountryNav.Count == 0 ? "Countries" : null, g.Code, $"Photos taken in {g.Name}") { Count = g.Count });
        }

        OnPropertyChanged(nameof(HasCountries));
        if (keep != null && CountryNav.FirstOrDefault(c => c.FolderPath == keep) is { } again)
        {
            SelectedCountryNav = again;
        }
        else if (SelectedNav.Filter == LibraryFilter.Country)
        {
            SelectedNav = NavItems[0];
        }
    }

    private void SaveExtras(IEnumerable<PhotoItemViewModel> items) => Repository.SaveExtras(items.Select(p => p.Record).ToList());

    // ----- Rating, favourite, your verdict -----

    [RelayCommand]
    private void SetRating(object? stars)
    {
        var n = Convert.ToInt32(stars, System.Globalization.CultureInfo.InvariantCulture);
        var targets = Targets;
        // a second click on the same star clears the rating
        var value = targets.Count == 1 && targets[0].Rating == n ? 0 : n;
        foreach (var p in targets)
        {
            p.Rating = value;
        }

        SaveExtras(targets);
    }

    [RelayCommand]
    private void ToggleFavourite()
    {
        var targets = Targets;
        if (targets.Count == 0)
        {
            return;
        }

        var value = !(SelectedPhoto ?? targets[0]).Favourite;
        foreach (var p in targets)
        {
            p.Favourite = value;
        }

        SaveExtras(targets);
        UpdateCounts();
        if (SelectedNav.Filter == LibraryFilter.Favourites)
        {
            ApplyFilter();
        }
    }

    /// <summary>"I know this is original" / "I know this was edited" / clear. Used to measure the checks and teach A14.</summary>
    [RelayCommand]
    private void SetLabel(string label)
    {
        var value = Enum.TryParse<UserLabel>(label, out var l) ? l : UserLabel.None;
        var targets = Targets;
        if (targets.Count == 1 && targets[0].Label == value)
        {
            value = UserLabel.None;
        }

        foreach (var p in targets)
        {
            p.Label = value;
        }

        SaveExtras(targets);
        UpdateCounts();
        OnPropertyChanged(nameof(ConfirmationText));
        if (value != UserLabel.None && targets.Count > 0)
        {
            ShowMessage(targets.Count == 1 ? $"Marked {targets[0].FileName} as {value.ToString().ToLowerInvariant()}." : $"Marked {targets.Count} photos as {value.ToString().ToLowerInvariant()}.",
                "Your marks measure how well the checks work (Settings) and teach the camera check (A14) at the next Check again.", warning: false);
        }
    }

    /// <summary>How the checks did on the photos you confirmed.</summary>
    public string ConfirmationText
    {
        get
        {
            var mine = _all.Where(p => p.Label != UserLabel.None && p.Record.Verdict != Verdict.NotChecked).ToList();
            if (mine.Count == 0)
            {
                return "You have not marked any photo as original or edited yet. Mark a few in the details (Checks tab) to measure the checks on your own photos.";
            }

            var originals = mine.Where(p => p.Label == UserLabel.Original).ToList();
            var edited = mine.Where(p => p.Label == UserLabel.Edited).ToList();
            var falseAlarms = originals.Count(p => p.Record.Verdict is Verdict.EditSigns or Verdict.Inconclusive);
            var caught = edited.Count(p => p.Record.Verdict is Verdict.EditSigns or Verdict.Inconclusive);
            var parts = new List<string>();
            if (originals.Count > 0)
            {
                parts.Add($"Of {originals.Count} photos you marked as original, the checks flagged {falseAlarms} ({100.0 * falseAlarms / originals.Count:0} % false alarms).");
            }

            if (edited.Count > 0)
            {
                parts.Add($"Of {edited.Count} photos you marked as edited, the checks flagged {caught} ({100.0 * caught / edited.Count:0} % found).");
            }

            parts.Add(mine.Count < 20 ? "With fewer than 20 marks this is a rough figure." : "");
            return string.Join(" ", parts.Where(x => x.Length > 0));
        }
    }

    // ----- Notes -----

    [RelayCommand]
    private void SaveNotes()
    {
        if (SelectedPhoto is { } p)
        {
            SaveExtras(new[] { p });
        }
    }

    // ----- Tags -----

    [ObservableProperty]
    private string _newTag = "";

    [RelayCommand]
    private void AddTag()
    {
        var tags = NewTag.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(t => t.Length is > 0 and <= 60).ToList();
        var targets = Targets;
        if (tags.Count == 0 || targets.Count == 0)
        {
            return;
        }

        foreach (var p in targets)
        {
            foreach (var t in tags.Where(t => !p.Record.Tags.Contains(t, StringComparer.OrdinalIgnoreCase)))
            {
                p.Record.Tags.Add(t);
            }

            p.Record.Tags.Sort(StringComparer.OrdinalIgnoreCase);
            p.TagsChanged();
        }

        SaveExtras(targets);
        NewTag = "";
        foreach (var t in tags.Where(t => !AllTags.Contains(t, StringComparer.OrdinalIgnoreCase)))
        {
            AllTags.Add(t);
        }
    }

    [RelayCommand]
    private void RemoveTag(string tag)
    {
        var targets = Targets;
        foreach (var p in targets)
        {
            p.Record.Tags.RemoveAll(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase));
            p.TagsChanged();
        }

        SaveExtras(targets);
    }

    // ----- Albums -----

    [ObservableProperty]
    private string _newAlbumName = "";

    [RelayCommand]
    private void NewAlbumWithSelection()
    {
        var name = NewAlbumName.Trim();
        if (name.Length == 0)
        {
            name = $"Album {DateTime.Now:yyyy-MM-dd HHmm}";
        }

        var id = Repository.CreateAlbum(name);
        NewAlbumName = "";
        AddToAlbum(id);
    }

    public void AddToAlbum(long albumId)
    {
        var targets = Targets;
        foreach (var p in targets.Where(p => !p.Record.AlbumIds.Contains(albumId)))
        {
            p.Record.AlbumIds.Add(albumId);
        }

        SaveExtras(targets);
        BuildAlbums();
        UpdateCounts();
        var name = AlbumNav.FirstOrDefault(a => a.AlbumId == albumId)?.Title ?? "the album";
        ShowMessage(targets.Count == 1 ? $"Added {targets[0].FileName} to {name}." : $"Added {targets.Count} photos to {name}.", null, warning: false);
    }

    [RelayCommand]
    private void RemoveFromAlbum()
    {
        if (SelectedNav.Filter != LibraryFilter.Album)
        {
            return;
        }

        var id = SelectedNav.AlbumId;
        var targets = Targets;
        foreach (var p in targets)
        {
            p.Record.AlbumIds.Remove(id);
        }

        SaveExtras(targets);
        ApplyFilter();
    }

    public bool InAlbum => SelectedNav?.Filter == LibraryFilter.Album;

    [ObservableProperty]
    private string _albumRenameText = "";

    [RelayCommand]
    private void RenameAlbum()
    {
        if (SelectedNav.Filter == LibraryFilter.Album && AlbumRenameText.Trim().Length > 0)
        {
            Repository.RenameAlbum(SelectedNav.AlbumId, AlbumRenameText);
            AlbumRenameText = "";
            BuildAlbums();
        }
    }

    [RelayCommand]
    private async Task DeleteAlbumAsync()
    {
        if (SelectedNav.Filter != LibraryFilter.Album)
        {
            return;
        }

        var nav = SelectedNav;
        if (await Ui.ConfirmAsync("Delete album", $"Delete the album \"{nav.Title}\"? The photos stay in the library.", "Delete album"))
        {
            Repository.DeleteAlbum(nav.AlbumId);
            foreach (var p in _all)
            {
                p.Record.AlbumIds.Remove(nav.AlbumId);
            }

            SelectedNav = NavItems[0];
            BuildAlbums();
        }
    }

    // ----- Stacks -----

    private Dictionary<long, long> _stacks = new();

    /// <summary>Similar files collapse into one row: the camera original (or earliest file) with "+N".</summary>
    [ObservableProperty]
    private bool _stackSimilar;

    partial void OnStackSimilarChanged(bool value)
    {
        Settings.StackSimilar = value;
        RecountStacks();
        ApplyFilter();
    }

    private void RecountStacks()
    {
        _stacks = Similarity.Stacks(_all.Select(p => p.Record).ToList());
        var counts = _stacks.GroupBy(kv => kv.Value).ToDictionary(g => g.Key, g => g.Count() - 1);
        foreach (var p in _all)
        {
            p.StackCount = StackSimilar ? counts.GetValueOrDefault(p.Id) : 0;
        }
    }

    private bool IsStackedAway(PhotoItemViewModel p) => _stacks.TryGetValue(p.Id, out var top) && top != p.Id;

    [RelayCommand]
    private void OpenStack()
    {
        if (SelectedPhoto is { HasSimilar: true })
        {
            ShowSimilarCommand.Execute(null);
        }
    }

    // ----- Content search (CLIP) state used by ApplyFilter -----

    /// <summary>Photo id to score (0..100) while a content search is active; null otherwise.</summary>
    public Dictionary<long, int>? ContentScores { get; private set; }
}
