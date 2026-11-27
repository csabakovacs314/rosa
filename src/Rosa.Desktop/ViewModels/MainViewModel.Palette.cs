using System.Collections.ObjectModel;
using System.Windows.Input;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ImageMagick;
using Rosa.Desktop.Services;

namespace Rosa.Desktop.ViewModels;

public sealed record PaletteCommand(string Name, string Group, string Gesture, ICommand Command, object? Parameter = null)
{
    public string AccessibleName => Gesture.Length > 0 ? $"{Name}, {Group}, shortcut {Gesture}" : $"{Name}, {Group}";
}

/// <summary>Command palette (Ctrl+K) and the large photo viewer.</summary>
public sealed partial class MainViewModel
{
    // ----- Command palette: every command by name, with its shortcut (Nielsen H6, H7, H10) -----

    [ObservableProperty]
    private bool _isPaletteOpen;

    [ObservableProperty]
    private string _paletteText = "";

    [ObservableProperty]
    private PaletteCommand? _selectedPaletteCommand;

    public ObservableCollection<PaletteCommand> PaletteResults { get; } = new();

    private List<PaletteCommand>? _palette;

    private List<PaletteCommand> AllCommands() => _palette ??= new List<PaletteCommand>
    {
        new("Home: the steps from photos to a map", "View", "Alt+Home", GoHomeCommand),
        new("Add photos", "Add", "Ctrl+O", AddPhotosCommand),
        new("Add folder", "Add", "Ctrl+Shift+O", AddFolderCommand),
        new("Show list", "View", "Ctrl+1", ShowListCommand),
        new("Show grid", "View", "Ctrl+2", ShowGridCommand),
        new("Show map", "View", "Ctrl+3", ShowMapCommand),
        new("Figures for papers", "View", "Ctrl+4", OpenFiguresCommand),
        new("Field days: copy and name the photos of a field day", "View", "", OpenFieldDaysCommand),
        new("Get published records from GBIF for this study", "Figures", "", Figures.FetchKnownCommand),
        new("Save everything for the paper (zip)", "Figures", "", Figures.SavePackCommand),
        new("Save voucher sheets (PDF)", "Figures", "", Figures.SaveVouchersCommand),
        new("Save the spread over time as an animation (GIF)", "Figures", "", Figures.SaveAnimationCommand),
        new("Copy a paragraph for the methods section", "Figures", "", Figures.CopyMethodsCommand),
        new("Figures in the Studio layout (one figure, every option beside it)", "Figures", "Ctrl+Shift+1", OpenFiguresInCommand, "Studio"),
        new("Figures in the Wizard layout (three steps)", "Figures", "Ctrl+Shift+2", OpenFiguresInCommand, "Wizard"),
        new("Figures in the Study layout (several figures, records table, sharing)", "Figures", "Ctrl+Shift+3", OpenFiguresInCommand, "Study"),
        new("Add photos to the figure from the library", "Figures", "", Figures.ChooseFromLibraryCommand),
        new("Add photo files from this PC to the figure", "Figures", "", Figures.AddPhotoFilesCommand),
        new("Show selected photo on the map", "View", "Ctrl+M", ShowSelectedOnMapCommand),
        new("Open the large viewer", "View", "F11", OpenViewerCommand),
        new("Inspect the evidence", "View", "Ctrl+I", OpenInspectorCommand),
        new("Search", "Find", "Ctrl+F", FocusSearchCommand),
        new("Search by content on or off", "Find", "Ctrl+Shift+F", ToggleContentSearchCommand),
        new("Select all photos in the list", "Select", "Ctrl+A", SelectAllCommand),
        new("Mark reviewed on or off", "Review", "Ctrl+R", ToggleReviewedCommand),
        new("Mark as original (you know it)", "Review", "", SetLabelCommand, "Original"),
        new("Mark as edited (you know it)", "Review", "", SetLabelCommand, "Edited"),
        new("Favourite on or off", "Organise", "Ctrl+D", ToggleFavouriteCommand),
        new("Rate 1 star", "Organise", "Ctrl+Alt+1", SetRatingCommand, 1),
        new("Rate 3 stars", "Organise", "Ctrl+Alt+3", SetRatingCommand, 3),
        new("Rate 5 stars", "Organise", "Ctrl+Alt+5", SetRatingCommand, 5),
        new("New album with the selected photos", "Organise", "", NewAlbumWithSelectionCommand),
        new("Rename files by pattern", "Files", "F2", OpenRenameCommand),
        new("Check again", "Checks", "", RecheckCommand),
        new("Check the selected photos again", "Checks", "", RecheckSelectionCommand),
        new("Place on the map by hand", "Location", "", PlaceOnMapCommand),
        new("Find locations from a location history", "Location", "Ctrl+L", OpenMatchCommand),
        new("Clear added locations", "Location", "", ClearLocationCommand),
        new("Export the list to Excel", "Export", "Ctrl+E", ExportCommand),
        new("Export without location columns", "Export", "", ExportWithoutLocationCommand),
        new("PDF report of the selected photos", "Export", "Ctrl+P", PdfReportCommand),
        new("Evidence package (zip)", "Export", "", EvidencePackageCommand),
        new("Copies without location", "Export", "", PrivacyCopyCommand),
        new("Copies with location written in", "Export", "", LocationCopyCommand),
        new("Export map for Google Earth (KMZ)", "Export", "", ExportMapCommand, "kmz"),
        new("Export map as a web page", "Export", "", ExportMapCommand, "html"),
        new("Remove from library", "Files", "Delete", RemoveFromLibraryCommand),
        new("Undo", "Edit", "Ctrl+Z", UndoCommand),
        new("Analyse pictures now (text, content, place hints)", "AI", "", StartAnalysisCommand),
        new("Stop analysing pictures", "AI", "", StopAnalysisCommand),
        new("Back up the library", "Library", "", BackupLibraryCommand),
        new("Open another library", "Library", "", OpenLibraryCommand),
        new("Settings", "App", "Ctrl+,", OpenSettingsCommand),
        new("Take the tour", "Help", "F1", StartTourCommand),
        new("Show message history", "Help", "", OpenHistoryCommand),
    };

    [RelayCommand]
    private void OpenPalette()
    {
        PaletteText = "";
        FilterPalette();
        IsPaletteOpen = true;
    }

    partial void OnPaletteTextChanged(string value) => FilterPalette();

    private void FilterPalette()
    {
        var words = PaletteText.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        PaletteResults.Clear();
        foreach (var c in AllCommands().Where(c => words.All(w => c.Name.Contains(w, StringComparison.OrdinalIgnoreCase) ||
                                                              c.Group.Contains(w, StringComparison.OrdinalIgnoreCase))))
        {
            PaletteResults.Add(c);
        }

        SelectedPaletteCommand = PaletteResults.FirstOrDefault();
    }

    [RelayCommand]
    private void RunPaletteCommand(PaletteCommand? command)
    {
        var c = command ?? SelectedPaletteCommand;
        IsPaletteOpen = false;
        if (c != null && c.Command.CanExecute(c.Parameter))
        {
            c.Command.Execute(c.Parameter);
        }
    }

    public void MovePaletteSelection(int step)
    {
        if (PaletteResults.Count == 0)
        {
            return;
        }

        var i = SelectedPaletteCommand == null ? -1 : PaletteResults.IndexOf(SelectedPaletteCommand);
        SelectedPaletteCommand = PaletteResults[Math.Clamp(i + step, 0, PaletteResults.Count - 1)];
    }

    [RelayCommand]
    private void ToggleContentSearch()
    {
        SearchByContent = !SearchByContent;
        Ui.FocusSearch();
    }

    [ObservableProperty]
    private bool _isHistoryOpen;

    [RelayCommand]
    private void OpenHistory() => IsHistoryOpen = true;

    // ----- Large viewer: zoom, pan, loupe, adjustments, rotation (Sherloq's visual inspection) -----

    [ObservableProperty]
    private bool _isViewerOpen;

    [ObservableProperty]
    private Bitmap? _viewerImage;

    [ObservableProperty]
    private string _viewerStatus = "";

    [ObservableProperty]
    private int _viewerRotation;

    [ObservableProperty]
    private bool _loupeOn;

    [ObservableProperty]
    private double _brightness;

    [ObservableProperty]
    private double _contrast;

    [ObservableProperty]
    private string _channel = "All";

    [ObservableProperty]
    private bool _invert;

    [ObservableProperty]
    private bool _equalise;

    public IReadOnlyList<string> Channels { get; } = new[] { "All", "Red", "Green", "Blue", "Brightness only" };

    public bool HasAdjustments => Brightness != 0 || Contrast != 0 || Channel != "All" || Invert || Equalise;

    private CancellationTokenSource? _viewerCts;
    private string? _viewerPath;

    [RelayCommand]
    private void OpenViewer()
    {
        if (SelectedPhoto == null)
        {
            return;
        }

        IsViewerOpen = true;
        LoadViewer();
    }

    [RelayCommand]
    private void CloseViewer()
    {
        IsViewerOpen = false;
        _viewerCts?.Cancel();
        ViewerImage = null;
        _viewerPath = null;
    }

    [RelayCommand]
    private void RotateViewer() => ViewerRotation = (ViewerRotation + 90) % 360;

    [RelayCommand]
    private void ResetAdjustments()
    {
        Brightness = 0;
        Contrast = 0;
        Channel = "All";
        Invert = false;
        Equalise = false;
    }

    private bool _keepViewer;

    partial void OnViewerRotationChanged(int value)
    {
        if (!_keepViewer)
        {
            LoadViewer();
        }
    }

    partial void OnBrightnessChanged(double value) => LoadViewer();
    partial void OnContrastChanged(double value) => LoadViewer();
    partial void OnChannelChanged(string value) => LoadViewer();
    partial void OnInvertChanged(bool value) => LoadViewer();
    partial void OnEqualiseChanged(bool value) => LoadViewer();

    /// <summary>Full resolution (up to 6000 px) for looking closely; adjustments re-render a copy after a short pause.</summary>
    private void LoadViewer()
    {
        OnPropertyChanged(nameof(HasAdjustments));
        if (!IsViewerOpen || SelectedPhoto is not { } p)
        {
            return;
        }

        _viewerCts?.Cancel();
        var cts = _viewerCts = new CancellationTokenSource();
        var adjust = HasAdjustments;
        if (_viewerPath != p.FilePath)
        {
            ViewerImage = p.Preview;
            _keepViewer = true;
            ViewerRotation = 0;
            _keepViewer = false;
        }

        var (b, c, ch, inv, eq, rot) = (Brightness, Contrast, Channel, Invert, Equalise, ViewerRotation);

        _viewerPath = p.FilePath;
        ViewerStatus = "Loading the full picture...";
        _ = Task.Run(async () =>
        {
            try
            {
                if (adjust || rot != 0)
                {
                    await Task.Delay(200, cts.Token);
                }

                using var image = ThumbnailRenderer.Open(p.FilePath, 0) ?? throw new InvalidOperationException("This file cannot be shown.");
                if (Math.Max(image.Width, image.Height) > 6000)
                {
                    image.Resize(new MagickGeometry(6000, 6000));
                }

                if (adjust)
                {
                    image.ColorSpace = ColorSpace.sRGB;
                    if (ch == "Brightness only")
                    {
                        image.Grayscale(PixelIntensityMethod.Rec709Luma);
                    }
                    else if (ch is "Red" or "Green" or "Blue")
                    {
                        // one colour channel as grey: retouching often shows in one channel
                        var channel = ch switch { "Red" => ImageMagick.Channels.Red, "Green" => ImageMagick.Channels.Green, _ => ImageMagick.Channels.Blue };
                        using var sep = (MagickImage)image.Separate(channel).First();
                        sep.ColorSpace = ColorSpace.Gray;
                        image.Composite(sep, CompositeOperator.Copy);
                    }

                    if (eq)
                    {
                        image.Equalize();
                    }

                    if (b != 0 || c != 0)
                    {
                        image.BrightnessContrast(new Percentage(b), new Percentage(c));
                    }

                    if (inv)
                    {
                        image.Negate();
                    }
                }

                if (rot != 0)
                {
                    image.Rotate(rot); // turned for looking only
                }

                var bytes = image.ToByteArray(MagickFormat.Bmp);
                var w = image.Width;
                var h = image.Height;
                cts.Token.ThrowIfCancellationRequested();
                Post(() =>
                {
                    if (!cts.IsCancellationRequested)
                    {
                        using var ms = new MemoryStream(bytes);
                        ViewerImage = new Bitmap(ms);
                        ViewerStatus = $"{w} × {h} pixels{(adjust ? ", adjusted for looking only (the file is not changed)" : "")}";
                    }
                });
            }
            catch (OperationCanceledException)
            {
                // a newer request
            }
            catch (Exception ex) when (ex is MagickException or IOException or InvalidOperationException)
            {
                Post(() => ViewerStatus = ex.Message);
            }
        });
    }

    internal void ViewerPhotoChanged()
    {
        if (IsViewerOpen)
        {
            LoadViewer();
        }
    }
}
