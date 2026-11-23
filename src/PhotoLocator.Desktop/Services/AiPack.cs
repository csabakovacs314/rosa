using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ImageMagick;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using PhotoLocator.Core.Models;
using PhotoLocator.Core.Places;

namespace PhotoLocator.Desktop.Services;

/// <summary>
/// The optional AI pack, run on this PC with ONNX Runtime (nothing is uploaded):
/// OpenAI CLIP ViT-L/14 (MIT) for search by content, and GeoCLIP (MIT, Vivanco Cepeda et al., NeurIPS 2023)
/// for a rough guess of where a picture was taken. About 450 MB, installed from a zip into the data folder.
/// </summary>
public sealed partial class AiPack : IDisposable
{
    public const string PackVersion = "geoclip-1.3-vitl14-int8";
    private readonly string _folder;
    private InferenceSession? _vision;
    private InferenceSession? _text;
    private float[]? _galleryCoords;
    private Half[]? _galleryFeats;
    private float _logitScale;
    private int _galleryCount;
    private readonly object _lock = new();

    public AiPack(string folder)
    {
        _folder = folder;
    }

    public static string DefaultFolder => Path.Combine(AppPaths.DataFolder, "models");

    public bool IsInstalled =>
        File.Exists(Path.Combine(_folder, "vision.onnx")) && File.Exists(Path.Combine(_folder, "text.onnx")) &&
        File.Exists(Path.Combine(_folder, "gallery.bin"));

    public string Folder => _folder;

    /// <summary>Copies the pack from a folder (vision.onnx, text.onnx, gallery.bin, manifest.json) into the models folder.</summary>
    public static void InstallFromFolder(string source, string folder)
    {
        var needed = new[] { "vision.onnx", "text.onnx", "gallery.bin" };
        if (needed.Any(n => !File.Exists(Path.Combine(source, n))))
        {
            throw new InvalidDataException("This folder is not a PhotoLocator AI pack (vision.onnx, text.onnx and gallery.bin are needed).");
        }

        Directory.CreateDirectory(folder);
        foreach (var n in needed.Append("manifest.json").Where(n => File.Exists(Path.Combine(source, n))))
        {
            File.Copy(Path.Combine(source, n), Path.Combine(folder, n), overwrite: true);
        }
    }

    /// <summary>Unpacks a pack zip (vision.onnx, text.onnx, gallery.bin, manifest.json) into the models folder.</summary>
    public static void Install(string zipPath, string folder)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var needed = new[] { "vision.onnx", "text.onnx", "gallery.bin" };
        if (needed.Any(n => zip.GetEntry(n) == null))
        {
            throw new InvalidDataException("This zip is not a PhotoLocator AI pack (vision.onnx, text.onnx and gallery.bin are needed).");
        }

        Directory.CreateDirectory(folder);
        foreach (var e in zip.Entries.Where(e => !string.IsNullOrEmpty(e.Name) && !e.FullName.Contains("..", StringComparison.Ordinal)))
        {
            e.ExtractToFile(Path.Combine(folder, e.Name), overwrite: true);
        }
    }

    private SessionOptions Options()
    {
        var o = new SessionOptions
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            IntraOpNumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 8),
        };
        return o;
    }

    private void EnsureVision()
    {
        lock (_lock)
        {
            if (_vision != null)
            {
                return;
            }

            _vision = new InferenceSession(Path.Combine(_folder, "vision.onnx"), Options());
            using var fs = File.OpenRead(Path.Combine(_folder, "gallery.bin"));
            using var br = new BinaryReader(fs);
            if (Encoding.ASCII.GetString(br.ReadBytes(6)) != "PLGAL1")
            {
                throw new InvalidDataException("gallery.bin has an unknown format.");
            }

            _galleryCount = br.ReadInt32();
            var dim = br.ReadInt32();
            _logitScale = br.ReadSingle();
            _galleryCoords = new float[_galleryCount * 2];
            var cb = br.ReadBytes(_galleryCoords.Length * 4);
            Buffer.BlockCopy(cb, 0, _galleryCoords, 0, cb.Length);
            var fb = br.ReadBytes(_galleryCount * dim * 2);
            _galleryFeats = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, Half>(fb).ToArray();
            if (dim != 512)
            {
                throw new InvalidDataException("gallery.bin has an unexpected size.");
            }
        }
    }

    // ----- Pictures -----

    private static readonly float[] Mean = { 0.48145466f, 0.4578275f, 0.40821073f };
    private static readonly float[] Std = { 0.26862954f, 0.26130258f, 0.27577711f };

    /// <summary>CLIP input: shortest side to 224 (bicubic), centre 224 x 224, scaled to the CLIP mean and spread.</summary>
    public static DenseTensor<float> Preprocess(MagickImage source)
    {
        using var img = new MagickImage(MagickColors.White, source.Width, source.Height);
        img.Composite(source, CompositeOperator.Over); // transparent parts on white, like CLIP's training data
        img.ColorSpace = ColorSpace.sRGB;
        img.FilterType = FilterType.Catrom;
        var scale = 224.0 / Math.Min(img.Width, img.Height);
        img.Resize((uint)Math.Max(224, Math.Round(img.Width * scale)), (uint)Math.Max(224, Math.Round(img.Height * scale)));
        img.Crop(new MagickGeometry((int)((img.Width - 224) / 2), (int)((img.Height - 224) / 2), 224, 224));
        img.ResetPage();
        var rgb = MagickPixelAnalyzer.Rgb(img);
        var t = new DenseTensor<float>(new[] { 1, 3, 224, 224 });
        for (var y = 0; y < 224; y++)
        {
            for (var x = 0; x < 224; x++)
            {
                var p = (y * 224 + x) * 3;
                for (var c = 0; c < 3; c++)
                {
                    t[0, c, y, x] = (rgb[p + c] / 255f - Mean[c]) / Std[c];
                }
            }
        }

        return t;
    }

    public sealed record PictureResult(float[] ClipEmbedding, List<GeoHint> Hints);

    /// <summary>Embedding for content search and the three likeliest places.</summary>
    public PictureResult AnalysePicture(string path)
    {
        EnsureVision();
        using var image = ThumbnailRenderer.Open(path, 512) ?? throw new InvalidOperationException("This file type cannot be analysed.");
        return Analyse(Preprocess(image));
    }

    public PictureResult Analyse(DenseTensor<float> input)
    {
        EnsureVision();
        using var results = _vision!.Run(new[] { NamedOnnxValue.CreateFromTensor("pixel_values", input) });
        var clip = Normalise(results.First(r => r.Name == "clip_embed").AsEnumerable<float>().ToArray());
        var geo = Normalise(results.First(r => r.Name == "geo_embed").AsEnumerable<float>().ToArray());
        return new PictureResult(clip, Hints(geo));
    }

    /// <summary>
    /// GeoCLIP: the picture is compared with 100,000 places; the probabilities of the best 300 are grouped by
    /// nearest town (within 150 km) and the three strongest groups are returned with their share in percent.
    /// </summary>
    private List<GeoHint> Hints(float[] geo)
    {
        var n = _galleryCount;
        var logits = new float[n];
        var feats = _galleryFeats!;
        for (var i = 0; i < n; i++)
        {
            float dot = 0;
            var o = i * 512;
            for (var k = 0; k < 512; k++)
            {
                dot += geo[k] * (float)feats[o + k];
            }

            logits[i] = dot * _logitScale;
        }

        var max = logits.Max();
        double sum = 0;
        for (var i = 0; i < n; i++)
        {
            sum += Math.Exp(logits[i] - max);
        }

        var top = Enumerable.Range(0, n).OrderByDescending(i => logits[i]).Take(300)
            .Select(i => (Lat: (double)_galleryCoords![i * 2], Lon: (double)_galleryCoords[i * 2 + 1], P: Math.Exp(logits[i] - max) / sum))
            .ToList();
        var groups = new List<(string Name, double Lat, double Lon, double P)>();
        foreach (var t in top)
        {
            var place = PlaceIndex.Shared.Nearest(t.Lat, t.Lon, 150);
            var name = place != null ? $"{place.Name}, {place.Country}" : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{t.Lat:0.0}, {t.Lon:0.0}");
            var gi = groups.FindIndex(g => g.Name == name);
            if (gi < 0)
            {
                groups.Add((name, t.Lat, t.Lon, t.P));
            }
            else
            {
                groups[gi] = (groups[gi].Name, groups[gi].Lat, groups[gi].Lon, groups[gi].P + t.P);
            }
        }

        return groups.OrderByDescending(g => g.P).Take(3)
            .Select(g => new GeoHint(g.Name, g.Lat, g.Lon, (int)Math.Round(g.P * 100)))
            .Where(h => h.Percent >= 1)
            .ToList();
    }

    // ----- Text -----

    public float[] EmbedText(string text)
    {
        lock (_lock)
        {
            _text ??= new InferenceSession(Path.Combine(_folder, "text.onnx"), Options());
        }

        var ids = ClipTokenizer.Shared.Encode(text);
        var t = new DenseTensor<long>(ids.Select(i => (long)i).ToArray(), new[] { 1, ids.Length });
        using var r = _text!.Run(new[] { NamedOnnxValue.CreateFromTensor("input_ids", t) });
        return Normalise(r.First().AsEnumerable<float>().ToArray());
    }

    public static float Cosine(float[] a, float[] b)
    {
        float s = 0;
        for (var i = 0; i < Math.Min(a.Length, b.Length); i++)
        {
            s += a[i] * b[i];
        }

        return s;
    }

    private static float[] Normalise(float[] v)
    {
        var n = (float)Math.Sqrt(v.Sum(x => x * x));
        return n < 1e-9f ? v : v.Select(x => x / n).ToArray();
    }

    public void Dispose()
    {
        _vision?.Dispose();
        _text?.Dispose();
    }
}

/// <summary>The CLIP byte-level BPE tokenizer (same rules as OpenAI's simple_tokenizer), 77 tokens with start and end marks.</summary>
public sealed partial class ClipTokenizer
{
    public const int StartToken = 49406;
    public const int EndToken = 49407;
    private readonly Dictionary<string, int> _vocab;
    private readonly Dictionary<(string, string), int> _ranks = new();
    private readonly Dictionary<byte, char> _byteToChar = new();
    private readonly Dictionary<string, string[]> _cache = new();

    public static readonly ClipTokenizer Shared = new();

    private ClipTokenizer()
    {
        var asm = typeof(ClipTokenizer).Assembly;
        using (var s = asm.GetManifestResourceStream("PhotoLocator.Clip.vocab.json")!)
        {
            _vocab = JsonSerializer.Deserialize<Dictionary<string, int>>(s)!;
        }

        using (var s = asm.GetManifestResourceStream("PhotoLocator.Clip.merges.txt")!)
        using (var r = new StreamReader(s))
        {
            var rank = 0;
            while (r.ReadLine() is { } line)
            {
                if (line.StartsWith("#version", StringComparison.Ordinal) || line.Length == 0)
                {
                    continue;
                }

                var parts = line.Split(' ');
                if (parts.Length == 2)
                {
                    _ranks[(parts[0], parts[1])] = rank++;
                }
            }
        }

        // GPT-2 / CLIP byte-to-unicode table: printable bytes map to themselves, the rest to 256+
        var bs = Enumerable.Range('!', '~' - '!' + 1).Concat(Enumerable.Range('¡', '¬' - '¡' + 1)).Concat(Enumerable.Range('®', 'ÿ' - '®' + 1)).ToList();
        var cs = bs.ToList();
        var n = 0;
        for (var b = 0; b < 256; b++)
        {
            if (!bs.Contains(b))
            {
                bs.Add(b);
                cs.Add(256 + n++);
            }
        }

        for (var i = 0; i < bs.Count; i++)
        {
            _byteToChar[(byte)bs[i]] = (char)cs[i];
        }
    }

    public int[] Encode(string text, int length = 77)
    {
        var clean = WhitespaceRegex().Replace(System.Net.WebUtility.HtmlDecode(text).Trim(), " ").ToLowerInvariant();
        var ids = new List<int> { StartToken };
        foreach (Match m in TokenRegex().Matches(clean))
        {
            var mapped = new string(Encoding.UTF8.GetBytes(m.Value).Select(b => _byteToChar[b]).ToArray());
            foreach (var piece in Bpe(mapped))
            {
                if (_vocab.TryGetValue(piece, out var id))
                {
                    ids.Add(id);
                }
            }
        }

        if (ids.Count > length - 1)
        {
            ids = ids.Take(length - 1).ToList();
        }

        ids.Add(EndToken);
        while (ids.Count < length)
        {
            ids.Add(EndToken);
        }

        return ids.ToArray();
    }

    private string[] Bpe(string token)
    {
        if (_cache.TryGetValue(token, out var cached))
        {
            return cached;
        }

        var word = token.Select(c => c.ToString()).ToList();
        word[^1] += "</w>";
        while (word.Count > 1)
        {
            var best = -1;
            var bestRank = int.MaxValue;
            for (var i = 0; i < word.Count - 1; i++)
            {
                if (_ranks.TryGetValue((word[i], word[i + 1]), out var r) && r < bestRank)
                {
                    bestRank = r;
                    best = i;
                }
            }

            if (best < 0)
            {
                break;
            }

            var (a, b) = (word[best], word[best + 1]);
            var merged = new List<string>();
            for (var i = 0; i < word.Count; i++)
            {
                if (i < word.Count - 1 && word[i] == a && word[i + 1] == b)
                {
                    merged.Add(a + b);
                    i++;
                }
                else
                {
                    merged.Add(word[i]);
                }
            }

            word = merged;
        }

        var result = word.ToArray();
        lock (_cache)
        {
            _cache[token] = result;
        }

        return result;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();

    [GeneratedRegex(@"<\|startoftext\|>|<\|endoftext\|>|'s|'t|'re|'ve|'m|'ll|'d|[\p{L}]+|[\p{N}]|[^\s\p{L}\p{N}]+", RegexOptions.IgnoreCase)]
    private static partial Regex TokenRegex();
}
