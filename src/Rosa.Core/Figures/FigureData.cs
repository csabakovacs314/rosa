using System.Globalization;
using System.Text;

namespace Rosa.Core.Figures;

/// <summary>One point as drawn: its number matches the row of the table exported with the figure.</summary>
public sealed record FigurePoint(int Number, string Group, double Latitude, double Longitude, DateTime? Date, string? Note,
    string Source, string? OriginalPosition, double? UncertaintyM, long RecordId,
    string? Recorder = null, string? Determiner = null, string? Abundance = null, string? Habitat = null);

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
                    Recorder = r.Recorder, Determiner = r.Determiner, Abundance = r.Abundance, Habitat = r.Habitat,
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
        var shown = records.Where(r => r.Visible && !hidden.Contains(r.Group) &&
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
            return new FigurePoint(++n, r.Group, lat, lon, r.Date, r.Note, r.Source, r.OriginalPosition,
                spec.BlurKm > 0 ? spec.BlurKm * 1000 / Math.Sqrt(2) : r.UncertaintyM, r.Id,
                r.Recorder, r.Determiner, r.Abundance, r.Habitat);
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

        sb.Append(' ').Append(baseMapCredit);
        return sb.ToString();
    }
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
                      "establishmentMeans,degreeOfEstablishment,occurrenceRemarks,datasetName,associatedMedia");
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
            sb.Append(CultureInfo.InvariantCulture, $"{Esc(p.Note ?? "")},{Esc(datasetName)},");
            sb.AppendLine(p.Source.StartsWith("Photo", StringComparison.Ordinal) ? Esc(p.Source[(p.Source.IndexOf(':', StringComparison.Ordinal) + 1)..].Trim()) : "");
        }

        return sb.ToString();
    }

    private static string Esc(string s) => s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : s;
}
