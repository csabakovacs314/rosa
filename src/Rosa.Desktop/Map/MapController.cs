using System.ComponentModel;
using BruTile.Cache;
using BruTile.Predefined;
using BruTile.Web;
using Mapsui;
using Mapsui.Extensions;
using Mapsui.Layers;
using Mapsui.Nts;
using Mapsui.Projections;
using Mapsui.Styles;
using Mapsui.Tiling.Layers;
using Rosa.Core.Clustering;
using Rosa.Core.Models;
using Rosa.Desktop.ViewModels;
using NetTopologySuite.Geometries;
using MapsuiMap = Mapsui.Map;

namespace Rosa.Desktop.Map;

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
    private readonly MemoryLayer _route = new("Route");
    private readonly MemoryLayer _cone = new("Direction");
    private readonly MemoryLayer _track = new("History track");
    private readonly MemoryLayer _preview = new("Proposed positions");
    private string _layerName = "";
    private int _keyboardIndex = -1;

    /// <summary>Colours for the day lines of the route, distinct also for colour-blind people (Okabe-Ito).</summary>
    private static readonly Color[] RouteColours =
    {
        Color.FromString("#0072B2"), Color.FromString("#D55E00"), Color.FromString("#009E73"),
        Color.FromString("#CC79A7"), Color.FromString("#E69F00"), Color.FromString("#56B4E9"),
    };
    private double _clusteredAtResolution = double.NaN;
    private List<Cluster> _clusters = new();
    private bool _zoomedOnce;

    public MapController(MapsuiMap map, MainViewModel vm)
    {
        _map = map;
        _vm = vm;
        _map.BackColor = Color.FromString("#E8EEF2");
        SetBaseLayer(vm.MapLayer);
        _photos.Style = null;
        _selected.Style = null;
        _route.Style = null;
        _cone.Style = null;
        _track.Style = null;
        _preview.Style = null;
        _map.Layers.Add(_track);
        _map.Layers.Add(_route);
        _map.Layers.Add(_cone);
        _map.Layers.Add(_photos);
        _map.Layers.Add(_selected);
        _map.Layers.Add(_preview);
        vm.Match.PreviewChanged += RefreshPreview;
        vm.MapGoTo += GoTo;
        vm.MapCentre = () =>
        {
            var v = _map.Navigator.Viewport;
            var (lon, lat) = SphericalMercator.ToLonLat(v.CenterX, v.CenterY);
            return (lat, lon, v.Resolution);
        };
        _map.Tapped += OnTapped;
        _map.Navigator.ViewportChanged += (_, _) =>
        {
            OnViewportChanged();
            if (_vm.SelectedPhoto?.Record.AccuracyM is > 0 || _vm.SelectedPhoto?.Record.DirectionDeg != null)
            {
                RefreshSelection(); // the accuracy circle and the direction cone are sized in pixels: resize them with the zoom
            }

            ViewportMoved?.Invoke(this, EventArgs.Empty);
        };

        vm.PhotosChanged += (_, _) =>
        {
            RefreshPhotos(force: true);
            RefreshRoute();
        };
        vm.PropertyChanged += OnVmPropertyChanged;
        RefreshPhotos(force: true);
        RefreshRoute();
    }

    /// <summary>Any pan or zoom: the view re-places the photo card.</summary>
    public event EventHandler? ViewportMoved;

    public static string UserAgent => $"ROSA/{AppPaths.Version} (desktop; research use)";

    /// <summary>Number of pins currently drawn (clusters count once). Used by tests.</summary>
    public int PinCount { get; private set; }

    /// <summary>The background map: Street (OpenStreetMap), Terrain (OpenTopoMap) or Satellite (EOX Sentinel-2 cloudless).</summary>
    public string BaseLayer => _layerName;

    /// <summary>Set from Settings: the user's own MapTiler key (their account, their terms), or null for OpenStreetMap.</summary>
    public static string? MapTilerKey { get; set; }

    /// <summary>The street map's tile address: MapTiler with the user's key, else OpenStreetMap's own tile servers.</summary>
    public static string StreetTileUrl => MapTilerKey is { Length: > 0 } key
        ? "https://api.maptiler.com/maps/streets-v4/256/{z}/{x}/{y}.png?key=" + Uri.EscapeDataString(key.Trim())
        : "https://tile.openstreetmap.org/{z}/{x}/{y}.png";

    public void SetBaseLayer(string name, bool force = false)
    {
        if (name == _layerName && !force)
        {
            return;
        }

        // Each tile server gets its own disk cache, light use and a clear User-Agent, as their tile policies ask.
        // Attribution is shown by the window as a clickable, keyboard-reachable button.
        HttpTileSource source = name switch
        {
            "Terrain" => new HttpTileSource(new GlobalSphericalMercator(0, 17),
                "https://{s}.tile.opentopomap.org/{z}/{x}/{y}.png", new[] { "a", "b", "c" }, name: "OpenTopoMap",
                persistentCache: new FileCache(Path.Combine(AppPaths.TileCacheFolder, "topo"), "png", TimeSpan.FromDays(30)),
                configureHttpRequestMessage: r => r.Headers.TryAddWithoutValidation("User-Agent", UserAgent)),
            "Satellite" => new HttpTileSource(new GlobalSphericalMercator(0, 16),
                "https://tiles.maps.eox.at/wmts/1.0.0/s2cloudless-2020_3857/default/g/{z}/{y}/{x}.jpg", name: "Sentinel-2 cloudless",
                persistentCache: new FileCache(Path.Combine(AppPaths.TileCacheFolder, "s2"), "jpg", TimeSpan.FromDays(90)),
                configureHttpRequestMessage: r => r.Headers.TryAddWithoutValidation("User-Agent", UserAgent)),
            _ => new HttpTileSource(new GlobalSphericalMercator(),
                StreetTileUrl, name: MapTilerKey is { Length: > 0 } ? "MapTiler" : "OpenStreetMap",
                persistentCache: new FileCache(MapTilerKey is { Length: > 0 } ? Path.Combine(AppPaths.TileCacheFolder, "maptiler") : AppPaths.TileCacheFolder, "png", TimeSpan.FromDays(30)),
                configureHttpRequestMessage: r => r.Headers.TryAddWithoutValidation("User-Agent", UserAgent)),
        };
        var layer = new TileLayer(source) { Name = "Base" };
        var old = _map.Layers.FirstOrDefault(l => l.Name == "Base");
        if (old != null)
        {
            _map.Layers.Remove(old);
        }

        _map.Layers.Insert(0, layer);
        _layerName = name is "Terrain" or "Satellite" ? name : "Street";
        _map.RefreshGraphics();
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.SelectedPhoto):
                RefreshSelection();
                break;
            case nameof(MainViewModel.MapLayer):
                SetBaseLayer(_vm.MapLayer);
                break;
            case nameof(MainViewModel.MapTilerKey):
                SetBaseLayer(_vm.MapLayer, force: true);
                break;
            case nameof(MainViewModel.ShowRoute):
                RefreshRoute();
                break;
        }
    }

    /// <summary>Moves the map to a place at a resolution in metres per pixel (20: a town).</summary>
    private (double Lat, double Lon, double Resolution)? _pendingGoTo;

    public void GoTo(double lat, double lon, double resolution)
    {
        if (!HasViewport)
        {
            _pendingGoTo = (lat, lon, resolution);
            return;
        }

        var (x, y) = SphericalMercator.FromLonLat(lon, lat);
        _map.Navigator.CenterOnAndZoomTo(new MPoint(x, y), resolution, 300);
    }

    /// <summary>True once the map knows its size on screen (before that, positions on screen mean nothing).</summary>
    public bool HasViewport => _map.Navigator.Viewport is { Width: > 0, Height: > 0, Resolution: > 0 };

    /// <summary>For test messages: what the map knows of its size and zoom.</summary>
    public string ViewportText
    {
        get
        {
            var v = _map.Navigator.Viewport;
            return $"viewport {v.Width:0}x{v.Height:0}, resolution {v.Resolution:0.##}, pending zoom {_pendingZoom != null}";
        }
    }

    /// <summary>The control has a size on screen (zooming before that is lost).</summary>
    private bool HasSize => _map.Navigator.Viewport is { Width: > 0, Height: > 0 };

    /// <summary>A zoom asked for before the map had a size; done as soon as it has one.</summary>
    private Action? _pendingZoom;

    /// <summary>Number of track points and proposed positions drawn (for tests).</summary>
    public int TrackPointCount { get; private set; }
    public int PreviewCount { get; private set; }

    /// <summary>The loaded location history as a dashed line, and hollow orange pins where photos would go.</summary>
    private void RefreshPreview()
    {
        var track = new List<IFeature>();
        var preview = new List<IFeature>();
        var m = _vm.Match;
        if (m.IsOpen && m.TrackForMap.Count > 1)
        {
            var coords = m.TrackForMap.Select(t =>
            {
                var (x, y) = SphericalMercator.FromLonLat(t.Longitude, t.Latitude);
                return new Coordinate(x, y);
            }).ToArray();
            var f = new GeometryFeature(new LineString(coords));
            f.Styles.Add(new VectorStyle { Line = new Pen(Color.FromArgb(230, 255, 255, 255), 5) });
            f.Styles.Add(new VectorStyle { Line = new Pen(Color.FromString("#7A3E9D"), 2.5) { PenStyle = PenStyle.Dash } });
            track.Add(f);
        }

        if (m.IsOpen)
        {
            foreach (var p in m.Proposals)
            {
                var (x, y) = SphericalMercator.FromLonLat(p.Proposal.Longitude, p.Proposal.Latitude);
                var pf = new PointFeature(x, y);
                pf.Styles.Add(new SymbolStyle
                {
                    SymbolScale = 0.55,
                    Fill = new Brush(p.IsChosen ? Color.FromArgb(200, 230, 120, 0) : Color.FromArgb(60, 230, 120, 0)),
                    Outline = new Pen(Color.FromString("#B35900"), 2.5),
                });
                preview.Add(pf);
            }
        }

        TrackPointCount = m.IsOpen ? m.TrackForMap.Count : 0;
        PreviewCount = preview.Count;
        _track.Features = track;
        _track.FeaturesWereModified();
        _preview.Features = preview;
        _preview.FeaturesWereModified();
        if (track.Count > 0 && _lastTrackFit != m.TrackForMap && HasViewport)
        {
            _lastTrackFit = m.TrackForMap;
            var env = track[0].Extent!;
            _map.Navigator.ZoomToBox(env.Grow(env.Width * 0.1 + 200, env.Height * 0.1 + 200), MBoxFit.Fit, 300);
        }

        _map.RefreshGraphics();
    }

    private object? _lastTrackFit;

    /// <summary>Number of day lines drawn (for tests).</summary>
    public int RouteLineCount { get; private set; }

    private void RefreshRoute()
    {
        var features = new List<IFeature>();
        if (_vm.ShowRoute)
        {
            var i = 0;
            foreach (var day in _vm.RouteDays())
            {
                var coords = day.Select(p =>
                {
                    var (x, y) = SphericalMercator.FromLonLat(p.Record.Longitude!.Value, p.Record.Latitude!.Value);
                    return new Coordinate(x, y);
                }).ToArray();
                var colour = RouteColours[i++ % RouteColours.Length];
                var f = new GeometryFeature(new LineString(coords));
                f.Styles.Add(new VectorStyle { Line = new Pen(Color.White, 6) });
                f.Styles.Add(new VectorStyle { Line = new Pen(colour, 3.5) });
                features.Add(f);
            }
        }

        RouteLineCount = features.Count;
        _route.Features = features;
        _route.FeaturesWereModified();
        _map.RefreshGraphics();
    }

    private double Resolution =>
        _map.Navigator.Viewport.Resolution is > 0 and var r && !double.IsInfinity(r) ? r : 10000;

    private void OnViewportChanged()
    {
        if (HasSize && _pendingZoom is { } zoom)
        {
            _pendingZoom = null;
            zoom();
        }
        else if (HasSize && _map.Navigator.Viewport.Resolution <= 0)
        {
            ZoomToAll(0);
        }

        // Moves asked for before the map had its size on screen are done now
        if (HasViewport && _pendingGoTo is { } g)
        {
            _pendingGoTo = null;
            GoTo(g.Lat, g.Lon, g.Resolution);
        }

        if (HasViewport && _vm.Match.IsOpen && _lastTrackFit != _vm.Match.TrackForMap && _vm.Match.TrackForMap.Count > 1)
        {
            RefreshPreview();
        }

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
        var cone = new List<IFeature>();
        if (_vm.SelectedPhoto is { HasLocation: true, Record.DirectionDeg: { } dir } dp)
        {
            cone.Add(DirectionCone(dp, dir));
        }

        _cone.Features = cone;
        _cone.FeaturesWereModified();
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

    /// <summary>
    /// Where the camera looked: a 50 degree wedge, 70 pixels long whatever the zoom, pointing in the recorded
    /// compass direction (degrees clockwise from north).
    /// </summary>
    private GeometryFeature DirectionCone(PhotoItemViewModel p, double directionDeg)
    {
        var (x, y) = SphericalMercator.FromLonLat(p.Record.Longitude!.Value, p.Record.Latitude!.Value);
        var length = 70 * Resolution;
        var coords = new List<Coordinate> { new(x, y) };
        for (var a = -25.0; a <= 25.0; a += 5)
        {
            var rad = (directionDeg + a) * Math.PI / 180;
            coords.Add(new Coordinate(x + Math.Sin(rad) * length, y + Math.Cos(rad) * length));
        }

        coords.Add(new Coordinate(x, y));
        var f = new GeometryFeature(new Polygon(new LinearRing(coords.ToArray())));
        f.Styles.Add(new VectorStyle
        {
            Fill = new Brush(Color.FromArgb(70, 0, 95, 184)),
            Outline = new Pen(Color.FromArgb(200, 0, 95, 184), 1.5),
        });
        return f;
    }

    /// <summary>True while the selected photo shows a direction cone (for tests).</summary>
    public bool HasDirectionCone => _cone.Features.Any();

    /// <summary>Map coordinate under a screen point, as latitude and longitude.</summary>
    public (double Lat, double Lon) LatLonAt(double screenX, double screenY)
    {
        var w = _map.Navigator.Viewport.ScreenToWorld(screenX, screenY);
        var (lon, lat) = SphericalMercator.ToLonLat(w.X, w.Y);
        return (lat, lon);
    }

    // ----- Keyboard (WCAG 2.1.1: everything the mouse does on the map can be done with keys) -----

    /// <summary>Moves the map by a quarter of its width or height.</summary>
    public void Pan(int dx, int dy)
    {
        var v = _map.Navigator.Viewport;
        var stepX = v.Width * v.Resolution / 4;
        var stepY = v.Height * v.Resolution / 4;
        _map.Navigator.CenterOn(new MPoint(v.CenterX + dx * stepX, v.CenterY - dy * stepY), 150);
    }

    /// <summary>Next or previous pin from west to east; its card opens and stays open.</summary>
    public void FocusPin(int step)
    {
        if (_clusters.Count == 0)
        {
            return;
        }

        var ordered = _clusters.OrderBy(c => c.X).ThenByDescending(c => c.Y).ToList();
        if (_vm.MapPopup.IsOpen && _keyboardIndex < 0)
        {
            _keyboardIndex = ordered.FindIndex(c => c.X == _vm.MapPopup.WorldX && c.Y == _vm.MapPopup.WorldY);
        }

        _keyboardIndex = _keyboardIndex < 0
            ? (step > 0 ? 0 : ordered.Count - 1)
            : ((_keyboardIndex + step) % ordered.Count + ordered.Count) % ordered.Count;
        var c = ordered[_keyboardIndex];
        var members = Members(c);
        if (members.Count == 0)
        {
            return;
        }

        var current = _vm.SelectedPhoto is { } sel && members.Contains(sel) ? sel : members[0];
        _vm.SelectById(current.Id);
        _vm.MapPopup.Pin(members, !c.IsSingle, c.X, c.Y, current.Id);
        var (sx, sy) = ScreenOf(c.X, c.Y);
        var v = _map.Navigator.Viewport;
        if (sx < 40 || sy < 40 || sx > v.Width - 40 || sy > v.Height - 40)
        {
            _map.Navigator.CenterOn(new MPoint(c.X, c.Y), 150);
        }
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
        if (_vm.IsPlacing)
        {
            var (lat, lon) = LatLonAt(e.ScreenPosition.X, e.ScreenPosition.Y);
            _vm.PlaceAt(lat, lon);
            e.Handled = true;
            return;
        }

        _keyboardIndex = -1;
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
        if (!HasSize)
        {
            _pendingZoom = () => ZoomToAll(0);
            return;
        }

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
        if (!HasSize)
        {
            _pendingZoom = () => ShowPhoto(id, 0);
            return;
        }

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
