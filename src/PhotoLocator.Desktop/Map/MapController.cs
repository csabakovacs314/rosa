using System.ComponentModel;
using BruTile.Cache;
using BruTile.Predefined;
using BruTile.Web;
using Mapsui;
using Mapsui.Layers;
using Mapsui.Projections;
using Mapsui.Styles;
using Mapsui.Tiling.Layers;
using PhotoLocator.Core.Models;
using PhotoLocator.Desktop.ViewModels;
using MapsuiMap = Mapsui.Map;

namespace PhotoLocator.Desktop.Map;

/// <summary>Keeps the Mapsui map in step with the view model: photo pins, selection, taps.</summary>
public sealed class MapController
{
    private const string IdField = "id";
    private static readonly Color Ink = Color.FromString("#3B3B3B");
    private static readonly Color Amber = Color.FromString("#9D5D00");
    private static readonly Color Accent = Color.FromString("#005FB8");

    private readonly MapsuiMap _map;
    private readonly MainViewModel _vm;
    private readonly MemoryLayer _photos = new("Photos");
    private readonly MemoryLayer _selected = new("Selected");
    private bool _zoomedOnce;

    public MapController(MapsuiMap map, MainViewModel vm)
    {
        _map = map;
        _vm = vm;
        _map.BackColor = Color.FromString("#E8EEF2");
        _map.Layers.Add(CreateTileLayer());
        _photos.Style = null;
        _selected.Style = null;
        _map.Layers.Add(_photos);
        _map.Layers.Add(_selected);
        _map.Tapped += OnTapped;

        vm.PhotosChanged += (_, _) => RefreshPhotos();
        vm.PropertyChanged += OnVmPropertyChanged;
        RefreshPhotos();
    }

    public static string UserAgent => $"PhotoLocator/{AppPaths.Version} (desktop; personal use)";

    private static TileLayer CreateTileLayer()
    {
        // OpenStreetMap tiles with a disk cache, as the OSM tile policy asks (light use, caching, attribution).
        var source = new HttpTileSource(
            new GlobalSphericalMercator(),
            "https://tile.openstreetmap.org/{z}/{x}/{y}.png",
            name: "OpenStreetMap",
            persistentCache: new FileCache(AppPaths.TileCacheFolder, "png", TimeSpan.FromDays(30)),
            // Attribution is shown by the window as a clickable, keyboard-reachable button.
            configureHttpRequestMessage: r => r.Headers.TryAddWithoutValidation("User-Agent", UserAgent));
        return new TileLayer(source) { Name = "OpenStreetMap" };
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.SelectedPhoto))
        {
            RefreshSelection();
        }
    }

    private void RefreshPhotos()
    {
        var features = new List<IFeature>();
        foreach (var p in _vm.Photos.Where(p => p.HasLocation))
        {
            var f = new PointFeature(ToPoint(p.Record.Longitude!.Value, p.Record.Latitude!.Value));
            f[IdField] = p.Id;
            f.Styles.Add(new SymbolStyle
            {
                SymbolType = SymbolType.Ellipse,
                SymbolScale = 0.55,
                Fill = new Brush(p.Record.Verdict == Verdict.EditSigns ? Amber : Ink),
                Outline = new Pen(Color.White, 2.5),
            });
            features.Add(f);
        }

        _photos.Features = features;
        _photos.FeaturesWereModified();
        RefreshSelection();
        _map.RefreshGraphics();
    }

    private void RefreshSelection()
    {
        var list = new List<IFeature>();
        if (_vm.SelectedPhoto is { HasLocation: true } p)
        {
            var f = new PointFeature(ToPoint(p.Record.Longitude!.Value, p.Record.Latitude!.Value));
            f[IdField] = p.Id;
            f.Styles.Add(new SymbolStyle
            {
                SymbolType = SymbolType.Ellipse,
                SymbolScale = 0.9,
                Fill = new Brush(Accent),
                Outline = new Pen(Color.White, 4),
            });
            list.Add(f);
        }

        _selected.Features = list;
        _selected.FeaturesWereModified();
        _map.RefreshGraphics();
    }

    private void OnTapped(object? sender, MapEventArgs e)
    {
        var info = e.GetMapInfo(new ILayer[] { _selected, _photos });
        if (info?.Feature?[IdField] is long id)
        {
            _vm.SelectById(id);
            e.Handled = true;
        }
    }

    public void ZoomToAll()
    {
        var points = _vm.Photos.Where(p => p.HasLocation)
            .Select(p => ToPoint(p.Record.Longitude!.Value, p.Record.Latitude!.Value))
            .ToList();
        if (points.Count == 0)
        {
            // Europe as a neutral start
            var (x, y) = SphericalMercator.FromLonLat(5, 50);
            _map.Navigator.CenterOnAndZoomTo(new MPoint(x, y), _map.Navigator.Resolutions.Count > 4 ? _map.Navigator.Resolutions[4] : 10000);
            return;
        }

        if (points.Count == 1)
        {
            ZoomTo(points[0]);
            return;
        }

        var box = new MRect(points.Min(p => p.X), points.Min(p => p.Y), points.Max(p => p.X), points.Max(p => p.Y));
        var pad = Math.Max(box.Width, box.Height) * 0.15 + 500;
        _map.Navigator.ZoomToBox(box.Grow(pad), MBoxFit.Fit, 300);
        _zoomedOnce = true;
    }

    public void ShowPhoto(long id)
    {
        var p = _vm.AllPhotos.FirstOrDefault(x => x.Id == id);
        if (p is { HasLocation: true })
        {
            ZoomTo(ToPoint(p.Record.Longitude!.Value, p.Record.Latitude!.Value));
        }
    }

    private void ZoomTo(MPoint point)
    {
        var res = _map.Navigator.Resolutions;
        var target = res.Count > 16 ? res[16] : (res.Count > 0 ? res[^1] : 2.4);
        _map.Navigator.CenterOnAndZoomTo(point, target, 300);
        _zoomedOnce = true;
    }

    private static MPoint ToPoint(double lon, double lat)
    {
        var (x, y) = SphericalMercator.FromLonLat(lon, lat);
        return new MPoint(x, y);
    }

    public void ZoomIn() => _map.Navigator.ZoomIn(200);

    public void ZoomOut() => _map.Navigator.ZoomOut(200);

    public void EnsureInitialView()
    {
        if (!_zoomedOnce)
        {
            ZoomToAll();
        }
    }
}
