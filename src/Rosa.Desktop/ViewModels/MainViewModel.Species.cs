using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rosa.Core.Places;
using Rosa.Core.Species;

namespace Rosa.Desktop.ViewModels;

/// <summary>An area a species list applies to: everywhere, a country, an island area or the island of Ireland.</summary>
public sealed record ListArea(string Code, string Text)
{
    public override string ToString() => Rosa.Core.Text.L.T(Text);
}

/// <summary>One of the user's own species lists in Settings.</summary>
public sealed class SpeciesListItem
{
    public SpeciesListItem(SpeciesList list, IRelayCommand remove)
    {
        List = list;
        Remove = remove;
    }

    public SpeciesList List { get; }
    public IRelayCommand Remove { get; }
    public string Name => List.Name;

    public string Detail
    {
        get
        {
            var cats = List.Entries.GroupBy(e => e.Category).Select(g => $"{g.Count()} {g.Key.ToLowerInvariant()}");
            var where = SpeciesIndex.RegionName(List.Region, PlaceIndex.Shared.CountryName);
            return $"{List.Entries.Count} species ({string.Join(", ", cats)}), {where}, added {List.Added:d MMM yyyy}";
        }
    }
}

/// <summary>0.11.0: the user's own species lists (Settings, Species lists), on top of the lists ROSA ships with.</summary>
public sealed partial class MainViewModel
{
    public ObservableCollection<SpeciesListItem> SpeciesLists { get; } = new();

    public bool HasSpeciesLists => SpeciesLists.Count > 0;

    public string BuiltInListsText =>
        "Built in: the EU list of invasive alien species of Union concern (114 species, for EU countries); GRIIS checklists of introduced " +
        "and invasive species for 196 countries and island areas such as the Canaries, Madeira, the Azores and the Galápagos; for the island " +
        "of Ireland, the 2013 risk prioritisation (47 high impact species and 49 on the watch list, not recorded there yet).";

    private IReadOnlyList<ListArea>? _listAreas;

    /// <summary>Everywhere, the island of Ireland, the island areas, then every country by name.</summary>
    public IReadOnlyList<ListArea> ListAreas => _listAreas ??= BuildAreas();

    private static List<ListArea> BuildAreas()
    {
        var list = new List<ListArea> { new("", "Everywhere"), new("IE-ISLAND", "The island of Ireland (Ireland and Northern Ireland)") };
        list.AddRange(SpeciesIndex.Areas.Select(a => new ListArea(a.Code, char.ToUpperInvariant(a.Name[0]) + a.Name[1..])));
        list.AddRange(PlaceIndex.Shared.Countries.OrderBy(c => c.Value, StringComparer.CurrentCulture).Select(c => new ListArea(c.Key, c.Value)));
        return list;
    }

    public IReadOnlyList<string> ListCategories { get; } = new[] { "Invasive", "High impact", "Medium impact", "Watch list", "Low impact", "Introduced" };

    // ----- Adding a list: pick a file, check what was read, name it, choose the area, add -----

    private List<(string Name, string? Category)> _pendingRows = new();

    [ObservableProperty]
    private bool _isAddingList;

    [ObservableProperty]
    private string _pendingListName = "";

    [ObservableProperty]
    private ListArea? _pendingListArea;

    [ObservableProperty]
    private int _pendingListCategoryIndex;

    [ObservableProperty]
    private string _pendingListSummary = "";

    private string? _pendingListSource;

    public void RefreshSpeciesLists()
    {
        SpeciesLists.Clear();
        if (SpeciesIndex.Shared is { } ix)
        {
            foreach (var l in ix.UserLists.OrderBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                var item = l;
                SpeciesLists.Add(new SpeciesListItem(item, new AsyncRelayCommand(() => RemoveSpeciesListAsync(item))));
            }
        }

        OnPropertyChanged(nameof(HasSpeciesLists));
    }

    [RelayCommand]
    private async Task AddSpeciesList()
    {
        var path = await Ui.PickFileAsync("Choose a species list (Excel, CSV or a text file with one name per line)", "xlsx;csv;tsv;txt", "Species list");
        if (path != null)
        {
            LoadPendingList(path);
        }
    }

    /// <summary>Reads the file and shows what was found before anything is added (rule H5: check before committing).</summary>
    public void LoadPendingList(string path)
    {
        try
        {
            _pendingRows = SpeciesIndex.ReadListFile(path);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            ShowMessage("The list could not be read", $"{Path.GetFileName(path)}: {ex.Message}", warning: true);
            return;
        }

        if (_pendingRows.Count == 0)
        {
            ShowMessage("No species names found", $"{Path.GetFileName(path)} has no names in its first column or in a column called Species or Name.", warning: true);
            return;
        }

        _pendingListSource = Path.GetFileName(path);
        PendingListName = Path.GetFileNameWithoutExtension(path);
        PendingListArea = ListAreas[0];
        PendingListCategoryIndex = 0;
        var withCategory = _pendingRows.Count(r => !string.IsNullOrWhiteSpace(r.Category));
        var found = SpeciesIndex.Shared is { IsReady: true } ix ? _pendingRows.Count(r => ix.Check(r.Name).Match is NameMatch.Accepted or NameMatch.Synonym) : -1;
        PendingListSummary = $"{_pendingRows.Count} names read" +
            (withCategory > 0 ? $", {withCategory} with an impact or category column (\"high\", \"medium\", \"watch\"...)" : "") +
            (found >= 0 ? $"; {found} are plant names in the GBIF list (animals and fungi are kept too)." : ".") +
            " Names without a category get the one chosen below.";
        IsAddingList = true;
    }

    [RelayCommand]
    private void SavePendingList()
    {
        if (SpeciesIndex.Shared is not { } ix || _pendingRows.Count == 0 || string.IsNullOrWhiteSpace(PendingListName))
        {
            return;
        }

        var list = ix.AddUserList(PendingListName, PendingListArea?.Code ?? "", _pendingRows, ListCategories[Math.Clamp(PendingListCategoryIndex, 0, ListCategories.Count - 1)], _pendingListSource);
        IsAddingList = false;
        _pendingRows = new();
        RefreshSpeciesLists();
        Figures.SpeciesReady();
        ShowInfo($"Added the list \"{list.Name}\"",
            $"{list.Entries.Count} species, {SpeciesIndex.RegionName(list.Region, PlaceIndex.Shared.CountryName)}. Studies show it at once; remove it in Settings, Species lists.");
    }

    [RelayCommand]
    private void CancelPendingList()
    {
        IsAddingList = false;
        _pendingRows = new();
    }

    private async Task RemoveSpeciesListAsync(SpeciesList list)
    {
        if (SpeciesIndex.Shared is not { } ix ||
            !await Ui.ConfirmAsync("Remove this species list?", $"\"{list.Name}\" ({list.Entries.Count} species) is removed from ROSA. The file you added it from is not touched.", "Remove the list"))
        {
            return;
        }

        ix.RemoveUserList(list);
        RefreshSpeciesLists();
        Figures.SpeciesReady();
        ShowInfo($"Removed the list \"{list.Name}\"", null);
    }
}
