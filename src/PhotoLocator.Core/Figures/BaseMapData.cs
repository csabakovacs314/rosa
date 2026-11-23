using System.IO.Compression;
using System.Reflection;

namespace PhotoLocator.Core.Figures;

/// <summary>One shape of the base map: rings of a polygon, or one line, in degrees (x = longitude).</summary>
public sealed class MapFeature
{
    public required int ScaleRank { get; init; }
    public required double[][] Rings { get; init; }
    public double West { get; init; }
    public double South { get; init; }
    public double East { get; init; }
    public double North { get; init; }

    public bool Intersects(double west, double south, double east, double north) =>
        East >= west && West <= east && North >= south && South <= north;
}

/// <summary>
/// Natural Earth 1:10m (public domain), bundled: land, small islands, lakes, rivers and land borders.
/// Good for maps of a county, a country or a continent; coarse (about 1 km) for a harbour or a town.
/// </summary>
public sealed class BaseMapData
{
    public IReadOnlyList<MapFeature> Land { get; }
    public IReadOnlyList<MapFeature> Islands { get; }
    public IReadOnlyList<MapFeature> Lakes { get; }
    public IReadOnlyList<MapFeature> Rivers { get; }
    public IReadOnlyList<MapFeature> Borders { get; }

    private static readonly Lazy<BaseMapData> SharedData = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    public static BaseMapData Shared => SharedData.Value;

    /// <summary>Below this width the Natural Earth coast is visibly rough.</summary>
    public const double CoarseBelowKm = 60;

    private BaseMapData(List<List<MapFeature>> layers)
    {
        Land = layers[0];
        Islands = layers[1];
        Lakes = layers[2];
        Rivers = layers[3];
        Borders = layers[4];
    }

    private static BaseMapData Load()
    {
        using var raw = Assembly.GetExecutingAssembly().GetManifestResourceStream("PhotoLocator.Core.Figures.naturalearth10m.gz")
                        ?? throw new InvalidOperationException("The base map is missing from the app.");
        using var gz = new GZipStream(raw, CompressionMode.Decompress);
        using var ms = new MemoryStream();
        gz.CopyTo(ms);
        var b = ms.ToArray();
        var pos = 0;
        if (b[0] != 'P' || b[1] != 'L' || b[2] != 'B' || b[3] != 'M')
        {
            throw new InvalidDataException("The base map is damaged.");
        }

        pos = 5;
        int layerCount = b[pos++];
        long Varint()
        {
            long v = 0;
            var shift = 0;
            while (true)
            {
                var x = b[pos++];
                v |= (long)(x & 0x7F) << shift;
                if ((x & 0x80) == 0)
                {
                    return v;
                }

                shift += 7;
            }
        }

        var layers = new List<List<MapFeature>>();
        for (var l = 0; l < layerCount; l++)
        {
            pos++; // kind
            var count = (int)Varint();
            var list = new List<MapFeature>(count);
            for (var f = 0; f < count; f++)
            {
                int rank = b[pos++];
                var ringCount = (int)Varint();
                var rings = new double[ringCount][];
                double w = 180, s = 90, e = -180, n = -90;
                for (var r = 0; r < ringCount; r++)
                {
                    var pts = (int)Varint();
                    var ring = new double[pts * 2];
                    long x = 0, y = 0;
                    for (var p = 0; p < pts; p++)
                    {
                        var dx = Varint();
                        var dy = Varint();
                        x += (dx >> 1) ^ -(dx & 1);
                        y += (dy >> 1) ^ -(dy & 1);
                        var lon = x / 1e5;
                        var lat = y / 1e5;
                        ring[p * 2] = lon;
                        ring[p * 2 + 1] = lat;
                        w = Math.Min(w, lon);
                        e = Math.Max(e, lon);
                        s = Math.Min(s, lat);
                        n = Math.Max(n, lat);
                    }

                    rings[r] = ring;
                }

                list.Add(new MapFeature { ScaleRank = rank, Rings = rings, West = w, South = s, East = e, North = n });
            }

            layers.Add(list);
        }

        return new BaseMapData(layers);
    }
}
