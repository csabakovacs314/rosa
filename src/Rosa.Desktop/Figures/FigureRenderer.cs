using Rosa.Core.Text;
using System.Globalization;
using System.Reflection;
using Rosa.Core.Figures;
using Rosa.Core.Places;
using SkiaSharp;

namespace Rosa.Desktop.Figures;

/// <summary>Everything a figure needs to be drawn.</summary>
public sealed class FigureInput
{
    public required FigureSpec Spec { get; init; }
    public required IReadOnlyList<FigurePoint> Points { get; init; }
    public required IReadOnlyList<GroupStyle> Groups { get; init; }

    /// <summary>One small marker in the middle, no legend (the map in the photo details).</summary>
    public bool Locator { get; init; }

    /// <summary>Accuracy circle radius for the locator map, in metres.</summary>
    public double? LocatorAccuracyM { get; init; }

    /// <summary>0.16.6: a text beside each point, by point number (the field day map names its plants). Italic for species names.</summary>
    public IReadOnlyDictionary<int, (string Text, bool Italic)>? PointLabels { get; init; }

    /// <summary>0.11.0: a mark after some species names in the legend ("*" for invasive), keyed by species name.</summary>
    public IReadOnlyDictionary<string, string>? Marks { get; init; }

    /// <summary>The footnote that explains the marks ("* invasive in Ireland: EU list, GRIIS").</summary>
    public string? MarkNote { get; init; }

    public string? MarkOf(string group) =>
        Marks != null && Marks.TryGetValue(group, out var m) ? m : null;

    public bool HasMarks => Marks is { Count: > 0 } && !string.IsNullOrEmpty(MarkNote);

    /// <summary>0.14.0: published records (GBIF), drawn as small grey dots under the study's records when the figure asks for them.</summary>
    public IReadOnlyList<KnownRecord>? Known { get; init; }

    /// <summary>A large label on the map ("2021"): the frames of the spread animation.</summary>
    public string? Stamp { get; init; }

    /// <summary>Species that stay in the legend even with no record shown (animation frames keep one legend).</summary>
    public IReadOnlyList<string>? LegendGroups { get; init; }

    /// <summary>The published records this figure shows: its species and years, none when the option is off.</summary>
    public IEnumerable<KnownRecord> KnownShown(string? onlyGroup = null, int? upToYear = null)
    {
        if (Known == null || !Spec.KnownRecords || Locator)
        {
            yield break;
        }

        var to = upToYear ?? Spec.ToYear;
        foreach (var k in Known)
        {
            if (Spec.HiddenGroups.Contains(k.Group, StringComparer.OrdinalIgnoreCase) ||
                onlyGroup != null && !string.Equals(k.Group, onlyGroup, StringComparison.OrdinalIgnoreCase) ||
                to != null && (k.Year == null || k.Year > to) ||
                Spec.FromYear != null && (k.Year == null || k.Year < Spec.FromYear))
            {
                continue; // an undated record cannot be put on a map of "up to this year"
            }

            yield return k;
        }
    }

    /// <summary>The legend explains present, treated and no longer found.</summary>
    public bool ShowsStatus => Spec.StatusSymbols && !Locator && Points.Any(p => p.Status != SiteStatus.Present);
}

/// <summary>One map of the figure: where it sits on the page and how positions map onto it.</summary>
public sealed class PanelGeometry
{
    public SKRect Rect { get; init; }
    public double CentreX { get; init; }
    public double CentreY { get; init; }

    /// <summary>Web Mercator metres per point (1/72 inch).</summary>
    public double MetresPerPt { get; init; }

    public string? Label { get; init; }

    public SKPoint ToPt(double lat, double lon)
    {
        var (x, y) = Mercator.FromLatLon(lat, lon);
        return new SKPoint((float)(Rect.MidX + (x - CentreX) / MetresPerPt), (float)(Rect.MidY - (y - CentreY) / MetresPerPt));
    }

    public (double Lat, double Lon) ToLatLon(float px, float py) =>
        Mercator.ToLatLon(CentreX + (px - Rect.MidX) * MetresPerPt, CentreY - (py - Rect.MidY) * MetresPerPt);
}

/// <summary>Where things ended up, for clicks and drags on the preview, and which map tiles were wanted.</summary>
public sealed class FigureLayout
{
    public float WidthPt { get; init; }
    public float HeightPt { get; init; }
    public List<PanelGeometry> Panels { get; } = new();
    public Dictionary<string, SKRect> Items { get; } = new();
    public HashSet<(int Z, int X, int Y)> Tiles { get; } = new();
    public int MissingTiles { get; set; }
    public List<(SKRect Rect, FigurePoint Point)> Markers { get; } = new();

    /// <summary>Published records drawn inside the first map.</summary>
    public int KnownDrawn { get; set; }

    /// <summary>0.16.6: symbols moved apart so they do not overlap (in the first map).</summary>
    public int Spread { get; set; }
}

public static class Mercator
{
    private const double R = 6378137;

    public static (double X, double Y) FromLatLon(double lat, double lon)
    {
        lat = Math.Clamp(lat, -85.05, 85.05);
        return (R * lon * Math.PI / 180, R * Math.Log(Math.Tan(Math.PI / 4 + lat * Math.PI / 360)));
    }

    public static (double Lat, double Lon) ToLatLon(double x, double y) =>
        ((2 * Math.Atan(Math.Exp(y / R)) - Math.PI / 2) * 180 / Math.PI, x / R * 180 / Math.PI);

    /// <summary>Mercator metres for a ground width at this latitude.</summary>
    public static double MercatorWidth(double groundKm, double lat) => groundKm * 1000 / Math.Cos(lat * Math.PI / 180);
}

/// <summary>
/// Draws a figure with SkiaSharp: the same drawing makes the preview, the PNG (with its dpi written in, so Word and
/// Google Docs insert it at the right size), the PDF and the SVG. Sizes are in points (1/72 inch).
/// </summary>
public static class FigureRenderer
{
    public const float PtPerCm = 72f / 2.54f;

    /// <summary>Raster maps are printed at this resolution, so their labels stay readable on paper.</summary>
    private const double TileDpi = 150;

    private static readonly Lazy<SKTypeface> Regular = new(() => Font("Lato-Regular.ttf", SKFontStyle.Normal));
    private static readonly Lazy<SKTypeface> Bold = new(() => Font("Lato-Bold.ttf", SKFontStyle.Bold));
    private static readonly Lazy<SKTypeface> Italic = new(() => Font("Lato-Italic.ttf", SKFontStyle.Italic));

    private static SKTypeface Font(string file, SKFontStyle style)
    {
        var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Rosa.Fonts." + file);
        return (s != null ? SKTypeface.FromStream(s) : null) ?? SKTypeface.FromFamilyName("Arial", style) ?? SKTypeface.Default;
    }

    public static (float W, float H) PageSize(FigureSpec s) => ((float)(s.WidthCm * PtPerCm), (float)(s.HeightCm * PtPerCm));

    // ----- Colours -----

    private sealed record Palette(SKColor Sea, SKColor Land, SKColor Coast, SKColor River, SKColor Border, SKColor Text, SKColor Halo);

    private static Palette Colours(FigureSpec s) => s.BlackAndWhite
        ? new Palette(SKColors.White, new SKColor(0xEE, 0xEE, 0xEE), new SKColor(0x30, 0x30, 0x30), new SKColor(0x9A, 0x9A, 0x9A), new SKColor(0x70, 0x70, 0x70), SKColors.Black, SKColors.White)
        : new Palette(new SKColor(0xDC, 0xE8, 0xF0), new SKColor(0xF6, 0xF3, 0xEC), new SKColor(0x7D, 0x76, 0x66), new SKColor(0x86, 0xAE, 0xCB), new SKColor(0x8A, 0x8A, 0x8A), new SKColor(0x1B, 0x1B, 0x1B), SKColors.White);

    private static SKColor Parse(string hex) => SKColor.TryParse(hex, out var c) ? c : new SKColor(0x00, 0x72, 0xB2);

    /// <summary>The fill of a group's marker; in black and white: black, white and grey in turn (the shapes differ too).</summary>
    public static SKColor FillOf(GroupStyle g, int index, bool bw) => bw
        ? (index % 3) switch { 0 => new SKColor(0x1B, 0x1B, 0x1B), 1 => SKColors.White, _ => new SKColor(0x9A, 0x9A, 0x9A) }
        : Parse(g.Colour);

    // ----- Drawing -----

    public static FigureLayout Draw(SKCanvas c, FigureInput input)
    {
        var s = input.Spec;
        var (w, h) = PageSize(s);
        var layout = new FigureLayout { WidthPt = w, HeightPt = h };
        c.Clear(SKColors.White);
        var font = (float)s.FontSizePt;
        var groups = GroupsInUse(input);
        var panels = input.Locator ? new List<FigurePanel> { new(null, input.Points, Array.Empty<FigureSquare>()) } : FigureData.Panels(input.Points, s);
        var multi = panels.Count > 1;

        // title on top
        float top = 0;
        if (!string.IsNullOrWhiteSpace(s.Title) && !input.Locator)
        {
            using var tf = new SKFont(Bold.Value, font * 1.4f);
            using var tp = Fill(SKColors.Black);
            c.DrawText(L.X(s.Title), w / 2, font * 1.4f, SKTextAlign.Center, tf, tp);
            top = font * 2.0f;
        }

        // one map, or a grid of small maps with a band for the legend and scale below
        float band = 0;
        if (multi && (s.Legend || s.ScaleBar))
        {
            band = BandHeight(input, groups, s, w);
        }

        var cols = panels.Count switch { 1 => 1, 2 => 2, 3 => 3, 4 => 2, _ => 3 };
        var rows = (panels.Count + cols - 1) / cols;
        const float gap = 8;
        var labelH = multi ? font * 1.6f : 0;
        var pw = (w - gap * (cols - 1)) / cols;
        var ph = (h - top - band - gap * (rows - 1) - labelH * rows) / rows;
        var mPerPt = Mercator.MercatorWidth(s.WidthKm, s.CentreLat) / pw;
        var (cx, cy) = Mercator.FromLatLon(s.CentreLat, s.CentreLon);
        for (var i = 0; i < panels.Count; i++)
        {
            var col = i % cols;
            var row = i / cols;
            var x = col * (pw + gap);
            var y = top + row * (ph + gap + labelH) + labelH;
            var geo = new PanelGeometry { Rect = new SKRect(x, y, x + pw, y + ph), CentreX = cx, CentreY = cy, MetresPerPt = mPerPt, Label = panels[i].Label };
            layout.Panels.Add(geo);
            if (multi && panels[i].Label != null)
            {
                using var lf = new SKFont(Bold.Value, font * 1.05f);
                using var lp = Fill(SKColors.Black);
                c.DrawText(L.X(panels[i].Label!), x, y - font * 0.45f, SKTextAlign.Left, lf, lp);
            }

            DrawPanel(c, input, panels[i], geo, layout, groups, first: i == 0, multi);
        }

        if (multi && band > 0)
        {
            DrawBand(c, input, groups, new SKRect(0, h - band + 4, w, h), layout);
        }

        return layout;
    }

    private static List<(GroupStyle Style, int Index, int Count)> GroupsInUse(FigureInput input)
    {
        var counts = input.Points.GroupBy(p => p.Group, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        var list = new List<(GroupStyle, int, int)>();
        for (var i = 0; i < input.Groups.Count; i++)
        {
            if (counts.TryGetValue(input.Groups[i].Name, out var n))
            {
                list.Add((input.Groups[i], i, n));
            }
        }

        // animation frames: every species of the whole series, so the legend does not jump
        if (input.LegendGroups != null)
        {
            for (var i = 0; i < input.Groups.Count; i++)
            {
                if (!counts.ContainsKey(input.Groups[i].Name) && input.LegendGroups.Contains(input.Groups[i].Name, StringComparer.OrdinalIgnoreCase))
                {
                    list.Add((input.Groups[i], i, 0));
                }
            }

            list.Sort((a, b) => a.Item2.CompareTo(b.Item2));
        }

        // groups without a style yet (should not happen, but never lose points)
        foreach (var name in counts.Keys.Where(k => !input.Groups.Any(g => string.Equals(g.Name, k, StringComparison.OrdinalIgnoreCase))))
        {
            list.Add((GroupDefaults.For(name, list.Count), list.Count, counts[name]));
        }

        return list;
    }

    private static void DrawPanel(SKCanvas c, FigureInput input, FigurePanel panel, PanelGeometry geo, FigureLayout layout,
        List<(GroupStyle Style, int Index, int Count)> groups, bool first, bool multi)
    {
        var s = input.Spec;
        var r = geo.Rect;
        var pal = Colours(s);
        var font = (float)s.FontSizePt;
        var occupied = new List<SKRect>();
        c.Save();
        c.ClipRect(r);

        // base map
        var sw = geo.ToLatLon(r.Left, r.Bottom);
        var ne = geo.ToLatLon(r.Right, r.Top);
        switch (s.BaseMap)
        {
            case BaseMapKind.Plain:
                DrawVector(c, geo, sw, ne, s, pal, insetScale: false);
                break;
            case BaseMapKind.None:
                c.DrawRect(r, Fill(SKColors.White));
                break;
            default:
                DrawTiles(c, geo, s.BaseMap, layout);
                break;
        }

        // grid squares, then the graticule
        foreach (var sq in panel.Squares)
        {
            var g = groups.FirstOrDefault(x => string.Equals(x.Style.Name, sq.Group, StringComparison.OrdinalIgnoreCase));
            using var path = new SKPath();
            path.MoveTo(geo.ToPt(sq.Corners[0].Lat, sq.Corners[0].Lon));
            foreach (var p in sq.Corners.Skip(1))
            {
                path.LineTo(geo.ToPt(p.Lat, p.Lon));
            }

            path.Close();
            var col = g.Style != null ? FillOf(g.Style, g.Index, s.BlackAndWhite) : SKColors.Gray;
            using var f = Fill(col.WithAlpha(s.BlackAndWhite ? (byte)200 : (byte)150));
            c.DrawPath(path, f);
            using var st = Stroke(s.BlackAndWhite ? SKColors.Black : col, 0.6f);
            c.DrawPath(path, st);
        }

        if (s.Grid && !input.Locator)
        {
            DrawGraticule(c, geo, sw, ne, s, pal);
        }

        // 0.14.0: published records (GBIF) as small grey dots, under the study's own records
        var knownHere = DrawKnown(c, input, panel, geo, multi);
        if (first)
        {
            layout.KnownDrawn = knownHere;
        }

        // place names under the markers, markers on top
        var markerRects = new List<SKRect>();
        // 0.16.6: where each symbol is drawn: its true spot, or moved apart from symbols it would overlap
        var drawAt = Spread(panel.Points, geo, s, input.Locator);
        if (first)
        {
            layout.Spread = panel.Points.Select((p, i) => SKPoint.Distance(drawAt[i], geo.ToPt(p.Latitude, p.Longitude)) > 0.75f).Count(m => m);
        }

        if (s.GridSquareKm <= 0)
        {
            for (var i = 0; i < panel.Points.Count; i++)
            {
                var pt = drawAt[i];
                var sz = (float)s.MarkerSizePt;
                // a little room around each symbol, so town names keep clear of it
                markerRects.Add(new SKRect(pt.X - sz / 2 - 2, pt.Y - sz / 2 - 2, pt.X + sz / 2 + 2, pt.Y + sz / 2 + 2));
            }
        }

        occupied.AddRange(markerRects);
        var furniture = FurnitureRects(c, input, geo, groups, first, multi);
        occupied.AddRange(furniture.Values);
        if (s.PlaceLabels && s.BaseMap is BaseMapKind.Plain or BaseMapKind.None or BaseMapKind.Satellite)
        {
            DrawPlaces(c, geo, sw, ne, s, pal, occupied, input.Locator);
        }

        if (input.Locator && input.LocatorAccuracyM is { } acc && panel.Points.Count > 0)
        {
            var p0 = geo.ToPt(panel.Points[0].Latitude, panel.Points[0].Longitude);
            var rad = (float)(acc / Math.Cos(panel.Points[0].Latitude * Math.PI / 180) / geo.MetresPerPt);
            if (rad > 4)
            {
                using var af = Fill(new SKColor(0x00, 0x5F, 0xB8, 40));
                using var ast = Stroke(new SKColor(0x00, 0x5F, 0xB8, 160), 0.8f);
                c.DrawCircle(p0, rad, af);
                c.DrawCircle(p0, rad, ast);
            }
        }

        if (s.GridSquareKm <= 0)
        {
            var outline = s.BaseMap == BaseMapKind.Satellite ? SKColors.White : new SKColor(0x1B, 0x1B, 0x1B);
            // leader lines first, under every symbol: from the true spot (a small dot) to where the symbol is drawn
            using (var lead = Stroke(s.BaseMap == BaseMapKind.Satellite ? SKColors.White : new SKColor(0x33, 0x33, 0x33, 220), 0.5f))
            using (var dot = Fill(s.BaseMap == BaseMapKind.Satellite ? SKColors.White : new SKColor(0x33, 0x33, 0x33, 230)))
            {
                for (var i = 0; i < panel.Points.Count; i++)
                {
                    var truePt = geo.ToPt(panel.Points[i].Latitude, panel.Points[i].Longitude);
                    if (r.Contains(truePt) && SKPoint.Distance(truePt, drawAt[i]) > 0.75f)
                    {
                        c.DrawLine(truePt, drawAt[i], lead);
                        c.DrawCircle(truePt, 0.9f, dot);
                    }
                }
            }

            for (var i = 0; i < panel.Points.Count; i++)
            {
                var p = panel.Points[i];
                var g = groups.FirstOrDefault(x => string.Equals(x.Style.Name, p.Group, StringComparison.OrdinalIgnoreCase));
                if (!r.Contains(geo.ToPt(p.Latitude, p.Longitude)))
                {
                    continue;
                }

                var pt = drawAt[i];

                var shape = input.Locator ? MarkerShape.Circle : g.Style?.Shape ?? MarkerShape.Circle;
                var fill = input.Locator ? new SKColor(0xC6, 0x28, 0x28) : g.Style != null ? FillOf(g.Style, g.Index, s.BlackAndWhite) : SKColors.Gray;
                DrawMarker(c, shape, pt, (float)s.MarkerSizePt, fill, outline, s.StatusSymbols && !input.Locator ? p.Status : SiteStatus.Present);
                var mr = new SKRect(pt.X - (float)s.MarkerSizePt / 2, pt.Y - (float)s.MarkerSizePt / 2, pt.X + (float)s.MarkerSizePt / 2, pt.Y + (float)s.MarkerSizePt / 2);
                if (first)
                {
                    layout.Markers.Add((mr, p));
                }
            }

            if ((s.Numbers || input.PointLabels != null) && !input.Locator)
            {
                using var nf = new SKFont(Bold.Value, font * 0.9f);
                using var itf = new SKFont(Italic.Value, font * 0.95f);
                using var upf = new SKFont(Regular.Value, font * 0.95f);
                // labels: the points drawn last (the selected one) get their place first
                var order = Enumerable.Range(0, panel.Points.Count);
                foreach (var i in input.PointLabels != null ? order.Reverse() : order)
                {
                    var p = panel.Points[i];
                    if (!r.Contains(geo.ToPt(p.Latitude, p.Longitude)))
                    {
                        continue;
                    }

                    var pt = drawAt[i];

                    var labelled = input.PointLabels != null;
                    var (text, italic) = labelled
                        ? input.PointLabels!.TryGetValue(p.Number, out var lb) ? lb : ("", false)
                        : (p.Number.ToString(CultureInfo.InvariantCulture), false);
                    if (text.Length == 0)
                    {
                        continue;
                    }

                    var tf = labelled ? (italic ? itf : upf) : nf;
                    var tw = tf.MeasureText(L.X(text));
                    var off = (float)s.MarkerSizePt / 2 + 1.5f;
                    var candidates = new[]
                    {
                        new SKRect(pt.X + off, pt.Y - font * 0.45f, pt.X + off + tw, pt.Y + font * 0.45f),
                        new SKRect(pt.X - off - tw, pt.Y - font * 0.45f, pt.X - off, pt.Y + font * 0.45f),
                        new SKRect(pt.X - tw / 2, pt.Y - off - font * 0.9f, pt.X + tw / 2, pt.Y - off),
                        new SKRect(pt.X - tw / 2, pt.Y + off, pt.X + tw / 2, pt.Y + off + font * 0.9f),
                    };
                    var box = candidates.FirstOrDefault(b => !occupied.Any(o => o.IntersectsWith(b) && !SameMarker(o, pt)) && (!labelled || r.Contains(b)));
                    if (box.IsEmpty)
                    {
                        if (labelled && p != panel.Points[^1])
                        {
                            // a crowded name is left out rather than drawn over another; the list beside the map has them all
                            continue;
                        }

                        box = candidates[0];
                    }

                    occupied.Add(box);
                    HaloText(c, text, box.Left, box.Bottom - font * 0.12f, tf, s.BaseMap == BaseMapKind.Satellite ? SKColors.White : pal.Text,
                        s.BaseMap == BaseMapKind.Satellite ? SKColors.Black : pal.Halo, SKTextAlign.Left);
                }
            }
        }

        // map credit (needed for OpenStreetMap, OpenTopoMap and EOX), bottom right inside the frame
        var credit = TileFetcher.MapCredit(s.BaseMap);
        if (credit.Length > 0)
        {
            using var cf = new SKFont(Regular.Value, Math.Max(5f, font * 0.68f));
            var cw = cf.MeasureText(L.X(credit));
            var y = r.Bottom - 2.5f;
            var corner = s.InsetCorner == Corner.BottomRight && s.Inset && first && !input.Locator || s.ScaleCorner == Corner.BottomRight && s.ScaleBar && !multi;
            var x = corner ? r.Left + 3 : r.Right - cw - 3;
            using var bg = Fill(SKColors.White.WithAlpha(200));
            if (corner && furniture.TryGetValue("scale", out var sr) && sr.Left < r.Left + cw + 10 && sr.Bottom > r.Bottom - 12)
            {
                x = r.Right - cw - 3;
            }

            c.DrawRect(new SKRect(x - 2, y - cf.Size, x + cw + 2, y + 2), bg);
            using var tp = Fill(new SKColor(0x33, 0x33, 0x33));
            c.DrawText(L.X(credit), x, y - 0.5f, SKTextAlign.Left, cf, tp);
        }

        // legend, scale bar, north arrow, inset
        if (!input.Locator)
        {
            if (!multi && s.Legend && furniture.TryGetValue("legend", out var lr))
            {
                DrawLegendBox(c, input, groups, lr, geo);
                layout.Items["legend"] = lr;
            }

            if (!multi && s.ScaleBar && furniture.TryGetValue("scale", out var sr2))
            {
                DrawScaleBar(c, geo, s, sr2);
                layout.Items["scale"] = sr2;
            }

            if (first && s.NorthArrow && furniture.TryGetValue("north", out var nr))
            {
                DrawNorth(c, nr, font);
                layout.Items["north"] = nr;
            }

            if (first && s.Inset && furniture.TryGetValue("inset", out var ir))
            {
                DrawInset(c, ir, s, pal);
                layout.Items["inset"] = ir;
            }
        }

        if (first && !string.IsNullOrEmpty(input.Stamp) && !input.Locator)
        {
            using var sf = new SKFont(Bold.Value, font * 2.2f);
            var tw = sf.MeasureText(L.X(input.Stamp));
            var box = new SKRect(r.MidX - tw / 2 - 6, r.Top + 6, r.MidX + tw / 2 + 6, r.Top + 6 + font * 2.9f);
            using var bg = Fill(SKColors.White.WithAlpha(235));
            using var bd = Stroke(new SKColor(0x55, 0x55, 0x55), 0.5f);
            using var ink = Fill(new SKColor(0x1B, 0x1B, 0x1B));
            c.DrawRect(box, bg);
            c.DrawRect(box, bd);
            c.DrawText(L.X(input.Stamp), r.MidX, box.Bottom - font * 0.75f, SKTextAlign.Center, sf, ink);
            layout.Items["stamp"] = box;
        }

        c.Restore();
        if (s.Frame || multi)
        {
            using var fr = Stroke(SKColors.Black, 0.75f);
            c.DrawRect(r, fr);
        }
    }

    /// <summary>The published records of this panel (its species or its year), one dot per place. Returns how many are inside the map.</summary>
    private static int DrawKnown(SKCanvas c, FigureInput input, FigurePanel panel, PanelGeometry geo, bool multi)
    {
        var s = input.Spec;
        if (!s.KnownRecords || input.Known == null || input.Locator)
        {
            return 0;
        }

        string? onlyGroup = multi && s.Panels == SmallMultiples.ByGroup ? panel.Label : null;
        int? upTo = multi && s.Panels == SmallMultiples.ByYear && int.TryParse(panel.Label, NumberStyles.Integer, CultureInfo.InvariantCulture, out var y) ? y : null;
        var (fill, edge, width) = KnownLook(s);
        var radius = KnownRadius(s);
        using var f = Fill(fill);
        using var st = Stroke(edge, width);
        var seen = new HashSet<(int, int)>();
        var n = 0;
        foreach (var k in input.KnownShown(onlyGroup, upTo))
        {
            var pt = geo.ToPt(k.Latitude, k.Longitude);
            if (!geo.Rect.Contains(pt))
            {
                continue;
            }

            n++;
            if (!seen.Add(((int)Math.Round(pt.X * 2), (int)Math.Round(pt.Y * 2))))
            {
                continue; // many published records share one position (a grid square centre)
            }

            c.DrawCircle(pt, radius, f);
            c.DrawCircle(pt, radius, st);
        }

        return n;
    }

    private static float KnownRadius(FigureSpec s) => Math.Max(1.1f, (float)s.MarkerSizePt * 0.24f);

    private static (SKColor Fill, SKColor Edge, float Width) KnownLook(FigureSpec s) =>
        s.BaseMap == BaseMapKind.Satellite ? (SKColors.White.WithAlpha(230), new SKColor(0x22, 0x22, 0x22), 0.4f)
        : s.BlackAndWhite ? (SKColors.White, SKColors.Black, 0.5f)
        : (new SKColor(0x7A, 0x7A, 0x7A), SKColors.White, 0.35f);

    /// <summary>Published records inside the first map, for the legend entry.</summary>
    private static int KnownInView(FigureInput input, PanelGeometry geo) =>
        input.KnownShown().Count(k => geo.Rect.Contains(geo.ToPt(k.Latitude, k.Longitude)));

    /// <summary>Legend rows after the species: the three status symbols, then the published records.</summary>
    private static List<(string Kind, string Text)> ExtraLegend(FigureInput input, PanelGeometry? geo)
    {
        var list = new List<(string, string)>();
        if (input.ShowsStatus)
        {
            list.Add(("present", "present"));
            list.Add(("treated", "treated"));
            list.Add(("gone", "no longer found"));
        }

        if (input.Spec.KnownRecords && input.Known is { Count: > 0 } && !input.Locator)
        {
            var n = geo != null ? KnownInView(input, geo) : input.KnownShown().Count();
            list.Add(("known", input.Spec.LegendCounts ? $"Published records, GBIF (n = {n.ToString("N0", CultureInfo.InvariantCulture)})" : "Published records, GBIF"));
        }

        return list;
    }

    private static float DrawExtraEntry(SKCanvas c, (string Kind, string Text) e, FigureSpec s, float x, float midY, float font)
    {
        var ms = (float)s.MarkerSizePt;
        var at = new SKPoint(x + ms / 2, midY);
        if (e.Kind == "known")
        {
            var (fill, edge, width) = KnownLook(s);
            using var f = Fill(fill);
            using var st = Stroke(s.BaseMap == BaseMapKind.Satellite || s.BlackAndWhite ? edge : new SKColor(0x7A, 0x7A, 0x7A), width);
            c.DrawCircle(at, KnownRadius(s), f);
            c.DrawCircle(at, KnownRadius(s), st);
        }
        else
        {
            var status = e.Kind == "treated" ? SiteStatus.Treated : e.Kind == "gone" ? SiteStatus.Gone : SiteStatus.Present;
            DrawMarker(c, MarkerShape.Circle, at, ms, new SKColor(0x55, 0x55, 0x55), new SKColor(0x1B, 0x1B, 0x1B), status);
        }

        using var rf = new SKFont(Regular.Value, font);
        using var ink = Fill(new SKColor(0x1B, 0x1B, 0x1B));
        c.DrawText(L.X(e.Text), x + ms + 5, midY + font * 0.35f, SKTextAlign.Left, rf, ink);
        return ms + 5 + rf.MeasureText(L.X(e.Text));
    }

    private static bool SameMarker(SKRect o, SKPoint pt) => o.Contains(pt);

    /// <summary>
    /// 0.16.6: where each symbol goes. Symbols closer than their size (joined in chains) form a group; a group is set in a
    /// ring around its middle (more than 6: a sunflower spiral), keeping the order of the true spots around the middle, or the
    /// record numbers when they share one spot. A spread group that then touches another symbol or group takes it in, and
    /// is set again. Everything else stays exactly where it is.
    /// </summary>
    internal static SKPoint[] Spread(IReadOnlyList<FigurePoint> points, PanelGeometry geo, FigureSpec s, bool locator)
    {
        var n = points.Count;
        var truePts = new SKPoint[n];
        for (var i = 0; i < n; i++)
        {
            truePts[i] = geo.ToPt(points[i].Latitude, points[i].Longitude);
        }

        var at = (SKPoint[])truePts.Clone();
        if (!s.SpreadOverlaps || locator || n < 2 || s.GridSquareKm > 0)
        {
            return at;
        }

        var d = (float)s.MarkerSizePt * 1.15f;
        var parent = Enumerable.Range(0, n).ToArray();
        int Find(int i)
        {
            while (parent[i] != i)
            {
                parent[i] = parent[parent[i]];
                i = parent[i];
            }

            return i;
        }

        void Join(int a, int b)
        {
            a = Find(a);
            b = Find(b);
            if (a != b)
            {
                parent[Math.Max(a, b)] = Math.Min(a, b);
            }
        }

        // neighbours closer than d, found through a grid of d-sized cells
        var cells = new Dictionary<(int, int), List<int>>();
        for (var i = 0; i < n; i++)
        {
            var key = ((int)Math.Floor(truePts[i].X / d), (int)Math.Floor(truePts[i].Y / d));
            if (!cells.TryGetValue(key, out var list))
            {
                cells[key] = list = new List<int>();
            }

            list.Add(i);
        }

        foreach (var ((cx, cy), list) in cells)
        {
            foreach (var i in list)
            {
                for (var dx = -1; dx <= 1; dx++)
                {
                    for (var dy = -1; dy <= 1; dy++)
                    {
                        if (cells.TryGetValue((cx + dx, cy + dy), out var other))
                        {
                            foreach (var j in other)
                            {
                                if (j > i && SKPoint.Distance(truePts[i], truePts[j]) < d)
                                {
                                    Join(i, j);
                                }
                            }
                        }
                    }
                }
            }
        }

        for (var round = 0; round < 8; round++)
        {
            var groups = Enumerable.Range(0, n).GroupBy(Find).Select(g => g.ToList()).ToList();
            var circles = new List<(SKPoint C, float R, int Root, bool Multi)>();
            foreach (var g in groups)
            {
                if (g.Count == 1)
                {
                    at[g[0]] = truePts[g[0]];
                    circles.Add((truePts[g[0]], d / 2, g[0], false));
                    continue;
                }

                var (centre, radius) = Arrange(g, truePts, points, at, d);
                circles.Add((centre, radius + d / 2, Find(g[0]), true));
            }

            // a spread group now touching something else takes it in
            var merged = false;
            var multi = circles.Where(c => c.Multi).ToList();
            foreach (var a in multi)
            {
                foreach (var b in circles)
                {
                    if (a.Root != b.Root && Find(a.Root) != Find(b.Root) && SKPoint.Distance(a.C, b.C) < a.R + b.R - 0.5f)
                    {
                        Join(a.Root, b.Root);
                        merged = true;
                    }
                }
            }

            if (!merged)
            {
                break;
            }
        }

        return at;
    }

    /// <summary>Sets one group of symbols around its middle; gives the middle and the radius used.</summary>
    private static (SKPoint Centre, float Radius) Arrange(List<int> g, SKPoint[] truePts, IReadOnlyList<FigurePoint> points, SKPoint[] at, float d)
    {
        var cx = g.Average(i => truePts[i].X);
        var cy = g.Average(i => truePts[i].Y);
        var centre = new SKPoint(cx, cy);
        var oneSpot = g.All(i => SKPoint.Distance(truePts[i], centre) < 0.5f);
        var k = g.Count;
        if (k <= 6)
        {
            // around the middle, in the order of the true spots (or of the record numbers), starting where the first one is
            var ordered = oneSpot
                ? g.OrderBy(i => points[i].Number).ThenBy(i => i).ToList()
                : g.OrderBy(i => Math.Atan2(truePts[i].Y - cy, truePts[i].X - cx)).ThenBy(i => i).ToList();
            var start = oneSpot ? (k == 2 ? Math.PI : -Math.PI / 2) : Math.Atan2(truePts[ordered[0]].Y - cy, truePts[ordered[0]].X - cx);
            var radius = k == 2 ? d / 2 : (float)(d / (2 * Math.Sin(Math.PI / k)));
            for (var j = 0; j < k; j++)
            {
                var a = start + 2 * Math.PI * j / k;
                at[ordered[j]] = new SKPoint(cx + (float)(radius * Math.Cos(a)), cy + (float)(radius * Math.Sin(a)));
            }

            return (centre, radius);
        }

        // many: a sunflower spiral, the symbols nearest the middle in the middle; spaced until no two touch
        var byDistance = g.OrderBy(i => SKPoint.Distance(truePts[i], centre)).ThenBy(i => points[i].Number).ToList();
        var golden = Math.PI * (3 - Math.Sqrt(5));
        var c = d / 1.5f;
        var slots = new SKPoint[k];
        for (var tries = 0; tries < 30; tries++)
        {
            for (var j = 0; j < k; j++)
            {
                var r = c * Math.Sqrt(j + 0.5);
                slots[j] = new SKPoint(cx + (float)(r * Math.Cos(j * golden)), cy + (float)(r * Math.Sin(j * golden)));
            }

            var closest = float.MaxValue;
            for (var a = 0; a < k && closest >= d * 0.98f; a++)
            {
                for (var b = a + 1; b < k; b++)
                {
                    closest = Math.Min(closest, SKPoint.Distance(slots[a], slots[b]));
                }
            }

            if (closest >= d * 0.98f)
            {
                break;
            }

            c *= 1.06f;
        }

        for (var j = 0; j < k; j++)
        {
            at[byDistance[j]] = slots[j];
        }

        return (centre, (float)(c * Math.Sqrt(k - 0.5)));
    }

    // ----- Placing legend, scale, north arrow and inset in the corners -----

    private static Dictionary<string, SKRect> FurnitureRects(SKCanvas c, FigureInput input, PanelGeometry geo,
        List<(GroupStyle Style, int Index, int Count)> groups, bool first, bool multi)
    {
        var s = input.Spec;
        var r = geo.Rect;
        var result = new Dictionary<string, SKRect>();
        if (input.Locator)
        {
            return result;
        }

        var font = (float)s.FontSizePt;
        const float pad = 6;
        var stacks = new Dictionary<Corner, float>();
        void Place(string key, Corner corner, float w, float h)
        {
            stacks.TryGetValue(corner, out var used);
            var left = corner is Corner.TopLeft or Corner.BottomLeft;
            var topSide = corner is Corner.TopLeft or Corner.TopRight;
            var x = left ? r.Left + pad : r.Right - pad - w;
            var y = topSide ? r.Top + pad + used : r.Bottom - pad - used - h;
            result[key] = new SKRect(x, y, x + w, y + h);
            stacks[corner] = used + h + 4;
        }

        if (first && s.NorthArrow)
        {
            Place("north", s.NorthCorner, font * 2.0f, font * 3.4f);
        }

        if (!multi && s.Legend && (groups.Count > 0 || ExtraLegend(input, geo).Count > 0))
        {
            var (lw, lh) = LegendSize(input, groups, geo);
            Place("legend", s.LegendCorner, lw, lh);
        }

        if (first && s.Inset)
        {
            var iw = Math.Clamp(r.Width * 0.2f, 50, 140);
            Place("inset", s.InsetCorner, iw, iw * 0.9f);
        }

        if (!multi && s.ScaleBar)
        {
            var (sw, sh) = ScaleSize(geo, s);
            Place("scale", s.ScaleCorner, sw, sh);
        }

        return result;
    }

    // ----- Legend -----

    private static string Label(GroupStyle g, int n, FigureSpec s, string? mark = null) =>
        (s.LegendCounts ? $"{g.Name} (n = {n})" : g.Name) + (mark != null ? " " + mark : "");

    private static (float W, float H) LegendSize(FigureInput input, List<(GroupStyle Style, int Index, int Count)> groups, PanelGeometry? geo = null)
    {
        var s = input.Spec;
        var font = (float)s.FontSizePt;
        using var tf = new SKFont(Bold.Value, font);
        using var rf = new SKFont(Regular.Value, font);
        using var itf = new SKFont(Italic.Value, font);
        var title = s.LegendTitle ?? FigureData.DefaultLegendTitle(input.Points);
        var w = tf.MeasureText(L.X(title));
        foreach (var g in groups)
        {
            var name = g.Style.IsItalic ? itf.MeasureText(L.X(g.Style.Name)) : rf.MeasureText(L.X(g.Style.Name));
            var count = s.LegendCounts ? rf.MeasureText(L.X($" (n = {g.Count})")) : 0;
            var mark = input.MarkOf(g.Style.Name) is { } m ? rf.MeasureText(L.X(" " + m)) : 0;
            w = Math.Max(w, (float)s.MarkerSizePt + 5 + name + count + mark);
        }

        var line = Math.Max(font * 1.35f, (float)s.MarkerSizePt + 3);
        var extra = ExtraLegend(input, geo);
        foreach (var e in extra)
        {
            w = Math.Max(w, (float)s.MarkerSizePt + 5 + rf.MeasureText(L.X(e.Text)));
        }

        var note = 0f;
        if (input.HasMarks && groups.Any(g => input.MarkOf(g.Style.Name) != null))
        {
            using var nf = new SKFont(Regular.Value, font * 0.85f);
            w = Math.Max(w, nf.MeasureText(L.X(input.MarkNote!)));
            note = font * 1.3f;
        }

        return (w + 12, font * 1.5f + (groups.Count + extra.Count) * line + (extra.Count > 0 && groups.Count > 0 ? 3 : 0) + note + 8);
    }

    private static void DrawLegendBox(SKCanvas c, FigureInput input, List<(GroupStyle Style, int Index, int Count)> groups, SKRect box, PanelGeometry? geo = null)
    {
        var s = input.Spec;
        var font = (float)s.FontSizePt;
        using var bg = Fill(SKColors.White.WithAlpha(235));
        using var border = Stroke(new SKColor(0x55, 0x55, 0x55), 0.5f);
        c.DrawRect(box, bg);
        c.DrawRect(box, border);
        using var tf = new SKFont(Bold.Value, font);
        using var ink = Fill(new SKColor(0x1B, 0x1B, 0x1B));
        c.DrawText(L.X(s.LegendTitle ?? FigureData.DefaultLegendTitle(input.Points)), box.Left + 6, box.Top + font * 1.25f, SKTextAlign.Left, tf, ink);
        var line = Math.Max(font * 1.35f, (float)s.MarkerSizePt + 3);
        var y = box.Top + font * 1.5f + 4;
        foreach (var g in groups)
        {
            DrawLegendEntry(c, g, s, box.Left + 6, y + line / 2, font, input.MarkOf(g.Style.Name));
            y += line;
        }

        var extra = ExtraLegend(input, geo);
        if (extra.Count > 0 && groups.Count > 0)
        {
            y += 3;
        }

        foreach (var e in extra)
        {
            DrawExtraEntry(c, e, s, box.Left + 6, y + line / 2, font);
            y += line;
        }

        if (input.HasMarks && groups.Any(g => input.MarkOf(g.Style.Name) != null))
        {
            using var nf = new SKFont(Regular.Value, font * 0.85f);
            c.DrawText(L.X(input.MarkNote!), box.Left + 6, y + font * 0.95f, SKTextAlign.Left, nf, ink);
        }
    }

    private static float DrawLegendEntry(SKCanvas c, (GroupStyle Style, int Index, int Count) g, FigureSpec s, float x, float midY, float font, string? mark = null)
    {
        var ms = (float)s.MarkerSizePt;
        var fill = FillOf(g.Style, g.Index, s.BlackAndWhite);
        if (s.GridSquareKm > 0)
        {
            using var f = Fill(fill.WithAlpha(s.BlackAndWhite ? (byte)200 : (byte)150));
            using var st = Stroke(s.BlackAndWhite ? SKColors.Black : fill, 0.6f);
            var sq = new SKRect(x, midY - ms / 2, x + ms, midY + ms / 2);
            c.DrawRect(sq, f);
            c.DrawRect(sq, st);
        }
        else
        {
            DrawMarker(c, g.Style.Shape, new SKPoint(x + ms / 2, midY), ms, fill, new SKColor(0x1B, 0x1B, 0x1B));
        }

        using var nameFont = new SKFont(g.Style.IsItalic ? Italic.Value : Regular.Value, font);
        using var rf = new SKFont(Regular.Value, font);
        using var ink = Fill(new SKColor(0x1B, 0x1B, 0x1B));
        var tx = x + ms + 5;
        var baseY = midY + font * 0.35f;
        c.DrawText(L.X(g.Style.Name), tx, baseY, SKTextAlign.Left, nameFont, ink);
        var nw = nameFont.MeasureText(L.X(g.Style.Name));
        if (s.LegendCounts)
        {
            var count = $" (n = {g.Count})";
            c.DrawText(L.X(count), tx + nw, baseY, SKTextAlign.Left, rf, ink);
            nw += rf.MeasureText(L.X(count));
        }

        if (mark != null)
        {
            c.DrawText(L.X(" " + mark), tx + nw, baseY, SKTextAlign.Left, rf, ink);
            nw += rf.MeasureText(L.X(" " + mark));
        }

        return ms + 5 + nw;
    }

    private static float BandHeight(FigureInput input, List<(GroupStyle Style, int Index, int Count)> groups, FigureSpec s, float w)
    {
        var font = (float)s.FontSizePt;
        using var rf = new SKFont(Regular.Value, font);
        var x = 0f;
        var rows = 1;
        var avail = w - (s.ScaleBar ? 130 : 0);
        foreach (var g in groups)
        {
            var ew = (float)s.MarkerSizePt + 5 + rf.MeasureText(L.X(Label(g.Style, g.Count, s, input.MarkOf(g.Style.Name)))) + 14;
            if (x + ew > avail && x > 0)
            {
                rows++;
                x = 0;
            }

            x += ew;
        }

        foreach (var e in ExtraLegend(input, null))
        {
            var ew = (float)s.MarkerSizePt + 5 + rf.MeasureText(L.X(e.Text)) + 14;
            if (x + ew > avail && x > 0)
            {
                rows++;
                x = 0;
            }

            x += ew;
        }

        if (s.Legend && input.HasMarks && groups.Any(g => input.MarkOf(g.Style.Name) != null))
        {
            rows++; // the footnote under the entries
        }

        var line = Math.Max(font * 1.4f, (float)s.MarkerSizePt + 3);
        return Math.Max(rows * line, font * 3.2f) + 8;
    }

    private static void DrawBand(SKCanvas c, FigureInput input, List<(GroupStyle Style, int Index, int Count)> groups, SKRect band, FigureLayout layout)
    {
        var s = input.Spec;
        var font = (float)s.FontSizePt;
        var line = Math.Max(font * 1.4f, (float)s.MarkerSizePt + 3);
        float x = band.Left, y = band.Top + line / 2;
        var avail = band.Width - (s.ScaleBar ? 130 : 0);
        using var rf = new SKFont(Regular.Value, font);
        if (s.Legend)
        {
            foreach (var g in groups)
            {
                var mark = input.MarkOf(g.Style.Name);
                var ew = (float)s.MarkerSizePt + 5 + rf.MeasureText(L.X(Label(g.Style, g.Count, s, mark))) + 14;
                if (x + ew > band.Left + avail && x > band.Left)
                {
                    x = band.Left;
                    y += line;
                }

                DrawLegendEntry(c, g, s, x, y, font, mark);
                x += ew;
            }

            foreach (var e in ExtraLegend(input, null))
            {
                var ew = (float)s.MarkerSizePt + 5 + rf.MeasureText(L.X(e.Text)) + 14;
                if (x + ew > band.Left + avail && x > band.Left)
                {
                    x = band.Left;
                    y += line;
                }

                DrawExtraEntry(c, e, s, x, y, font);
                x += ew;
            }

            if (input.HasMarks && groups.Any(g => input.MarkOf(g.Style.Name) != null))
            {
                using var nf = new SKFont(Regular.Value, font * 0.85f);
                using var ink = Fill(new SKColor(0x1B, 0x1B, 0x1B));
                c.DrawText(L.X(input.MarkNote!), band.Left, y + line / 2 + font * 0.95f, SKTextAlign.Left, nf, ink);
            }

            layout.Items["legend"] = new SKRect(band.Left, band.Top, band.Left + avail, band.Bottom);
        }

        if (s.ScaleBar && layout.Panels.Count > 0)
        {
            var (sw, sh) = ScaleSize(layout.Panels[0], s);
            var rect = new SKRect(band.Right - sw, band.Top, band.Right, band.Top + sh);
            DrawScaleBar(c, layout.Panels[0], s, rect);
            layout.Items["scale"] = rect;
        }
    }

    // ----- Scale bar and north arrow -----

    private static (double Km, float LengthPt) ScaleLength(PanelGeometry geo, FigureSpec s)
    {
        var widthKm = geo.Rect.Width * geo.MetresPerPt * Math.Cos(s.CentreLat * Math.PI / 180) / 1000;
        var km = FigureData.NiceDistanceKm(widthKm);
        var len = (float)(km * 1000 / Math.Cos(s.CentreLat * Math.PI / 180) / geo.MetresPerPt);
        return (km, len);
    }

    private static (float W, float H) ScaleSize(PanelGeometry geo, FigureSpec s)
    {
        var (_, len) = ScaleLength(geo, s);
        var font = (float)s.FontSizePt;
        using var f = new SKFont(Regular.Value, font * 0.85f);
        // room for the labels hanging over both ends of the bar
        return (len + 16 + f.MeasureText(L.X(Distance(FigureData.NiceDistanceKm(1)) + " km")), font * 2.4f + 6);
    }

    private static string Distance(double km) => km >= 1
        ? km.ToString("0.##", CultureInfo.InvariantCulture)
        : (km * 1000).ToString("0", CultureInfo.InvariantCulture);

    private static void DrawScaleBar(SKCanvas c, PanelGeometry geo, FigureSpec s, SKRect box)
    {
        var (km, len) = ScaleLength(geo, s);
        var font = (float)s.FontSizePt * 0.85f;
        using var bg = Fill(SKColors.White.WithAlpha(225));
        c.DrawRect(box, bg);
        var x0 = box.Left + 8;
        var y0 = box.Top + 4;
        var barH = 3.2f;
        using var black = Fill(new SKColor(0x1B, 0x1B, 0x1B));
        using var white = Fill(SKColors.White);
        using var edge = Stroke(new SKColor(0x1B, 0x1B, 0x1B), 0.5f);
        for (var i = 0; i < 4; i++)
        {
            var seg = new SKRect(x0 + len / 4 * i, y0, x0 + len / 4 * (i + 1), y0 + barH);
            c.DrawRect(seg, i % 2 == 0 ? black : white);
        }

        c.DrawRect(new SKRect(x0, y0, x0 + len, y0 + barH), edge);
        using var f = new SKFont(Regular.Value, font);
        var unit = km >= 1 ? " km" : " m";
        var ty = y0 + barH + font * 1.15f;
        var end = Distance(km) + unit;
        var half = Distance(km / 2);
        var room = len / 2 - (f.MeasureText(L.X(end)) + f.MeasureText(L.X(half))) / 2;
        c.DrawText(L.X("0"), x0, ty, SKTextAlign.Center, f, black);
        if (room > font * 0.8f)
        {
            c.DrawText(L.X(half), x0 + len / 2, ty, SKTextAlign.Center, f, black);
        }

        c.DrawText(L.X(end), x0 + len, ty, SKTextAlign.Center, f, black);
    }

    private static void DrawNorth(SKCanvas c, SKRect box, float font)
    {
        using var bg = Fill(SKColors.White.WithAlpha(225));
        c.DrawRect(box, bg);
        using var ink = Fill(new SKColor(0x1B, 0x1B, 0x1B));
        using var f = new SKFont(Bold.Value, font);
        c.DrawText(L.X("N"), box.MidX, box.Top + font * 1.05f, SKTextAlign.Center, f, ink);
        using var path = new SKPath();
        var top = box.Top + font * 1.35f;
        var bottom = box.Bottom - 3;
        var half = box.Width * 0.28f;
        path.MoveTo(box.MidX, top);
        path.LineTo(box.MidX + half, bottom);
        path.LineTo(box.MidX, bottom - (bottom - top) * 0.28f);
        path.LineTo(box.MidX - half, bottom);
        path.Close();
        c.DrawPath(path, ink);
    }

    // ----- Base maps -----

    private static void DrawVector(SKCanvas c, PanelGeometry geo, (double Lat, double Lon) sw, (double Lat, double Lon) ne, FigureSpec s, Palette pal, bool insetScale)
    {
        var data = BaseMapData.Shared;
        c.DrawRect(geo.Rect, Fill(pal.Sea));
        var widthKm = geo.Rect.Width * geo.MetresPerPt * Math.Cos(s.CentreLat * Math.PI / 180) / 1000;
        if (insetScale)
        {
            widthKm = geo.Rect.Width * geo.MetresPerPt * Math.Cos((sw.Lat + ne.Lat) / 2 * Math.PI / 180) / 1000;
        }

        var tol = insetScale ? 0.6f : 0.25f;
        double w = sw.Lon - 0.2, e = ne.Lon + 0.2, so = sw.Lat - 0.2, n = ne.Lat + 0.2;
        using var land = Fill(pal.Land);
        using var coast = Stroke(pal.Coast, insetScale ? 0.3f : 0.45f);
        foreach (var f in data.Land.Concat(data.Islands).Where(f => f.Intersects(w, so, e, n)))
        {
            using var p = PathOf(geo, f, tol, closed: true);
            c.DrawPath(p, land);
            c.DrawPath(p, coast);
        }

        if (insetScale)
        {
            return;
        }

        // lakes and rivers: fewer and only the large ones when the map covers a big area
        var maxRank = widthKm > 2500 ? 3 : widthKm > 800 ? 6 : widthKm > 250 ? 8 : 12;
        using var lake = Fill(pal.Sea);
        using var lakeEdge = Stroke(pal.River, 0.35f);
        foreach (var f in data.Lakes.Where(f => f.ScaleRank <= maxRank && f.Intersects(w, so, e, n)))
        {
            using var p = PathOf(geo, f, tol, closed: true);
            c.DrawPath(p, lake);
            c.DrawPath(p, lakeEdge);
        }

        using var river = Stroke(pal.River, widthKm > 800 ? 0.4f : 0.6f);
        foreach (var f in data.Rivers.Where(f => f.ScaleRank <= maxRank && f.Intersects(w, so, e, n)))
        {
            using var p = PathOf(geo, f, tol, closed: false);
            c.DrawPath(p, river);
        }

        using var border = Stroke(pal.Border, 0.6f);
        border.PathEffect = SKPathEffect.CreateDash(new[] { 3f, 1.5f, 0.8f, 1.5f }, 0);
        foreach (var f in data.Borders.Where(f => f.Intersects(w, so, e, n)))
        {
            using var p = PathOf(geo, f, tol, closed: false);
            c.DrawPath(p, border);
        }
    }

    private static SKPath PathOf(PanelGeometry geo, MapFeature f, float tolerance, bool closed)
    {
        var path = new SKPath { FillType = SKPathFillType.EvenOdd };
        foreach (var ring in f.Rings)
        {
            SKPoint last = default;
            for (var i = 0; i < ring.Length; i += 2)
            {
                var p = geo.ToPt(ring[i + 1], ring[i]);
                if (i == 0)
                {
                    path.MoveTo(p);
                    last = p;
                }
                else if (Math.Abs(p.X - last.X) + Math.Abs(p.Y - last.Y) >= tolerance || i == ring.Length - 2)
                {
                    path.LineTo(p);
                    last = p;
                }
            }

            if (closed)
            {
                path.Close();
            }
        }

        return path;
    }

    private static void DrawTiles(SKCanvas c, PanelGeometry geo, BaseMapKind kind, FigureLayout layout)
    {
        var r = geo.Rect;
        using (var bg = Fill(new SKColor(0xEC, 0xEC, 0xEC)))
        {
            c.DrawRect(r, bg);
        }

        var mpp = geo.MetresPerPt * 72 / TileDpi;
        var z = (int)Math.Clamp(Math.Round(Math.Log2(156543.03392804097 / mpp)), 0, TileFetcher.MaxZoom(kind));
        var tileM = 2 * Math.PI * 6378137 / Math.Pow(2, z);
        const double origin = Math.PI * 6378137;
        double minX = geo.CentreX - r.Width / 2 * geo.MetresPerPt, maxX = geo.CentreX + r.Width / 2 * geo.MetresPerPt;
        double minY = geo.CentreY - r.Height / 2 * geo.MetresPerPt, maxY = geo.CentreY + r.Height / 2 * geo.MetresPerPt;
        int x0 = (int)Math.Floor((minX + origin) / tileM), x1 = (int)Math.Floor((maxX + origin) / tileM);
        int y0 = (int)Math.Floor((origin - maxY) / tileM), y1 = (int)Math.Floor((origin - minY) / tileM);
        var n = 1 << z;
        using var paint = new SKPaint { IsAntialias = true };
        if (kind == BaseMapKind.LightStreet)
        {
            paint.ColorFilter = SKColorFilter.CreateColorMatrix(new float[]
            {
                0.3f, 0.59f, 0.11f, 0, 0,
                0.3f, 0.59f, 0.11f, 0, 0,
                0.3f, 0.59f, 0.11f, 0, 0,
                0, 0, 0, 1, 0,
            });
        }

        var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);
        for (var ty = Math.Max(0, y0); ty <= Math.Min(n - 1, y1); ty++)
        {
            for (var tx = x0; tx <= x1; tx++)
            {
                var wx = ((tx % n) + n) % n;
                layout.Tiles.Add((z, wx, ty));
                var img = TileFetcher.Shared.Get(kind, z, wx, ty);
                var left = (float)(r.MidX + (tx * tileM - origin - geo.CentreX) / geo.MetresPerPt);
                var top = (float)(r.MidY - (origin - ty * tileM - geo.CentreY) / geo.MetresPerPt);
                var size = (float)(tileM / geo.MetresPerPt);
                var dest = new SKRect(left, top, left + size, top + size);
                if (img == null)
                {
                    layout.MissingTiles++;
                    continue;
                }

                // a hair larger, so no seams show between tiles
                dest.Inflate(0.05f, 0.05f);
                c.DrawImage(img, dest, sampling, paint);
            }
        }

        if (kind == BaseMapKind.LightStreet)
        {
            using var wash = Fill(SKColors.White.WithAlpha(110));
            c.DrawRect(r, wash);
        }
    }

    // ----- Graticule, place names, inset -----

    private static void DrawGraticule(SKCanvas c, PanelGeometry geo, (double Lat, double Lon) sw, (double Lat, double Lon) ne, FigureSpec s, Palette pal)
    {
        var span = ne.Lon - sw.Lon;
        var steps = new[] { 0.01, 0.02, 0.05, 0.1, 0.2, 0.25, 0.5, 1, 2, 5, 10, 20, 30 };
        var step = steps.FirstOrDefault(x => span / x <= 6, 30);
        var dec = step >= 1 ? 0 : step >= 0.1 ? 1 : 2;
        using var line = Stroke(new SKColor(0x55, 0x55, 0x55, 150), 0.35f);
        using var f = new SKFont(Regular.Value, (float)s.FontSizePt * 0.75f);
        var r = geo.Rect;
        for (var lon = Math.Ceiling(sw.Lon / step) * step; lon <= ne.Lon; lon += step)
        {
            var x = geo.ToPt(sw.Lat, lon).X;
            c.DrawLine(x, r.Top, x, r.Bottom, line);
            if (x < r.Left + f.Size * 4.5f || x > r.Right - f.Size * 4)
            {
                continue; // the corner belongs to the latitude labels
            }

            HaloText(c, $"{Math.Abs(lon).ToString("F" + dec, CultureInfo.InvariantCulture)}°{(lon < 0 ? "W" : "E")}", x + 2, r.Bottom - 3, f, pal.Text, pal.Halo, SKTextAlign.Left);
        }

        for (var lat = Math.Ceiling(sw.Lat / step) * step; lat <= ne.Lat; lat += step)
        {
            var y = geo.ToPt(lat, sw.Lon).Y;
            c.DrawLine(r.Left, y, r.Right, y, line);
            if (y > r.Bottom - f.Size * 2.2f || y < r.Top + f.Size * 1.5f)
            {
                continue;
            }

            HaloText(c, $"{Math.Abs(lat).ToString("F" + dec, CultureInfo.InvariantCulture)}°{(lat < 0 ? "S" : "N")}", r.Left + 3, y - 2, f, pal.Text, pal.Halo, SKTextAlign.Left);
        }
    }

    private static void DrawPlaces(SKCanvas c, PanelGeometry geo, (double Lat, double Lon) sw, (double Lat, double Lon) ne, FigureSpec s, Palette pal,
        List<SKRect> occupied, bool locator)
    {
        var widthKm = (ne.Lon - sw.Lon) * 111.32 * Math.Cos(s.CentreLat * Math.PI / 180);
        var minPop = widthKm > 1500 ? 500000 : widthKm > 400 ? 50000 : widthKm > 120 ? 10000 : widthKm > 30 ? 2500 : 1000;
        var max = locator ? 4 : Math.Clamp((int)(geo.Rect.Width * geo.Rect.Height / 9000), 3, 14);
        var places = PlaceIndex.Shared.InBox(sw.Lat, sw.Lon, ne.Lat, ne.Lon, max * 2, minPop);
        var font = (float)s.FontSizePt * 0.85f;
        using var f = new SKFont(Regular.Value, font);
        var sat = s.BaseMap == BaseMapKind.Satellite;
        using var dot = Fill(sat ? SKColors.White : new SKColor(0x55, 0x55, 0x55));
        var shown = 0;
        foreach (var p in places)
        {
            if (shown >= max)
            {
                break;
            }

            var pt = geo.ToPt(p.Latitude, p.Longitude);
            var tw = f.MeasureText(L.X(p.Name));
            var box = new SKRect(pt.X - 2, pt.Y - font * 0.8f, pt.X + 4 + tw, pt.Y + font * 0.4f);
            if (!geo.Rect.Contains(box) || occupied.Any(o => o.IntersectsWith(box)))
            {
                continue;
            }

            occupied.Add(box);
            c.DrawCircle(pt, 1.3f, dot);
            HaloText(c, p.Name, pt.X + 3, pt.Y + font * 0.32f, f, sat ? SKColors.White : new SKColor(0x3A, 0x3A, 0x3A), sat ? SKColors.Black : pal.Halo, SKTextAlign.Left);
            shown++;
        }
    }

    private static void DrawInset(SKCanvas c, SKRect box, FigureSpec s, Palette pal)
    {
        var areaKm = Math.Clamp(s.WidthKm * 8, 350, 9000);
        var mPerPt = Mercator.MercatorWidth(areaKm, s.CentreLat) / box.Width;
        var (cx, cy) = Mercator.FromLatLon(s.CentreLat, s.CentreLon);
        var geo = new PanelGeometry { Rect = box, CentreX = cx, CentreY = cy, MetresPerPt = mPerPt };
        c.Save();
        c.ClipRect(box);
        DrawVector(c, geo, geo.ToLatLon(box.Left, box.Bottom), geo.ToLatLon(box.Right, box.Top), s, pal, insetScale: true);
        // the area of the main map
        var halfW = (float)(Mercator.MercatorWidth(s.WidthKm, s.CentreLat) / 2 / mPerPt);
        var (pw, ph) = PageSize(s);
        var halfH = halfW * ph / pw;
        halfW = Math.Max(halfW, 2.5f);
        halfH = Math.Max(halfH, 2.5f);
        using var red = Stroke(new SKColor(0xB3, 0x26, 0x1E), 1.2f);
        c.DrawRect(new SKRect(box.MidX - halfW, box.MidY - halfH, box.MidX + halfW, box.MidY + halfH), red);
        c.Restore();
        using var fr = Stroke(new SKColor(0x55, 0x55, 0x55), 0.6f);
        c.DrawRect(box, fr);
    }

    // ----- Markers and text -----

    /// <summary>
    /// A symbol. Monitoring status reads without colour: filled (present), a white centre (treated),
    /// hollow with a heavier outline (no longer found).
    /// </summary>
    public static void DrawMarker(SKCanvas c, MarkerShape shape, SKPoint at, float size, SKColor fill, SKColor outline, SiteStatus status = SiteStatus.Present)
    {
        using var path = MarkerPath(shape, at, size);
        if (status == SiteStatus.Gone)
        {
            using var white = Fill(SKColors.White);
            // the species colour moves to the outline; a dark hairline keeps it visible on any map
            using var edge = Stroke(outline, Math.Max(0.9f, size * 0.26f));
            using var colour = Stroke(Luminance(fill) > 0.8 ? outline : fill, Math.Max(0.6f, size * 0.17f));
            c.DrawPath(path, white);
            c.DrawPath(path, edge);
            c.DrawPath(path, colour);
            return;
        }

        using var f = Fill(fill);
        using var st = Stroke(outline, Math.Max(0.5f, size * 0.09f));
        c.DrawPath(path, f);
        c.DrawPath(path, st);
        if (status == SiteStatus.Treated)
        {
            using var dot = Fill(SKColors.White);
            using var ring = Stroke(outline, Math.Max(0.3f, size * 0.05f));
            c.DrawCircle(at, size * 0.19f, dot);
            c.DrawCircle(at, size * 0.19f, ring);
        }
    }

    private static double Luminance(SKColor c) => (0.2126 * c.Red + 0.7152 * c.Green + 0.0722 * c.Blue) / 255;

    private static SKPath MarkerPath(MarkerShape shape, SKPoint at, float size)
    {
        var r = size / 2;
        var p = new SKPath();
        void Polygon(int sides, float rot, float radius)
        {
            for (var i = 0; i < sides; i++)
            {
                var a = rot + i * 2 * Math.PI / sides;
                var pt = new SKPoint(at.X + (float)(radius * Math.Cos(a)), at.Y + (float)(radius * Math.Sin(a)));
                if (i == 0)
                {
                    p.MoveTo(pt);
                }
                else
                {
                    p.LineTo(pt);
                }
            }

            p.Close();
        }

        switch (shape)
        {
            case MarkerShape.Circle:
                p.AddCircle(at.X, at.Y, r);
                break;
            case MarkerShape.Square:
                p.AddRect(new SKRect(at.X - r * 0.88f, at.Y - r * 0.88f, at.X + r * 0.88f, at.Y + r * 0.88f));
                break;
            case MarkerShape.Triangle:
                Polygon(3, (float)(-Math.PI / 2), r * 1.15f);
                break;
            case MarkerShape.InvertedTriangle:
                Polygon(3, (float)(Math.PI / 2), r * 1.15f);
                break;
            case MarkerShape.Diamond:
                Polygon(4, (float)(-Math.PI / 2), r * 1.1f);
                break;
            case MarkerShape.Pentagon:
                Polygon(5, (float)(-Math.PI / 2), r * 1.05f);
                break;
            case MarkerShape.Star:
                for (var i = 0; i < 10; i++)
                {
                    var a = -Math.PI / 2 + i * Math.PI / 5;
                    var rr = i % 2 == 0 ? r * 1.25 : r * 0.55;
                    var pt = new SKPoint(at.X + (float)(rr * Math.Cos(a)), at.Y + (float)(rr * Math.Sin(a)));
                    if (i == 0)
                    {
                        p.MoveTo(pt);
                    }
                    else
                    {
                        p.LineTo(pt);
                    }
                }

                p.Close();
                break;
            case MarkerShape.Cross:
                var t = r * 0.38f;
                p.AddRect(new SKRect(at.X - r, at.Y - t, at.X + r, at.Y + t));
                p.AddRect(new SKRect(at.X - t, at.Y - r, at.X + t, at.Y + r));
                p.FillType = SKPathFillType.Winding;
                break;
        }

        return p;
    }

    private static void HaloText(SKCanvas c, string text, float x, float y, SKFont f, SKColor ink, SKColor halo, SKTextAlign align)
    {
        using var h = new SKPaint { IsAntialias = true, Color = halo, Style = SKPaintStyle.Stroke, StrokeWidth = f.Size * 0.28f, StrokeJoin = SKStrokeJoin.Round };
        using var p = Fill(ink);
        c.DrawText(L.X(text), x, y, align, f, h);
        c.DrawText(L.X(text), x, y, align, f, p);
    }

    private static SKPaint Fill(SKColor c) => new() { IsAntialias = true, Color = c, Style = SKPaintStyle.Fill };

    private static SKPaint Stroke(SKColor c, float w) => new() { IsAntialias = true, Color = c, Style = SKPaintStyle.Stroke, StrokeWidth = w, StrokeJoin = SKStrokeJoin.Round };

    // ----- Output -----

    /// <summary>A bitmap at this many pixels per point (preview: about 1 to 2, print: dpi / 72).</summary>
    public static (SKBitmap Bitmap, FigureLayout Layout) Raster(FigureInput input, float pxPerPt)
    {
        var (w, h) = PageSize(input.Spec);
        var bmp = new SKBitmap(new SKImageInfo(Math.Max(1, (int)Math.Round(w * pxPerPt)), Math.Max(1, (int)Math.Round(h * pxPerPt)), SKColorType.Bgra8888, SKAlphaType.Premul));
        using var canvas = new SKCanvas(bmp);
        canvas.Scale(pxPerPt);
        var layout = Draw(canvas, input);
        return (bmp, layout);
    }

    /// <summary>PNG at the figure's dpi, with the dpi written into the file (pHYs) so documents insert it at its real size.</summary>
    public static byte[] Png(FigureInput input, out FigureLayout layout)
    {
        var dpi = Math.Clamp(input.Spec.Dpi, 72, 1200);
        var (bmp, l) = Raster(input, dpi / 72f);
        layout = l;
        using (bmp)
        using (var img = SKImage.FromBitmap(bmp))
        using (var data = img.Encode(SKEncodedImageFormat.Png, 100))
        {
            return PngWithDpi(data.ToArray(), dpi);
        }
    }

    public static void Pdf(FigureInput input, Stream output, string title)
    {
        var (w, h) = PageSize(input.Spec);
        var meta = new SKDocumentPdfMetadata { Title = title, Creator = "ROSA", Producer = "ROSA", RasterDpi = Math.Clamp(input.Spec.Dpi, 72, 600) };
        using var doc = SKDocument.CreatePdf(output, meta);
        using (var c = doc.BeginPage(w, h))
        {
            Draw(c, input);
        }

        doc.EndPage();
        doc.Close();
    }

    public static void Svg(FigureInput input, Stream output)
    {
        var (w, h) = PageSize(input.Spec);
        using (var c = SKSvgCanvas.Create(new SKRect(0, 0, w, h), output))
        {
            Draw(c, input);
        }
    }

    /// <summary>Inserts a pHYs chunk (pixels per metre) after IHDR.</summary>
    public static byte[] PngWithDpi(byte[] png, int dpi)
    {
        var ppm = (uint)Math.Round(dpi / 0.0254);
        var chunk = new byte[21];
        WriteBE(chunk, 0, 9);
        "pHYs"u8.CopyTo(chunk.AsSpan(4));
        WriteBE(chunk, 8, ppm);
        WriteBE(chunk, 12, ppm);
        chunk[16] = 1;
        WriteBE(chunk, 17, Crc32(chunk.AsSpan(4, 13)));
        // signature 8 + IHDR (4 length + 4 type + 13 data + 4 crc) = 33
        var output = new byte[png.Length + chunk.Length];
        png.AsSpan(0, 33).CopyTo(output);
        chunk.CopyTo(output, 33);
        png.AsSpan(33).CopyTo(output.AsSpan(33 + chunk.Length));
        return output;
    }

    private static void WriteBE(byte[] b, int at, uint v)
    {
        b[at] = (byte)(v >> 24);
        b[at + 1] = (byte)(v >> 16);
        b[at + 2] = (byte)(v >> 8);
        b[at + 3] = (byte)v;
    }

    private static uint Crc32(ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++)
            {
                crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
            }
        }

        return ~crc;
    }

    /// <summary>A small picture of a group's symbol, for the lists.</summary>
    public static SKBitmap Symbol(GroupStyle g, int index, bool bw, int px = 20)
    {
        var bmp = new SKBitmap(new SKImageInfo(px, px, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var c = new SKCanvas(bmp);
        c.Clear(SKColors.Transparent);
        DrawMarker(c, g.Shape, new SKPoint(px / 2f, px / 2f), px * 0.62f, FillOf(g, index, bw), new SKColor(0x1B, 0x1B, 0x1B));
        return bmp;
    }
}
