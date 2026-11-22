using PhotoLocator.Core.Clustering;

namespace PhotoLocator.Core.Tests;

public class ClusterTests
{
    [Fact]
    public void Points_in_one_cell_become_one_cluster_at_their_average()
    {
        var c = GridClusterer.Cluster(new[]
        {
            new ClusterPoint(1, 10, 10, false),
            new ClusterPoint(2, 30, 50, true),
            new ClusterPoint(3, 90, 90, false),
        }, 100);

        var only = Assert.Single(c);
        Assert.Equal(3, only.Count);
        Assert.Equal(1, only.FlaggedCount);
        Assert.Equal(130.0 / 3, only.X, 6);
        Assert.Equal(150.0 / 3, only.Y, 6);
        Assert.Equal(10, only.MinX);
        Assert.Equal(90, only.MaxY);
    }

    [Fact]
    public void Points_in_different_cells_stay_apart_and_big_clusters_come_first()
    {
        var c = GridClusterer.Cluster(new[]
        {
            new ClusterPoint(1, 5, 5, false),
            new ClusterPoint(2, 505, 5, false),
            new ClusterPoint(3, 510, 8, false),
        }, 100);

        Assert.Equal(2, c.Count);
        Assert.Equal(2, c[0].Count);
        Assert.True(c[1].IsSingle);
        Assert.Equal(1, c[1].Ids[0]);
    }

    [Fact]
    public void Negative_coordinates_use_floor_not_truncation()
    {
        // -1 and +1 must not share cell 0
        var c = GridClusterer.Cluster(new[] { new ClusterPoint(1, -1, 0, false), new ClusterPoint(2, 1, 0, false) }, 100);
        Assert.Equal(2, c.Count);
    }

    [Fact]
    public void Smaller_cells_split_clusters()
    {
        var pts = Enumerable.Range(0, 10).Select(i => new ClusterPoint(i, i * 50.0, 0, false)).ToList();
        Assert.Single(GridClusterer.Cluster(pts, 1000));
        Assert.Equal(10, GridClusterer.Cluster(pts, 10).Count);
    }

    [Fact]
    public void Same_spot_is_detected()
    {
        var c = GridClusterer.Cluster(new[] { new ClusterPoint(1, 7, 7, false), new ClusterPoint(2, 7.2, 7.1, false) }, 100)[0];
        Assert.True(c.IsSameSpot(1));
        Assert.False(c.IsSameSpot(0.05));
    }

    [Fact]
    public void Empty_input_and_bad_cell_size()
    {
        Assert.Empty(GridClusterer.Cluster(Array.Empty<ClusterPoint>(), 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => GridClusterer.Cluster(Array.Empty<ClusterPoint>(), 0));
    }
}
