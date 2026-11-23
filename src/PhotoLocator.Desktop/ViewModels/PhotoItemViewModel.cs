using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using PhotoLocator.Core.Export;
using PhotoLocator.Core.Models;
using PhotoLocator.Core.Util;
using PhotoLocator.Desktop.Services;

namespace PhotoLocator.Desktop.ViewModels;

/// <summary>
/// Colours for a status badge. Every badge also shows an icon and text (WCAG 1.4.1).
/// Light and dark sets; text on its background is at least 7:1 in both.
/// </summary>
public sealed record Tone(IBrush Background, IBrush Foreground, string IconKey)
{
    private static readonly Tone OkLight = new(Brush.Parse("#DFF6DD"), Brush.Parse("#0E5C0E"), "IconCheck");
    private static readonly Tone WarnLight = new(Brush.Parse("#FFF4CE"), Brush.Parse("#6B4200"), "IconAlert");
    private static readonly Tone FailLight = new(Brush.Parse("#FDE7E9"), Brush.Parse("#A4262C"), "IconAlert");
    private static readonly Tone InfoLight = new(Brush.Parse("#EDEBE9"), Brush.Parse("#3B3A39"), "IconInfo");
    private static readonly Tone OkDark = new(Brush.Parse("#1D3A1D"), Brush.Parse("#A6E3A6"), "IconCheck");
    private static readonly Tone WarnDark = new(Brush.Parse("#443514"), Brush.Parse("#FFD983"), "IconAlert");
    private static readonly Tone FailDark = new(Brush.Parse("#4A2427"), Brush.Parse("#FFB3B8"), "IconAlert");
    private static readonly Tone InfoDark = new(Brush.Parse("#383838"), Brush.Parse("#E0E0E0"), "IconInfo");

    /// <summary>Set by the app when the theme changes; views then ask for their tones again.</summary>
    public static bool Dark { get; set; }

    public static Tone Ok => Dark ? OkDark : OkLight;
    public static Tone Warn => Dark ? WarnDark : WarnLight;
    public static Tone Fail => Dark ? FailDark : FailLight;
    public static Tone Info => Dark ? InfoDark : InfoLight;

    public static Tone ForVerdict(Verdict v) => v switch
    {
        Verdict.NoEditSigns => Ok,
        Verdict.EditSigns => Warn,
        _ => Info,
    };

    public static Tone ForResult(CheckResult r) => r switch
    {
        CheckResult.Pass => Ok,
        CheckResult.Warn => Warn,
        CheckResult.Fail => Fail,
        _ => Info,
    };

    public Geometry? Icon =>
        Avalonia.Application.Current != null &&
        Avalonia.Application.Current.TryGetResource(IconKey, null, out var g) ? g as Geometry : null;
}

public sealed class CheckItemViewModel : ObservableObject
{
    public CheckItemViewModel(CheckOutcome c)
    {
        Outcome = c;
    }

    public CheckOutcome Outcome { get; }
    public Tone Tone => Tone.ForResult(Outcome.Result);
    public string HelpText => PhotoLocator.Core.Checks.CheckHelp.For(Outcome.CheckId);
    public string HelpName => $"What does the check {Name} mean?";

    public void RefreshTheme() => OnPropertyChanged(nameof(Tone));
    public string Id => Outcome.CheckId;
    public string Name => Outcome.Name;
    public string Detail => Outcome.Detail;
    public string ResultText => ExcelExporter.ResultText(Outcome.Result);
    public string AccessibleText => $"{Name}: {ResultText}. {Detail}";
}

public sealed partial class PhotoItemViewModel : ObservableObject
{
    private static readonly CultureInfo Ui = CultureInfo.InvariantCulture;

    public PhotoItemViewModel(PhotoRecord record)
    {
        Record = record;
        _reviewed = record.Reviewed;
        Checks = record.Checks.OrderBy(c => c.Result switch
        {
            CheckResult.Fail => 0,
            CheckResult.Warn => 1,
            CheckResult.Pass => 2,
            _ => 3,
        }).ThenBy(c => c.CheckId).Select(c => new CheckItemViewModel(c)).ToList();
    }

    public PhotoRecord Record { get; }
    public long Id => Record.Id;
    public string FileName => Record.FileName;
    public string FilePath => Record.FilePath;
    public string Folder => Path.GetDirectoryName(Record.FilePath) ?? "";
    public IReadOnlyList<CheckItemViewModel> Checks { get; }
    public ObservableCollection<RawTag> RawTags { get; } = new();

    public bool HasLocation => Record.HasLocation;
    public bool HasNoLocation => !Record.HasLocation;

    public DateTime? Taken => Record.TakenLocal;

    public string TakenText => Record.TakenLocal?.ToString("dd MMM yyyy HH:mm", Ui) ?? "Unknown";

    public string TakenLongText
    {
        get
        {
            if (Record.TakenLocal is not { } t)
            {
                return "Capture date unknown";
            }

            var text = t.ToString("dd MMM yyyy, HH:mm:ss", Ui);
            return Record.TimeZoneOffset is { } tz ? $"{text} (UTC{tz})" : $"{text} (time zone not recorded)";
        }
    }

    public string CameraText
    {
        get
        {
            var make = Record.CameraMake ?? "";
            var model = Record.CameraModel ?? "";
            // Avoid "Canon Canon EOS R6"
            var text = model.StartsWith(make, StringComparison.OrdinalIgnoreCase) ? model : $"{make} {model}".Trim();
            return text.Length == 0 ? "Unknown camera" : text;
        }
    }

    public string SubtitleText => $"{TakenText} · {CameraText}";

    public string CoordinatesText =>
        Record is { Latitude: { } lat, Longitude: { } lon } ? Geo.FormatCoordinates(lat, lon) : "No location";

    public string CoordinatesFull =>
        Record is { Latitude: { } lat, Longitude: { } lon } ? Geo.FormatCoordinatesFull(lat, lon) : "";

    public IBrush CoordinatesBrush => HasLocation
        ? Brush.Parse(Tone.Dark ? "#FFFFFF" : "#1B1B1B")
        : Brush.Parse(Tone.Dark ? "#C8C8C8" : "#5C5C5C");

    /// <summary>Nearest town, or the coordinates when the photo is far from any town.</summary>
    public string PlaceText => Record.Place ?? (HasLocation ? CoordinatesText : "No location");

    public bool HasPlaceName => Record.Place != null;

    public string SourceText => SourceClassifier.Text(Record.Source);

    public bool CanClearLocation => Record.LocationSource is LocationSource.Manual or LocationSource.Gpx or LocationSource.NearbyPhoto;

    [ObservableProperty]
    private bool _isSelected;

    /// <summary>Other files in the library that show the same picture (set by the library).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSimilar), nameof(SimilarText))]
    private int _similarCount;

    public bool HasSimilar => SimilarCount > 0;

    public string SimilarText => SimilarCount == 1 ? "1 other file shows the same picture" : $"{SimilarCount} other files show the same picture";

    public string TileName => $"{FileName}, {VerdictText}, {PlaceText}{(IsSelected ? ", selected" : "")}";

    partial void OnIsSelectedChanged(bool value) => OnPropertyChanged(nameof(TileName));

    /// <summary>The location or place name changed (placed by hand or matched).</summary>
    public void LocationChanged()
    {
        foreach (var n in new[] { nameof(HasLocation), nameof(HasNoLocation), nameof(CoordinatesText), nameof(CoordinatesFull),
                     nameof(CoordinatesBrush), nameof(LocationDetailText), nameof(PlaceText), nameof(HasPlaceName), nameof(CanClearLocation), nameof(TileName) })
        {
            OnPropertyChanged(n);
        }
    }

    public void RefreshTheme()
    {
        OnPropertyChanged(nameof(VerdictTone));
        OnPropertyChanged(nameof(CoordinatesBrush));
        foreach (var c in Checks)
        {
            c.RefreshTheme();
        }
    }

    public string LocationDetailText
    {
        get
        {
            var parts = new List<string>();
            if (Record.AccuracyM is { } acc)
            {
                parts.Add(string.Create(Ui, $"Accuracy about {acc:0} m"));
            }

            if (Record.AltitudeM is { } alt)
            {
                parts.Add(string.Create(Ui, $"Altitude {alt:0} m"));
            }

            if (Record.DirectionDeg is { } dir)
            {
                parts.Add(string.Create(Ui, $"Facing {dir:0}°"));
            }

            parts.Add("Source: " + ExcelExporter.SourceText(Record.LocationSource));
            return string.Join(" · ", parts);
        }
    }

    public Tone VerdictTone => Tone.ForVerdict(Record.Verdict);
    public string VerdictText => ExcelExporter.VerdictText(Record.Verdict);

    public string VerdictSummary
    {
        get
        {
            var total = Record.Checks.Count;
            var judged = Record.Checks.Count(c => c.Result != CheckResult.NoData);
            if (Record.Checks.Any(c => c.CheckId == "A12" && c.Result == CheckResult.Fail))
            {
                return "The file itself declares that it was generated or changed by AI.";
            }

            return Record.Verdict switch
            {
                Verdict.EditSigns =>
                    $"{Record.FailCount} of {total} checks failed{(Record.WarnCount > 0 ? $", {Record.WarnCount} raised a warning" : "")}. " +
                    "The photo was most likely changed after it was taken.",
                Verdict.Inconclusive =>
                    $"{Record.WarnCount} warnings, no failed checks. Look at the details before you rely on this photo.",
                Verdict.ScreenshotOrGraphic =>
                    "A screenshot or graphic, not a camera photo. There is no camera data to check.",
                Verdict.MetadataRemoved =>
                    "The file has no camera data, so it cannot be judged. Typical for messaging apps and screenshots.",
                Verdict.NoEditSigns =>
                    $"{judged} of {total} checks had data and none found a problem. This lowers the risk, it does not prove the photo is original.",
                _ => "Not checked yet.",
            };
        }
    }

    public string SizeText
    {
        get
        {
            var dims = Record is { Width: { } w, Height: { } h } ? $"{w} × {h}, " : "";
            return dims + Humanize.FileSize(Record.FileSize);
        }
    }

    public string FileTypeText => Record.FileType ?? Path.GetExtension(Record.FileName).TrimStart('.').ToUpperInvariant();
    public string Sha256 => Record.Sha256;
    public string ShaShort => Record.Sha256.Length >= 12 ? $"{Record.Sha256[..6]}…{Record.Sha256[^6..]}" : Record.Sha256;
    public string SoftwareText => Record.Software ?? Record.CreatorTool ?? "Not named";
    public string LensText => Record.LensModel ?? "Not recorded";
    public string ImportedText => Record.ImportedUtc.ToLocalTime().ToString("dd MMM yyyy, HH:mm", Ui);
    public bool HasReadError => Record.ReadError != null;
    public string ReadErrorText => Record.ReadError is { } e ? $"The metadata could not be read: {e}" : "";

    [ObservableProperty]
    private bool _reviewed;

    // ----- Previews (loaded on demand; the list only asks for rows on screen) -----

    private bool _thumbLoading;
    private bool _previewLoading;

    public Bitmap? Thumbnail => GetImage(ThumbnailService.ThumbSize, ref _thumbLoading, nameof(Thumbnail));

    public Bitmap? Preview => GetImage(ThumbnailService.PreviewSize, ref _previewLoading, nameof(Preview), nameof(PreviewText), nameof(HasPreview));

    public bool HasPreview => ThumbnailService.Shared.TryGetCached(Record.Sha256, ThumbnailService.PreviewSize) != null;

    public string PreviewText =>
        ThumbnailService.Shared.FailureReason(Record.Sha256, ThumbnailService.PreviewSize) is { } why
            ? $"No preview: {why}"
            : "Loading preview...";

    private Bitmap? GetImage(int size, ref bool loading, params string[] notify)
    {
        var svc = ThumbnailService.Shared;
        if (svc.TryGetCached(Record.Sha256, size) is { } bmp)
        {
            return bmp;
        }

        if (!loading && !svc.HasFailed(Record.Sha256, size))
        {
            loading = true;
            _ = LoadAsync(size, notify);
        }

        return null;
    }

    // ----- Inspector images -----

    private bool _elaLoading;
    private bool _exifPreviewLoading;

    public bool IsJpeg => Record.MimeType == "image/jpeg" ||
                          Path.GetExtension(Record.FileName).ToLowerInvariant() is ".jpg" or ".jpeg" or ".jpe";

    public Bitmap? ElaImage => GetGenerated("ela", ref _elaLoading, dest =>
        IsJpeg ? MagickPixelAnalyzer.RenderEla(Record.FilePath, dest) : "Error level analysis works on JPEG files only.",
        nameof(ElaImage), nameof(ElaText));

    public string ElaText =>
        ThumbnailService.Shared.GeneratedFailure(Record.Sha256, "ela") is { } why ? why : "Making the error level image...";

    public Bitmap? EmbeddedPreview => GetGenerated("exifpreview", ref _exifPreviewLoading, dest =>
        MagickPixelAnalyzer.ExtractPreview(Record, dest) ? null : "This file has no embedded preview.",
        nameof(EmbeddedPreview), nameof(EmbeddedPreviewText));

    public string EmbeddedPreviewText =>
        ThumbnailService.Shared.GeneratedFailure(Record.Sha256, "exifpreview") is { } why ? why : "Reading the embedded preview...";

    public CheckItemViewModel? CheckById(string id) => Checks.FirstOrDefault(c => c.Id == id);

    public string PreviewCheckText => CheckById("A04")?.Detail ?? "";
    public string ElaCheckText => CheckById("A07")?.Detail ?? "";

    private Bitmap? GetGenerated(string kind, ref bool loading, Func<string, string?> produce, params string[] notify)
    {
        var svc = ThumbnailService.Shared;
        if (svc.TryGetGenerated(Record.Sha256, kind) is { } bmp)
        {
            return bmp;
        }

        if (!loading && svc.GeneratedFailure(Record.Sha256, kind) == null)
        {
            loading = true;
            _ = LoadGeneratedAsync(kind, produce, notify);
        }

        return null;
    }

    private async Task LoadGeneratedAsync(string kind, Func<string, string?> produce, string[] notify)
    {
        await ThumbnailService.Shared.GetGeneratedAsync(Record.Sha256, kind, produce).ConfigureAwait(false);
        Dispatcher.UIThread.Post(() =>
        {
            if (kind == "ela")
            {
                _elaLoading = false;
            }
            else
            {
                _exifPreviewLoading = false;
            }

            foreach (var n in notify)
            {
                OnPropertyChanged(n);
            }
        });
    }

    private async Task LoadAsync(int size, string[] notify)
    {
        await ThumbnailService.Shared.GetAsync(Record.Sha256, Record.FilePath, size).ConfigureAwait(false);
        Dispatcher.UIThread.Post(() =>
        {
            if (size == ThumbnailService.ThumbSize)
            {
                _thumbLoading = false;
            }
            else
            {
                _previewLoading = false;
            }

            foreach (var n in notify)
            {
                OnPropertyChanged(n);
            }
        });
    }

    public bool Matches(string search)
    {
        if (string.IsNullOrWhiteSpace(search))
        {
            return true;
        }

        var s = search.Trim();
        return Contains(Record.FileName, s) || Contains(Record.FilePath, s) || Contains(Record.CameraMake, s) ||
               Contains(Record.CameraModel, s) || Contains(Record.Software, s) || Contains(Record.Place, s) ||
               Contains(VerdictText, s) || Contains(SourceText, s);

        static bool Contains(string? hay, string needle) =>
            hay != null && hay.Contains(needle, StringComparison.OrdinalIgnoreCase);
    }
}
