using Rosa.Core.Field;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Rosa.Desktop.ViewModels;

/// <summary>
/// 0.16.1: the Identify window. A window of its own (about 90 % of the screen, size remembered) on the same plant as
/// the field day screen: the photos large, Pl@ntNet's suggestions with bigger reference pictures, a reference
/// picture next to your photo to compare, what is known about each name, and the same decisions and keys.
/// J and K move through the plants in the window; the field day screen follows.
/// </summary>
public sealed partial class FieldDayViewModel
{
    /// <summary>The Identify window is open (the view opens and closes the window when this changes).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IdentifyTitle))]
    private bool _identifyOpen;

    /// <summary>The reference picture shown next to your photo, or none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsComparing), nameof(CompareTitle))]
    private RefPicture? _comparePicture;

    public bool IsComparing => ComparePicture != null;

    /// <summary>Where the window remembers its size and place.</summary>
    public AppSettings AppSettings => _main.Settings;
    public string CompareTitle => ComparePicture is { } c ? $"Pl@ntNet reference: {c.Caption}" : "";

    public string IdentifyTitle => Selected is { } p
        ? $"Identify plant {p.Index} of {Plants.Count}"
        : "Identify";

    public string IdentifySubText => Selected is { } p
        ? string.Join(" · ", new[] { p.StopText, p.Photos.Count == 1 ? "1 photo" : $"{p.Photos.Count} photos", p.Centre == null ? "no location" : null }
            .Where(x => !string.IsNullOrEmpty(x)))
        : "";

    /// <summary>Why the lists that need a place are empty, shown in the window.</summary>
    public string IdentifyPlaceNote => Selected is { Centre: null }
        ? "This plant has no location, so the lists of the place (invasive status, seen here before, recorded nearby) are not shown."
        : "";

    public bool HasIdentifyPlaceNote => IdentifyPlaceNote.Length > 0;

    [RelayCommand(CanExecute = nameof(HasSelected))]
    private void OpenIdentify()
    {
        ComparePicture = null;
        IdentifyOpen = true;
        foreach (var s in Suggestions.Take(5))
        {
            Track(LoadLargeAsync(s));
        }
    }

    [RelayCommand]
    private void CloseIdentify()
    {
        ComparePicture = null;
        IdentifyOpen = false;
    }

    [RelayCommand]
    private void Compare(RefPicture? picture) => ComparePicture = picture == ComparePicture ? null : picture;

    [RelayCommand]
    private void CloseCompare() => ComparePicture = null;

    /// <summary>Called when the plant changes: the window's title and notes follow, a comparison ends.</summary>
    private void IdentifyPlantChanged()
    {
        ComparePicture = null;
        OnPropertyChanged(nameof(IdentifyTitle));
        OnPropertyChanged(nameof(IdentifySubText));
        OnPropertyChanged(nameof(IdentifyPlaceNote));
        OnPropertyChanged(nameof(HasIdentifyPlaceNote));
    }

    /// <summary>Marks each suggestion that one of your own records near this plant already has.</summary>
    private void MarkSeen()
    {
        if (Selected is not { Centre: { } c } plant || Suggestions.Count == 0)
        {
            return;
        }

        var own = plant.Photos.Select(p => p.Photo.Id).ToHashSet();
        var known = _known.Where(k => k.PhotoId is not { } id || !own.Contains(id)).Select(k => (k.Species, k.Lat, k.Lon));
        var seen = FieldHelp.SeenHere(known, c.Lat, c.Lon)
            .GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        foreach (var s in Suggestions)
        {
            if (!seen.TryGetValue(s.Name, out var x))
            {
                s.SeenText = "";
                continue;
            }

            var records = x.Records == 1 ? "1 of your records" : $"{x.Records} of your records";
            s.SeenText = x.NearestM < 10 ? $"Seen here before: {records}, at this spot" : $"Seen here before: {records}, {x.DistanceText}";
        }
    }

    /// <summary>Up to six reference pictures at a size to compare with (Pl@ntNet's medium size).</summary>
    private async Task LoadLargeAsync(HelpSuggestion item)
    {
        if (NoPictures || item.LargeAsked)
        {
            return;
        }

        item.LargeAsked = true;
        var organs = Organs.GroupBy(o => o.Value).ToDictionary(g => g.Key, g => g.First().Label);
        foreach (var im in item.Suggestion.Images.Take(6))
        {
            try
            {
                var bytes = await PictureHttp.GetByteArrayAsync(im.Medium ?? im.Small).ConfigureAwait(false);
                await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() =>
                {
                    using var ms = new MemoryStream(bytes);
                    var organ = im.Organ is { } o && organs.TryGetValue(o, out var label) ? label : im.Organ;
                    item.Large.Add(new RefPicture(Bitmap.DecodeToWidth(ms, 520), item.Name, organ, im.Credit));
                    item.LargeChanged();
                });
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or ArgumentException or InvalidOperationException)
            {
                return; // offline: the names are enough
            }
        }
    }

    /// <summary>For tests: a reference picture without the internet.</summary>
    public static void AddLargeForTest(HelpSuggestion item, Bitmap image, string organ)
    {
        item.LargeAsked = true;
        item.Large.Add(new RefPicture(image, item.Name, organ, "test"));
        item.LargeChanged();
    }
}
