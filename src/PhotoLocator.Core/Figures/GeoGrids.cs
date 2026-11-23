using System.Globalization;
using System.Text.RegularExpressions;

namespace PhotoLocator.Core.Figures;

/// <summary>A national grid: transverse Mercator on its own ellipsoid and datum.</summary>
public sealed record GridSystem(string Name, double A, double B, double F0, double Lat0, double Lon0, double E0, double N0, double[]? Shift)
{
    /// <summary>Irish Grid (TM65, Airy modified, Ireland 1965 datum). Used by most Irish biological records.</summary>
    public static readonly GridSystem Irish = new("Irish Grid", 6377340.189, 6356034.447, 1.000035, 53.5, -8, 200000, 250000,
        new[] { 482.5, -130.6, 564.6, -1.042, -0.214, -0.631, 8.15 });

    /// <summary>Irish Transverse Mercator (GRS80, ETRS89; the same as WGS84 to within a metre).</summary>
    public static readonly GridSystem Itm = new("ITM", 6378137, 6356752.314140, 0.999820, 53.5, -8, 600000, 750000, null);

    /// <summary>Ordnance Survey National Grid (Airy 1830, OSGB36), Great Britain.</summary>
    public static readonly GridSystem British = new("British National Grid", 6377563.396, 6356256.909, 0.9996012717, 49, -2, 400000, -100000,
        new[] { 446.448, -125.157, 542.06, 0.1502, 0.2470, 0.8421, -20.4894 });

    private const double WgsA = 6378137, WgsB = 6356752.314245;

    // ----- Easting/northing <-> WGS84 -----

    public (double Lat, double Lon) ToWgs84(double easting, double northing)
    {
        var (lat, lon) = TmInverse(easting, northing);
        return Shift == null ? (lat, lon) : Helmert(lat, lon, A, B, Shift, WgsA, WgsB, inverse: false);
    }

    public (double E, double N) FromWgs84(double lat, double lon)
    {
        if (Shift != null)
        {
            (lat, lon) = Helmert(lat, lon, WgsA, WgsB, Shift, A, B, inverse: true);
        }

        return TmForward(lat, lon);
    }

    // Ordnance Survey "A guide to coordinate systems in Great Britain", annex C
    private double M(double phi)
    {
        var n = (A - B) / (A + B);
        double n2 = n * n, n3 = n2 * n;
        var p0 = Rad(Lat0);
        return B * F0 * ((1 + n + 5.0 / 4 * n2 + 5.0 / 4 * n3) * (phi - p0)
                         - (3 * n + 3 * n2 + 21.0 / 8 * n3) * Math.Sin(phi - p0) * Math.Cos(phi + p0)
                         + (15.0 / 8 * n2 + 15.0 / 8 * n3) * Math.Sin(2 * (phi - p0)) * Math.Cos(2 * (phi + p0))
                         - 35.0 / 24 * n3 * Math.Sin(3 * (phi - p0)) * Math.Cos(3 * (phi + p0)));
    }

    private (double E, double N) TmForward(double lat, double lon)
    {
        double phi = Rad(lat), lam = Rad(lon), lam0 = Rad(Lon0);
        var e2 = 1 - B * B / (A * A);
        double s = Math.Sin(phi), c = Math.Cos(phi), t = Math.Tan(phi);
        var nu = A * F0 / Math.Sqrt(1 - e2 * s * s);
        var rho = A * F0 * (1 - e2) / Math.Pow(1 - e2 * s * s, 1.5);
        var eta2 = nu / rho - 1;
        var m = M(phi);
        var I = m + N0;
        var II = nu / 2 * s * c;
        var III = nu / 24 * s * c * c * c * (5 - t * t + 9 * eta2);
        var IIIA = nu / 720 * s * Math.Pow(c, 5) * (61 - 58 * t * t + Math.Pow(t, 4));
        var IV = nu * c;
        var V = nu / 6 * c * c * c * (nu / rho - t * t);
        var VI = nu / 120 * Math.Pow(c, 5) * (5 - 18 * t * t + Math.Pow(t, 4) + 14 * eta2 - 58 * t * t * eta2);
        var d = lam - lam0;
        var n = I + II * d * d + III * Math.Pow(d, 4) + IIIA * Math.Pow(d, 6);
        var e = E0 + IV * d + V * Math.Pow(d, 3) + VI * Math.Pow(d, 5);
        return (e, n);
    }

    private (double Lat, double Lon) TmInverse(double e, double n)
    {
        var e2 = 1 - B * B / (A * A);
        var phi = (n - N0) / (A * F0) + Rad(Lat0);
        for (var i = 0; i < 20 && Math.Abs(n - N0 - M(phi)) >= 0.00001; i++)
        {
            phi += (n - N0 - M(phi)) / (A * F0);
        }

        double s = Math.Sin(phi), c = Math.Cos(phi), t = Math.Tan(phi);
        var nu = A * F0 / Math.Sqrt(1 - e2 * s * s);
        var rho = A * F0 * (1 - e2) / Math.Pow(1 - e2 * s * s, 1.5);
        var eta2 = nu / rho - 1;
        var VII = t / (2 * rho * nu);
        var VIII = t / (24 * rho * Math.Pow(nu, 3)) * (5 + 3 * t * t + eta2 - 9 * t * t * eta2);
        var IX = t / (720 * rho * Math.Pow(nu, 5)) * (61 + 90 * t * t + 45 * Math.Pow(t, 4));
        var X = 1 / (c * nu);
        var XI = 1 / (c * 6 * Math.Pow(nu, 3)) * (nu / rho + 2 * t * t);
        var XII = 1 / (c * 120 * Math.Pow(nu, 5)) * (5 + 28 * t * t + 24 * Math.Pow(t, 4));
        var XIIA = 1 / (c * 5040 * Math.Pow(nu, 7)) * (61 + 662 * t * t + 1320 * Math.Pow(t, 4) + 720 * Math.Pow(t, 6));
        var de = e - E0;
        var lat = phi - VII * de * de + VIII * Math.Pow(de, 4) - IX * Math.Pow(de, 6);
        var lon = Rad(Lon0) + X * de - XI * Math.Pow(de, 3) + XII * Math.Pow(de, 5) - XIIA * Math.Pow(de, 7);
        return (Deg(lat), Deg(lon));
    }

    /// <summary>Seven-parameter Helmert shift (proj "towgs84", position vector). inverse: from WGS84 to the local datum.</summary>
    private static (double Lat, double Lon) Helmert(double lat, double lon, double a1, double b1, double[] p, double a2, double b2, bool inverse)
    {
        var k = inverse ? -1 : 1;
        double tx = k * p[0], ty = k * p[1], tz = k * p[2];
        double rx = k * Rad(p[3] / 3600), ry = k * Rad(p[4] / 3600), rz = k * Rad(p[5] / 3600), s = k * p[6] * 1e-6;
        double phi = Rad(lat), lam = Rad(lon);
        var e2 = 1 - b1 * b1 / (a1 * a1);
        var nu = a1 / Math.Sqrt(1 - e2 * Math.Sin(phi) * Math.Sin(phi));
        var x = nu * Math.Cos(phi) * Math.Cos(lam);
        var y = nu * Math.Cos(phi) * Math.Sin(lam);
        var z = (1 - e2) * nu * Math.Sin(phi);
        var x2 = tx + (1 + s) * (x - rz * y + ry * z);
        var y2 = ty + (1 + s) * (rz * x + y - rx * z);
        var z2 = tz + (1 + s) * (-ry * x + rx * y + z);
        var e22 = 1 - b2 * b2 / (a2 * a2);
        var pp = Math.Sqrt(x2 * x2 + y2 * y2);
        var phi2 = Math.Atan2(z2, pp * (1 - e22));
        for (var i = 0; i < 10; i++)
        {
            var nu2 = a2 / Math.Sqrt(1 - e22 * Math.Sin(phi2) * Math.Sin(phi2));
            phi2 = Math.Atan2(z2 + e22 * nu2 * Math.Sin(phi2), pp);
        }

        return (Deg(phi2), Deg(Math.Atan2(y2, x2)));
    }

    private static double Rad(double d) => d * Math.PI / 180;
    private static double Deg(double r) => r * 180 / Math.PI;
}

/// <summary>A position read from a grid reference: the centre of the square, and the square's size.</summary>
public sealed record GridPosition(double Latitude, double Longitude, double SquareM, GridSystem System, double Easting, double Northing);

/// <summary>Grid references ("W 7570 6870", "TQ 30 80", "W76K"), and grid squares for presence maps.</summary>
public static class GridRef
{
    private const string Letters25 = "ABCDEFGHJKLMNOPQRSTUVWXYZ"; // no I
    private const string Tetrads = "ABCDEFGHIJKLMNPQRSTUVWXYZ"; // DINTY letters: no O

    private static readonly Regex Ref = new(@"^\s*(?<l>[A-HJ-Z]{1,2})\s*(?<d>[0-9\s]*?)\s*(?<t>[A-NP-Z])?\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Reads an Irish (one letter) or British (two letters) grid reference, with 0 to 10 digits or a tetrad letter.</summary>
    public static GridPosition? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var m = Ref.Match(text.Replace("-", " ", StringComparison.Ordinal));
        if (!m.Success)
        {
            return null;
        }

        var letters = m.Groups["l"].Value.ToUpperInvariant();
        var digits = new string(m.Groups["d"].Value.Where(char.IsDigit).ToArray());
        var tetrad = m.Groups["t"].Success ? char.ToUpperInvariant(m.Groups["t"].Value[0]) : (char?)null;
        if (digits.Length % 2 != 0 || digits.Length > 10 || (tetrad != null && digits.Length != 2))
        {
            return null;
        }

        double e100, n100;
        GridSystem sys;
        if (letters.Length == 1)
        {
            var i = Letters25.IndexOf(letters[0], StringComparison.Ordinal);
            if (i < 0)
            {
                return null;
            }

            sys = GridSystem.Irish;
            e100 = i % 5;
            n100 = 4 - i / 5;
        }
        else
        {
            int l1 = Letters25.IndexOf(letters[0], StringComparison.Ordinal), l2 = Letters25.IndexOf(letters[1], StringComparison.Ordinal);
            if (l1 < 0 || l2 < 0)
            {
                return null;
            }

            sys = GridSystem.British;
            e100 = ((l1 - 2) % 5 + 5) % 5 * 5 + l2 % 5;
            n100 = 19 - Math.Floor(l1 / 5.0) * 5 - Math.Floor(l2 / 5.0);
            if (e100 < 0 || e100 > 7 || n100 < 0 || n100 > 12)
            {
                return null;
            }
        }

        var half = digits.Length / 2;
        var size = half == 0 ? 100000 : 100000 / Math.Pow(10, half);
        double e = e100 * 100000, n = n100 * 100000;
        if (half > 0)
        {
            e += double.Parse(digits[..half], CultureInfo.InvariantCulture) * size;
            n += double.Parse(digits[half..], CultureInfo.InvariantCulture) * size;
        }

        if (tetrad is { } t)
        {
            var ti = Tetrads.IndexOf(t, StringComparison.Ordinal);
            if (ti < 0)
            {
                return null;
            }

            e += ti / 5 * 2000;
            n += ti % 5 * 2000;
            size = 2000;
        }

        e += size / 2;
        n += size / 2;
        var (lat, lon) = sys.ToWgs84(e, n);
        return new GridPosition(lat, lon, size, sys, e, n);
    }

    /// <summary>"W 75700 68700" style reference of a position, or null outside Ireland and Great Britain.</summary>
    public static string? Format(double lat, double lon, int digits = 10)
    {
        var sys = SystemFor(lat, lon);
        if (sys == null)
        {
            return null;
        }

        var (e, n) = sys.FromWgs84(lat, lon);
        if (e < 0 || n < 0)
        {
            return null;
        }

        int e100 = (int)(e / 100000), n100 = (int)(n / 100000);
        string letters;
        if (sys == GridSystem.Irish)
        {
            if (e100 > 4 || n100 > 4)
            {
                return null;
            }

            letters = Letters25[(4 - n100) * 5 + e100].ToString();
        }
        else
        {
            if (e100 > 7 || n100 > 12)
            {
                return null;
            }

            var l1 = (19 - n100) - (19 - n100) % 5 + (e100 + 10) / 5;
            var l2 = (19 - n100) * 5 % 25 + e100 % 5;
            letters = $"{Letters25[l1]}{Letters25[l2]}";
        }

        var half = digits / 2;
        var div = Math.Pow(10, 5 - half);
        var ee = ((int)(e % 100000 / div)).ToString(CultureInfo.InvariantCulture).PadLeft(half, '0');
        var nn = ((int)(n % 100000 / div)).ToString(CultureInfo.InvariantCulture).PadLeft(half, '0');
        return half == 0 ? letters : $"{letters} {ee} {nn}";
    }

    /// <summary>The national grid used for records at this position: Irish Grid in Ireland, OS grid in Great Britain, else none.</summary>
    public static GridSystem? SystemFor(double lat, double lon)
    {
        if (lat is > 51.2 and < 55.45 && lon is > -10.8 and < -5.3)
        {
            // Northern Ireland and Ireland use the Irish Grid; the Scottish islands west of -5.3 are left to the British grid below
            if (!(lat > 54.6 && lon > -6.1))
            {
                return GridSystem.Irish;
            }
        }

        if (lat is > 49.8 and < 61 && lon is > -8.7 and < 2)
        {
            return GridSystem.British;
        }

        return null;
    }

    /// <summary>
    /// The grid square of a position, as its four corners (lat, lon), and a key that is the same for every record in it.
    /// Outside Ireland and Britain the squares are made in latitude and longitude around a reference latitude.
    /// </summary>
    public static (string Key, (double Lat, double Lon)[] Corners) Square(double lat, double lon, int km, double refLat)
    {
        var size = km * 1000.0;
        if (SystemFor(lat, lon) is { } sys)
        {
            var (e, n) = sys.FromWgs84(lat, lon);
            double e0 = Math.Floor(e / size) * size, n0 = Math.Floor(n / size) * size;
            var corners = new[] { (e0, n0), (e0 + size, n0), (e0 + size, n0 + size), (e0, n0 + size) }
                .Select(p => sys.ToWgs84(p.Item1, p.Item2)).ToArray();
            return (string.Create(CultureInfo.InvariantCulture, $"{sys.Name}:{e0}:{n0}"), corners);
        }

        var dLat = km / 111.32;
        var dLon = km / (111.32 * Math.Cos(refLat * Math.PI / 180));
        double la0 = Math.Floor(lat / dLat) * dLat, lo0 = Math.Floor(lon / dLon) * dLon;
        return (string.Create(CultureInfo.InvariantCulture, $"deg:{la0:0.#####}:{lo0:0.#####}"),
            new[] { (la0, lo0), (la0, lo0 + dLon), (la0 + dLat, lo0 + dLon), (la0 + dLat, lo0) });
    }
}
