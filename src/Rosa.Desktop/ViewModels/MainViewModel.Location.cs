using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rosa.Core.Import;
using Rosa.Core.Models;
using Rosa.Core.Places;

namespace Rosa.Desktop.ViewModels;

/// <summary>Placing photos by hand, location history matches, map layers and the day route.</summary>
public sealed partial class MainViewModel
{
    private List<PhotoItemViewModel> _placing = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMapMissing))]
    private bool _isPlacing;

    [ObservableProperty]
    private string _placingText = "";

    /// <summary>"Place on map": the next click on the map sets where the selected photos were taken.</summary>
    [RelayCommand]
    private void PlaceOnMap()
    {
        var targets = Targets.ToList();
        if (targets.Count == 0)
        {
            return;
        }

        _placing = targets;
        PlacingText = targets.Count == 1
            ? $"Click the map where {targets[0].FileName} was taken. Zoom in first for a precise spot. Esc cancels."
            : $"Click the map where these {targets.Count} photos were taken. Zoom in first for a precise spot. Esc cancels.";
        var alreadyThere = targets.FirstOrDefault(p => p.HasLocation);
        IsMapView = true;
        IsPlacing = true;
        MapPopup.Close();
        if (alreadyThere != null)
        {
            Ui.ShowOnMap(alreadyThere.Id);
        }
    }

    [RelayCommand]
    private void CancelPlacing()
    {
        IsPlacing = false;
        _placing.Clear();
    }

    /// <summary>The map was clicked while placing.</summary>
    public void PlaceAt(double latitude, double longitude)
    {
        if (!IsPlacing || _placing.Count == 0)
        {
            return;
        }

        var targets = _placing.ToList();
        IsPlacing = false;
        _placing.Clear();
        SetLocations(targets.Select(p => (p, (double?)latitude, (double?)longitude)).ToList(), LocationSource.Manual,
            targets.Count == 1 ? $"place {targets[0].FileName}" : $"place {targets.Count} photos");
        var place = targets[0].Record.Place;
        ShowMessage(targets.Count == 1 ? $"Placed {targets[0].FileName}{(place != null ? $" in {place}" : "")}." : $"Placed {targets.Count} photos{(place != null ? $" in {place}" : "")}.",
            "Saved as placed by hand, so exports and reports show it was not recorded by the camera. Undo with Ctrl+Z.",
            warning: false, "Undo", UndoCommand);
    }

    /// <summary>Only positions set in this app can be cleared; what the camera recorded stays.</summary>
    [RelayCommand]
    private void ClearLocation()
    {
        var targets = Targets.Where(p => p.CanClearLocation).ToList();
        if (targets.Count == 0)
        {
            return;
        }

        SetLocations(targets.Select(p => (p, (double?)null, (double?)null)).ToList(), LocationSource.None,
            targets.Count == 1 ? $"clear the location of {targets[0].FileName}" : $"clear {targets.Count} locations");
        ShowMessage(targets.Count == 1 ? $"Cleared the location of {targets[0].FileName}." : $"Cleared {targets.Count} locations.",
            null, warning: false, "Undo", UndoCommand);
    }

    /// <summary>Writes new positions (with place names) and keeps the old ones for undo.</summary>
    internal void SetLocations(IReadOnlyList<(PhotoItemViewModel Photo, double? Lat, double? Lon)> changes, LocationSource source, string undoText,
        double? accuracyM = null)
    {
        var before = changes.Select(c => (c.Photo, c.Photo.Record.Latitude, c.Photo.Record.Longitude, c.Photo.Record.LocationSource,
            c.Photo.Record.Place, c.Photo.Record.CountryCode, c.Photo.Record.AccuracyM)).ToList();
        foreach (var (p, lat, lon) in changes)
        {
            Apply(p, lat, lon, lat == null ? LocationSource.None : source, null, null, lat == null ? null : accuracyM, computePlace: true);
        }

        AfterLocationChange();
        PushUndo(undoText, () =>
        {
            foreach (var b in before)
            {
                Apply(b.Photo, b.Latitude, b.Longitude, b.LocationSource, b.Place, b.CountryCode, b.AccuracyM, computePlace: false);
            }

            AfterLocationChange();
        });
    }

    private void Apply(PhotoItemViewModel p, double? lat, double? lon, LocationSource source, string? place, string? cc, double? acc, bool computePlace)
    {
        var r = p.Record;
        r.Latitude = lat;
        r.Longitude = lon;
        r.LocationSource = lat == null ? LocationSource.None : source;
        r.AccuracyM = acc;
        if (lat == null)
        {
            r.AltitudeM = null;
            r.DirectionDeg = null;
        }

        if (computePlace)
        {
            ImportService.SetPlace(r);
        }
        else
        {
            r.Place = place;
            r.CountryCode = cc;
        }

        Repository.UpdateLocation(r.Id, r.Latitude, r.Longitude, r.LocationSource, r.Place, r.CountryCode, r.AccuracyM);
        p.LocationChanged();
    }

    private void AfterLocationChange()
    {
        var keep = Targets.ToList();
        var current = SelectedPhoto;
        ApplyFilter();
        if (current != null && Photos.Contains(current))
        {
            SetSelection(keep.Where(Photos.Contains), current);
        }

        OnPropertyChanged(nameof(SelectionHasNoLocation));
        OnPropertyChanged(nameof(SelectionCanClearLocation));
    }

    // ----- Location history -----

    /// <summary>Photos the match dialog looks for: the selected ones without a location, else all in the list without one.</summary>
    internal List<PhotoItemViewModel> MatchCandidates()
    {
        var pool = SelectedItems.Count > 1 ? SelectedItems.ToList() : Photos.ToList();
        var list = pool.Where(p => !p.HasLocation && p.Taken != null).ToList();
        if (list.Count == 0 && SelectedItems.Count <= 1)
        {
            list = _all.Where(p => !p.HasLocation && p.Taken != null).ToList();
        }

        return list;
    }

    [RelayCommand]
    private void OpenMatch()
    {
        LeaveHome();
        Match.Open(MatchCandidates(), _all.Where(p => p.HasLocation).ToList());
        IsMapView = true; // the track and the proposed positions are drawn on the map beside the panel
    }

    internal void ApplyMatches(IReadOnlyList<(PhotoItemViewModel Photo, double Lat, double Lon)> chosen, LocationSource source)
    {
        if (chosen.Count == 0)
        {
            return;
        }

        SetLocations(chosen.Select(c => (c.Photo, (double?)c.Lat, (double?)c.Lon)).ToList(), source, $"add {chosen.Count} locations");
        ShowMessage(chosen.Count == 1 ? "Added a location to 1 photo." : $"Added locations to {chosen.Count} photos.",
            source == LocationSource.NearbyPhoto
                ? "Taken from photos shot at about the same time. Exports and reports show where each position came from."
                : "Taken from your location history. Exports and reports show where each position came from.",
            warning: false, "Undo", UndoCommand);
    }

    // ----- Map layers and route -----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AttributionText), nameof(IsStreetLayer), nameof(IsTerrainLayer), nameof(IsSatelliteLayer))]
    private string _mapLayer;

    public bool IsStreetLayer => MapLayer == "Street";
    public bool IsTerrainLayer => MapLayer == "Terrain";
    public bool IsSatelliteLayer => MapLayer == "Satellite";

    partial void OnMapLayerChanged(string value) => Settings.MapLayer = value;

    [RelayCommand]
    private void SetMapLayer(string layer) => MapLayer = layer is "Terrain" or "Satellite" ? layer : "Street";

    public string AttributionText => MapLayer switch
    {
        "Terrain" => "© OpenStreetMap contributors, SRTM · © OpenTopoMap (CC BY-SA)",
        "Satellite" => "Sentinel-2 cloudless 2020 by EOX (Copernicus data)",
        _ => Map.MapController.MapTilerKey is { Length: > 0 } ? "© MapTiler © OpenStreetMap contributors" : "© OpenStreetMap contributors",
    };

    public string AttributionUrl => MapLayer switch
    {
        "Terrain" => "https://opentopomap.org/about",
        "Satellite" => "https://s2maps.eu",
        _ => Map.MapController.MapTilerKey is { Length: > 0 } ? "https://www.maptiler.com/copyright/" : "https://www.openstreetmap.org/copyright",
    };

    /// <summary>Lines from photo to photo in the order they were taken, one line per day.</summary>
    [ObservableProperty]
    private bool _showRoute;

    partial void OnShowRouteChanged(bool value) => Settings.ShowRoute = value;

    /// <summary>Located photos with a time, grouped by day and ordered by time (days with at least two photos).</summary>
    public List<List<PhotoItemViewModel>> RouteDays() =>
        Photos.Where(p => p.HasLocation && p.Taken != null)
            .GroupBy(p => p.Taken!.Value.Date)
            .OrderBy(g => g.Key)
            .Select(g => g.OrderBy(p => p.Taken).ToList())
            .Where(d => d.Count >= 2)
            .ToList();

    public static string PlaceNameFor(double lat, double lon) =>
        PlaceIndex.Shared.Nearest(lat, lon)?.Display ?? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{lat:0.0000}, {lon:0.0000}");
}
