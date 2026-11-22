using System.Text;

namespace PhotoLocator.Core.Metadata;

/// <summary>What the JPEG file structure says, independent of its metadata tags.</summary>
public sealed class JpegInfo
{
    public int Width { get; set; }
    public int Height { get; set; }
    public bool Progressive { get; set; }
    public int Components { get; set; }
    public string? Sampling { get; set; }

    /// <summary>Luminance quantization table in natural (row by row) order, or null.</summary>
    public int[]? LumaTable { get; set; }
    public int[]? ChromaTable { get; set; }

    /// <summary>Quality 1..100 on the libjpeg (IJG) scale: exact when the tables are standard, else closest.</summary>
    public int? Quality { get; set; }

    /// <summary>True when the tables are exactly the standard libjpeg tables at <see cref="Quality"/>.</summary>
    public bool StandardTables { get; set; }

    public bool HasJfif { get; set; }
    public bool HasExif { get; set; }
    public bool HasPhotoshopBlock { get; set; }
    public bool HasAdobeMarker { get; set; }
    public List<string> Comments { get; } = new();

    /// <summary>Byte range of the JPEG preview stored inside the EXIF block, if any.</summary>
    public long ThumbnailOffset { get; set; } = -1;
    public int ThumbnailLength { get; set; }

    public C2paInfo? ContentCredentials { get; set; }
}

/// <summary>What the Content Credentials (C2PA) block says. Its signature is NOT verified here.</summary>
public sealed class C2paInfo
{
    public string? ClaimGenerator { get; set; }
    public List<string> Actions { get; } = new();
    public List<string> DigitalSourceTypes { get; } = new();
    public int Bytes { get; set; }
}

/// <summary>
/// Reads the marker structure of a JPEG file without decoding pixels: quantization tables,
/// frame size, application segments, the EXIF preview position and any C2PA block.
/// Pure .NET, so it works on Android too.
/// </summary>
public static class JpegInspector
{
    private const int MaxSegmentBytes = 0xFFFF;

    /// <summary>Zigzag position i holds natural index ZigZag[i].</summary>
    internal static readonly int[] ZigZag =
    {
        0, 1, 8, 16, 9, 2, 3, 10, 17, 24, 32, 25, 18, 11, 4, 5,
        12, 19, 26, 33, 40, 48, 41, 34, 27, 20, 13, 6, 7, 14, 21, 28,
        35, 42, 49, 56, 57, 50, 43, 36, 29, 22, 15, 23, 30, 37, 44, 51,
        58, 59, 52, 45, 38, 31, 39, 46, 53, 60, 61, 54, 47, 55, 62, 63,
    };

    /// <summary>Standard luminance table from the JPEG standard (Annex K), natural order.</summary>
    internal static readonly int[] StdLuma =
    {
        16, 11, 10, 16, 24, 40, 51, 61, 12, 12, 14, 19, 26, 58, 60, 55,
        14, 13, 16, 24, 40, 57, 69, 56, 14, 17, 22, 29, 51, 87, 80, 62,
        18, 22, 37, 56, 68, 109, 103, 77, 24, 35, 55, 64, 81, 104, 113, 92,
        49, 64, 78, 87, 103, 121, 120, 101, 72, 92, 95, 98, 112, 100, 103, 99,
    };

    internal static readonly int[] StdChroma =
    {
        17, 18, 24, 47, 99, 99, 99, 99, 18, 21, 26, 66, 99, 99, 99, 99,
        24, 26, 56, 99, 99, 99, 99, 99, 47, 66, 99, 99, 99, 99, 99, 99,
        99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99,
        99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99,
    };

    public static bool LooksLikeJpeg(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            return fs.ReadByte() == 0xFF && fs.ReadByte() == 0xD8;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static JpegInfo? Read(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
            return Read(fs);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static JpegInfo? Read(Stream s)
    {
        if (s.ReadByte() != 0xFF || s.ReadByte() != 0xD8)
        {
            return null;
        }

        var info = new JpegInfo();
        var tables = new Dictionary<int, int[]>();
        var componentTables = new List<int>();
        var c2pa = new MemoryStream();

        while (true)
        {
            var b = s.ReadByte();
            if (b < 0)
            {
                break;
            }

            if (b != 0xFF)
            {
                continue; // tolerate garbage between segments
            }

            int marker;
            do
            {
                marker = s.ReadByte();
            }
            while (marker == 0xFF);

            if (marker < 0 || marker == 0xD9)
            {
                break;
            }

            if (marker is 0x01 or (>= 0xD0 and <= 0xD7))
            {
                continue; // markers without a length
            }

            var len = (s.ReadByte() << 8) | s.ReadByte();
            if (len < 2)
            {
                break;
            }

            var segmentStart = s.Position;
            var data = new byte[Math.Min(len - 2, MaxSegmentBytes)];
            if (ReadExactly(s, data) < data.Length)
            {
                break;
            }

            switch (marker)
            {
                case 0xDB:
                    ReadDqt(data, tables);
                    break;
                case >= 0xC0 and <= 0xCF when marker is not (0xC4 or 0xC8 or 0xCC):
                    ReadSof(data, marker, info, componentTables);
                    break;
                case 0xE0 when StartsWith(data, "JFIF\0"):
                    info.HasJfif = true;
                    break;
                case 0xE1 when StartsWith(data, "Exif\0\0"):
                    info.HasExif = true;
                    FindExifThumbnail(data, segmentStart + 6, info);
                    break;
                case 0xEB when data.Length > 8 && data[0] == (byte)'J' && data[1] == (byte)'P':
                    // JUMBF (ISO 19566-5), used by C2PA. Each segment repeats an 8-byte header plus the box header.
                    var payloadStart = c2pa.Length == 0 ? 8 : 16;
                    if (data.Length > payloadStart)
                    {
                        c2pa.Write(data, payloadStart, data.Length - payloadStart);
                    }

                    break;
                case 0xED when StartsWith(data, "Photoshop 3.0\0"):
                    info.HasPhotoshopBlock = true;
                    break;
                case 0xEE when StartsWith(data, "Adobe"):
                    info.HasAdobeMarker = true;
                    break;
                case 0xFE:
                    var text = Encoding.Latin1.GetString(data).Trim('\0', ' ', '\r', '\n');
                    if (text.Length > 0)
                    {
                        info.Comments.Add(text.Length > 200 ? text[..200] : text);
                    }

                    break;
            }

            if (marker == 0xDA)
            {
                break; // start of scan: pixel data follows, all headers have been read
            }
        }

        if (componentTables.Count > 0 && tables.TryGetValue(componentTables[0], out var luma))
        {
            info.LumaTable = luma;
            if (componentTables.Count > 1 && tables.TryGetValue(componentTables[1], out var chroma))
            {
                info.ChromaTable = chroma;
            }
        }
        else if (tables.TryGetValue(0, out var t0))
        {
            info.LumaTable = t0;
            info.ChromaTable = tables.GetValueOrDefault(1);
        }

        if (info.LumaTable != null)
        {
            (info.Quality, info.StandardTables) = EstimateQuality(info.LumaTable, info.ChromaTable);
        }

        if (c2pa.Length > 0)
        {
            info.ContentCredentials = ReadC2pa(c2pa.ToArray());
        }

        return info;
    }

    private static int ReadExactly(Stream s, byte[] buffer)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var n = s.Read(buffer, total, buffer.Length - total);
            if (n <= 0)
            {
                break;
            }

            total += n;
        }

        return total;
    }

    private static bool StartsWith(byte[] data, string ascii)
    {
        if (data.Length < ascii.Length)
        {
            return false;
        }

        for (var i = 0; i < ascii.Length; i++)
        {
            if (data[i] != (byte)ascii[i])
            {
                return false;
            }
        }

        return true;
    }

    private static void ReadDqt(byte[] d, Dictionary<int, int[]> tables)
    {
        var p = 0;
        while (p < d.Length)
        {
            var precision = d[p] >> 4;
            var id = d[p] & 0x0F;
            p++;
            var table = new int[64];
            for (var i = 0; i < 64; i++)
            {
                int v;
                if (precision == 0)
                {
                    if (p >= d.Length)
                    {
                        return;
                    }

                    v = d[p++];
                }
                else
                {
                    if (p + 1 >= d.Length)
                    {
                        return;
                    }

                    v = (d[p] << 8) | d[p + 1];
                    p += 2;
                }

                table[ZigZag[i]] = v;
            }

            tables[id] = table;
        }
    }

    private static void ReadSof(byte[] d, int marker, JpegInfo info, List<int> componentTables)
    {
        if (d.Length < 6)
        {
            return;
        }

        info.Height = (d[1] << 8) | d[2];
        info.Width = (d[3] << 8) | d[4];
        info.Components = d[5];
        info.Progressive = marker is 0xC2 or 0xC6 or 0xCA or 0xCE;
        var sampling = new List<string>();
        for (var c = 0; c < info.Components && 6 + c * 3 + 2 < d.Length; c++)
        {
            var f = d[6 + c * 3 + 1];
            sampling.Add($"{f >> 4}x{f & 0x0F}");
            componentTables.Add(d[6 + c * 3 + 2]);
        }

        info.Sampling = string.Join(",", sampling);
    }

    /// <summary>The libjpeg (IJG) table for a quality, as jpeg_set_quality builds it.</summary>
    internal static int[] IjgTable(int[] baseTable, int quality)
    {
        quality = Math.Clamp(quality, 1, 100);
        var scale = quality < 50 ? 5000 / quality : 200 - quality * 2;
        var t = new int[64];
        for (var i = 0; i < 64; i++)
        {
            t[i] = Math.Clamp((baseTable[i] * scale + 50) / 100, 1, 255);
        }

        return t;
    }

    internal static (int Quality, bool Standard) EstimateQuality(int[] luma, int[]? chroma)
    {
        var best = 1;
        var bestErr = double.MaxValue;
        for (var q = 1; q <= 100; q++)
        {
            var l = IjgTable(StdLuma, q);
            if (l.AsSpan().SequenceEqual(luma) && (chroma == null || IjgTable(StdChroma, q).AsSpan().SequenceEqual(chroma)))
            {
                return (q, true);
            }

            double err = 0;
            for (var i = 0; i < 64; i++)
            {
                err += Math.Abs(Math.Log(Math.Max(1, luma[i])) - Math.Log(l[i]));
            }

            if (err < bestErr)
            {
                bestErr = err;
                best = q;
            }
        }

        return (best, false);
    }

    /// <summary>Finds IFD1's JPEGInterchangeFormat in the EXIF TIFF block. tiffStart is the file offset of the TIFF header.</summary>
    private static void FindExifThumbnail(byte[] app1, long tiffStart, JpegInfo info)
    {
        const int b = 6; // TIFF header starts after "Exif\0\0"
        if (app1.Length < b + 8)
        {
            return;
        }

        var little = app1[b] == 'I' && app1[b + 1] == 'I';
        if (!little && !(app1[b] == 'M' && app1[b + 1] == 'M'))
        {
            return;
        }

        int U16(int o) => o + 1 >= app1.Length - b ? -1 : little
            ? app1[b + o] | (app1[b + o + 1] << 8)
            : (app1[b + o] << 8) | app1[b + o + 1];
        long U32(int o) => o + 3 >= app1.Length - b ? -1 : little
            ? app1[b + o] | (app1[b + o + 1] << 8) | (app1[b + o + 2] << 16) | ((long)app1[b + o + 3] << 24)
            : ((long)app1[b + o] << 24) | (app1[b + o + 1] << 16) | (app1[b + o + 2] << 8) | app1[b + o + 3];

        var ifd0 = U32(4);
        if (ifd0 <= 0 || ifd0 > app1.Length)
        {
            return;
        }

        var n0 = U16((int)ifd0);
        if (n0 < 0)
        {
            return;
        }

        var ifd1 = U32((int)ifd0 + 2 + n0 * 12);
        if (ifd1 <= 0 || ifd1 > app1.Length)
        {
            return;
        }

        var n1 = U16((int)ifd1);
        long offset = -1, length = -1;
        for (var i = 0; i < n1 && i < 200; i++)
        {
            var e = (int)ifd1 + 2 + i * 12;
            var tag = U16(e);
            var type = U16(e + 2);
            var value = type == 3 ? U16(e + 8) : U32(e + 8);
            if (tag == 0x0201)
            {
                offset = value;
            }
            else if (tag == 0x0202)
            {
                length = value;
            }
        }

        if (offset > 0 && length > 0 && offset + length <= app1.Length - b)
        {
            info.ThumbnailOffset = tiffStart + offset;
            info.ThumbnailLength = (int)length;
        }
    }

    public static byte[]? ReadThumbnail(string path, JpegInfo info)
    {
        if (info.ThumbnailOffset < 0 || info.ThumbnailLength <= 0)
        {
            return null;
        }

        try
        {
            using var fs = File.OpenRead(path);
            fs.Seek(info.ThumbnailOffset, SeekOrigin.Begin);
            var buf = new byte[info.ThumbnailLength];
            return ReadExactly(fs, buf) == buf.Length && buf.Length > 2 && buf[0] == 0xFF && buf[1] == 0xD8 ? buf : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static readonly string[] KnownActions =
    {
        "c2pa.created", "c2pa.opened", "c2pa.edited", "c2pa.cropped", "c2pa.resized", "c2pa.filtered",
        "c2pa.color_adjustments", "c2pa.drawing", "c2pa.placed", "c2pa.removed", "c2pa.converted",
        "c2pa.transcoded", "c2pa.published", "c2pa.repackaged", "c2pa.orientation", "c2pa.watermarked",
        "c2pa.edited.metadata", "c2pa.unknown",
    };

    /// <summary>Reads a few readable facts from the C2PA manifest store. Does not verify signatures.</summary>
    internal static C2paInfo? ReadC2pa(byte[] jumbf)
    {
        var text = Encoding.Latin1.GetString(jumbf);
        if (!text.Contains("c2pa", StringComparison.Ordinal))
        {
            return null;
        }

        var info = new C2paInfo { Bytes = jumbf.Length };
        info.ClaimGenerator = CborTextAfter(jumbf, "claim_generator") ?? CborTextAfterKeyIn(jumbf, "claim_generator_info", "name");
        foreach (var a in KnownActions.OrderByDescending(a => a.Length))
        {
            var idx = text.IndexOf(a, StringComparison.Ordinal);
            // "c2pa.edited.metadata" also contains "c2pa.edited": count the longer name only once
            if (idx >= 0 && !info.Actions.Any(x => x.StartsWith(a + ".", StringComparison.Ordinal)))
            {
                info.Actions.Add(a);
            }
        }

        foreach (var t in new[] { "compositeWithTrainedAlgorithmicMedia", "trainedAlgorithmicMedia", "algorithmicMedia", "digitalCapture", "compositeCapture" })
        {
            if (text.Contains("digitalsourcetype/" + t, StringComparison.OrdinalIgnoreCase) &&
                !info.DigitalSourceTypes.Any(x => x.Contains(t, StringComparison.OrdinalIgnoreCase)))
            {
                info.DigitalSourceTypes.Add(t);
            }
        }

        info.Actions.Sort(StringComparer.Ordinal);
        return info;
    }

    /// <summary>Finds CBOR text key and returns the CBOR text string that follows it.</summary>
    private static string? CborTextAfter(byte[] d, string key)
    {
        var k = Encoding.ASCII.GetBytes(key);
        for (var i = 1; i + k.Length < d.Length; i++)
        {
            // key encoded as CBOR text: 0x60+len (len < 24)
            if (d[i - 1] == 0x60 + k.Length && d.AsSpan(i, k.Length).SequenceEqual(k))
            {
                return ReadCborText(d, i + k.Length);
            }
        }

        return null;
    }

    private static string? CborTextAfterKeyIn(byte[] d, string mapKey, string innerKey)
    {
        var k = Encoding.ASCII.GetBytes(mapKey);
        var idx = d.AsSpan().IndexOf(k);
        if (idx < 0)
        {
            return null;
        }

        var inner = Encoding.ASCII.GetBytes(innerKey);
        var end = Math.Min(d.Length, idx + 400);
        for (var i = idx + k.Length; i + inner.Length < end; i++)
        {
            if (d[i - 1] == 0x60 + inner.Length && d.AsSpan(i, inner.Length).SequenceEqual(inner))
            {
                return ReadCborText(d, i + inner.Length);
            }
        }

        return null;
    }

    private static string? ReadCborText(byte[] d, int p)
    {
        if (p >= d.Length)
        {
            return null;
        }

        var head = d[p];
        if (head >> 5 != 3)
        {
            return null; // not a text string
        }

        int len = head & 0x1F, start = p + 1;
        if (len == 24 && p + 1 < d.Length)
        {
            len = d[p + 1];
            start = p + 2;
        }
        else if (len == 25 && p + 2 < d.Length)
        {
            len = (d[p + 1] << 8) | d[p + 2];
            start = p + 3;
        }
        else if (len > 23)
        {
            return null;
        }

        if (start + len > d.Length || len > 500)
        {
            return null;
        }

        return Encoding.UTF8.GetString(d, start, len);
    }
}
