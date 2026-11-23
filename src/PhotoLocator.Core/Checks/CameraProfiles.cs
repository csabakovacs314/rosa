using System.Security.Cryptography;
using System.Text;
using PhotoLocator.Core.Models;

namespace PhotoLocator.Core.Checks;

/// <summary>What Content Credentials verification found (set by the platform's verifier, c2pa.net on Windows).</summary>
public sealed record ProvenanceResult(
    string State,
    string? Signer,
    string? Issuer,
    DateTime? SignedUtc,
    string? Generator,
    IReadOnlyList<string> Actions,
    IReadOnlyList<string> Failures,
    bool Trusted,
    string? Json);

public interface IProvenanceVerifier
{
    /// <summary>Null when the file has no Content Credentials.</summary>
    ProvenanceResult? Verify(string path);
}

/// <summary>
/// Camera fingerprints learned from the user's own library: for each camera model, the picture sizes and the
/// JPEG compression tables its untouched photos have. A photo that does not fit its camera was most likely
/// cropped or saved again by another program.
/// </summary>
public sealed class CameraProfiles
{
    /// <summary>Photos of a model needed before it can be compared (fewer: no judgement).</summary>
    public const int MinReference = 3;

    private readonly Dictionary<string, Profile> _profiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<long, ((int, int) Size, string? Sig, int Weight)> _contribution = new();

    public sealed class Profile
    {
        public int Photos { get; set; }
        public Dictionary<(int, int), int> Sizes { get; } = new();
        public Dictionary<string, int> Signatures { get; } = new();
    }

    public static string? Key(PhotoRecord p) =>
        string.IsNullOrWhiteSpace(p.CameraModel) ? null : $"{p.CameraMake?.Trim()} {p.CameraModel.Trim()}".Trim();

    public static (int, int) SizeKey(int w, int h) => w >= h ? (w, h) : (h, w);

    /// <summary>The fingerprint of a JPEG: its quantization tables, hashed.</summary>
    public static string? Signature(Metadata.JpegInfo? j)
    {
        if (j?.LumaTable == null)
        {
            return null;
        }

        var text = string.Join(",", j.LumaTable) + "|" + (j.ChromaTable == null ? "" : string.Join(",", j.ChromaTable));
        return Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(text)), 0, 8);
    }

    /// <summary>
    /// Builds profiles from photos that look untouched: an image editor did not save them and the user did not
    /// mark them as edited. Photos the user confirmed as original count double.
    /// </summary>
    public static CameraProfiles Learn(IEnumerable<PhotoRecord> library)
    {
        var cp = new CameraProfiles();
        foreach (var p in library)
        {
            if (Key(p) is not { } key || p.Width is not { } w || p.Height is not { } h || p.UserLabel == UserLabel.Edited)
            {
                continue;
            }

            var editor = p.Checks.Any(c => c.CheckId is "A01" or "A10" && c.Result == CheckResult.Fail);
            if (editor && p.UserLabel != UserLabel.Original)
            {
                continue;
            }

            var weight = p.UserLabel == UserLabel.Original ? 2 : 1;
            if (!cp._profiles.TryGetValue(key, out var prof))
            {
                cp._profiles[key] = prof = new Profile();
            }

            prof.Photos += weight;
            var sk = SizeKey(w, h);
            prof.Sizes[sk] = prof.Sizes.GetValueOrDefault(sk) + weight;
            if (p.JpegSignature is { } sig)
            {
                prof.Signatures[sig] = prof.Signatures.GetValueOrDefault(sig) + weight;
            }

            if (p.Id != 0)
            {
                cp._contribution[p.Id] = (sk, p.JpegSignature, weight);
            }
        }

        return cp;
    }

    public Profile? For(PhotoRecord p) => Key(p) is { } k && _profiles.TryGetValue(k, out var prof) ? prof : null;

    public int Count => _profiles.Count;

    /// <summary>A14. The photo itself is left out of its own reference (it may be the only one of its kind).</summary>
    public CheckOutcome Check(PhotoRecord p)
    {
        const string id = "A14", name = "Fits its camera";
        if (p.Jpeg == null && p.JpegSignature == null)
        {
            return new(id, name, CheckResult.NoData, "Only JPEG files are compared with the camera's other photos.");
        }

        var key = Key(p);
        if (key == null || p.Width is not { } w || p.Height is not { } h)
        {
            return new(id, name, CheckResult.NoData, "No camera model recorded.");
        }

        var prof = For(p);
        var sk = SizeKey(w, h);
        var sig = p.JpegSignature ?? Signature(p.Jpeg);
        // leave this photo out of its own reference
        var own = _contribution.TryGetValue(p.Id, out var c) ? c : default;
        var refs = (prof?.Photos ?? 0) - own.Weight;
        if (prof == null || refs < MinReference)
        {
            return new(id, name, CheckResult.NoData,
                $"Fewer than {MinReference} other untouched photos from the {key} are in the library, so there is nothing to compare with yet.");
        }

        var sizeSeen = prof.Sizes.GetValueOrDefault(sk) - (own.Size == sk ? own.Weight : 0) > 0;
        var sigSeen = sig == null || prof.Signatures.Count == 0 ||
                      prof.Signatures.GetValueOrDefault(sig) - (own.Sig == sig ? own.Weight : 0) > 0;
        var known = string.Join(", ", prof.Sizes.OrderByDescending(s => s.Value).Take(3).Select(s => $"{s.Key.Item1} × {s.Key.Item2}"));
        if (!sizeSeen && !sigSeen)
        {
            return new(id, name, CheckResult.Warn,
                $"Neither the size ({w} × {h}) nor the compression matches the {refs} other photos from the {key} (sizes: {known}). " +
                "It was most likely cropped and saved again by an app.");
        }

        if (!sizeSeen)
        {
            return new(id, name, CheckResult.Warn,
                $"No other photo from the {key} has this size ({w} × {h}); its photos are {known}. Usually a crop or straighten, often in the phone's own gallery.");
        }

        if (!sigSeen)
        {
            return new(id, name, CheckResult.Warn,
                $"The size fits, but the JPEG compression differs from the {refs} other photos from the {key}: another app saved this file.");
        }

        return new(id, name, CheckResult.Pass, $"Size and compression match the {refs} other untouched photos from the {key}.");
    }
}
