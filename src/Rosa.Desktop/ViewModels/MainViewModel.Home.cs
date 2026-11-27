using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rosa.Core.Models;

namespace Rosa.Desktop.ViewModels;

/// <summary>One step card of the Home page: from photos to a map.</summary>
public sealed class HomeStep
{
    public HomeStep(int number, string iconKey, string title, string state, string detail, string button, IRelayCommand command, bool done, bool primary)
    {
        Number = number;
        IconKey = iconKey;
        Title = title;
        State = state;
        Detail = detail;
        Button = button;
        Command = command;
        IsDone = done;
        IsPrimary = primary;
    }

    public int Number { get; }
    public string IconKey { get; }

    public Avalonia.Media.Geometry? Icon =>
        Avalonia.Application.Current != null &&
        Avalonia.Application.Current.TryGetResource(IconKey, null, out var g) ? g as Avalonia.Media.Geometry : null;
    public string Title { get; }

    /// <summary>What is left, in numbers: "567 need attention".</summary>
    public string State { get; }

    public string Detail { get; }
    public string Button { get; }
    public IRelayCommand Command { get; }

    /// <summary>Nothing left to do here (a check mark instead of the number; icon and text, not colour alone).</summary>
    public bool IsDone { get; }

    public bool IsNotDone => !IsDone;

    /// <summary>The first step with work left: its button is the accent one (one primary action per page).</summary>
    public bool IsPrimary { get; }

    public bool IsSecondary => !IsPrimary;
    public string NumberText => Number.ToString(CultureInfo.InvariantCulture);
    public string AccessibleName => $"Step {Number}, {Title}: {State}{(IsDone ? ", done" : "")}";
    public string ButtonName => $"{Button} ({Title})";
}

/// <summary>
/// 0.13.0: Home, the start page (layout B of the 24 Nov 2026 plan): the work as five steps with what is left in each,
/// and a card to go on with the last study. Opens at start; the Home button and Alt+Home bring it back from anywhere.
/// </summary>
public sealed partial class MainViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowLibraryContent), nameof(ShowEmptyState), nameof(ShowHome), nameof(ShowNavToggle))]
    private bool _isHomeOpen;

    /// <summary>Home is on screen: nothing else covers the main area.</summary>
    public bool ShowHome => IsHomeOpen && !IsFiguresOpen && !IsInspectorOpen;

    public ObservableCollection<HomeStep> HomeSteps { get; } = new();

    [ObservableProperty]
    private string _homeSubtitle = "";

    [ObservableProperty]
    private string? _continueTitle;

    [ObservableProperty]
    private string _continueDetail = "";

    public bool HasContinue => ContinueTitle != null;

    partial void OnContinueTitleChanged(string? value) => OnPropertyChanged(nameof(HasContinue));

    private long? _continueStudyId;

    /// <summary>The Settings checkbox: open on Home (on by default) or straight in the library.</summary>
    public bool StartOnHome
    {
        get => Settings.StartOnHome;
        set
        {
            if (value != Settings.StartOnHome)
            {
                Settings.StartOnHome = value;
                OnPropertyChanged();
            }
        }
    }

    partial void OnIsHomeOpenChanged(bool value)
    {
        if (value)
        {
            RefreshHome();
        }
    }

    /// <summary>Home from anywhere: closes Figures (saving), the inspector, the viewer and Settings.</summary>
    [RelayCommand]
    private void GoHome()
    {
        if (IsFiguresOpen)
        {
            CloseFigures();
        }

        if (IsViewerOpen)
        {
            CloseViewer();
        }

        IsInspectorOpen = false;
        IsSettingsOpen = false;
        IsNavOpen = false;
        MapPopup.Close();
        IsHomeOpen = true;
        RefreshHome();
    }

    /// <summary>Leaves Home for the library (any step that shows photos, the search, a view command).</summary>
    internal void LeaveHome() => IsHomeOpen = false;

    [RelayCommand]
    private void GoToLibrary()
    {
        LeaveHome();
        IsMapView = false;
    }

    /// <summary>Counts for the five steps. Cheap: everything is in memory, plus two small queries for the studies.</summary>
    public void RefreshHome()
    {
        var total = _all.Count;
        var attention = _all.Count(p => p.Record.NeedsAttention);
        // screenshots and graphics never have a location, so they are not counted as missing one
        var noLocation = _all.Count(p => !p.HasLocation && p.Record.Source != SourceKind.ScreenshotOrGraphic);
        var named = _all.Count(p => p.HasSpecies);
        var kinds = _all.Where(p => p.HasSpecies).Select(p => p.Record.Species!).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        var waiting = _all.Count(p => p.HasSuggestionWaiting);
        var studies = Repository.GetStudies();
        var withRecords = studies.Select(s => (Study: s, Records: Repository.GetRecords(s.Id).Count)).Where(x => x.Records > 0).ToList();

        var done = new[]
        {
            total > 0,
            total > 0 && attention == 0,
            total > 0 && noLocation == 0,
            named > 0 && waiting == 0,
            withRecords.Count > 0,
        };
        var primary = Array.IndexOf(done, false);
        if (primary < 0)
        {
            primary = 4; // everything done: making maps is what is left to do
        }

        HomeSteps.Clear();
        HomeSteps.Add(new HomeStep(1, "IconAdd", "Add photos",
            total == 0 ? "No photos yet" : $"{N(total)} in the library",
            "Photos or folders from this PC, or drop them on this window. Originals are never changed.",
            total == 0 ? "Add photos" : "Add more", AddPhotosCommand, done[0], primary == 0));
        HomeSteps.Add(new HomeStep(2, "IconShield", "Check them",
            total == 0 ? "Nothing to check yet" : attention == 0 ? "Nothing needs attention" : $"{N(attention)} need attention",
            "Signs of editing, missing camera data, messenger copies and screenshots.",
            attention > 0 ? $"Review {N(attention)}" : "Open the library",
            attention > 0 ? new RelayCommand(() => OpenFilter(LibraryFilter.NeedsAttention)) : GoToLibraryCommand, done[1], primary == 1));
        HomeSteps.Add(new HomeStep(3, "IconPlace", "Find locations",
            total == 0 ? "Nothing to place yet" : noLocation == 0 ? "Every photo has a location" : $"{N(noLocation)} without a location",
            "From a phone timeline, a GPX track, nearby photos, or by hand on the map.",
            noLocation > 0 ? "Find locations" : "Show the map",
            noLocation > 0 ? new RelayCommand(() => { LeaveHome(); OpenMatch(); }) : new RelayCommand(() => { LeaveHome(); ShowMap(); }),
            done[2], primary == 2));
        HomeSteps.Add(new HomeStep(4, "IconLeaf", "Name the species",
            waiting > 0 ? $"{N(waiting)} Pl@ntNet suggestions to review"
                : named == 0 ? "No species named yet"
                : $"{N(named)} photos of {N(kinds)} species",
            "Type a name from the plant list or ask Pl@ntNet. Invasive lists are shown for the place.",
            waiting > 0 ? "Review suggestions" : "Name species",
            new RelayCommand(() => NameSpecies(waiting > 0)), done[3], primary == 3));
        HomeSteps.Add(new HomeStep(5, "IconMap", "Map and export",
            withRecords.Count == 0 ? "No maps yet" : withRecords.Count == 1 ? "1 study with records" : $"{N(withRecords.Count)} studies with records",
            "A figure for a paper, an Excel table, Darwin Core or a PDF report.",
            "Make a map", new RelayCommand(() => { LeaveHome(); OpenFigures(); }), done[4], primary == 4));

        HomeSubtitle = total == 0
            ? "Start with step 1. Every step can be opened at any time; the numbers show what is still to do."
            : "Every step can be opened at any time. The numbers show what is still to do.";

        RefreshFieldDaysLine();

        // go on with the study last opened in Figures, if it has records
        var last = withRecords.FirstOrDefault(x => x.Study.Id == Settings.FigureStudyId);
        if (last.Study == null && withRecords.Count > 0)
        {
            last = withRecords[^1];
        }

        if (last.Study is { } s)
        {
            var figures = Repository.GetFigures(s.Id).Count;
            var species = Repository.GetRecords(s.Id).Select(r => r.Group).Distinct(StringComparer.OrdinalIgnoreCase).Take(3).ToList();
            _continueStudyId = s.Id;
            ContinueTitle = $"Continue: {s.Name}";
            ContinueDetail = $"Study with {Plural(last.Records, "record")}, {Plural(figures, "figure")}" +
                             (species.Count > 0 ? " · " + string.Join(", ", species) : "");
        }
        else
        {
            _continueStudyId = null;
            ContinueTitle = null;
            ContinueDetail = "";
        }
    }

    private static string N(int n) => n.ToString("N0", CultureInfo.InvariantCulture);

    private static string Plural(int n, string word) => n == 1 ? $"1 {word}" : $"{N(n)} {word}s";

    [RelayCommand]
    private void ContinueStudy()
    {
        if (_continueStudyId is not { } id)
        {
            return;
        }

        LeaveHome();
        OpenFigures();
        Figures.ShowStudy(id);
    }

    private void OpenFilter(LibraryFilter filter)
    {
        LeaveHome();
        var nav = NavItems.Concat(SpeciesNav).FirstOrDefault(n => n.Filter == filter);
        if (nav != null)
        {
            SelectedNav = nav;
        }

        IsMapView = false;
    }

    /// <summary>Step 4: the suggestions waiting for a choice, or the photos without a species, with a hint where to type.</summary>
    private void NameSpecies(bool suggestions)
    {
        if (suggestions)
        {
            OpenFilter(LibraryFilter.SpeciesWaiting);
            ShowInfo("Photos with a Pl@ntNet suggestion", "Select a photo and press Use on the right suggestion in its Species card.");
            return;
        }

        if (SpeciesNav.Any(n => n.Filter == LibraryFilter.NoSpecies))
        {
            OpenFilter(LibraryFilter.NoSpecies);
        }
        else
        {
            GoToLibrary();
        }

        ShowInfo("Name the species", "Select a photo, then type the name in its Species card (3 letters search the plant list) or press Identify. Several photos: select them and use Species for all.");
    }
}
