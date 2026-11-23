using System.ComponentModel;
using BruTile.Cache;
using BruTile.Predefined;
using BruTile.Web;
using Mapsui;
using Mapsui.Extensions;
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
        _map.Navigator.ViewportChanged += (_, _) =>
        {
            OnViewportChanged();
            if (_vm.SelectedPhoto?.Record.AccuracyM is > 0)
            {
                RefreshSelection(); // the accuracy circle is drawn in pixels: resize it with the zoom
            }

            ViewportMoved?.Invoke(this, EventArgs.Empty);
        };

        vm.PhotosChanged += (_, _) => RefreshPhotos(force: true);
        vm.PropertyChanged += OnVmPropertyChanged;
        RefreshPhotos(force: true);
    }

    /// <summary>Any pan or zoom: the view re-places the photo card.</summary>
    public event EventHandler? ViewportMoved;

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
        _vm.MapPopup.GroupsChanged();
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
            if (p.Record.AccuracyM is > 0 and var acc)
            {
                // GPS accuracy as a circle: metres on the ground are 1/cos(latitude) Mercator units
                var (ax, ay) = SphericalMercator.FromLonLat(p.Record.Longitude!.Value, p.Record.Latitude!.Value);
                var radiusPx = acc / Math.Cos(p.Record.Latitude!.Value * Math.PI / 180) / Resolution;
                if (radiusPx >= 6)
                {
                    var circle = new PointFeature(ax, ay);
                    circle.Styles.Add(new SymbolStyle
                    {
                        SymbolType = SymbolType.Ellipse,
                        SymbolScale = Math.Min(radiusPx * 2 / 32, 200),
                        Fill = new Brush(Color.FromArgb(40, 0, 95, 184)),
                        Outline = new Pen(Color.FromArgb(160, 0, 95, 184), 1.5),
                    });
                    list.Add(circle);
                }
            }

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

    /// <summary>Screen position (pixels in the map control) of a map coordinate.</summary>
    public (double X, double Y) ScreenOf(double worldX, double worldY)
    {
        var p = _map.Navigator.Viewport.WorldToScreen(worldX, worldY);
        return (p.X, p.Y);
    }

    /// <summary>Radius in pixels of a drawn pin (Mapsui symbols are 32 px at scale 1), plus a little slack.</summary>
    private static double HitRadius(Cluster c) =>
        16 * (c.IsSingle ? 0.55 : 0.95 + Math.Min(0.6, Math.Log10(c.Count) * 0.35)) + 4;

    /// <summary>The pin or group under a screen point, if any (the nearest one when pins overlap).</summary>
    public Cluster? HitTest(double screenX, double screenY)
    {
        Cluster? best = null;
        var bestDistance = double.MaxValue;
        foreach (var c in _clusters)
        {
            var (x, y) = ScreenOf(c.X, c.Y);
            var d = Math.Sqrt((x - screenX) * (x - screenX) + (y - screenY) * (y - screenY));
            if (d <= HitRadius(c) && d < bestDistance)
            {
                best = c;
                bestDistance = d;
            }
        }

        return best;
    }

    /// <summary>The photos of a pin or group, oldest first.</summary>
    public List<PhotoItemViewModel> Members(Cluster c)
    {
        var ids = c.Ids.ToHashSet();
        return _vm.AllPhotos.Where(p => ids.Contains(p.Id)).OrderBy(p => p.Taken ?? DateTime.MaxValue).ThenBy(p => p.FileName).ToList();
    }

    public bool IsSameSpot(Cluster c)
    {
        var members = Members(c).Where(p => p.HasLocation)
            .Select(p => SphericalMercator.FromLonLat(p.Record.Longitude!.Value, p.Record.Latitude!.Value)).ToList();
        return members.Count > 0 &&
               members.Max(m => m.x) - members.Min(m => m.x) <= SameSpotMetres &&
               members.Max(m => m.y) - members.Min(m => m.y) <= SameSpotMetres;
    }

    /// <summary>The pointer moved over the map: show, keep or release the hover card.</summary>
    public void PointerAt(double screenX, double screenY)
    {
        if (HitTest(screenX, screenY) is { } c)
        {
            _vm.MapPopup.Hover(Members(c), IsSameSpot(c), c.X, c.Y);
        }
        else
        {
            _vm.MapPopup.PointerLeftPin();
        }
    }

    private void OnTapped(object? sender, MapEventArgs e)
    {
        var c = HitTest(e.ScreenPosition.X, e.ScreenPosition.Y);
        e.Handled = c != null;
        Tap(c);
    }

    /// <summary>A click on a pin pins its card; on a group it zooms in (or pins the card when zooming cannot split it).</summary>
    public void Tap(Cluster? c)
    {
        if (c == null)
        {
            _vm.MapPopup.Close(); // click on empty map
            return;
        }

        var members = Members(c);
        if (members.Count == 0)
        {
            return;
        }

        if (c.IsSingle || IsSameSpot(c))
        {
            var current = _vm.SelectedPhoto is { } sel && members.Contains(sel) ? sel : members[0];
            _vm.SelectById(current.Id);
            _vm.MapPopup.Pin(members, !c.IsSingle, c.X, c.Y, current.Id);
            return;
        }

        _vm.MapPopup.Close();
        var box = new MRect(c.MinX, c.MinY, c.MaxX, c.MaxY);
        _map.Navigator.ZoomToBox(box.Grow(Math.Max(box.Width, box.Height) * 0.3 + 50), MBoxFit.Fit, 300);
    }

    /// <summary>Current pins and groups (for tests).</summary>
    public IReadOnlyList<Cluster> Clusters => _clusters;

    public void ZoomToAll(long duration = 300)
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
            ZoomTo(points[0], duration);
            return;
        }

        var box = new MRect(points.Min(p => p.X), points.Min(p => p.Y), points.Max(p => p.X), points.Max(p => p.Y));
        var pad = Math.Max(box.Width, box.Height) * 0.15 + 500;
        _map.Navigator.ZoomToBox(box.Grow(pad), MBoxFit.Fit, duration);
        _zoomedOnce = true;
    }

    public void ShowPhoto(long id, long duration = 300)
    {
        var p = _vm.AllPhotos.FirstOrDefault(x => x.Id == id);
        if (p is { HasLocation: true })
        {
            ZoomTo(ToPoint(p.Record.Longitude!.Value, p.Record.Latitude!.Value), duration);
        }
    }

    private void ZoomTo(MPoint point, long duration = 300)
    {
        var res = _map.Navigator.Resolutions;
        var target = res.Count > 16 ? res[16] : (res.Count > 0 ? res[^1] : 2.4);
        _map.Navigator.CenterOnAndZoomTo(point, target, duration);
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
