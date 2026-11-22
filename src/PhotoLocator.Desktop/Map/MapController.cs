using System.ComponentModel;
using BruTile.Cache;
using BruTile.Predefined;
using BruTile.Web;
using Mapsui;
using Mapsui.Layers;
using Mapsui.Projections;
using Mapsui.Styles;
using Mapsui.Tiling.Layers;
using PhotoLocator.Core.Clustering;
using PhotoLocator.Core.Models;
using PhotoLocator.Desktop.ViewModels;
using MapsuiMap = Mapsui.Map;

namespace PhotoLocator.Desktop.Map;

/// <summary>Keeps the Mapsui map in step with the view model: clustered photo pins, selection, taps.</summary>
public sealed class MapController
{
    private const string IdsField = "ids";

    /// <summary>Pins closer than this many screen pixels are merged into one numbered pin.</summary>
    public const double ClusterCellPixels = 64;

    /// <summary>Photos within this many metres of each other count as "the same spot".</summary>
    private const double SameSpotMetres = 3;

    private static readonly Color Ink = Color.FromString("#3B3B3B");
    private static readonly Color Amber = Color.FromString("#9D5D00");
    private static readonly Color Accent = Color.FromString("#005FB8");

    private readonly MapsuiMap _map;
    private readonly MainViewModel _vm;
    private readonly MemoryLayer _photos = new("Photos");
    private readonly MemoryLayer _selected = new("Selected");
    private double _clusteredAtResolution = double.NaN;
    private List<Cluster> _clusters = new();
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
        _map.Navigator.ViewportChanged += (_, _) => OnViewportChanged();

        vm.PhotosChanged += (_, _) => RefreshPhotos(force: true);
        vm.PropertyChanged += OnVmPropertyChanged;
        RefreshPhotos(force: true);
    }

    public static string UserAgent => $"PhotoLocator/{AppPaths.Version} (desktop; personal use)";

    /// <summary>Number of pins currently drawn (clusters count once). Used by tests.</summary>
    public int PinCount { get; private set; }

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

    private double Resolution =>
        _map.Navigator.Viewport.Resolution is > 0 and var r && !double.IsInfinity(r) ? r : 10000;

    private void OnViewportChanged()
    {
        // The grid is anchored at the origin, so only a zoom change needs new clusters.
        if (Math.Abs(Resolution - _clusteredAtResolution) > Resolution * 1e-6)
        {
            RefreshPhotos(force: false);
        }
    }

    private void RefreshPhotos(bool force)
    {
        var resolution = Resolution;
        if (!force && Math.Abs(resolution - _clusteredAtResolution) <= resolution * 1e-6)
        {
            return;
        }

        _clusteredAtResolution = resolution;
        var points = _vm.Photos.Where(p => p.HasLocation).Select(p =>
        {
            var (x, y) = SphericalMercator.FromLonLat(p.Record.Longitude!.Value, p.Record.Latitude!.Value);
            return new ClusterPoint(p.Id, x, y, p.Record.Verdict == Verdict.EditSigns);
        });

        var clusters = GridClusterer.Cluster(points, ClusterCellPixels * resolution);
        _clusters = clusters;
        var features = new List<IFeature>(clusters.Count);
        foreach (var c in clusters)
        {
            var f = new PointFeature(c.X, c.Y);
            f[IdsField] = c.Ids.ToArray();
            f.Styles.Add(c.IsSingle ? SingleStyle(c.FlaggedCount > 0) : ClusterStyle(c));
            if (!c.IsSingle)
            {
                f.Styles.Add(CountLabel(c.Count));
            }

            features.Add(f);
        }

        PinCount = features.Count;
        _photos.Features = features;
        _photos.FeaturesWereModified();
        RefreshSelection();
        _map.RefreshGraphics();
    }

    private static SymbolStyle SingleStyle(bool flagged) => new()
    {
        SymbolType = SymbolType.Ellipse,
        SymbolScale = 0.55,
        Fill = new Brush(flagged ? Amber : Ink),
        Outline = new Pen(Color.White, 2.5),
    };

    private static SymbolStyle ClusterStyle(Cluster c) => new()
    {
        SymbolType = SymbolType.Ellipse,
        SymbolScale = 0.95 + Math.Min(0.6, Math.Log10(c.Count) * 0.35),
        Fill = new Brush(Ink),
        // An amber ring means at least one photo in the group has edit signs.
        Outline = new Pen(c.FlaggedCount > 0 ? Amber : Color.White, c.FlaggedCount > 0 ? 4 : 3),
    };

    private static LabelStyle CountLabel(int count) => new()
    {
        Text = count > 999 ? "999+" : count.ToString(System.Globalization.CultureInfo.InvariantCulture),
        ForeColor = Color.White,
        BackColor = new Brush(Color.Transparent),
        Font = new Font { Size = 13, Bold = true },
        HorizontalAlignment = LabelStyle.HorizontalAlignmentEnum.Center,
        VerticalAlignment = LabelStyle.VerticalAlignmentEnum.Center,
        CollisionDetection = false,
    };

    private void RefreshSelection()
    {
        var list = new List<IFeature>();
        if (_vm.SelectedPhoto is { HasLocation: true } p)
        {
            var group = _clusters.FirstOrDefault(c => !c.IsSingle && c.Ids.Contains(p.Id));
            if (group != null)
            {
                // Selected photo is inside a group: ring the group so its number stays readable.
                var ring = new PointFeature(group.X, group.Y);
                ring[IdsField] = group.Ids.ToArray();
                ring.Styles.Add(new SymbolStyle
                {
                    SymbolType = SymbolType.Ellipse,
                    SymbolScale = ClusterStyle(group).SymbolScale + 0.35,
                    Fill = new Brush(Color.Transparent),
                    Outline = new Pen(Accent, 4),
                });
                list.Add(ring);
            }
            else
            {
                var (x, y) = SphericalMercator.FromLonLat(p.Record.Longitude!.Value, p.Record.Latitude!.Value);
                var f = new PointFeature(x, y);
                f[IdsField] = new[] { p.Id };
                f.Styles.Add(new SymbolStyle
                {
                    SymbolType = SymbolType.Ellipse,
                    SymbolScale = 0.6,
                    Fill = new Brush(Accent),
                    Outline = new Pen(Color.White, 3),
                });
                list.Add(f);
            }
        }

        _selected.Features = list;
        _selected.FeaturesWereModified();
        _map.RefreshGraphics();
    }

    private void OnTapped(object? sender, MapEventArgs e)
    {
        var info = e.GetMapInfo(new ILayer[] { _photos, _selected });
        if (info?.Feature?[IdsField] is not long[] ids || ids.Length == 0)
        {
            return;
        }

        e.Handled = true;
        if (ids.Length == 1)
        {
            _vm.SelectById(ids[0]);
            return;
        }

        var members = _vm.AllPhotos.Where(p => ids.Contains(p.Id) && p.HasLocation)
            .Select(p => SphericalMercator.FromLonLat(p.Record.Longitude!.Value, p.Record.Latitude!.Value))
            .ToList();
        var box = new MRect(members.Min(m => m.x), members.Min(m => m.y), members.Max(m => m.x), members.Max(m => m.y));
        if (box.Width <= SameSpotMetres && box.Height <= SameSpotMetres)
        {
            // Zooming in cannot split photos taken on the same spot: select the first and say so.
            _vm.SelectById(ids[0]);
            _vm.ShowInfo($"{ids.Length} photos were taken at this spot.",
                "They are all in the list. Sort the list by Coordinates to see them together.");
            return;
        }

        _map.Navigator.ZoomToBox(box.Grow(Math.Max(box.Width, box.Height) * 0.3 + 50), MBoxFit.Fit, 300);
    }

    public void ZoomToAll()
    {
        var points = _vm.Photos.Where(p => p.HasLocation)
            .Select(p => ToPoint(p.Record.Longitude!.Value, p.Record.Latitude!.Value))
            .ToList();
        if (points.Count == 0)
        {
            // Europe as a neutral start
            var res = _map.Navigator.Resolutions;
            _map.Navigator.CenterOnAndZoomTo(ToPoint(5, 50), res.Count > 4 ? res[4] : 10000);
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
