using System.Text.Json;
using ContentAuthenticity;
using PhotoLocator.Core.Checks;

namespace PhotoLocator.Desktop.Services;

/// <summary>
/// Verifies Content Credentials with the official C2PA library (c2pa-rs through c2pa.net, MIT) against the
/// C2PA trust list that ships with the app. Offline: remote manifests and OCSP are not fetched.
/// </summary>
public sealed class C2paVerifier : IProvenanceVerifier
{
    private static readonly Lazy<string> Settings = new(() =>
    {
        using var s = typeof(C2paVerifier).Assembly.GetManifestResourceStream("PhotoLocator.C2paTrustList.pem")!;
        var pem = new StreamReader(s).ReadToEnd();
        return JsonSerializer.Serialize(new { verify = new { verify_trust = true }, trust = new { trust_anchors = pem } });
    });

    private static readonly HashSet<string> Formats = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".jpe", ".png", ".webp", ".heic", ".heif", ".avif", ".tif", ".tiff", ".dng",
    };

    /// <summary>Quick look for a C2PA (JUMBF) block, so files without one never reach the native library.</summary>
    private static bool MayHaveManifest(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            var buf = new byte[Math.Min(fs.Length, 4 * 1024 * 1024)];
            var n = fs.Read(buf, 0, buf.Length);
            var span = buf.AsSpan(0, n);
            return span.IndexOf("jumb"u8) >= 0 || span.IndexOf("c2pa"u8) >= 0;
        }
        catch (IOException)
        {
            return false;
        }
    }

    public ProvenanceResult? Verify(string path)
    {
        if (!Formats.Contains(Path.GetExtension(path)) || !MayHaveManifest(path))
        {
            return null;
        }

        string json;
        try
        {
            using var cb = new ContextBuilder();
            cb.SetSettings(Settings.Value, "json");
            using var ctx = cb.Build();
            using var reader = new Reader(ctx).WithFile(path);
            json = reader.Json;
        }
        catch (Exception ex) when (ex.Message.Contains("no JUMBF", StringComparison.OrdinalIgnoreCase) ||
                                   ex.Message.Contains("ManifestNotFound", StringComparison.OrdinalIgnoreCase) ||
                                   ex.GetType().Name.Contains("NotFound", StringComparison.Ordinal))
        {
            return null;
        }

        return Parse(json);
    }

    public static ProvenanceResult Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var state = root.TryGetProperty("validation_state", out var vs) ? vs.GetString() ?? "Unknown" : "Unknown";
        var failures = new List<string>();
        if (root.TryGetProperty("validation_results", out var vr) && vr.TryGetProperty("activeManifest", out var am) &&
            am.TryGetProperty("failure", out var fl))
        {
            foreach (var f in fl.EnumerateArray())
            {
                var code = f.TryGetProperty("code", out var c) ? c.GetString() : null;
                var expl = f.TryGetProperty("explanation", out var e) ? e.GetString() : code;
                if (expl != null)
                {
                    failures.Add(expl);
                }
            }
        }

        string? signer = null, issuer = null, generator = null;
        DateTime? when = null;
        var actions = new List<string>();
        if (root.TryGetProperty("active_manifest", out var a) && a.GetString() is { } active &&
            root.TryGetProperty("manifests", out var ms) && ms.TryGetProperty(active, out var m))
        {
            if (m.TryGetProperty("signature_info", out var si))
            {
                signer = si.TryGetProperty("common_name", out var cn) ? cn.GetString() : null;
                issuer = si.TryGetProperty("issuer", out var iss) ? iss.GetString() : null;
                if (si.TryGetProperty("time", out var t) && DateTimeOffset.TryParse(t.GetString(), out var dto))
                {
                    when = dto.UtcDateTime;
                }
            }

            if (m.TryGetProperty("claim_generator_info", out var cg) && cg.ValueKind == JsonValueKind.Array && cg.GetArrayLength() > 0 &&
                cg[0].TryGetProperty("name", out var gn))
            {
                generator = gn.GetString();
            }
            else if (m.TryGetProperty("claim_generator", out var cgs))
            {
                generator = cgs.GetString();
            }

            if (m.TryGetProperty("assertions", out var asr))
            {
                foreach (var x in asr.EnumerateArray())
                {
                    if (x.TryGetProperty("label", out var l) && l.GetString() is { } label && label.StartsWith("c2pa.actions", StringComparison.Ordinal) &&
                        x.TryGetProperty("data", out var d) && d.TryGetProperty("actions", out var acts))
                    {
                        foreach (var act in acts.EnumerateArray())
                        {
                            if (act.TryGetProperty("action", out var an) && an.GetString() is { } n)
                            {
                                actions.Add(n.StartsWith("c2pa.", StringComparison.Ordinal) ? n[5..] : n);
                            }
                        }
                    }
                }
            }
        }

        var trusted = state == "Trusted";
        return new ProvenanceResult(state, signer, issuer, when, generator, actions.Distinct().ToList(), failures, trusted, json);
    }
}
