using System.Numerics;
using PhotoLocator.Core.Models;

namespace PhotoLocator.Core.Similar;

/// <summary>Makes a 64-bit perceptual hash of a photo (difference hash). Platform-specific: needs decoding.</summary>
public interface IImageHasher
{
    long? Hash(PhotoRecord photo);
}

public sealed record SimilarPhoto(PhotoRecord Photo, int Distance)
{
    /// <summary>0..100: how alike the two pictures look (100 = the same picture).</summary>
    public int Percent => (int)Math.Round((64 - Distance) * 100.0 / 64);
}

/// <summary>Finds files that show the same picture: re-saved, edited, resized or recompressed copies.</summary>
public static class Similarity
{
    /// <summary>Up to this many differing bits counts as the same picture (about 88 % alike).</summary>
    public const int MaxDistance = 8;

    public static int Distance(long a, long b) => BitOperations.PopCount((ulong)(a ^ b));

    /// <summary>dHash: brightness of a 9 x 8 grey image, one bit per pair of horizontal neighbours.</summary>
    public static long DifferenceHash(byte[] gray9x8)
    {
        if (gray9x8.Length != 72)
        {
            throw new ArgumentException("Expected 9 x 8 grey pixels.", nameof(gray9x8));
        }

        ulong h = 0;
        var bit = 0;
        for (var y = 0; y < 8; y++)
        {
            for (var x = 0; x < 8; x++, bit++)
            {
                if (gray9x8[y * 9 + x] > gray9x8[y * 9 + x + 1])
                {
                    h |= 1UL << bit;
                }
            }
        }

        return (long)h;
    }

    /// <summary>
    /// Screenshots and graphics are left out: screenshots of the same app look alike without being copies,
    /// and the point is finding edited versions of photos.
    /// </summary>
    private static bool Comparable(PhotoRecord p) => p.PerceptualHash is not null && p.Source != SourceKind.ScreenshotOrGraphic;

    public static List<SimilarPhoto> FindFor(PhotoRecord target, IEnumerable<PhotoRecord> library, int maxDistance = MaxDistance)
    {
        if (target.PerceptualHash is not { } h || !Comparable(target))
        {
            return new List<SimilarPhoto>();
        }

        return library
            .Where(p => p.Id != target.Id && Comparable(p) && p.Sha256 != target.Sha256)
            .Select(p => new SimilarPhoto(p, Distance(h, p.PerceptualHash!.Value)))
            .Where(s => s.Distance <= maxDistance)
            .OrderBy(s => s.Distance)
            .ThenBy(s => s.Photo.TakenLocal ?? DateTime.MaxValue)
            .ToList();
    }

    /// <summary>Number of other files that look the same, for every photo (by id). O(n²), fine for tens of thousands.</summary>
    public static Dictionary<long, int> CountAll(IReadOnlyList<PhotoRecord> photos, int maxDistance = MaxDistance)
    {
        var withHash = photos.Where(Comparable).ToArray();
        var counts = new Dictionary<long, int>();
        for (var i = 0; i < withHash.Length; i++)
        {
            for (var j = i + 1; j < withHash.Length; j++)
            {
                if (withHash[i].Sha256 != withHash[j].Sha256 &&
                    Distance(withHash[i].PerceptualHash!.Value, withHash[j].PerceptualHash!.Value) <= maxDistance)
                {
                    counts[withHash[i].Id] = counts.GetValueOrDefault(withHash[i].Id) + 1;
                    counts[withHash[j].Id] = counts.GetValueOrDefault(withHash[j].Id) + 1;
                }
            }
        }

        return counts;
    }
}
