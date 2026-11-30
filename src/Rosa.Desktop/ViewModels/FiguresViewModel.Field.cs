using System.Globalization;
using System.IO.Compression;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Rosa.Core.Figures;
using Rosa.Core.Models;
using Rosa.Core.Places;
using Rosa.Core.Species;
using Rosa.Desktop.Figures;
using Rosa.Desktop.Services;

namespace Rosa.Desktop.ViewModels;

/// <summary>
/// 0.14.0: published records from GBIF behind the study's own, monitoring (status and stands), the spread over time
/// (year slider, animation), voucher sheets and the submission pack.
/// </summary>
public sealed partial class FiguresViewModel
{
    private List<KnownRecord> _known = new();
    private List<KnownFetch> _knownFetches = new();
    private Dictionary<long, Sites.Info> _sites = new();
    private CancellationTokenSource? _knownCts;
    private DispatcherTimer? _playTimer;

    // ----- Published records (GBIF) -----

    private void LoadKnown()
    {
        if (CurrentStudy is { } s)
        {
            _known = _main.Repository.GetKnownRecords(s.Id);
            _knownFetches = _main.Repository.GetKnownFetches(s.Id);
        }
        else
        {
            _known = new();
            _knownFetches = new();
        }

        _knownVersion++;

        RaiseKnown();
    }

    private void RaiseKnown()
    {
        OnPropertyChanged(nameof(HasKnown));
        OnPropertyChanged(nameof(KnownText));
        OnPropertyChanged(nameof(NoveltyText));
        OnPropertyChanged(nameof(HasNovelty));
        OnPropertyChanged(nameof(FetchKnownText));
        OnPropertyChanged(nameof(DefaultCaption));
        OnPropertyChanged(nameof(CaptionText));
        foreach (var r in Records)
        {
            r.KnownChanged();
        }
    }

    public bool HasKnown => _knownFetches.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FetchKnownText))]
    private bool _isFetchingKnown;

    public string FetchKnownText => IsFetchingKnown ? "Stop" : HasKnown ? "Get them again" : "Get published records";

    /// <summary>"1,214 published records of 3 species, fetched 26 Nov 2026."</summary>
    public string KnownText
    {
        get
        {
            if (!HasKnown)
            {
                return "Published records of each species near your records, from GBIF.org (free, no account). Only the species and the map area are sent.";
            }

            var day = _knownFetches.Max(f => f.FetchedUtc).ToLocalTime().ToString("d MMM yyyy", Rosa.Core.Text.L.UiCulture);
            var text = $"{_known.Count.ToString("N0", CultureInfo.InvariantCulture)} published records of {_knownFetches.Count} species, fetched {day}.";
            var cut = _knownFetches.Where(f => f.Truncated).Select(f => f.Group).ToList();
            if (cut.Count > 0)
            {
                text += $" {string.Join(", ", cut)}: more than {GbifClient.MaxRecords.ToString("N0", CultureInfo.InvariantCulture)} in the area, the first {GbifClient.MaxRecords.ToString("N0", CultureInfo.InvariantCulture)} are shown.";
            }

            var missing = Groups.Select(g => g.Name).Where(n => !_knownFetches.Any(f => string.Equals(f.Group, n, StringComparison.OrdinalIgnoreCase))).ToList();
            if (missing.Count > 0)
            {
                text += $" Not fetched: {string.Join(", ", missing)}.";
            }

            return text;
        }
    }

    // the distance of every record to thousands of published ones: worked out once, until the records, the
    // published records or the distance asked for change
    private Dictionary<long, string> _novelty = new();
    private (int Known, int Resolved, int Km) _noveltyKey = (-1, -1, -1);
    private int _knownVersion;
    private int _resolvedVersion;

    private Dictionary<long, string> NoveltyTexts()
    {
        var km = CurrentSpec?.NoveltyKm ?? 10;
        var key = (_knownVersion, _resolvedVersion, km);
        if (key != _noveltyKey)
        {
            _novelty = HasKnown
                ? _resolved.ToDictionary(r => r.Id, r => Novelty.Text(r.Latitude, r.Longitude, r.Group, _known, _knownFetches, km))
                : new Dictionary<long, string>();
            _noveltyKey = key;
        }

        return _novelty;
    }

    internal string NoveltyOf(StudyRecord resolved) => NoveltyTexts().TryGetValue(resolved.Id, out var t) ? t : "";

    /// <summary>"3 of your 9 records have no published record of their species within 10 km (GBIF)."</summary>
    public string NoveltyText
    {
        get
        {
            if (!HasKnown)
            {
                return "";
            }

            var km = CurrentSpec?.NoveltyKm ?? 10;
            var texts = NoveltyTexts().Values.Where(t => t.Length > 0).ToList();
            if (texts.Count == 0)
            {
                return "";
            }

            var fresh = texts.Count(Novelty.IsNew);
            return fresh == 0
                ? $"Every record has a published record of its species within {km} km."
                : $"{fresh} of {texts.Count} records have no published record of their species within {km} km (in GBIF; not the same as new to science or to the area).";
        }
    }

    public bool HasNovelty => NoveltyText.Length > 0;

    /// <summary>The area asked for: all records of the study with a margin for the "none within x km" check, and the map itself.</summary>
    private (double S, double W, double N, double E)? KnownBox()
    {
        var pts = _resolved.Select(r => (r.Latitude, r.Longitude)).ToList();
        if (pts.Count == 0 || CurrentSpec is not { } s)
        {
            return null;
        }

        var box = GeoMath.Box(pts, Math.Max(10, s.NoveltyKm) + 2);
        var halfW = s.WidthKm / 2;
        var halfH = s.WidthKm * s.HeightCm / s.WidthCm / 2;
        var map = GeoMath.Box(new[] { (s.CentreLat, s.CentreLon) }, 0);
        var dLat = halfH / 111.32;
        var dLon = halfW / (111.32 * Math.Max(0.1, Math.Cos(s.CentreLat * Math.PI / 180)));
        // the map is used only when it is not far larger than the records need (a zoomed-out locator view)
        if (halfW <= 400)
        {
            box = (Math.Min(box.S, map.S - dLat), Math.Min(box.W, map.W - dLon), Math.Max(box.N, map.N + dLat), Math.Max(box.E, map.E + dLon));
        }

        return box;
    }

    [RelayCommand]
    private async Task FetchKnownAsync()
    {
        if (IsFetchingKnown)
        {
            _knownCts?.Cancel();
            return;
        }

        if (CurrentStudy is not { } study || KnownBox() is not { } box)
        {
            _main.ShowMessage("There are no records yet.", "Add your own records first: published records are fetched for their species and their area.", warning: true);
            return;
        }

        var names = _styles.Select(g => g.Name).Where(n => _records.Any(r => string.Equals(r.Group, n, StringComparison.OrdinalIgnoreCase))).ToList();
        IsFetchingKnown = true;
        var cts = _knownCts = new CancellationTokenSource();
        var notFound = new List<string>();
        var done = 0;
        try
        {
            using var gbif = new GbifClient();
            var progress = new Progress<string>(t => _main.ShowMessage("Getting published records from GBIF...", t, warning: false));
            foreach (var name in names)
            {
                _main.ShowMessage("Getting published records from GBIF...", name, warning: false);
                // the offline plant list has the GBIF key of an accepted name; anything else (animals, new names) is asked
                GbifMatch? match = SpeciesIndex.Shared is { IsReady: true } ix && ix.Check(name).Accepted is { } acc
                    ? new GbifMatch(acc.Id, acc.Name, true)
                    : await gbif.MatchAsync(name, cts.Token);
                if (match == null)
                {
                    notFound.Add(name);
                    continue;
                }

                var (fetch, records) = await gbif.FetchAsync(name, match, box, progress, cts.Token);
                await Task.Run(() => _main.Repository.SaveKnown(study.Id, fetch, records), cts.Token);
                done++;
            }

            LoadKnown();
            if (CurrentSpec is { } s && Spec != null && done > 0)
            {
                Spec.KnownRecords = true;
            }

            Preview.Refresh();
            var detail = NoveltyText;
            if (notFound.Count > 0)
            {
                detail += $" GBIF does not know these names: {string.Join(", ", notFound)}.";
            }

            _main.ShowMessage(done == 0 ? "No published records were fetched." : $"Got {_known.Count.ToString("N0", CultureInfo.InvariantCulture)} published records from GBIF.",
                detail.Trim() + " Citing them: Save > GBIF datasets used.", warning: done == 0);
        }
        catch (GbifException ex)
        {
            LoadKnown();
            _main.ShowMessage("The published records could not be fetched.", ex.Message + (done > 0 ? $" {done} species were fetched before that." : ""), warning: true);
        }
        catch (OperationCanceledException)
        {
            LoadKnown();
            _main.ShowMessage("Stopped.", done > 0 ? $"{done} species were fetched." : null, warning: false);
        }
        finally
        {
            IsFetchingKnown = false;
        }
    }

    [RelayCommand]
    private async Task RemoveKnownAsync()
    {
        if (CurrentStudy is not { } s || !HasKnown ||
            !await _main.Ui.ConfirmAsync("Remove the published records?", "The grey dots of this study are removed. Your own records stay. You can fetch them again at any time.", "Remove"))
        {
            return;
        }

        _main.Repository.DeleteKnown(s.Id);
        LoadKnown();
        Preview.Refresh();
    }

    [RelayCommand]
    private async Task SaveGbifDatasetsAsync()
    {
        if (!HasKnown)
        {
            _main.ShowMessage("No published records have been fetched.", "Turn on Published records in the figure settings first.", warning: true);
            return;
        }

        var path = await _main.Ui.PickSaveFileAsync("Save the list of GBIF datasets used", $"{Safe(CurrentStudy?.Name)} gbif-datasets.csv", "csv", "CSV table");
        if (path == null)
        {
            return;
        }

        try
        {
            File.WriteAllText(path, GbifCitation.DatasetsCsv(_known));
            _main.LastOutput = path;
            _main.ShowMessage($"Saved {Path.GetFileName(path)}.",
                "GBIF asks that the datasets are cited. Register this list as a derived dataset at gbif.org/derived-dataset/register (free account): it gives one DOI to cite.",
                warning: false, "Open", _main.OpenLastOutputCommand);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _main.ShowMessage("Could not save the list.", ex.Message, warning: true);
        }
    }

    /// <summary>The sentence the caption needs when grey dots are on the map.</summary>
    private string KnownCaption(FigureSpec s)
    {
        if (!s.KnownRecords || !HasKnown)
        {
            return "";
        }

        var day = _knownFetches.Max(f => f.FetchedUtc).ToLocalTime().ToString("d MMMM yyyy", Rosa.Core.Text.L.ExportCulture);
        return $" Small grey dots: records published through GBIF.org (accessed {day}).";
    }

    [RelayCommand]
    private void OpenFieldDays() => _main.FieldDays.Open();

    // ----- Monitoring: status and stands -----

    public IReadOnlyList<string> StatusNames { get; } = SiteStatusText.Names;

    internal Sites.Info SiteOf(long recordId) => _sites.TryGetValue(recordId, out var v) ? v : default;

    private void RebuildSites()
    {
        _sites = Sites.Assign(_resolved, CurrentSpec?.SiteRadiusM ?? 50);
        OnPropertyChanged(nameof(SitesText));
        OnPropertyChanged(nameof(HasMonitoring));
        foreach (var r in Records)
        {
            r.SiteChanged();
            r.KnownChanged();
        }
    }

    /// <summary>Some record was revisited, or is not simply "present".</summary>
    public bool HasMonitoring => _records.Any(r => r.Status != SiteStatus.Present) || _sites.Values.Any(v => v.Visits > 1);

    public string SitesText => HasMonitoring ? Sites.Summary(_resolved, CurrentSpec?.SiteRadiusM ?? 50) : "";

    /// <summary>Sets the status of the selected records (the Status menu above the table).</summary>
    [RelayCommand]
    private void MarkPresent(System.Collections.IList? items) => SetStatus(Chosen(items), SiteStatus.Present);

    [RelayCommand]
    private void MarkTreated(System.Collections.IList? items) => SetStatus(Chosen(items), SiteStatus.Treated);

    [RelayCommand]
    private void MarkGone(System.Collections.IList? items) => SetStatus(Chosen(items), SiteStatus.Gone);

    private List<RecordItem> Chosen(System.Collections.IList? items)
    {
        var list = items?.OfType<RecordItem>().ToList() ?? new List<RecordItem>();
        return list.Count == 0 && SelectedRecord != null ? new List<RecordItem> { SelectedRecord } : list;
    }

    public void SetStatus(IReadOnlyList<RecordItem> items, SiteStatus status)
    {
        if (items.Count == 0)
        {
            _main.ShowMessage("No record is selected.", "Select rows in the table first.", warning: true);
            return;
        }

        foreach (var it in items)
        {
            it.Record.Status = status;
        }

        _main.Repository.SaveRecords(items.Select(i => i.Record));
        AfterStatusChange();
        foreach (var it in items)
        {
            it.StatusChanged();
        }
    }

    internal void AfterStatusChange()
    {
        Resolve();
        RebuildPoints();
        Preview.Refresh();
    }

    /// <summary>A new visit to the stand of the selected record: same species and place, today's date, the status found.</summary>
    [RelayCommand]
    private void AddRevisit(string status)
    {
        if (SelectedRecord is not { } sel || CurrentStudy is not { } s)
        {
            _main.ShowMessage("No record is selected.", "Select the record of the stand you went back to.", warning: true);
            return;
        }

        var st = Enum.Parse<SiteStatus>(status);
        var rec = new StudyRecord
        {
            StudyId = s.Id, Group = sel.Record.Group, Latitude = sel.Resolved.Latitude, Longitude = sel.Resolved.Longitude, Date = DateTime.Today,
            Source = "Map", Note = "Revisit", Status = st, Recorder = sel.Record.Recorder, Habitat = sel.Record.Habitat, UncertaintyM = sel.Resolved.UncertaintyM,
        };
        _main.Repository.SaveRecords(new[] { rec });
        Reload();
        SelectedRecord = Records.FirstOrDefault(r => r.Record.Id == rec.Id);
        _main.ShowMessage($"Added a visit of today: {SiteStatusText.Name(st).ToLowerInvariant()}.",
            "Change the date in the table if the visit was on another day. Turn on Status symbols in the figure settings to show it on the map.", warning: false);
    }

    // ----- Spread over time: the year slider and the animation -----

    public int YearMin { get; private set; }
    public int YearMax { get; private set; }
    public bool HasYears => YearMax > YearMin;

    private void RebuildYears()
    {
        var years = _resolved.Where(r => r.Visible && r.Date != null).Select(r => r.Date!.Value.Year).ToList();
        (YearMin, YearMax) = years.Count == 0 ? (0, 0) : (years.Min(), years.Max());
        OnPropertyChanged(nameof(YearMin));
        OnPropertyChanged(nameof(YearMax));
        OnPropertyChanged(nameof(HasYears));
        OnPropertyChanged(nameof(SliderYear));
        OnPropertyChanged(nameof(YearText));
    }

    /// <summary>The year the map stops at. At the right end: all years (the figure has no "to" year).</summary>
    public double SliderYear
    {
        get => CurrentSpec?.ToYear is { } y ? Math.Clamp(y, YearMin, YearMax) : YearMax;
        set
        {
            var y = (int)Math.Round(value);
            if (Spec == null || !HasYears)
            {
                return;
            }

            var text = y >= YearMax ? "" : y.ToString(CultureInfo.InvariantCulture);
            if (Spec.ToYear != text)
            {
                Spec.ToYear = text;
            }

            OnPropertyChanged();
            OnPropertyChanged(nameof(YearText));
        }
    }

    public string YearText => !HasYears ? "" : CurrentSpec?.ToYear is { } y && y < YearMax ? $"Up to {y}" : $"All years ({YearMin} to {YearMax})";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlayText))]
    private bool _isPlaying;

    public string PlayText => IsPlaying ? "Stop" : "Play";

    /// <summary>Steps the map through the years, about one a second, and stops at the last.</summary>
    [RelayCommand]
    private void PlayYears()
    {
        if (IsPlaying)
        {
            StopPlaying();
            return;
        }

        if (!HasYears)
        {
            return;
        }

        IsPlaying = true;
        SliderYear = YearMin;
        _playTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
        _playTimer.Tick += (_, _) => StepYear();
        _playTimer.Start();
    }

    /// <summary>One year on (the timer, and tests).</summary>
    public void StepYear()
    {
        if (SliderYear >= YearMax)
        {
            StopPlaying();
            return;
        }

        SliderYear += 1;
        if (SliderYear >= YearMax)
        {
            StopPlaying();
        }
    }

    internal void StopPlaying()
    {
        _playTimer?.Stop();
        _playTimer = null;
        IsPlaying = false;
    }

    /// <summary>One frame per year from the first to the last record: all records up to that year, the year on the map.</summary>
    public List<FigureInput> AnimationFrames()
    {
        var frames = new List<FigureInput>();
        if (CurrentSpec is not { } spec || !HasYears)
        {
            return frames;
        }

        var years = Enumerable.Range(YearMin, YearMax - YearMin + 1).ToList();
        if (years.Count > 40)
        {
            // a long series: only the years in which something was recorded
            years = _resolved.Where(r => r.Visible && r.Date != null).Select(r => r.Date!.Value.Year).Distinct().Order().ToList();
        }

        var all = _styles.Select(g => g.Name).Where(n => !spec.HiddenGroups.Contains(n, StringComparer.OrdinalIgnoreCase)).ToList();
        foreach (var y in years)
        {
            var s = spec.Clone();
            s.ToYear = y;
            s.Panels = SmallMultiples.None;
            s.AutoArea = false;
            s.LegendTitle ??= "Records";
            var (marks, note) = InvasiveMarks(s);
            frames.Add(new FigureInput
            {
                Spec = s, Points = FigureData.Points(_resolved, s, _styles), Groups = _styles, Marks = marks, MarkNote = note, Known = _known,
                Stamp = y.ToString(CultureInfo.InvariantCulture), LegendGroups = all,
            });
        }

        return frames;
    }

    [RelayCommand]
    private async Task SaveAnimationAsync()
    {
        var frames = AnimationFrames();
        if (frames.Count < 2)
        {
            _main.ShowMessage("An animation needs records from at least two years.", "Give the records dates (the Date column of the table), or add photos from other years.", warning: true);
            return;
        }

        var path = await _main.Ui.PickSaveFileAsync("Save the spread over time as an animation", $"{Safe(CurrentStudy?.Name)} {Safe(CurrentFigure?.Name)} spread.gif", "gif", "Animated GIF");
        if (path != null)
        {
            await SaveAnimationToAsync(frames, path);
        }
    }

    public async Task SaveAnimationToAsync(IReadOnlyList<FigureInput> frames, string path)
    {
        try
        {
            _main.ShowMessage("Drawing the animation...", $"{frames.Count} frames", warning: false);
            await FigureExport.SaveAnimationAsync(frames, path);
            _main.LastOutput = path;
            _main.ShowMessage($"Saved {Path.GetFileName(path)}.",
                $"{frames.Count} years, about a second each, in a loop. In PowerPoint or Google Slides: Insert > Picture. In Word it shows the first year only.",
                warning: false, "Open", _main.OpenLastOutputCommand);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ImageMagick.MagickException)
        {
            _main.ShowMessage("Could not save the animation.", ex.Message, warning: true);
        }
    }

    /// <summary>MP4 needs the Windows video encoder (0.14.1); the GIF works everywhere.</summary>
    public bool CanSaveVideo => FigureExport.CanSaveVideo;

    [RelayCommand]
    private async Task SaveVideoAsync()
    {
        var frames = AnimationFrames();
        if (frames.Count < 2)
        {
            _main.ShowMessage("A video needs records from at least two years.", "Give the records dates (the Date column of the table), or add photos from other years.", warning: true);
            return;
        }

        var path = await _main.Ui.PickSaveFileAsync("Save the spread over time as a video", $"{Safe(CurrentStudy?.Name)} {Safe(CurrentFigure?.Name)} spread.mp4", "mp4", "MP4 video");
        if (path != null)
        {
            await SaveVideoToAsync(frames, path);
        }
    }

    public async Task SaveVideoToAsync(IReadOnlyList<FigureInput> frames, string path)
    {
        try
        {
            _main.ShowMessage("Making the video...", $"{frames.Count} years. Windows encodes it; this takes a few seconds.", warning: false);
            await FigureExport.SaveVideoAsync(frames, path);
            _main.LastOutput = path;
            _main.ShowMessage($"Saved {Path.GetFileName(path)}.",
                $"{frames.Count} years, a second each, the last one three seconds. MP4 (H.264), plays in PowerPoint, Google Slides, browsers and on phones.",
                warning: false, "Open", _main.OpenLastOutputCommand);
        }
        catch (OperationCanceledException)
        {
            _main.ShowMessage("The video was not saved.", null, warning: true);
        }
        catch (Exception ex)
        {
            // the Windows encoder reports its problems as COM errors of many kinds
            _main.ShowMessage("Windows could not write the video.",
                ex.Message + " On Windows N editions the Media Feature Pack is needed. \"Save as GIF\" works on every PC.", warning: true);
        }
    }

    // ----- Voucher sheets -----

    public List<VoucherItem> VoucherItems()
    {
        var photos = _main.AllPhotos.ToDictionary(p => p.Id);
        var byId = _records.ToDictionary(r => r.Id);
        var ix = SpeciesIndex.Shared is { IsReady: true } ready ? ready : null;
        var checks = new Dictionary<string, NameCheck?>(StringComparer.OrdinalIgnoreCase);
        var styles = _styles.ToDictionary(g => g.Name, StringComparer.OrdinalIgnoreCase);
        return _points.Select(p =>
        {
            if (!checks.TryGetValue(p.Group, out var check))
            {
                checks[p.Group] = check = SpeciesIndex.Shared?.Check(p.Group);
            }

            return new VoucherItem
            {
                Point = p,
                Photo = byId.TryGetValue(p.RecordId, out var r) && r.PhotoId is { } id && photos.TryGetValue(id, out var ph) ? ph : null,
                Check = check,
                Listed = ix != null ? string.Join("; ", ix.StatusAt(p.Group, p.Latitude, p.Longitude).Select(st => st.Text(PlaceIndex.Shared.CountryName))) : "",
                NearestKnown = NoveltyTexts().TryGetValue(p.RecordId, out var near) ? near : "",
                Italic = styles.TryGetValue(p.Group, out var g) ? g.IsItalic : GroupStyle.LooksScientific(p.Group),
            };
        }).ToList();
    }

    [RelayCommand]
    private async Task SaveVouchersAsync()
    {
        var items = VoucherItems();
        if (items.Count == 0)
        {
            _main.ShowMessage("There are no records on this figure.", "Voucher sheets are made for the records the figure shows.", warning: true);
            return;
        }

        if (CurrentSpec is { BlurKm: > 0 } &&
            !await _main.Ui.ConfirmAsync("The figure rounds its positions", "Voucher sheets show the positions as rounded on this figure. For exact positions set Positions to Exact first.", "Make them anyway"))
        {
            return;
        }

        var path = await _main.Ui.PickSaveFileAsync("Save voucher sheets, one page for each record", $"{Safe(CurrentStudy?.Name)} voucher sheets.pdf", "pdf", "PDF");
        if (path != null)
        {
            await SaveVouchersToAsync(items, path);
        }
    }

    public async Task SaveVouchersToAsync(IReadOnlyList<VoucherItem> items, string path)
    {
        try
        {
            var progress = new Progress<string>(t => _main.ShowMessage("Making voucher sheets...", t, warning: false));
            await VoucherSheets.WriteAsync(path, CurrentStudy?.Name ?? "Study", items, progress);
            _main.LastOutput = path;
            var withPhoto = items.Count(i => i.Photo != null);
            _main.ShowMessage($"Saved {Path.GetFileName(path)}.",
                $"{items.Count} pages, {withPhoto} with a photo, its SHA-256 and the result of the photo checks.", warning: false, "Open", _main.OpenLastOutputCommand);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _main.ShowMessage("Could not save the voucher sheets.", ex.Message, warning: true);
        }
    }

    // ----- Submission pack -----

    /// <summary>The paragraph for a methods section, from what this figure uses.</summary>
    public string MethodsParagraph()
    {
        if (CurrentSpec is not { } s)
        {
            return "";
        }

        var photos = _main.AllPhotos.ToDictionary(p => p.Id);
        var shown = _points.Select(p => p.RecordId).ToHashSet();
        var plantNet = _records.Count(r => shown.Contains(r.Id) && r.PhotoId is { } id && photos.TryGetValue(id, out var ph) && ph.Record.SpeciesSource == SpeciesSource.PlantNet);
        return MethodsText.Write(_points, s, new MethodsText.Facts
        {
            AppVersion = AppPaths.Version,
            BaseMapCredit = TileFetcher.Credit(s.BaseMap),
            NamesChecked = SpeciesIndex.Shared is { IsReady: true } && Groups.Any(g => g.Check?.Accepted != null),
            InvasiveMarked = InvasiveMarks(s).Marks != null,
            PlantNetPhotos = plantNet,
            KnownFetches = s.KnownRecords ? _knownFetches : Array.Empty<KnownFetch>(),
            Known = s.KnownRecords ? _known : Array.Empty<KnownRecord>(),
        });
    }

    [RelayCommand]
    private async Task CopyMethodsAsync()
    {
        var text = MethodsParagraph();
        if (text.Length == 0 || _points.Count == 0)
        {
            _main.ShowMessage("There is no figure with records yet.", "Open Maps for papers and add records: the paragraph is written from what the figure uses.", warning: true);
            return;
        }

        await _main.Ui.CopyTextAsync(text);
        _main.ShowMessage("Copied a paragraph for the methods section.", text, warning: false);
    }

    [RelayCommand]
    private async Task SavePackAsync()
    {
        if (BuildInput() is null || CurrentFigure is null || _points.Count == 0)
        {
            _main.ShowMessage("There are no records on this figure.", "Add records first: the pack holds the figure and everything that goes with it.", warning: true);
            return;
        }

        var path = await _main.Ui.PickSaveFileAsync("Save everything for the paper as one zip file", $"{Safe(CurrentStudy?.Name)} {Safe(CurrentFigure.Name)} pack.zip", "zip", "Zip file");
        if (path != null)
        {
            await SavePackToAsync(path);
        }
    }

    /// <summary>The figure in three formats, caption, methods paragraph, the table, Darwin Core, voucher sheets, credits: one zip.</summary>
    public async Task SavePackToAsync(string path, bool vouchers = true)
    {
        if (BuildInput() is not { } input || CurrentFigure is not { } f)
        {
            return;
        }

        var temp = Path.Combine(Path.GetTempPath(), "Rosa-pack-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            _main.ShowMessage("Putting the pack together...", "Figure", warning: false);
            var name = Safe(f.Name);
            foreach (var ext in new[] { "png", "pdf", "svg" })
            {
                await FigureExport.SaveAsync(input, Path.Combine(temp, $"{name}.{ext}"), f.Name);
            }

            var caption = CaptionText;
            var methods = MethodsParagraph();
            File.WriteAllText(Path.Combine(temp, "caption.txt"), caption + Environment.NewLine);
            File.WriteAllText(Path.Combine(temp, "methods.txt"), methods + Environment.NewLine);
            FigureExport.SaveTable(_points, Path.Combine(temp, "records.xlsx"), caption, HasKnown ? p => Novelty.Text(p.Latitude, p.Longitude, p.Group, _known, _knownFetches, input.Spec.NoveltyKm) : null);
            FigureExport.SaveTable(_points, Path.Combine(temp, "records-darwin-core.csv"), caption);
            var contents = new List<string>
            {
                $"{name}.png          the figure for Word or Google Docs ({FigureExport.SizeText(input.Spec)})",
                $"{name}.pdf          the figure for printing, sharp at any size",
                $"{name}.svg          the figure as a drawing, to edit in Inkscape or Illustrator",
                "caption.txt         the caption",
                "methods.txt         a paragraph for the methods section: check and edit it",
                "records.xlsx        the records; the numbers match the map when Numbers is on",
                "records-darwin-core.csv   the records for GBIF or a biodiversity data centre",
            };
            if (input.Spec.KnownRecords && HasKnown)
            {
                File.WriteAllText(Path.Combine(temp, "gbif-datasets.csv"), GbifCitation.DatasetsCsv(_known));
                contents.Add("gbif-datasets.csv   the GBIF datasets behind the grey dots: register them as a derived dataset at");
                contents.Add("                    " + GbifCitation.DerivedDatasetUrl + " and cite the DOI you get");
            }

            if (HasYears && AnimationFrames() is { Count: >= 2 } frames)
            {
                _main.ShowMessage("Putting the pack together...", "Animation", warning: false);
                await FigureExport.SaveAnimationAsync(frames, Path.Combine(temp, $"{name} spread.gif"));
                contents.Add($"{name} spread.gif   the spread year by year, for a talk");
            }

            var items = VoucherItems();
            if (vouchers && items.Count is > 0 and <= 300)
            {
                var progress = new Progress<string>(t => _main.ShowMessage("Putting the pack together...", t, warning: false));
                await VoucherSheets.WriteAsync(Path.Combine(temp, "voucher-sheets.pdf"), CurrentStudy?.Name ?? "Study", items, progress);
                contents.Add("voucher-sheets.pdf  one page for each record: photo, position, who, and the file's fingerprint");
            }

            var credits = "Data credits" + Environment.NewLine + Environment.NewLine + TileFetcher.Credit(input.Spec.BaseMap) + Environment.NewLine +
                          (SpeciesIndex.Shared is { IsReady: true } ? SpeciesIndex.Credits + Environment.NewLine : "") +
                          (input.Spec.KnownRecords && HasKnown ? GbifCitation.Sentence(_knownFetches, _known) + " Citation guidelines: " + GbifCitation.GuidelinesUrl + Environment.NewLine : "") +
                          $"Made with ROSA {AppPaths.Version}." + Environment.NewLine;
            File.WriteAllText(Path.Combine(temp, "credits.txt"), Rosa.Core.Text.L.X(credits));
            contents.Add("credits.txt         data sources to acknowledge");
            File.WriteAllText(Path.Combine(temp, "README.txt"), Rosa.Core.Text.L.X(
                $"{CurrentStudy?.Name}, {f.Name}" + Environment.NewLine + $"Made with ROSA {AppPaths.Version} on {DateTime.Now.ToString("d MMMM yyyy", Rosa.Core.Text.L.ExportCulture)}" +
                Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine, contents) + Environment.NewLine));

            await Task.Run(() =>
            {
                if (File.Exists(path + ".tmp"))
                {
                    File.Delete(path + ".tmp");
                }

                ZipFile.CreateFromDirectory(temp, path + ".tmp", CompressionLevel.Optimal, includeBaseDirectory: false);
                File.Move(path + ".tmp", path, overwrite: true);
            });
            _main.LastOutput = path;
            _main.ShowMessage($"Saved {Path.GetFileName(path)}.", $"{contents.Count(c => !c.StartsWith(' '))} files and a README that says what each one is.", warning: false, "Open", _main.OpenLastOutputCommand);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _main.ShowMessage("Could not save the pack.", ex.Message, warning: true);
        }
        finally
        {
            try
            {
                Directory.Delete(temp, recursive: true);
            }
            catch (IOException)
            {
                // cleaned by Windows later
            }
        }
    }
}
