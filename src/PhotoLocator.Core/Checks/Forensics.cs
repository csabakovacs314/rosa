namespace PhotoLocator.Core.Checks;

/// <summary>Result of the copy-move search (an area copied to another place in the same picture).</summary>
public sealed record CopyMoveResult(bool Found, int ShiftX, int ShiftY, int MatchedBlocks, double Share,
    (int X, int Y, int W, int H) Source, (int X, int Y, int W, int H) Target, IReadOnlyList<(int X, int Y)> Blocks);

/// <summary>
/// Image forensics on a grey picture, in plain .NET so it also runs on Android later.
/// The methods follow the published techniques that the Sherloq toolset collects; the code is written here.
/// </summary>
public static class Forensics
{
    public const int Block = 16;

    /// <summary>
    /// Copy-move (clone stamp) detection after Fridrich et al. (2003), block matching with shift-vector voting:
    /// every 16 x 16 block (step 2) is described by 16 mean-free averages; similar blocks are found by sorting;
    /// a shift that many block pairs share, in one compact area, means a region was copied. Flat blocks are
    /// skipped because sky and walls match everywhere.
    /// </summary>
    public static CopyMoveResult FindCopyMove(byte[] gray, int width, int height, int minShift = 32, int minBlocks = 40)
    {
        const int step = 2;
        const double minStd = 5.0;
        var feats = new List<(short[] F, int X, int Y)>();
        for (var y = 0; y + Block <= height; y += step)
        {
            for (var x = 0; x + Block <= width; x += step)
            {
                double sum = 0, sq = 0;
                var cells = new double[16];
                for (var by = 0; by < Block; by++)
                {
                    var row = (y + by) * width + x;
                    for (var bx = 0; bx < Block; bx++)
                    {
                        double v = gray[row + bx];
                        sum += v;
                        sq += v * v;
                        cells[(by / 4) * 4 + bx / 4] += v;
                    }
                }

                var mean = sum / (Block * Block);
                var std = Math.Sqrt(Math.Max(0, sq / (Block * Block) - mean * mean));
                if (std < minStd)
                {
                    continue;
                }

                var f = new short[16];
                for (var i = 0; i < 16; i++)
                {
                    f[i] = (short)Math.Round((cells[i] / 16 - mean) / 2.0); // quantised: survives mild JPEG noise
                }

                feats.Add((f, x, y));
            }
        }

        feats.Sort((a, b) =>
        {
            for (var i = 0; i < 16; i++)
            {
                var c = a.F[i].CompareTo(b.F[i]);
                if (c != 0)
                {
                    return c;
                }
            }

            return 0;
        });

        var votes = new Dictionary<(int, int), List<(int X, int Y)>>();
        for (var i = 0; i < feats.Count; i++)
        {
            for (var j = i + 1; j < Math.Min(feats.Count, i + 6); j++)
            {
                var d = 0;
                for (var k = 0; k < 16 && d <= 3; k++)
                {
                    d += Math.Abs(feats[i].F[k] - feats[j].F[k]);
                }

                if (d > 3)
                {
                    continue;
                }

                var dx = feats[j].X - feats[i].X;
                var dy = feats[j].Y - feats[i].Y;
                if (dx * dx + dy * dy < minShift * minShift)
                {
                    continue;
                }

                // one direction per pair, so A->B and B->A vote together
                var from = (feats[i].X, feats[i].Y);
                if (dx < 0 || (dx == 0 && dy < 0))
                {
                    dx = -dx;
                    dy = -dy;
                    from = (feats[j].X, feats[j].Y);
                }

                // shifts within 2 px are the same copy (block step)
                var key = (dx / 2 * 2, dy / 2 * 2);
                if (!votes.TryGetValue(key, out var list))
                {
                    votes[key] = list = new List<(int, int)>();
                }

                list.Add(from);
            }
        }

        if (votes.Count == 0)
        {
            return new CopyMoveResult(false, 0, 0, 0, 0, default, default, Array.Empty<(int, int)>());
        }

        var best = votes.OrderByDescending(v => v.Value.Count).First();
        var blocks = best.Value.Distinct().ToList();
        // A real copy is one compact area; a repeated pattern (tiles, windows, text) scatters over the picture
        var minX = blocks.Min(b => b.X);
        var minY = blocks.Min(b => b.Y);
        var maxX = blocks.Max(b => b.X) + Block;
        var maxY = blocks.Max(b => b.Y) + Block;
        var boxArea = (double)(maxX - minX) * (maxY - minY);
        var covered = Math.Min(1.0, blocks.Count * step * step * 4.0 / Math.Max(1, boxArea));
        var share = boxArea / ((double)width * height);
        var found = blocks.Count >= minBlocks && covered >= 0.25 && share < 0.35;
        return new CopyMoveResult(found, best.Key.Item1, best.Key.Item2, blocks.Count, share,
            (minX, minY, maxX - minX, maxY - minY),
            (minX + best.Key.Item1, minY + best.Key.Item2, maxX - minX, maxY - minY), blocks);
    }

    /// <summary>
    /// Noise map: the difference between the picture and a 3 x 3 median of it, averaged per 8 x 8 block.
    /// A pasted part from another camera or a blurred retouch often has a different noise level.
    /// Returns one value per block (row by row) and the size of the grid.
    /// </summary>
    public static (float[] Map, int W, int H) NoiseMap(byte[] gray, int width, int height, int cell = 8)
    {
        var gw = width / cell;
        var gh = height / cell;
        var map = new float[gw * gh];
        Span<byte> n = stackalloc byte[9];
        for (var y = 1; y < height - 1; y++)
        {
            for (var x = 1; x < width - 1; x++)
            {
                var k = 0;
                for (var yy = -1; yy <= 1; yy++)
                {
                    for (var xx = -1; xx <= 1; xx++)
                    {
                        n[k++] = gray[(y + yy) * width + x + xx];
                    }
                }

                n.Sort();
                var gx = x / cell;
                var gy = y / cell;
                if (gx < gw && gy < gh)
                {
                    map[gy * gw + gx] += Math.Abs(gray[y * width + x] - n[4]);
                }
            }
        }

        for (var i = 0; i < map.Length; i++)
        {
            map[i] /= cell * cell;
        }

        return (map, gw, gh);
    }

    /// <summary>
    /// Resampling map after Popescu and Farid (2005), simplified: the error of a linear prediction from the
    /// four neighbours is periodic in an area that was scaled or rotated. Per 64 x 64 block, the strongest
    /// non-zero frequency of that error along rows and columns, against its median (1 = nothing periodic).
    /// </summary>
    public static (float[] Map, int W, int H) ResamplingMap(byte[] gray, int width, int height, int cell = 64)
    {
        var gw = width / cell;
        var gh = height / cell;
        var map = new float[gw * gh];
        var prof = new double[cell];
        for (var gy = 0; gy < gh; gy++)
        {
            for (var gx = 0; gx < gw; gx++)
            {
                double peak = 0;
                for (var axis = 0; axis < 2; axis++)
                {
                    Array.Clear(prof);
                    for (var j = 1; j < cell - 1; j++)
                    {
                        for (var i = 1; i < cell - 1; i++)
                        {
                            var x = gx * cell + (axis == 0 ? i : j);
                            var y = gy * cell + (axis == 0 ? j : i);
                            if (x <= 0 || y <= 0 || x >= width - 1 || y >= height - 1)
                            {
                                continue;
                            }

                            var p = gray[y * width + x];
                            var pred = (gray[y * width + x - 1] + gray[y * width + x + 1] + gray[(y - 1) * width + x] + gray[(y + 1) * width + x]) / 4.0;
                            prof[i] += Math.Abs(p - pred);
                        }
                    }

                    peak = Math.Max(peak, SpectralPeak(prof));
                }

                map[gy * gw + gx] = (float)peak;
            }
        }

        return (map, gw, gh);
    }

    /// <summary>Largest magnitude among frequencies 3..n/2 divided by their median (plain DFT, n = 64).</summary>
    private static double SpectralPeak(double[] s)
    {
        var n = s.Length;
        var mean = s.Average();
        var mags = new List<double>();
        for (var k = 3; k <= n / 2; k++)
        {
            double re = 0, im = 0;
            for (var t = 0; t < n; t++)
            {
                var a = 2 * Math.PI * k * t / n;
                re += (s[t] - mean) * Math.Cos(a);
                im -= (s[t] - mean) * Math.Sin(a);
            }

            mags.Add(Math.Sqrt(re * re + im * im));
        }

        var sorted = mags.OrderBy(m => m).ToList();
        var median = sorted[sorted.Count / 2];
        return median <= 1e-9 ? 1 : mags.Max() / median;
    }

    /// <summary>Stretches a map to 0..255 (1st to 99th percentile), for display as a picture.</summary>
    public static byte[] ToImage(float[] map)
    {
        if (map.Length == 0)
        {
            return Array.Empty<byte>();
        }

        var sorted = map.OrderBy(v => v).ToArray();
        var lo = sorted[(int)(sorted.Length * 0.01)];
        var hi = sorted[(int)(sorted.Length * 0.99)];
        var range = Math.Max(1e-6, hi - lo);
        return map.Select(v => (byte)Math.Clamp((v - lo) / range * 255, 0, 255)).ToArray();
    }

    /// <summary>Share of blocks whose noise is far from the picture's own (more than 3 robust deviations).</summary>
    public static double NoiseOutlierShare(float[] map)
    {
        if (map.Length < 16)
        {
            return 0;
        }

        var sorted = map.OrderBy(v => v).ToArray();
        var median = sorted[sorted.Length / 2];
        var mad = map.Select(v => Math.Abs(v - median)).OrderBy(v => v).ElementAt(map.Length / 2);
        if (mad < 1e-6)
        {
            return 0;
        }

        return map.Count(v => Math.Abs(v - median) > 3 * 1.4826 * mad) / (double)map.Length;
    }
}
