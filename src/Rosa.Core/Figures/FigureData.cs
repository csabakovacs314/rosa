using System.Globalization;
using System.Text;

namespace Rosa.Core.Figures;

/// <summary>One point as drawn: its number matches the row of the table exported with the figure.</summary>
public sealed record FigurePoint(int Number, string Group, double Latitude, double Longitude, DateTime? Date, string? Note,
    string Source, string? OriginalPosition, double? UncertaintyM, long RecordId,
    string? Recorder = null, string? Determiner = null, string? Abundance = null, string? Habitat = null,
    SiteStatus Status = SiteStatus.Present, int Site = 0, int Visit = 1, int Visits = 1, string? Qualifier = null, string? IdRemarks = null);

/// <summary>A filled grid square of a presence map.</summary>
public sealed record FigureSquare(string Group, (double Lat, double Lon)[] Corners, int Records);

/// <summary>One map of a figure (several when the figure shows one map per year or per species).</summary>
public sealed record FigurePanel(string? Label, IReadOnlyList<FigurePoint> Points, IReadOnlyList<FigureSquare> Squares);

/// <summary>Turns records into what a figure shows: filters, blurring, numbering, panels, grid squares.</summary>
public static class FigureData
{
    /// <summary>Records with the current position of their photo (a photo moved on the map moves on every figure).</summary>
    public static List<StudyRecord> Resolve(IEnumerable<StudyRecord> records, Func<long, (double Lat, double Lon, DateTime? Taken)?> photo)
    {
        var list = new List<StudyRecord>();
        foreach (var r in records)
        {
            if (r.PhotoId is { } id && photo(id) is { } p)
            {
                list.Add(new StudyRecord
                {
                    Id = r.Id, StudyId = r.StudyId, PhotoId = r.PhotoId, Group = r.Group, Latitude = p.Lat, Longitude = p.Lon,
                    Date = p.Taken ?? r.Date, Note = r.Note, Source = r.Source, OriginalPosition = r.OriginalPosition,
                    UncertaintyM = r.UncertaintyM, Visible = r.Visible,
                    Recorder = r.Recorder, Determiner = r.Determiner, Abundance = r.Abundance, Habitat = r.Habitat, Status = r.Status,
                    Qualifier = r.Qualifier, IdRemarks = r.IdRemarks,
                });
            }
            else
            {
                list.Add(r);
            }
        }

        return list;
    }

    /// <summary>The records a figure shows, numbered in a stable order (group, date, position).</summary>
    public static List<FigurePoint> Points(IEnumerable<StudyRecord> records, FigureSpec spec, IReadOnlyList<GroupStyle> groups)
    {
        var order = groups.Select((g, i) => (g.Name, i)).ToDictionary(x => x.Name, x => x.i, StringComparer.OrdinalIgnoreCase);
        var hidden = new HashSet<string>(spec.HiddenGroups, StringComparer.OrdinalIgnoreCase);
        var all = records as IReadOnlyList<StudyRecord> ?? records.ToList();
        var sites = Sites.Assign(all, spec.SiteRadiusM);
        IEnumerable<StudyRecord> pool = all;
        if (spec.LatestPerSite)
        {
            // one symbol per stand: its latest visit among the years shown
            pool = all.Where(r => r.Visible && (spec.ToYear == null || r.Date == null || r.Date.Value.Year <= spec.ToYear))
                .GroupBy(r => sites.TryGetValue(r.Id, out var v) ? v.Site : -r.Id)
                .Select(g => g.OrderBy(r => r.Date ?? DateTime.MinValue).ThenBy(r => r.Id).Last());
        }

        var shown = pool.Where(r => r.Visible && !hidden.Contains(r.Group) &&
                                       (spec.FromYear == null || r.Date?.Year >= spec.FromYear) &&
                                       (spec.ToYear == null || r.Date?.Year <= spec.ToYear) &&
                                       (spec.FromYear == null && spec.ToYear == null || r.Date != null))
            .OrderBy(r => order.TryGetValue(r.Group, out var i) ? i : int.MaxValue)
            .ThenBy(r => r.Group, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Date ?? DateTime.MaxValue)
            .ThenBy(r => r.Latitude).ThenBy(r => r.Longitude)
            .ToList();
        var n = 0;
        return shown.Select(r =>
        {
            var (lat, lon) = Blur(r.Latitude, r.Longitude, spec.BlurKm);
            var site = sites.TryGetValue(r.Id, out var v) ? v : default;
            return new FigurePoint(++n, r.Group, lat, lon, r.Date, r.Note, r.Source, r.OriginalPosition,
                spec.BlurKm > 0 ? spec.BlurKm * 1000 / Math.Sqrt(2) : r.UncertaintyM, r.Id,
                r.Recorder, r.Determiner, r.Abundance, r.Habitat, r.Status, site.Site, Math.Max(1, site.Visit), Math.Max(1, site.Visits),
                r.Qualifier, r.IdRemarks);
        }).ToList();
    }

    /// <summary>Rounds a position to the centre of a square of this many km (in the national grid where there is one).</summary>
    public static (double Lat, double Lon) Blur(double lat, double lon, int km)
    {
        if (km <= 0)
        {
            return (lat, lon);
        }

        var (_, c) = GridRef.Square(lat, lon, km, lat);
        return (c.Average(p => p.Lat), c.Average(p => p.Lon));
    }

    /// <summary>The panels to draw: one, or one per year or per group (at most 9).</summary>
    public static List<FigurePanel> Panels(IReadOnlyList<FigurePoint> points, FigureSpec spec)
    {
        var panels = new List<FigurePanel>();
        if (spec.Panels == SmallMultiples.ByYear)
        {
            var years = points.Where(p => p.Date != null).Select(p => p.Date!.Value.Year).Distinct().Order().TakeLast(9).ToList();
            // cumulative: each year shows everything recorded up to and including it, which is how spread is read
            foreach (var y in years)
            {
                var upTo = points.Where(p => p.Date?.Year <= y).ToList();
                panels.Add(new FigurePanel(y.ToString(CultureInfo.InvariantCulture), upTo, Squares(upTo, spec)));
            }
        }
        else if (spec.Panels == SmallMultiples.ByGroup)
        {
            foreach (var g in points.Select(p => p.Group).Distinct(StringComparer.OrdinalIgnoreCase).Take(9))
            {
                var mine = points.Where(p => string.Equals(p.Group, g, StringComparison.OrdinalIgnoreCase)).ToList();
                panels.Add(new FigurePanel(g, mine, Squares(mine, spec)));
            }
        }

        if (panels.Count == 0)
        {
            panels.Add(new FigurePanel(null, points, Squares(points, spec)));
        }

        return panels;
    }

    public static List<FigureSquare> Squares(IEnumerable<FigurePoint> points, FigureSpec spec)
    {
        if (spec.GridSquareKm <= 0)
        {
            return new List<FigureSquare>();
        }

        var squares = new Dictionary<(string, string), (string Group, (double Lat, double Lon)[] Corners, int Count)>();
        foreach (var p in points)
        {
            var (key, corners) = GridRef.Square(p.Latitude, p.Longitude, spec.GridSquareKm, spec.CentreLat);
            var k = (p.Group.ToUpperInvariant(), key);
            squares[k] = squares.TryGetValue(k, out var v) ? (v.Group, v.Corners, v.Count + 1) : (p.Group, corners, 1);
        }

        return squares.Values.Select(v => new FigureSquare(v.Group, v.Corners, v.Count)).ToList();
    }

    /// <summary>The area that holds all points, as centre and width, with a margin, for the figure's shape.</summary>
    public static (double Lat, double Lon, double WidthKm) FitArea(IReadOnlyList<(double Lat, double Lon)> pts, double aspect)
    {
        if (pts.Count == 0)
        {
            return (53.4, -8.0, 450); // Ireland
        }

        double s = pts.Min(p => p.Lat), n = pts.Max(p => p.Lat), w = pts.Min(p => p.Lon), e = pts.Max(p => p.Lon);
        var lat = (s + n) / 2;
        var cos = Math.Cos(lat * Math.PI / 180);
        var wKm = Math.Max((e - w) * 111.32 * cos, (n - s) * 111.32 / aspect);
        return (lat, (w + e) / 2, Math.Max(2, wKm * 1.35 + 2));
    }

    /// <summary>A round length for the scale bar, about a quarter of the map width: 1, 2 or 5 times a power of ten.</summary>
    public static double NiceDistanceKm(double mapWidthKm)
    {
        var target = mapWidthKm / 4;
        var p = Math.Pow(10, Math.Floor(Math.Log10(target)));
        foreach (var m in new[] { 5.0, 2.0, 1.0 })
        {
            if (m * p <= target)
            {
                return m * p;
            }
        }

        return p;
    }

    /// <summary>"Species recorded, 2024 to 2026" from the points shown.</summary>
    public static string DefaultLegendTitle(IReadOnlyList<FigurePoint> points)
    {
        var years = points.Where(p => p.Date != null).Select(p => p.Date!.Value.Year).ToList();
        if (years.Count == 0)
        {
            return "Records";
        }

        int a = years.Min(), b = years.Max();
        return a == b ? $"Records, {a}" : $"Records, {a} to {b}";
    }

    /// <summary>A caption to paste under the figure, with the counts and the base map credit.</summary>
    public static string DefaultCaption(IReadOnlyList<FigurePoint> points, FigureSpec spec, string baseMapCredit)
    {
        var groups = points.Select(p => p.Group).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        var years = points.Where(p => p.Date != null).Select(p => p.Date!.Value.Year).ToList();
        var when = years.Count == 0 ? "" : years.Min() == years.Max() ? $" in {years.Min()}" : $", {years.Min()} to {years.Max()}";
        var what = groups == 1 ? $"Records of {points.FirstOrDefault()?.Group ?? "the species"}" : $"Records of {groups} species";
        var sb = new StringBuilder($"{what}{when} (n = {points.Count}).");
        if (spec.GridSquareKm > 0)
        {
            sb.Append(CultureInfo.InvariantCulture, $" Shown as presence in {spec.GridSquareKm} km grid squares.");
        }

        if (spec.BlurKm > 0)
        {
            sb.Append(CultureInfo.InvariantCulture, $" Positions rounded to {spec.BlurKm} km.");
        }

        if (spec.Panels == SmallMultiples.ByYear)
        {
            sb.Append(" Each map shows all records up to the end of that year.");
        }

        if (spec.LatestPerSite)
        {
            sb.Append(" One symbol for each stand, showing its latest visit.");
        }

        if (spec.StatusSymbols && points.Any(p => p.Status != SiteStatus.Present))
        {
            sb.Append(" Filled symbols: present; white centre: treated; hollow: no longer found.");
        }

        sb.Append(' ').Append(baseMapCredit);
        return sb.ToString();
    }
}

/// <summary>
/// 0.14.0, monitoring: records of one species close to each other are visits to the same stand.
/// Stands are numbered in the order they were first recorded; visits in date order.
/// </summary>
public static class Sites
{
    public readonly record struct Info(int Site, int Visit, int Visits);

    public static Dictionary<long, Info> Assign(IReadOnlyList<StudyRecord> records, int radiusM)
    {
        var result = new Dictionary<long, Info>();
        var radius = Math.Max(1, radiusM);
        var sites = new List<(string Group, double Lat, double Lon, List<StudyRecord> Members)>();
        foreach (var r in records.OrderBy(r => r.Date ?? DateTime.MaxValue).ThenBy(r => r.Id))
        {
            var at = -1;
            var best = double.MaxValue;
            for (var i = 0; i < sites.Count; i++)
            {
                if (!string.Equals(sites[i].Group, r.Group, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var d = GeoMath.DistanceM(sites[i].Lat, sites[i].Lon, r.Latitude, r.Longitude);
                if (d <= radius && d < best)
                {
                    (at, best) = (i, d);
                }
            }

            if (at < 0)
            {
                // the first record fixes where the stand is, so later visits cannot make it wander
                sites.Add((r.Group, r.Latitude, r.Longitude, new List<StudyRecord> { r }));
            }
            else
            {
                sites[at].Members.Add(r);
            }
        }

        for (var i = 0; i < sites.Count; i++)
        {
            var m = sites[i].Members;
            for (var v = 0; v < m.Count; v++)
            {
                result[m[v].Id] = new Info(i + 1, v + 1, m.Count);
            }
        }

        return result;
    }

    /// <summary>"12 stands: 7 present, 3 treated, 2 no longer found" from the latest visit to each.</summary>
    public static string Summary(IReadOnlyList<StudyRecord> records, int radiusM)
    {
        if (records.Count == 0)
        {
            return "";
        }

        var info = Assign(records, radiusM);
        var latest = records.GroupBy(r => info[r.Id].Site).Select(g => g.OrderBy(r => r.Date ?? DateTime.MinValue).ThenBy(r => r.Id).Last()).ToList();
        int present = latest.Count(r => r.Status == SiteStatus.Present), treated = latest.Count(r => r.Status == SiteStatus.Treated), gone = latest.Count(r => r.Status == SiteStatus.Gone);
        var revisited = records.GroupBy(r => info[r.Id].Site).Count(g => g.Count() > 1);
        var parts = new List<string>();
        if (present > 0)
        {
            parts.Add($"{present} present");
        }

        if (treated > 0)
        {
            parts.Add($"{treated} treated");
        }

        if (gone > 0)
        {
            parts.Add($"{gone} no longer found");
        }

        return (latest.Count == 1 ? "1 stand" : $"{latest.Count} stands") + ": " + string.Join(", ", parts) +
               (revisited > 0 ? $" · {revisited} visited more than once" : "");
    }
}

/// <summary>Distances on the ground.</summary>
public static class GeoMath
{
    public static double DistanceM(double lat1, double lon1, double lat2, double lon2)
    {
        const double r = 6371008.8;
        double p1 = lat1 * Math.PI / 180, p2 = lat2 * Math.PI / 180, dp = p2 - p1, dl = (lon2 - lon1) * Math.PI / 180;
        var a = Math.Sin(dp / 2) * Math.Sin(dp / 2) + Math.Cos(p1) * Math.Cos(p2) * Math.Sin(dl / 2) * Math.Sin(dl / 2);
        return 2 * r * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }

    /// <summary>A box this many km around a set of positions: (south, west, north, east).</summary>
    public static (double S, double W, double N, double E) Box(IEnumerable<(double Lat, double Lon)> pts, double marginKm)
    {
        var list = pts.ToList();
        double s = list.Min(p => p.Lat), n = list.Max(p => p.Lat), w = list.Min(p => p.Lon), e = list.Max(p => p.Lon);
        var dLat = marginKm / 111.32;
        var dLon = marginKm / (111.32 * Math.Max(0.1, Math.Cos((s + n) / 2 * Math.PI / 180)));
        return (Math.Max(-90, s - dLat), Math.Max(-180, w - dLon), Math.Min(90, n + dLat), Math.Min(180, e + dLon));
    }
}

/// <summary>0.14.0: how a study's own records sit among the published ones.</summary>
public static class Novelty
{
    /// <summary>Distance in km to the nearest published record of the same species; null when there is none.</summary>
    public static double? NearestKm(double lat, double lon, string group, IEnumerable<KnownRecord> known)
    {
        double? best = null;
        foreach (var k in known)
        {
            if (!string.Equals(k.Group, group, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var d = GeoMath.DistanceM(lat, lon, k.Latitude, k.Longitude) / 1000;
            if (best == null || d < best)
            {
                best = d;
            }
        }

        return best;
    }

    /// <summary>
    /// "3.2 km" or "none within 10 km". Empty when the species was not fetched, or the record lies outside the
    /// area that was fetched (nothing can be said there).
    /// </summary>
    public static string Text(double lat, double lon, string group, IReadOnlyList<KnownRecord> known, IReadOnlyList<KnownFetch> fetches, int noveltyKm)
    {
        var f = fetches.FirstOrDefault(x => string.Equals(x.Group, group, StringComparison.OrdinalIgnoreCase));
        if (f == null || lat < f.South || lat > f.North || lon < f.West || lon > f.East)
        {
            return "";
        }

        var d = NearestKm(lat, lon, group, known);
        if (d is { } km && km <= noveltyKm)
        {
            return km < 0.1 ? "under 100 m" : km.ToString(km < 10 ? "0.0" : "0", CultureInfo.InvariantCulture) + " km";
        }

        // with more records published than fetched, a nearer one may exist among those not fetched
        return f.Truncated ? "not checked (too many published records)" : $"none within {noveltyKm} km";
    }

    public static bool IsNew(string text) => text.StartsWith("none within", StringComparison.Ordinal);
}

/// <summary>
/// Darwin Core occurrence table (https://dwc.tdwg.org): the format GBIF and the National Biodiversity Data Centre accept.
/// </summary>
public static class DarwinCore
{
    /// <summary>
    /// The records as Darwin Core. With the species list: the accepted name, GBIF taxon id and family, and
    /// establishmentMeans / degreeOfEstablishment when a list has the species for the record's country.
    /// </summary>
    public static string Csv(IEnumerable<FigurePoint> points, string datasetName, Species.SpeciesIndex? species = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("occurrenceID,basisOfRecord,scientificName,acceptedNameUsage,taxonID,family,eventDate,decimalLatitude,decimalLongitude,geodeticDatum," +
                      "coordinateUncertaintyInMeters,verbatimCoordinates,countryCode,recordedBy,identifiedBy,organismQuantity,habitat," +
                      "establishmentMeans,degreeOfEstablishment,occurrenceRemarks,datasetName,associatedMedia,occurrenceStatus," +
                      "identificationQualifier,identificationRemarks");
        var checks = new Dictionary<string, Species.NameCheck>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in points)
        {
            var basis = p.Source.StartsWith("Photo", StringComparison.Ordinal) ? "MachineObservation" : "HumanObservation";
            var country = Species.SpeciesIndex.CountryOf(p.Latitude, p.Longitude) ?? "";
            Species.NameCheck? check = null;
            IReadOnlyList<Species.SpeciesStatus> status = Array.Empty<Species.SpeciesStatus>();
            if (species is { IsReady: true })
            {
                if (!checks.TryGetValue(p.Group, out check))
                {
                    checks[p.Group] = check = species.Check(p.Group);
                }

                status = species.StatusAt(p.Group, p.Latitude, p.Longitude);
            }

            var accepted = check?.Accepted;
            sb.Append(CultureInfo.InvariantCulture, $"{Esc(datasetName)}-{p.Number},{basis},{Esc(p.Group)},");
            sb.Append(CultureInfo.InvariantCulture, $"{Esc(accepted?.WithAuthor ?? "")},{(accepted != null ? "https://www.gbif.org/species/" + accepted.Id.ToString(CultureInfo.InvariantCulture) : "")},{Esc(accepted?.Family ?? "")},");
            sb.Append(CultureInfo.InvariantCulture, $"{p.Date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)},");
            sb.Append(CultureInfo.InvariantCulture, $"{p.Latitude:0.######},{p.Longitude:0.######},WGS84,{(p.UncertaintyM is { } u ? Math.Round(u).ToString(CultureInfo.InvariantCulture) : "")},");
            sb.Append(CultureInfo.InvariantCulture, $"{Esc(p.OriginalPosition ?? "")},{country},{Esc(p.Recorder ?? "")},{Esc(p.Determiner ?? "")},{Esc(p.Abundance ?? "")},{Esc(p.Habitat ?? "")},");
            sb.Append(status.Count > 0 ? "introduced," : ",").Append(status.Any(s => s.Invasive) ? "invasive," : ",");
            // a treated stand is still there: the remark says so; "no longer found" is a record of absence
            var remark = p.Status == SiteStatus.Treated ? (string.IsNullOrWhiteSpace(p.Note) ? "treated" : "treated; " + p.Note) : p.Note ?? "";
            sb.Append(CultureInfo.InvariantCulture, $"{Esc(remark)},{Esc(datasetName)},");
            sb.Append(p.Source.StartsWith("Photo", StringComparison.Ordinal) ? Esc(p.Source[(p.Source.IndexOf(':', StringComparison.Ordinal) + 1)..].Trim()) : "");
            sb.Append(p.Status == SiteStatus.Gone ? ",absent" : ",present");
            sb.AppendLine(CultureInfo.InvariantCulture, $",{Esc(p.Qualifier ?? "")},{Esc(p.IdRemarks ?? "")}");
        }

        return sb.ToString();
    }

    private static string Esc(string s) => s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : s;
}
