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

/// <summary>Colours for a status badge. Every badge also shows an icon and text (WCAG 1.4.1).</summary>
public sealed record Tone(IBrush Background, IBrush Foreground, string IconKey)
{
    public static readonly Tone Ok = new(Brush.Parse("#DFF6DD"), Brush.Parse("#0E5C0E"), "IconCheck");
    public static readonly Tone Warn = new(Brush.Parse("#FFF4CE"), Brush.Parse("#7A4B00"), "IconAlert");
    public static readonly Tone Fail = new(Brush.Parse("#FDE7E9"), Brush.Parse("#A4262C"), "IconAlert");
    public static readonly Tone Info = new(Brush.Parse("#EDEBE9"), Brush.Parse("#3B3A39"), "IconInfo");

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

public sealed class CheckItemViewModel
{
    public CheckItemViewModel(CheckOutcome c)
    {
        Outcome = c;
        Tone = Tone.ForResult(c.Result);
    }

    public CheckOutcome Outcome { get; }
    public Tone Tone { get; }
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

    public IBrush CoordinatesBrush => HasLocation ? Brush.Parse("#1B1B1B") : Brush.Parse("#5C5C5C");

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
               Contains(VerdictText, s);

        static bool Contains(string? hay, string needle) =>
            hay != null && hay.Contains(needle, StringComparison.OrdinalIgnoreCase);
    }
}
