using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Rosa.Desktop.ViewModels;

/// <summary>0.14.0: the field day inbox, reached from Home, the command palette and Add photos in Maps for papers.</summary>
public sealed partial class MainViewModel
{
    private InboxViewModel? _inbox;

    public InboxViewModel Inbox => _inbox ??= new InboxViewModel(this);

    /// <summary>"12 new photos in 3 visits" for the line on Home; empty when nothing waits.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasInbox))]
    private string _inboxText = "";

    public bool HasInbox => InboxText.Length > 0;

    private void RefreshInboxLine()
    {
        var visits = Inbox.Waiting();
        var photos = visits.Sum(v => v.Photos.Count);
        InboxText = visits.Count == 0 ? "" :
            $"{(photos == 1 ? "1 photo is" : $"{N(photos)} photos are")} not a record yet, from {(visits.Count == 1 ? "1 visit" : $"{N(visits.Count)} visits")} · latest: {visits[0].WhenText}";
    }

    [RelayCommand]
    private void OpenInbox() => Inbox.Open();

    /// <summary>The photos of a visit, selected in the library (to identify them or look closer).</summary>
    internal void ShowPhotosInLibrary(IReadOnlyList<PhotoItemViewModel> photos)
    {
        if (IsFiguresOpen)
        {
            CloseFigures();
        }

        SearchText = "";
        OpenFilter(LibraryFilter.All);
        SetSelection(photos, photos.FirstOrDefault());
        ShowInfo(photos.Count == 1 ? "1 photo of the visit is selected" : $"The {photos.Count} photos of the visit are selected",
            "Identify in the Species card asks Pl@ntNet. Home > Field day inbox brings you back.");
    }

    internal void OpenStudy(long id)
    {
        LeaveHome();
        OpenFigures();
        Figures.ShowStudy(id);
    }
}
