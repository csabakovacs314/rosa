using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace PhotoLocator.Desktop.ViewModels;

/// <summary>
/// The card that appears over a map pin.
/// Hover: shown while the pointer is on the pin or on the card, hidden shortly after it leaves both.
/// Click: pinned, stays open until closed (x, Esc, a click on empty map) or another pin is clicked.
/// Meets WCAG 2.2 SC 1.4.13 (content on hover): hoverable, dismissible with Esc, persistent.
/// </summary>
public sealed partial class MapPopupViewModel : ObservableObject
{
    private IReadOnlyList<PhotoItemViewModel> _group = Array.Empty<PhotoItemViewModel>();
    private bool _pointerOnPin;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HintText))]
    private bool _isOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HintText), nameof(IsNotPinned))]
    private bool _isPinned;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PositionText), nameof(HasPhoto))]
    [NotifyCanExecuteChangedFor(nameof(NextCommand), nameof(PreviousCommand))]
    private int _index;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPhoto))]
    private PhotoItemViewModel? _photo;

    /// <summary>Where the card points to, in map (Web Mercator) coordinates. The view turns it into screen position.</summary>
    public double WorldX { get; private set; }
    public double WorldY { get; private set; }

    /// <summary>True when the group cannot be split by zooming in (all photos on the same spot).</summary>
    public bool SameSpot { get; private set; }

    public bool PointerOnCard { get; set; }

    public int Count => _group.Count;
    public bool IsGroup => _group.Count > 1;
    public bool HasPhoto => Photo != null;
    public bool IsNotPinned => !IsPinned;

    public string PositionText => IsGroup
        ? $"Photo {Index + 1} of {Count}{(SameSpot ? " at this spot" : " in this group")}"
        : "";

    public string HintText => IsPinned
        ? ""
        : IsGroup && !SameSpot ? "Click the group to zoom in" : "Click the pin to keep this open";

    /// <summary>Raised when the view should re-place the card (new anchor or new content size).</summary>
    public event EventHandler? AnchorChanged;

    /// <summary>The pointer is over a pin or group.</summary>
    public void Hover(IReadOnlyList<PhotoItemViewModel> photos, bool sameSpot, double worldX, double worldY)
    {
        _pointerOnPin = true;
        if (IsPinned || photos.Count == 0)
        {
            return; // a pinned card is not replaced by hovering other pins
        }

        if (IsOpen && SameIds(photos))
        {
            return;
        }

        Show(photos, sameSpot, worldX, worldY, 0);
    }

    /// <summary>The pointer left the pin. The view calls <see cref="HideIfUnused"/> after a short delay.</summary>
    public void PointerLeftPin() => _pointerOnPin = false;

    /// <summary>Hides an unpinned card that neither the pin nor the card is hovered any more.</summary>
    public void HideIfUnused()
    {
        if (!IsPinned && !_pointerOnPin && !PointerOnCard)
        {
            IsOpen = false;
        }
    }

    /// <summary>The pins were regrouped (zoom). An unpinned card may now describe a group that no longer exists: close it.</summary>
    public void GroupsChanged()
    {
        if (!IsPinned)
        {
            IsOpen = false;
        }
    }

    /// <summary>A click on a pin (or a same-spot group): keep the card open.</summary>
    public void Pin(IReadOnlyList<PhotoItemViewModel> photos, bool sameSpot, double worldX, double worldY, long? selectedId = null)
    {
        var start = selectedId is { } id ? Math.Max(0, photos.ToList().FindIndex(p => p.Id == id)) : 0;
        if (!(IsOpen && SameIds(photos)))
        {
            Show(photos, sameSpot, worldX, worldY, start);
        }

        IsPinned = true;
    }

    [RelayCommand]
    public void Close()
    {
        IsPinned = false;
        IsOpen = false;
        PointerOnCard = false;
    }

    private bool CanNext() => Index < Count - 1;

    private bool CanPrevious() => Index > 0;

    [RelayCommand(CanExecute = nameof(CanNext))]
    private void Next() => SetIndex(Index + 1);

    [RelayCommand(CanExecute = nameof(CanPrevious))]
    private void Previous() => SetIndex(Index - 1);

    private void Show(IReadOnlyList<PhotoItemViewModel> photos, bool sameSpot, double worldX, double worldY, int index)
    {
        _group = photos;
        SameSpot = sameSpot;
        WorldX = worldX;
        WorldY = worldY;
        SetIndex(Math.Clamp(index, 0, photos.Count - 1));
        OnPropertyChanged(nameof(Count));
        OnPropertyChanged(nameof(IsGroup));
        OnPropertyChanged(nameof(PositionText));
        OnPropertyChanged(nameof(HintText));
        IsOpen = true;
        AnchorChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SetIndex(int i)
    {
        Index = i;
        Photo = _group.Count > 0 ? _group[i] : null;
        // Index may not change (a new group opens at 0 again), so refresh the buttons every time
        NextCommand.NotifyCanExecuteChanged();
        PreviousCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(PositionText));
        AnchorChanged?.Invoke(this, EventArgs.Empty);
    }

    private bool SameIds(IReadOnlyList<PhotoItemViewModel> photos) =>
        photos.Count == _group.Count && photos.Select(p => p.Id).SequenceEqual(_group.Select(p => p.Id));
}
