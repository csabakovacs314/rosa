using System.Text;

namespace PhotoLocator.Core.Privacy;

/// <summary>
/// Removes the GPS position from a JPEG without touching the image data (no re-compression):
/// the EXIF GPS block is emptied in place and an XMP block that carries GPS values is dropped.
/// Text someone typed into captions (for example a town name) is not changed.
/// </summary>
public static class GpsStripper
{
    public sealed record Result(byte[] Bytes, bool HadExifGps, bool RemovedXmp);

    public static Result StripJpeg(byte[] jpeg)
    {
        if (jpeg.Length < 4 || jpeg[0] != 0xFF || jpeg[1] != 0xD8)
        {
            throw new FormatException("Not a JPEG file.");
        }

        var data = (byte[])jpeg.Clone();
        var keep = new List<(int Start, int Length)>();
        var hadGps = false;
        var removedXmp = false;
        var p = 2;
        keep.Add((0, 2));
        while (p + 4 <= data.Length)
        {
            if (data[p] != 0xFF)
            {
                break;
            }

            var marker = data[p + 1];
            if (marker == 0xDA || marker == 0xD9)
            {
                keep.Add((p, data.Length - p)); // scan data and the rest stay exactly as they are
                p = data.Length;
                break;
            }

            if (marker is 0x01 or (>= 0xD0 and <= 0xD7))
            {
                keep.Add((p, 2));
                p += 2;
                continue;
            }

            var len = (data[p + 2] << 8) | data[p + 3];
            var segEnd = Math.Min(data.Length, p + 2 + len);
            var bodyStart = p + 4;
            if (marker == 0xE1 && Starts(data, bodyStart, "Exif\0\0"))
            {
                hadGps |= EmptyGpsIfd(data, bodyStart + 6, segEnd);
                keep.Add((p, segEnd - p));
            }
            else if (marker == 0xE1 && Starts(data, bodyStart, "http://ns.adobe.com/xap/1.0/\0") &&
                     Encoding.UTF8.GetString(data, bodyStart, segEnd - bodyStart).Contains("GPS", StringComparison.Ordinal))
            {
                removedXmp = true; // drop the whole XMP block
            }
            else
            {
                keep.Add((p, segEnd - p));
            }

            p = segEnd;
        }

        if (p < data.Length)
        {
            keep.Add((p, data.Length - p));
        }

        var outBytes = new byte[keep.Sum(k => k.Length)];
        var o = 0;
        foreach (var (start, length) in keep)
        {
            Buffer.BlockCopy(data, start, outBytes, o, length);
            o += length;
        }

        return new Result(outBytes, hadGps, removedXmp);
    }

    private static bool Starts(byte[] d, int at, string ascii)
    {
        if (at + ascii.Length > d.Length)
        {
            return false;
        }

        for (var i = 0; i < ascii.Length; i++)
        {
            if (d[at + i] != (byte)ascii[i])
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Finds IFD0's GPSInfo pointer and empties that IFD: entries, their values, entry count 0.</summary>
    private static bool EmptyGpsIfd(byte[] d, int tiff, int end)
    {
        if (tiff + 8 > end)
        {
            return false;
        }

        var little = d[tiff] == 'I';
        int U16(int at) => little ? d[at] | (d[at + 1] << 8) : (d[at] << 8) | d[at + 1];
        long U32(int at) => little
            ? d[at] | (d[at + 1] << 8) | (d[at + 2] << 16) | ((long)d[at + 3] << 24)
            : ((long)d[at] << 24) | (d[at + 1] << 16) | (d[at + 2] << 8) | d[at + 3];
        bool In(long at, long len) => at >= tiff && at + len <= end;

        var ifd0 = tiff + U32(tiff + 4);
        if (!In(ifd0, 2))
        {
            return false;
        }

        var n0 = U16((int)ifd0);
        long gps = -1;
        for (var i = 0; i < n0; i++)
        {
            var e = (int)ifd0 + 2 + i * 12;
            if (!In(e, 12))
            {
                return false;
            }

            if (U16(e) == 0x8825)
            {
                gps = tiff + U32(e + 8);
            }
        }

        if (gps < 0 || !In(gps, 2))
        {
            return false;
        }

        var n = U16((int)gps);
        int[] sizes = { 0, 1, 1, 2, 4, 8, 1, 1, 2, 4, 8, 4, 8 };
        for (var i = 0; i < n; i++)
        {
            var e = (int)gps + 2 + i * 12;
            if (!In(e, 12))
            {
                break;
            }

            var type = U16(e + 2);
            var count = U32(e + 4);
            var size = (type is > 0 and < 13 ? sizes[type] : 1) * count;
            if (size > 4)
            {
                var at = tiff + U32(e + 8);
                if (In(at, size))
                {
                    Array.Clear(d, (int)at, (int)size);
                }
            }

            Array.Clear(d, e, 12);
        }

        d[gps] = 0;
        d[gps + 1] = 0;
        return n > 0;
    }
}
