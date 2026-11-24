using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rosa.Core.Models;
using Rosa.Desktop.Services;

namespace Rosa.Desktop.ViewModels;

/// <summary>
/// Background picture analysis on this PC: text in pictures (Windows OCR), search by content (CLIP) and
/// location hints (GeoCLIP). Runs one photo at a time at low priority and can be stopped.
/// </summary>
public sealed partial class MainViewModel
{
    private AiPack? _ai;
    private CancellationTokenSource? _analysisCts;
    private CancellationTokenSource? _searchCts;

    public AiPack Ai => _ai ??= new AiPack(AiPack.DefaultFolder);

    /// <summary>Uses a pack from another folder (tests, portable use).</summary>
    public void UseAiPack(AiPack pack)
    {
        _ai = pack;
        OnPropertyChanged(nameof(AiInstalled));
        OnPropertyChanged(nameof(AiStatusText));
    }

    public bool AiInstalled => Ai.IsInstalled;
    public bool OcrAvailable => OcrService.IsAvailable;

    public string AiStatusText => AiInstalled
        ? $"Installed in {Ai.Folder}. {_all.Count(p => p.Record.ClipEmbedding != null)} of {_all.Count} pictures analysed."
        : "Not installed. The AI pack (about 650 MB) adds search by content and a guess of where a picture without GPS was taken. " +
          "Install it from the folder \"ROSA-AI-pack\" (called \"PhotoLocator-AI-pack\" before 0.10.0).";

    public string OcrStatusText => OcrAvailable
        ? $"Windows text recognition ({OcrService.LanguageText}). {_all.Count(p => p.Record.OcrText != null)} of {_all.Count} pictures read."
        : "Windows text recognition is not available on this computer.";

    [ObservableProperty]
    private bool _isAnalysing;

    [ObservableProperty]
    private string _analysisText = "";

    public bool ReadText
    {
        get => Settings.ReadText;
        set
        {
            Settings.ReadText = value;
            OnPropertyChanged();
            if (value)
            {
                StartAnalysis();
            }
        }
    }

    public bool AnalysePictures
    {
        get => Settings.AnalysePictures;
        set
        {
            Settings.AnalysePictures = value;
            OnPropertyChanged();
            if (value)
            {
                StartAnalysis();
            }
        }
    }

    /// <summary>Pictures that failed in this session; tried again at the next start, not marked as done.</summary>
    private readonly HashSet<long> _analysisFailed = new();

    private List<PhotoItemViewModel> AnalysisTodo() => _all.Where(p =>
        p.Record.ReadError == null && !_analysisFailed.Contains(p.Id) && File.Exists(p.FilePath) &&
        ((Settings.ReadText && OcrAvailable && p.Record.OcrText == null) ||
         (Settings.AnalysePictures && AiInstalled && (p.Record.ClipEmbedding == null || p.Record.AiVersion != AiPack.PackVersion)))).ToList();

    /// <summary>Starts (or continues) the background analysis of pictures not analysed yet.</summary>
    [RelayCommand]
    public void StartAnalysis()
    {
        if (IsAnalysing)
        {
            return;
        }

        var todo = AnalysisTodo();
        if (todo.Count == 0)
        {
            return;
        }

        _analysisCts = new CancellationTokenSource();
        var ct = _analysisCts.Token;
        IsAnalysing = true;
        _ = Task.Run(async () =>
        {
            var done = 0;
            var failedInRow = 0;
            string? lastError = null;
            var batch = new List<PhotoItemViewModel>();
            foreach (var p in todo)
            {
                if (ct.IsCancellationRequested)
                {
                    break;
                }

                done++;
                Post(() => AnalysisText = $"Analysing pictures {done} of {todo.Count}: {p.FileName}");
                try
                {
                    if (Settings.ReadText && OcrAvailable && p.Record.OcrText == null)
                    {
                        p.Record.OcrText = await OcrService.ReadAsync(p.FilePath).ConfigureAwait(false) ?? "";
                    }

                    if (Settings.AnalysePictures && AiInstalled && (p.Record.ClipEmbedding == null || p.Record.AiVersion != AiPack.PackVersion))
                    {
                        var r = Ai.AnalysePicture(p.FilePath);
                        p.Record.ClipEmbedding = r.ClipEmbedding;
                        p.Record.GeoHints = r.Hints;
                        p.Record.AiVersion = AiPack.PackVersion;
                    }
                }
                catch (Exception ex)
                {
                    // not marked as done: a broken AI pack must not label the whole library as analysed
                    _analysisFailed.Add(p.Id);
                    lastError = ex.Message;
                    if (++failedInRow >= 3 && batch.Count == 0 && done == failedInRow)
                    {
                        var msg = lastError;
                        Post(() => ShowMessage("Picture analysis stopped", "The first pictures could not be analysed: " + msg + " Try installing the AI pack again in Settings.", warning: true));
                        break;
                    }

                    continue;
                }

                failedInRow = 0;
                batch.Add(p);
                if (batch.Count >= 10)
                {
                    Repository.SaveAnalysis(batch.Select(b => b.Record).ToList());
                    var changed = batch.ToList();
                    Post(() => changed.ForEach(c => c.AnalysisChanged()));
                    batch.Clear();
                }
            }

            if (batch.Count > 0)
            {
                Repository.SaveAnalysis(batch.Select(b => b.Record).ToList());
                Post(() => batch.ForEach(c => c.AnalysisChanged()));
            }

            Post(() =>
            {
                IsAnalysing = false;
                AnalysisText = "";
                OnPropertyChanged(nameof(AiStatusText));
                OnPropertyChanged(nameof(OcrStatusText));
            });
        }, CancellationToken.None);
    }

    [RelayCommand]
    private void StopAnalysis() => _analysisCts?.Cancel();

    /// <summary>Runs on the UI thread when there is one (tests have none: run directly).</summary>
    private static void Post(Action a)
    {
        if (Avalonia.Application.Current != null)
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(a);
        }
        else
        {
            a();
        }
    }

    [RelayCommand]
    private async Task InstallAiPackAsync()
    {
        var folder = await Ui.PickFolderAsync("Choose the folder ROSA-AI-pack or PhotoLocator-AI-pack (vision.onnx, text.onnx, gallery.bin)");
        if (folder != null)
        {
            await InstallAiPackFromAsync(folder);
        }
    }

    public async Task InstallAiPackFromAsync(string folder)
    {
        try
        {
            ShowMessage("Installing the AI pack...", null, warning: false);
            _ai?.Dispose();
            _ai = null;
            await Task.Run(() =>
            {
                if (File.Exists(folder) && folder.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    AiPack.Install(folder, AiPack.DefaultFolder);
                }
                else
                {
                    AiPack.InstallFromFolder(folder, AiPack.DefaultFolder);
                }
            });
            OnPropertyChanged(nameof(AiInstalled));
            OnPropertyChanged(nameof(AiStatusText));
            ShowMessage("The AI pack is installed.", "Pictures are analysed in the background now; search by content and location hints fill in as it goes.", warning: false);
            StartAnalysis();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            ShowMessage("The AI pack could not be installed.", ex.Message, warning: true);
        }
    }

    // ----- Search by content -----

    /// <summary>The search box finds pictures by what they show (CLIP) instead of by name and metadata.</summary>
    [ObservableProperty]
    private bool _searchByContent;

    public string SearchWatermark => SearchByContent ? "Describe the picture: a beach at sunset, a receipt, a dog" : "Search (Ctrl+F)";

    partial void OnSearchByContentChanged(bool value)
    {
        OnPropertyChanged(nameof(SearchWatermark));
        if (value && !AiInstalled)
        {
            SearchByContent = false;
            ShowMessage("Search by content needs the AI pack.", "Install it in Settings, AI pack.", warning: true, "Settings", OpenSettingsCommand);
            return;
        }

        _ = RunContentSearchAsync();
    }

    /// <summary>Waits a moment after typing, then ranks the analysed pictures by similarity to the words.</summary>
    public async Task RunContentSearchAsync(int delayMs = 350)
    {
        _searchCts?.Cancel();
        if (!SearchByContent || string.IsNullOrWhiteSpace(SearchText))
        {
            if (ContentScores != null)
            {
                ContentScores = null;
                ApplyFilter();
            }

            return;
        }

        var cts = _searchCts = new CancellationTokenSource();
        try
        {
            await Task.Delay(delayMs, cts.Token);
            var text = SearchText;
            var q = await Task.Run(() => Ai.EmbedText(text), cts.Token);
            var scored = _all.Where(p => p.Record.ClipEmbedding is { Length: > 0 })
                .Select(p => (p.Id, Score: AiPack.Cosine(q, p.Record.ClipEmbedding!)))
                .OrderByDescending(x => x.Score).ToList();
            if (cts.IsCancellationRequested)
            {
                return;
            }

            // CLIP similarities of matching pictures sit around 0.2 to 0.35: keep the clear matches near the best one
            var best = scored.Count > 0 ? scored[0].Score : 0;
            ContentScores = scored.Where(x => x.Score >= Math.Max(0.17f, best - 0.07f)).Take(300)
                .ToDictionary(x => x.Id, x => (int)Math.Round(Math.Clamp((x.Score - 0.1) / 0.25, 0, 1) * 100));
            ApplyFilter();
        }
        catch (OperationCanceledException)
        {
            // newer typing
        }
    }

    // ----- Location hints -----

    /// <summary>Uses a GeoCLIP guess as the photo's position: saved as "estimated from the picture", with a 25 km uncertainty.</summary>
    [RelayCommand]
    private void UseHint(GeoHint hint)
    {
        if (SelectedPhoto is not { } p)
        {
            return;
        }

        SetLocations(new[] { (p, (double?)hint.Latitude, (double?)hint.Longitude) }, LocationSource.Estimated, $"estimate {p.FileName}", 25_000);
        ShowMessage($"Placed {p.FileName} near {hint.Place} ({hint.Percent} %).",
            "Saved as estimated from the picture, with a 25 km circle. Move it on the map if you know the spot. Ctrl+Z undoes it.",
            warning: false, "Undo", UndoCommand);
    }
}
