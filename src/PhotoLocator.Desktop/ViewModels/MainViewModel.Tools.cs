using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhotoLocator.Core.Similar;
using PhotoLocator.Desktop.Services;

namespace PhotoLocator.Desktop.ViewModels;

public sealed partial class SimilarItem : ObservableObject
{
    private readonly Action<SimilarItem> _chosen;

    public SimilarItem(PhotoItemViewModel photo, int percent, Action<SimilarItem> chosen)
    {
        Photo = photo;
        Percent = percent;
        _chosen = chosen;
    }

    /// <summary>Shown beside the current photo in the inspector.</summary>
    [ObservableProperty]
    private bool _isCompared;

    partial void OnIsComparedChanged(bool value)
    {
        if (value)
        {
            _chosen(this);
        }
    }

    public PhotoItemViewModel Photo { get; }
    public int Percent { get; }
    public string PercentText => $"{Percent} % alike";
    public string AccessibleName => $"{Photo.FileName}, {PercentText}, {Photo.VerdictText}";
}

/// <summary>Similar files, privacy copies and PDF reports.</summary>
public sealed partial class MainViewModel
{
    public ObservableCollection<SimilarItem> SimilarPhotos { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCompare))]
    private SimilarItem? _compareWith;

    public bool HasCompare => CompareWith != null;

    partial void OnCompareWithChanged(SimilarItem? value)
    {
        foreach (var s in SimilarPhotos)
        {
            s.IsCompared = s == value;
        }
    }

    public string SimilarTabText => SimilarPhotos.Count == 0 ? "Similar files" : $"Similar files ({SimilarPhotos.Count})";

    private void UpdateSimilar()
    {
        SimilarPhotos.Clear();
        if (SelectedPhoto is { } p)
        {
            var byId = _all.ToDictionary(x => x.Id);
            foreach (var s in Similarity.FindFor(p.Record, _all.Select(x => x.Record)))
            {
                if (byId.TryGetValue(s.Photo.Id, out var item))
                {
                    SimilarPhotos.Add(new SimilarItem(item, s.Percent, chosen => CompareWith = chosen));
                }
            }
        }

        CompareWith = SimilarPhotos.FirstOrDefault();
        OnPropertyChanged(nameof(SimilarTabText));
        if (InspectorShowsSimilar && SimilarPhotos.Count == 0)
        {
            InspectorMode = "photo";
        }
    }

    [RelayCommand]
    private void ShowSimilar()
    {
        if (SelectedPhoto is { HasSimilar: true })
        {
            InspectorMode = "similar";
            IsInspectorOpen = true;
        }
    }

    [RelayCommand]
    private void OpenSimilar(SimilarItem? item)
    {
        if (item != null)
        {
            SelectById(item.Photo.Id);
        }
    }


    // ----- Copy without location -----

    [RelayCommand]
    private async Task PrivacyCopyAsync()
    {
        if (Targets.Count == 0)
        {
            return;
        }

        var folder = await Ui.PickFolderAsync("Choose where to save the copies without location");
        if (folder != null)
        {
            await MakePrivacyCopiesAsync(folder);
        }
    }

    public async Task MakePrivacyCopiesAsync(string folder)
    {
        var targets = Targets.Select(p => p.Record).ToList();
        var results = await Task.Run(() => targets.Select(r => PrivacyCopy.Make(r, folder)).ToList());
        var ok = results.Count(r => r.Copy != null);
        var failed = results.Where(r => r.Error != null).ToList();
        var notes = results.Where(r => r.Note != null).Select(r => $"{Path.GetFileName(r.Source)}: {r.Note}").Take(3);
        Settings.LastCopyFolder = folder;
        _lastOutput = folder;
        var detail = string.Join(Environment.NewLine,
            failed.Take(4).Select(f => $"{Path.GetFileName(f.Source)}: {f.Error}").Concat(notes)
                .DefaultIfEmpty("The picture data is unchanged. Camera and date are kept; the GPS position is removed. Your originals were not changed."));
        ShowMessage(ok == 1 ? $"Saved 1 copy without location to {folder}." : $"Saved {ok} copies without location to {folder}.",
            detail, warning: failed.Count > 0, "Open folder", OpenLastOutputCommand);
    }

    // ----- PDF report -----

    [RelayCommand]
    private async Task PdfReportAsync()
    {
        var targets = Targets;
        if (targets.Count == 0)
        {
            return;
        }

        var name = targets.Count == 1
            ? $"Report {Path.GetFileNameWithoutExtension(targets[0].FileName)}.pdf"
            : $"Report {targets.Count} photos {DateTime.Now:yyyy-MM-dd}.pdf";
        var path = await Ui.PickSaveFileAsync("Save a PDF report", name, "pdf", "PDF document");
        if (path != null)
        {
            await WriteReportAsync(path);
        }
    }

    public async Task WriteReportAsync(string path)
    {
        var targets = Targets.ToList();
        var library = _all.Select(p => p.Record).ToList();
        try
        {
            ImportText = targets.Count == 1 ? "Making the PDF report..." : $"Making the PDF report for {targets.Count} photos...";
            await Task.Run(() => PdfReport.Write(targets, library, path));
            _lastOutput = path;
            ShowMessage(targets.Count == 1 ? "Saved the PDF report." : $"Saved the PDF report for {targets.Count} photos.", path,
                warning: false, "Open report", OpenLastOutputCommand);
        }
        catch (IOException ex)
        {
            ShowMessage("Could not save the PDF. Is it open in another program?", ex.Message, warning: true);
        }
        catch (Exception ex)
        {
            ShowMessage("Could not make the PDF report.", ex.Message, warning: true);
        }
    }
}
