namespace PhotoLocator.Core.Clustering;

/// <summary>A point to cluster, in any planar coordinate system (the map uses Web Mercator metres).</summary>
public readonly record struct ClusterPoint(long Id, double X, double Y, bool Flagged);

/// <summary>One or more photos drawn as a single pin.</summary>
public sealed class Cluster
{
    public required IReadOnlyList<long> Ids { get; init; }
    public required double X { get; init; }
    public required double Y { get; init; }
    public required double MinX { get; init; }
    public required double MinY { get; init; }
    public required double MaxX { get; init; }
    public required double MaxY { get; init; }
    public required int FlaggedCount { get; init; }

    public int Count => Ids.Count;
    public bool IsSingle => Ids.Count == 1;

    /// <summary>True when every photo in the cluster sits on (almost) the same spot, so zooming in cannot split it.</summary>
    public bool IsSameSpot(double tolerance) => MaxX - MinX <= tolerance && MaxY - MinY <= tolerance;
}

/// <summary>
/// Grid clustering: points in the same square cell are drawn as one pin at their average position.
/// The grid is anchored at the coordinate origin, so panning does not change the result;
/// only a zoom change (a new cell size) does.
/// </summary>
public static class GridClusterer
{
    public static List<Cluster> Cluster(IEnumerable<ClusterPoint> points, double cellSize)
    {
        if (cellSize <= 0 || double.IsNaN(cellSize) || double.IsInfinity(cellSize))
        {
            throw new ArgumentOutOfRangeException(nameof(cellSize), "Cell size must be a positive number.");
        }

        var cells = new Dictionary<(long, long), List<ClusterPoint>>();
        foreach (var p in points)
        {
            var key = ((long)Math.Floor(p.X / cellSize), (long)Math.Floor(p.Y / cellSize));
            if (!cells.TryGetValue(key, out var list))
            {
                list = new List<ClusterPoint>();
                cells[key] = list;
            }

            list.Add(p);
        }

        var result = new List<Cluster>(cells.Count);
        foreach (var list in cells.Values)
        {
            result.Add(new Cluster
            {
                Ids = list.Select(p => p.Id).ToList(),
                X = list.Average(p => p.X),
                Y = list.Average(p => p.Y),
                MinX = list.Min(p => p.X),
                MinY = list.Min(p => p.Y),
                MaxX = list.Max(p => p.X),
                MaxY = list.Max(p => p.Y),
                FlaggedCount = list.Count(p => p.Flagged),
            });
        }

        // Stable order: big clusters first, then by position, so redraws do not flicker.
        result.Sort((a, b) => b.Count != a.Count ? b.Count.CompareTo(a.Count) : a.X != b.X ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y));
        return result;
    }
}
