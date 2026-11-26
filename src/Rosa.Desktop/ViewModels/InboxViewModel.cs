using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rosa.Core.Field;
using Rosa.Core.Figures;
using Rosa.Core.Models;

namespace Rosa.Desktop.ViewModels;

/// <summary>One visit in the field day inbox: when, where, its photos, and the species to record them as.</summary>
public sealed partial class VisitItem : ObservableObject
{
    private readonly InboxViewModel _owner;

    public VisitItem(InboxViewModel owner, Visit visit, IReadOnlyList<PhotoItemViewModel> photos)
    {
        _owner = owner;
        Visit = visit;
        Photos = photos;
        _species = visit.CommonSpecies ?? "";
    }

    public Visit Visit { get; }
    public IReadOnlyList<PhotoItemViewModel> Photos { get; }

    /// <summary>The first photos, as small pictures.</summary>
    public IReadOnlyList<PhotoItemViewModel> Thumbs => Photos.Take(8).ToList();

    public string MoreText => Photos.Count > 8 ? $"+{Photos.Count - 8}" : "";
    public bool HasMore => Photos.Count > 8;
    public string When => Visit.WhenText;
    public string Place => Visit.PlaceText.Length > 0 ? Visit.PlaceText : "No location yet";
    public int Located => Visit.WithLocation;
    public bool CanAdd => Located > 0;
    public bool NoneLocated => Located == 0;

    public string CountText
    {
        get
        {
            var n = Photos.Count == 1 ? "1 photo" : $"{Photos.Count} photos";
            return Located == Photos.Count ? n : Located == 0 ? $"{n}, none with a location" : $"{n}, {Located} with a location";
        }
    }

    /// <summary>The species for the photos that have none yet.</summary>
    [ObservableProperty]
    private string _species;

    /// <summary>"2 species named already: A, B. The name below is for the 3 photos without one."</summary>
    public string NamedText
    {
        get
        {
            var named = Photos.Where(p => p.HasSpecies).Select(p => p.Record.Species!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var without = Photos.Count(p => !p.HasSpecies);
            if (named.Count == 0)
            {
                return "";
            }

            var names = string.Join(", ", named.Take(3)) + (named.Count > 3 ? $" and {named.Count - 3} more" : "");
            return without == 0
                ? $"All named already: {names}."
                : $"Named already: {names}. The name below is for the {(without == 1 ? "photo" : $"{without} photos")} without one.";
        }
    }

    public bool HasNamedText => NamedText.Length > 0;
    public bool NeedsSpecies => Photos.Any(p => p.HasLocation && !p.HasSpecies);
    public string AddText => Located == 1 ? "Add 1 record" : $"Add {Located} records";
    public string AccessibleName => $"Visit {When}, {Place}, {CountText}";
    public string AddName => $"{AddText} from the visit of {When}";
    public string DismissName => $"Not records: the visit of {When}";
    public Func<string?, CancellationToken, Task<IEnumerable<object>>> SpeciesPopulator => _owner.SpeciesPopulator;

    [RelayCommand]
    private void Add() => _owner.Add(this);

    [RelayCommand]
    private void Dismiss() => _owner.Dismiss(this);

    [RelayCommand]
    private void Show() => _owner.Show(this);
}

/// <summary>
/// 0.14.0, the field day inbox: photos that are not records yet, sorted into visits (a pause of 45 minutes or a move
/// of 500 m starts a new one). Each visit becomes records of a study with one button, or is set aside.
/// </summary>
public sealed partial class InboxViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private List<long>? _lastDismissed;

    public InboxViewModel(MainViewModel main) => _main = main;

    [ObservableProperty]
    private bool _isOpen;

    public ObservableCollection<VisitItem> Visits { get; } = new();
    public ObservableCollection<Study> Studies { get; } = new();

    [ObservableProperty]
    private Study? _study;

    public bool IsEmpty => Visits.Count == 0;
    public bool HasVisits => Visits.Count > 0;

    /// <summary>"12 photos in 3 visits".</summary>
    public string Summary
    {
        get
        {
            var photos = Visits.Sum(v => v.Photos.Count);
            return Visits.Count == 0 ? "Nothing waiting" : $"{(photos == 1 ? "1 photo" : $"{photos} photos")} in {(Visits.Count == 1 ? "1 visit" : $"{Visits.Count} visits")}";
        }
    }

    internal Func<string?, CancellationToken, Task<IEnumerable<object>>> SpeciesPopulator => _main.Figures.SpeciesPopulator;

    /// <summary>The visits waiting, worked out from the library (also for the line on Home, without opening).</summary>
    public List<Visit> Waiting()
    {
        var repo = _main.Repository;
        var candidates = VisitGrouper.Candidates(_main.AllPhotos.Select(p => p.Record), repo.PhotoIdsInStudies(), repo.GetInboxDone());
        return VisitGrouper.Group(candidates);
    }

    public void Open()
    {
        Studies.Clear();
        _main.Repository.DefaultStudy();
        foreach (var s in _main.Repository.GetStudies())
        {
            Studies.Add(s);
        }

        Study = Studies.FirstOrDefault(s => s.Id == _main.Settings.FigureStudyId) ?? Studies.FirstOrDefault();
        Refresh();
        IsOpen = true;
    }

    public void Refresh()
    {
        var typed = Visits.ToDictionary(v => v.Photos[0].Id, v => v.Species);
        var byId = _main.AllPhotos.ToDictionary(p => p.Id);
        Visits.Clear();
        foreach (var v in Waiting())
        {
            var item = new VisitItem(this, v, v.Photos.Select(p => byId[p.Id]).ToList());
            if (typed.TryGetValue(item.Photos[0].Id, out var t) && t.Length > 0)
            {
                item.Species = t; // keep what was typed for a visit that is still here
            }

            Visits.Add(item);
        }

        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(HasVisits));
        OnPropertyChanged(nameof(Summary));
        DismissAllCommand.NotifyCanExecuteChanged();
    }

    /// <summary>The located photos of a visit become records of the chosen study; photos without a species get the one typed.</summary>
    internal void Add(VisitItem v)
    {
        if (Study is not { } study)
        {
            return;
        }

        var name = v.Species.Trim();
        if (v.NeedsSpecies && name.Length == 0)
        {
            _main.ShowMessage("Which species is it?", "Type the species for this visit first. Not sure: Show in the library, then Identify in the Species card asks Pl@ntNet.", warning: true);
            return;
        }

        var located = v.Photos.Where(p => p.HasLocation).ToList();
        var unnamed = located.Where(p => !p.HasSpecies).ToList();
        if (unnamed.Count > 0)
        {
            _main.SetSpecies(unnamed, name, SpeciesSource.You, null);
        }

        var figures = _main.Figures;
        if (figures.CurrentStudy?.Id != study.Id)
        {
            figures.ShowStudy(study.Id);
        }

        var added = figures.AddPhotos(located);
        var left = v.Photos.Count - located.Count;
        Refresh();
        _main.RefreshHome();
        _main.ShowMessage(added == 1 ? $"Added 1 record to \"{study.Name}\"." : $"Added {added} records to \"{study.Name}\".",
            left > 0 ? $"{left} without a location stay in the inbox: give them a place with Find locations, or by hand on the map." : "Open the study to see them on the map.",
            warning: added == 0, "Open the study", OpenStudyCommand);
    }

    internal void Dismiss(VisitItem v)
    {
        _lastDismissed = v.Photos.Select(p => p.Id).ToList();
        _main.Repository.SetInboxDone(_lastDismissed);
        Refresh();
        _main.RefreshHome();
        _main.ShowMessage(v.Photos.Count == 1 ? "1 photo set aside." : $"{v.Photos.Count} photos set aside.",
            "They stay in the library and can still be added to a study from there.", warning: false, "Undo", UndoDismissCommand);
    }

    [RelayCommand]
    private void UndoDismiss()
    {
        if (_lastDismissed is { } ids)
        {
            _main.Repository.SetInboxDone(ids, done: false);
            _lastDismissed = null;
            Refresh();
            _main.RefreshHome();
            _main.ShowMessage("Back in the inbox.", null, warning: false);
        }
    }

    [RelayCommand(CanExecute = nameof(HasVisits))]
    private async Task DismissAllAsync()
    {
        var n = Visits.Sum(v => v.Photos.Count);
        if (!await _main.Ui.ConfirmAsync("Set all of them aside?", $"The {n} photos stay in the library, they only leave this inbox. New photos will still show up here.", "Set aside"))
        {
            return;
        }

        _lastDismissed = Visits.SelectMany(v => v.Photos).Select(p => p.Id).ToList();
        _main.Repository.SetInboxDone(_lastDismissed);
        Refresh();
        _main.RefreshHome();
        _main.ShowMessage($"{n} photos set aside.", "They stay in the library.", warning: false, "Undo", UndoDismissCommand);
    }

    internal void Show(VisitItem v)
    {
        IsOpen = false;
        _main.ShowPhotosInLibrary(v.Photos);
    }

    [RelayCommand]
    private void OpenStudy()
    {
        if (Study is not { } s)
        {
            return;
        }

        IsOpen = false;
        _main.OpenStudy(s.Id);
    }

    [RelayCommand]
    private void Close() => IsOpen = false;
}
