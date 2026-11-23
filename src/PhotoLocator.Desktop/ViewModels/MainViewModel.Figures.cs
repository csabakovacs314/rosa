using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhotoLocator.Core.Figures;
using PhotoLocator.Desktop.Figures;

namespace PhotoLocator.Desktop.ViewModels;

/// <summary>
/// Maps for papers (off by default, so the app stays a simple photo checker) and the map in the photo details.
/// </summary>
public sealed partial class MainViewModel
{
    public FiguresViewModel Figures { get; }

    // ----- Turning maps for papers on, and choosing the layout -----

    public IReadOnlyList<string> FigureLayoutNames { get; } = new[]
    {
        "Off: photo checking only (simple)",
        "Studio: one figure, every option beside it",
        "Wizard: three steps, for a map now and then",
        "Study: a project with several figures and a records table, to share with colleagues",
    };

    private static readonly string[] FigureLayouts = { "Off", "Studio", "Wizard", "Study" };

    public int FigureLayoutIndex
    {
        get => Math.Max(0, Array.IndexOf(FigureLayouts, Settings.FigureLayout));
        set
        {
            if (value < 0 || value >= FigureLayouts.Length || FigureLayouts[value] == Settings.FigureLayout)
            {
                return;
            }

            Settings.FigureLayout = FigureLayouts[value];
            OnPropertyChanged();
            OnPropertyChanged(nameof(MapsForPapers));
            Figures.LayoutChanged();
            if (!MapsForPapers && IsFiguresOpen)
            {
                CloseFigures();
            }
        }
    }

    public bool MapsForPapers => Settings.FigureLayout != "Off";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowLibraryContent), nameof(ShowEmptyState))]
    private bool _isFiguresOpen;

    [RelayCommand]
    private void OpenFigures()
    {
        if (!MapsForPapers)
        {
            ShowMessage("Maps for papers are switched off.", "Turn them on in Settings > Maps for papers.", warning: false, "Settings", OpenSettingsCommand);
            return;
        }

        IsInspectorOpen = false;
        Figures.Open();
        IsFiguresOpen = true;
        if (Figures.IsWizardLayout)
        {
            Figures.Wizard.Start(SelectedItems.Count > 0 ? SelectedItems : null);
        }
    }

    [RelayCommand]
    private void CloseFigures()
    {
        Figures.Flush();
        Figures.Wizard.IsOpen = false;
        IsFiguresOpen = false;
    }

    /// <summary>From the library: the selected photos go onto a map (the wizard, or the current study).</summary>
    [RelayCommand]
    private void MakeMapOfSelection()
    {
        var photos = SelectedItems.Count > 0 ? SelectedItems.ToList() : SelectedPhoto is { } p ? new List<PhotoItemViewModel> { p } : new();
        if (!MapsForPapers)
        {
            OpenFigures();
            return;
        }

        if (Figures.IsWizardLayout)
        {
            Figures.Open();
            Figures.Wizard.Start(photos);
            return;
        }

        OpenFigures();
        var n = Figures.AddPhotos(photos);
        ShowMessage(n == 1 ? $"Added 1 photo to \"{Figures.CurrentStudy?.Name}\"." : $"Added {n} photos to \"{Figures.CurrentStudy?.Name}\".",
            photos.Count > n ? $"{photos.Count - n} left out: no location, or already in it." : "Their species comes from the first tag of each photo.", warning: n == 0);
    }

    // ----- The map in the photo details -----

    [ObservableProperty]
    private Bitmap? _detailsMap;

    [ObservableProperty]
    private string _detailsMapText = "";

    private int _detailsMapVersion;
    private static readonly double[] DetailsWidths = { 0.3, 0.8, 2, 6, 20, 80, 400, 2000 };

    public double DetailsMapKm
    {
        get => Settings.DetailsMapKm;
        set
        {
            Settings.DetailsMapKm = value;
            OnPropertyChanged();
            RenderDetailsMap();
        }
    }

    [RelayCommand]
    private void DetailsMapZoomIn() => DetailsMapKm = DetailsWidths.LastOrDefault(w => w < DetailsMapKm - 1e-6, DetailsWidths[0]);

    [RelayCommand]
    private void DetailsMapZoomOut() => DetailsMapKm = DetailsWidths.FirstOrDefault(w => w > DetailsMapKm + 1e-6, DetailsWidths[^1]);

    /// <summary>Street map tiles around the photo; the plain offline map when zoomed far out or without internet.</summary>
    internal void RenderDetailsMap()
    {
        var p = SelectedPhoto;
        var v = ++_detailsMapVersion;
        if (p is not { HasLocation: true } || SelectedItems.Count > 1)
        {
            DetailsMap = null;
            DetailsMapText = "";
            return;
        }

        var lat = p.Record.Latitude!.Value;
        var lon = p.Record.Longitude!.Value;
        var km = DetailsMapKm;
        var spec = new FigureSpec
        {
            WidthCm = 11.5, HeightCm = 7.2, CentreLat = lat, CentreLon = lon, WidthKm = km, AutoArea = false,
            BaseMap = km > 150 ? BaseMapKind.Plain : BaseMapKind.Street, Legend = false, ScaleBar = false, NorthArrow = false,
            Inset = false, Frame = false, PlaceLabels = km > 150, MarkerSizePt = 9, FontSizePt = 8,
        };
        var input = new FigureInput
        {
            Spec = spec, Groups = Array.Empty<GroupStyle>(), Locator = true, LocatorAccuracyM = p.Record.AccuracyM,
            Points = new[] { new FigurePoint(1, "", lat, lon, null, null, "", null, null, p.Id) },
        };
        DetailsMapText = km < 1 ? $"{km * 1000:0} m across" : $"{km:0.#} km across";
        _ = Task.Run(async () =>
        {
            // arrow keys through a list: draw only the photo the person stops at
            await Task.Delay(150).ConfigureAwait(false);
            if (v != _detailsMapVersion)
            {
                return;
            }

            for (var attempt = 0; attempt < 2; attempt++)
            {
                var (bmp, layout) = FigureRenderer.Raster(input, 2f);
                using (bmp)
                using (var img = SkiaSharp.SKImage.FromBitmap(bmp))
                using (var data = img.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100))
                {
                    var bytes = data.ToArray();
                    Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                    {
                        if (v == _detailsMapVersion)
                        {
                            using var ms = new MemoryStream(bytes);
                            DetailsMap = new Bitmap(ms);
                        }
                    });
                }

                if (layout.MissingTiles == 0 || attempt == 1)
                {
                    break;
                }

                var failed = await TileFetcher.Shared.EnsureAsync(spec.BaseMap, layout.Tiles.ToList()).ConfigureAwait(false);
                if (v != _detailsMapVersion)
                {
                    return;
                }

                if (failed == layout.Tiles.Count)
                {
                    // no internet: the offline map
                    spec.BaseMap = BaseMapKind.Plain;
                    spec.PlaceLabels = true;
                }
            }
        });
    }

    /// <summary>The larger map: the library map, centred on the photo.</summary>
    [RelayCommand]
    private void ShowDetailsOnMap()
    {
        if (SelectedPhoto is { HasLocation: true } p)
        {
            ShowMap();
            _ui.ShowOnMap(p.Id);
        }
    }
}
