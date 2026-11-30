using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rosa.Core.Location;
using Rosa.Core.Models;

namespace Rosa.Desktop.ViewModels;

public sealed partial class ProposalItem : ObservableObject
{
    public ProposalItem(PhotoItemViewModel photo, LocationProposal p, string place, string source)
    {
        Photo = photo;
        Proposal = p;
        PlaceText = place;
        SourceText = source;
        _isChosen = p.ConfidencePercent >= 55;
    }

    public PhotoItemViewModel Photo { get; }
    public LocationProposal Proposal { get; }
    public string FileName => Photo.FileName;
    public string TimeText => Photo.TakenText;
    public string PlaceText { get; }
    public string SourceText { get; }
    public string GapText => Proposal.Gap < TimeSpan.FromMinutes(1) ? "same minute" : $"{Proposal.Gap.TotalMinutes:0} min apart";
    public string ConfidenceText => $"{Proposal.ConfidencePercent} %";
    public string AccessibleName => $"{FileName}, {TimeText}, {PlaceText}, {GapText}, confidence {ConfidenceText}";

    [ObservableProperty]
    private bool _isChosen;
}

public sealed record ToleranceOption(string Text, TimeSpan Value);

public sealed record ZoneOption(string Text, TimeZoneInfo Zone);

/// <summary>
/// "Add locations from a location history": a GPX file, a Google Takeout or phone Timeline export,
/// or the photos in the library that already have a location (same time, same place).
/// </summary>
public sealed partial class MatchViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private List<PhotoItemViewModel> _candidates = new();
    private List<PhotoItemViewModel> _located = new();
    private IReadOnlyList<TrackPoint> _track = Array.Empty<TrackPoint>();
    private Dictionary<DateTime, PhotoItemViewModel> _trackPhotos = new();

    public MatchViewModel(MainViewModel main)
    {
        _main = main;
        Tolerances = new[]
        {
            new ToleranceOption("5 minutes", TimeSpan.FromMinutes(5)),
            new ToleranceOption("15 minutes", TimeSpan.FromMinutes(15)),
            new ToleranceOption("30 minutes", TimeSpan.FromMinutes(30)),
            new ToleranceOption("1 hour", TimeSpan.FromHours(1)),
            new ToleranceOption("3 hours", TimeSpan.FromHours(3)),
        };
        _selectedTolerance = Tolerances[2];
        Zones = TimeZoneInfo.GetSystemTimeZones().Select(z => new ZoneOption(z.DisplayName, z)).ToList();
        _selectedZone = Zones.FirstOrDefault(z => z.Zone.Id == TimeZoneInfo.Local.Id) ?? new ZoneOption(TimeZoneInfo.Local.DisplayName, TimeZoneInfo.Local);
        if (!Zones.Contains(_selectedZone))
        {
            Zones.Insert(0, _selectedZone);
        }
    }

    public IReadOnlyList<ToleranceOption> Tolerances { get; }
    public List<ZoneOption> Zones { get; }
    public ObservableCollection<ProposalItem> Proposals { get; } = new();

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSource))]
    private string? _sourceText;

    [ObservableProperty]
    private string? _errorText;

    [ObservableProperty]
    private ToleranceOption _selectedTolerance;

    [ObservableProperty]
    private ZoneOption _selectedZone;

    /// <summary>True when the positions come from other photos in the library.</summary>
    [ObservableProperty]
    private bool _fromLibrary;

    public bool HasSource => SourceText != null;
    public string CandidatesText => _candidates.Count == 1
        ? "1 photo without a location has a capture time to match."
        : $"{_candidates.Count} photos without a location have a capture time to match.";

    public int ChosenCount => Proposals.Count(p => p.IsChosen);
    public bool HasProposals => Proposals.Count > 0;
    public bool HasNoProposals => HasSource && Proposals.Count == 0 && ErrorText == null && !IsBusy;
    public string ApplyText => ChosenCount == 1 ? "Add 1 location" : $"Add {ChosenCount} locations";
    public string ResultText => Proposals.Count == 0 ? "" :
        $"Found a position for {Proposals.Count} of {_candidates.Count} photos. Positions with a confidence below 55 % are not ticked.";

    public void Open(List<PhotoItemViewModel> candidates, List<PhotoItemViewModel> located)
    {
        _candidates = candidates;
        _located = located;
        _track = Array.Empty<TrackPoint>();
        Proposals.Clear();
        ClockOffsetMinutes = 0;
        SourceText = null;
        ErrorText = null;
        FromLibrary = false;
        IsOpen = true;
        Changed();
    }

    [RelayCommand]
    private async Task ChooseFileAsync()
    {
        var path = await _main.Ui.PickLocationHistoryAsync();
        if (path != null)
        {
            await LoadFileAsync(path);
        }
    }

    public async Task LoadFileAsync(string path)
    {
        IsBusy = true;
        ErrorText = null;
        try
        {
            var file = await Task.Run(() => LocationHistory.Read(path));
            FromLibrary = false;
            _track = file.Points;
            _trackPhotos = new();
            var inv = CultureInfo.InvariantCulture;
            SourceText = file.Points.Count == 0
                ? $"{Path.GetFileName(path)}: no positions with a time."
                : $"{Path.GetFileName(path)}: {file.Format}, {file.Points.Count:N0} positions from {file.First!.Value.ToLocalTime().ToString("dd MMM yyyy", Rosa.Core.Text.L.UiCulture)} to {file.Last!.Value.ToLocalTime().ToString("dd MMM yyyy", Rosa.Core.Text.L.UiCulture)}.";
            Recompute();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or System.Text.Json.JsonException or System.Xml.XmlException)
        {
            SourceText = Path.GetFileName(path);
            ErrorText = ex is FormatException ? ex.Message : $"The file could not be read: {ex.Message}";
            Proposals.Clear();
        }
        finally
        {
            IsBusy = false;
            Changed();
        }
    }

    [RelayCommand]
    private void UseLibrary()
    {
        FromLibrary = true;
        ErrorText = null;
        var points = new List<TrackPoint>();
        _trackPhotos = new();
        foreach (var p in _located)
        {
            if (p.Taken is not { } local)
            {
                continue;
            }

            var utc = p.Record.TakenUtc ?? TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), SelectedZone.Zone);
            points.Add(new TrackPoint(utc, p.Record.Latitude!.Value, p.Record.Longitude!.Value));
            _trackPhotos.TryAdd(utc, p);
        }

        points.Sort((a, b) => a.Utc.CompareTo(b.Utc));
        _track = points;
        SourceText = $"Photos in this library with a location: {points.Count}.";
        Recompute();
        Changed();
    }

    partial void OnSelectedToleranceChanged(ToleranceOption value) => Recompute();

    partial void OnSelectedZoneChanged(ZoneOption value)
    {
        if (FromLibrary)
        {
            UseLibrary();
        }
        else
        {
            Recompute();
        }
    }

    private void Recompute()
    {
        foreach (var p in Proposals)
        {
            p.PropertyChanged -= OnProposalChanged;
        }

        Proposals.Clear();
        if (_track.Count > 0 && _candidates.Count > 0)
        {
            var byId = _candidates.ToDictionary(c => c.Id);
            foreach (var m in LocationMatcher.Match(_candidates.Select(c => c.Record), _track, SelectedTolerance.Value, SelectedZone.Zone,
                         TimeSpan.FromMinutes(ClockOffsetMinutes)))
            {
                var source = "Location history";
                if (FromLibrary)
                {
                    var nearest = _trackPhotos.OrderBy(t => Math.Abs((t.Key - m.PhotoUtc).Ticks)).First().Value;
                    source = $"Like {nearest.FileName}";
                }

                var item = new ProposalItem(byId[m.PhotoId], m, MainViewModel.PlaceNameFor(m.Latitude, m.Longitude), source);
                item.PropertyChanged += OnProposalChanged;
                Proposals.Add(item);
            }
        }

        Changed();
        PreviewChanged?.Invoke();
    }

    // ----- 0.8: the track on the map and the camera clock (ideas from GottenGeography and GpsPrune) -----

    /// <summary>How far the camera clock was ahead (+) or behind (-), in minutes. Moves every photo along the track.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ClockOffsetText))]
    private double _clockOffsetMinutes;

    partial void OnClockOffsetMinutesChanged(double value) => Recompute();

    public string ClockOffsetText
    {
        get
        {
            var m = (int)Math.Round(ClockOffsetMinutes);
            if (m == 0)
            {
                return "The camera clock was right";
            }

            var t = TimeSpan.FromMinutes(Math.Abs(m));
            var text = t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes} min" : $"{t.Minutes} min";
            return m > 0 ? $"The camera clock was {text} ahead" : $"The camera clock was {text} behind";
        }
    }

    [RelayCommand]
    private void ShiftClock(string minutes) =>
        ClockOffsetMinutes = Math.Clamp(ClockOffsetMinutes + double.Parse(minutes, System.Globalization.CultureInfo.InvariantCulture), -1440, 1440);

    /// <summary>The loaded track, thinned out for drawing (at most 5,000 points).</summary>
    public IReadOnlyList<TrackPoint> TrackForMap
    {
        get
        {
            if (_track.Count <= 5000)
            {
                return _track;
            }

            var step = _track.Count / 5000.0;
            return Enumerable.Range(0, 5000).Select(i => _track[(int)(i * step)]).ToList();
        }
    }

    /// <summary>Raised when the track or the proposals change, so the map can draw them.</summary>
    public event Action? PreviewChanged;

    partial void OnIsOpenChanged(bool value) => PreviewChanged?.Invoke();

    private void OnProposalChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => Changed();

    private void Changed()
    {
        foreach (var n in new[] { nameof(ChosenCount), nameof(HasProposals), nameof(HasNoProposals), nameof(ApplyText), nameof(ResultText), nameof(CandidatesText) })
        {
            OnPropertyChanged(n);
        }

        ApplyCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void ChooseAll()
    {
        foreach (var p in Proposals)
        {
            p.IsChosen = true;
        }
    }

    [RelayCommand]
    private void ChooseNone()
    {
        foreach (var p in Proposals)
        {
            p.IsChosen = false;
        }
    }

    private bool CanApply() => ChosenCount > 0;

    [RelayCommand(CanExecute = nameof(CanApply))]
    private void Apply()
    {
        var chosen = Proposals.Where(p => p.IsChosen).Select(p => (p.Photo, p.Proposal.Latitude, p.Proposal.Longitude)).ToList();
        IsOpen = false;
        _main.ApplyMatches(chosen, FromLibrary ? LocationSource.NearbyPhoto : LocationSource.Gpx);
    }

    [RelayCommand]
    private void Cancel() => IsOpen = false;
}
