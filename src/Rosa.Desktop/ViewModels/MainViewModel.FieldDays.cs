using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rosa.Core.Field;

namespace Rosa.Desktop.ViewModels;

/// <summary>
/// 0.15.0: field days (replacing the 0.14 inbox), reached from Home, the command palette and Add photos in Maps for
/// papers. Opening asks where the photos are; a saved field day opens again from the same dialog.
/// </summary>
public sealed partial class MainViewModel
{
    private FieldDaysViewModel? _fieldDays;

    public FieldDaysViewModel FieldDays => _fieldDays ??= new FieldDaysViewModel(this);

    /// <summary>The line on Home: photos waiting in the library, or the last field day.</summary>
    [ObservableProperty]
    private string _fieldDaysText = "";

    private void RefreshFieldDaysLine()
    {
        var inStudies = Repository.PhotoIdsInStudies();
        var waiting = VisitGrouper.Group(VisitGrouper.Candidates(AllPhotos.Select(p => p.Record), inStudies, new HashSet<long>()));
        var photos = waiting.Sum(v => v.Photos.Count);
        var last = Repository.GetFieldDays().FirstOrDefault();
        var parts = new List<string>();
        if (last != null)
        {
            parts.Add($"Last: {last.Name}");
        }

        if (photos > 0)
        {
            parts.Add($"{(photos == 1 ? "1 photo in the library is" : $"{N(photos)} photos in the library are")} not a record yet");
        }

        FieldDaysText = parts.Count > 0
            ? string.Join(" · ", parts)
            : "Copy the photos of a field day from Google Drive, a folder, a zip or an SD card, then name the plants with Pl@ntNet and your own records.";
    }

    [RelayCommand]
    private void OpenFieldDays() => FieldDays.Open();

    // ----- Settings, Field days -----

    /// <summary>Open the last field day straight away instead of asking where the photos are.</summary>
    public bool FieldOpenLast
    {
        get => Settings.FieldOpenLast;
        set
        {
            if (value != Settings.FieldOpenLast)
            {
                Settings.FieldOpenLast = value;
                Settings.Save();
                OnPropertyChanged();
            }
        }
    }

    /// <summary>Where field day copies are kept, as shown in Settings.</summary>
    public string FieldDaysFolderText => FieldDays.FieldDaysRoot;

    [RelayCommand]
    private async Task ChooseFieldDaysFolderAsync()
    {
        var folder = await Ui.PickFolderAsync("Folder for the copies of field day photos");
        if (folder != null)
        {
            Settings.FieldDaysFolder = folder;
            Settings.Save();
            OnPropertyChanged(nameof(FieldDaysFolderText));
            ShowInfo("New field days are copied there.", "Field days copied before stay where they are.");
        }
    }

    [RelayCommand]
    private void ShowFieldDaysFolder()
    {
        Directory.CreateDirectory(FieldDays.FieldDaysRoot);
        Ui.OpenFile(FieldDays.FieldDaysRoot);
    }

    /// <summary>The photos of a plant or field day, selected in the library (to look closer or place them).</summary>
    internal void ShowPhotosInLibrary(IReadOnlyList<PhotoItemViewModel> photos)
    {
        if (IsFiguresOpen)
        {
            CloseFigures();
        }

        SearchText = "";
        OpenFilter(LibraryFilter.All);
        SetSelection(photos, photos.FirstOrDefault());
        ShowInfo(photos.Count == 1 ? "1 photo of the field day is selected" : $"The {photos.Count} photos of the field day are selected",
            "Home > Field days brings you back.");
    }

    internal void OpenStudy(long id)
    {
        LeaveHome();
        OpenFigures();
        Figures.ShowStudy(id);
    }
}
