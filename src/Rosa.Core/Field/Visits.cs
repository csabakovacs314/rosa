using System.Globalization;
using Rosa.Core.Figures;
using Rosa.Core.Models;
using Rosa.Core.Places;

namespace Rosa.Core.Field;

/// <summary>Photos taken in one go at one place: a stop on a field day.</summary>
public sealed class Visit
{
    public List<PhotoRecord> Photos { get; } = new();
    public DateTime Start => Photos[0].TakenLocal!.Value;
    public DateTime End => Photos[^1].TakenLocal!.Value;
    public int WithLocation => Photos.Count(p => p.Latitude != null && p.Longitude != null);

    /// <summary>The middle of the photos that have a position; null when none has.</summary>
    public (double Lat, double Lon)? Centre
    {
        get
        {
            var located = Photos.Where(p => p.Latitude != null && p.Longitude != null).ToList();
            return located.Count == 0 ? null : (located.Average(p => p.Latitude!.Value), located.Average(p => p.Longitude!.Value));
        }
    }

    public string PlaceText => Centre is { } c ? PlaceIndex.Shared.Nearest(c.Lat, c.Lon)?.Display ?? "" : "";

    /// <summary>"Sat 21 Nov 2026, 10:12 to 11:40".</summary>
    public string WhenText
    {
        get
        {
            var day = Start.ToString("ddd d MMM yyyy", CultureInfo.InvariantCulture);
            var from = Start.ToString("HH:mm", CultureInfo.InvariantCulture);
            var to = End.ToString("HH:mm", CultureInfo.InvariantCulture);
            return from == to ? $"{day}, {from}" : End.Date == Start.Date ? $"{day}, {from} to {to}" : $"{day}, {from} to {End.ToString("ddd HH:mm", CultureInfo.InvariantCulture)}";
        }
    }

    /// <summary>The species most of the photos already have, if any.</summary>
    public string? CommonSpecies => Photos.Where(p => !string.IsNullOrWhiteSpace(p.Species))
        .GroupBy(p => p.Species!, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key;
}

/// <summary>
/// 0.14.0, the field day inbox: new photos sorted into visits. A new visit starts after a pause (45 minutes) or a
/// move (500 m) since the photo before.
/// </summary>
public static class VisitGrouper
{
    public const int GapMinutes = 45;
    public const int GapMetres = 500;

    /// <summary>
    /// Photos that could be records and have not been dealt with: taken with a camera or phone (a capture time),
    /// not a screenshot, not in any study yet, not taken out of the inbox.
    /// </summary>
    public static List<PhotoRecord> Candidates(IEnumerable<PhotoRecord> photos, ISet<long> inStudies, ISet<long> done) =>
        photos.Where(p => p.TakenLocal != null && p.Source != SourceKind.ScreenshotOrGraphic && !inStudies.Contains(p.Id) && !done.Contains(p.Id)).ToList();

    public static List<Visit> Group(IEnumerable<PhotoRecord> photos, int gapMinutes = GapMinutes, int gapMetres = GapMetres)
    {
        var visits = new List<Visit>();
        Visit? current = null;
        PhotoRecord? lastLocated = null;
        foreach (var p in photos.Where(p => p.TakenLocal != null).OrderBy(p => p.TakenLocal).ThenBy(p => p.FileName, StringComparer.OrdinalIgnoreCase))
        {
            var pause = current != null && (p.TakenLocal!.Value - current.End).TotalMinutes > gapMinutes;
            var moved = current != null && lastLocated != null && p.Latitude != null && p.Longitude != null &&
                        GeoMath.DistanceM(lastLocated.Latitude!.Value, lastLocated.Longitude!.Value, p.Latitude.Value, p.Longitude.Value) > gapMetres;
            if (current == null || pause || moved)
            {
                current = new Visit();
                visits.Add(current);
                lastLocated = null;
            }

            current.Photos.Add(p);
            if (p.Latitude != null && p.Longitude != null)
            {
                lastLocated = p;
            }
        }

        // newest first: the last field day is what people come for
        visits.Reverse();
        return visits;
    }
}
