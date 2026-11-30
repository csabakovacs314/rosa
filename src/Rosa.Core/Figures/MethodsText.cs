using Rosa.Core.Text;
using System.Globalization;
using System.Text;
using Rosa.Core.Species;

namespace Rosa.Core.Figures;

/// <summary>
/// 0.14.0: a paragraph for the methods section of a paper, written from what the figure actually used.
/// Only facts ROSA knows go in; the author edits the rest.
/// </summary>
public static class MethodsText
{
    public sealed class Facts
    {
        public string AppVersion { get; init; } = "";
        public string BaseMapCredit { get; init; } = "";
        public bool NamesChecked { get; init; }
        public bool InvasiveMarked { get; init; }

        /// <summary>Photo records whose species came from a Pl@ntNet suggestion the user accepted.</summary>
        public int PlantNetPhotos { get; init; }

        public IReadOnlyList<KnownFetch> KnownFetches { get; init; } = Array.Empty<KnownFetch>();
        public IReadOnlyList<KnownRecord> Known { get; init; } = Array.Empty<KnownRecord>();
    }

    public static string Write(IReadOnlyList<FigurePoint> points, FigureSpec spec, Facts facts)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        int photos = points.Count(p => p.Source.StartsWith("Photo", StringComparison.Ordinal) || p.Source.StartsWith("Sent photo", StringComparison.Ordinal)),
            tables = points.Count(p => p.Source.StartsWith("Table", StringComparison.Ordinal)),
            byHand = points.Count - photos - tables;
        var species = points.Select(p => p.Group).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        var years = points.Where(p => p.Date != null).Select(p => p.Date!.Value.Year).ToList();

        sb.Append(L.X(string.Create(inv, $"The map shows {points.Count} record{(points.Count == 1 ? "" : "s")} of {species} species")));
        if (years.Count > 0)
        {
            sb.Append(L.X(years.Min() == years.Max() ? string.Create(inv, $" from {years.Min()}") : string.Create(inv, $" from {years.Min()} to {years.Max()}")));
        }

        sb.Append(". ");
        var sources = new List<string>();
        if (photos > 0)
        {
            sources.Add(string.Create(inv, $"the GPS position stored in georeferenced photographs (n = {photos})"));
        }

        if (tables > 0)
        {
            sources.Add(string.Create(inv, $"field records supplied as tables (n = {tables})"));
        }

        if (byHand > 0)
        {
            sources.Add(string.Create(inv, $"positions placed by hand on the map (n = {byHand})"));
        }

        if (sources.Count > 0)
        {
            sb.Append(L.X("Positions come from ")).Append(Join(sources.Select(L.X).ToList())).Append(L.X("; coordinates are WGS84. "));
        }

        if (spec.BlurKm > 0)
        {
            sb.Append(L.X(string.Create(inv, $"Positions were rounded to {spec.BlurKm} km before mapping. ")));
        }

        if (spec.GridSquareKm > 0)
        {
            sb.Append(L.X(string.Create(inv, $"Records are shown as presence in {spec.GridSquareKm} km grid squares. ")));
        }

        if (spec.LatestPerSite || spec.StatusSymbols)
        {
            sb.Append(L.X(string.Create(inv, $"Records of one species within {spec.SiteRadiusM} m of each other were treated as visits to the same stand")));
            sb.Append(spec.LatestPerSite ? L.X("; each stand is shown once, with the result of its latest visit. ") : ". ");
        }

        if (facts.NamesChecked)
        {
            sb.Append(L.X("Species names follow the GBIF Backbone Taxonomy (GBIF Secretariat 2023). "));
        }

        if (facts.InvasiveMarked)
        {
            sb.Append(L.X("Invasive status follows the Global Register of Introduced and Invasive Species (Pagad et al. 2022) and, in EU member states, the list of invasive alien species of Union concern. "));
        }

        if (facts.PlantNetPhotos > 0)
        {
            sb.Append(L.X(string.Create(inv, $"For {facts.PlantNetPhotos} photograph{(facts.PlantNetPhotos == 1 ? "" : "s")} the identification started from a Pl@ntNet suggestion that was then checked by the determiner. ")));
        }

        if (spec.KnownRecords && facts.KnownFetches.Count > 0)
        {
            var day = facts.KnownFetches.Max(f => f.FetchedUtc).ToLocalTime().ToString("d MMMM yyyy", Rosa.Core.Text.L.ExportCulture);
            var datasets = GbifCitation.Datasets(facts.Known).Count;
            sb.Append(L.X(string.Create(inv, $"Previously published records ({facts.Known.Count.ToString("N0", inv)} occurrences from {datasets} dataset{(datasets == 1 ? "" : "s")}) were taken from the GBIF occurrence search (GBIF.org, accessed {day}) with coordinates, without flagged geospatial issues")));
            if (facts.KnownFetches.Any(f => f.Truncated))
            {
                sb.Append(L.X(string.Create(inv, $"; for species with more than {GbifClient.MaxRecords.ToString("N0", inv)} records in the area only the first {GbifClient.MaxRecords.ToString("N0", inv)} were used")));
            }

            sb.Append(L.X(". [Register the datasets listed in gbif-datasets.csv as a derived dataset at GBIF.org and cite its DOI here.] "));
        }

        sb.Append(L.X(string.Create(inv, $"The map was drawn with ROSA {facts.AppVersion}. {facts.BaseMapCredit}")));
        return sb.ToString().Trim();
    }

    private static string Join(List<string> parts) => parts.Count switch
    {
        1 => parts[0],
        2 => parts[0] + L.X(" and ") + parts[1],
        _ => string.Join(", ", parts.Take(parts.Count - 1)) + L.X(" and ") + parts[^1],
    };
}
