using System.Globalization;

namespace UnitSport.Terrain.Format;

/// <summary>
/// The geodetic datum a source's coordinates are really in (#2195, G3): stated by the source, never guessed from a
/// file's label. P0 of #2183 met the Ontario DTM's ImageServer labelling NAD83(CSRS) data as original NAD83
/// (EPSG:26917 for 2958): taken at its word, PROJ moves it a metre.
/// </summary>
public enum GeoDatum
{
    /// <summary>WGS84 itself.</summary>
    Wgs84,
    /// <summary>NAD83(CSRS), Canada's ITRF-aligned realisation: taken as WGS84 (1-2 m apart, the same everywhere in a region).</summary>
    Nad83Csrs,
    /// <summary>ETRS89: taken as WGS84 (centimetres to decimetres apart), as the European sources always were.</summary>
    Etrs89,
    /// <summary>
    /// The original NAD83 (1986): ~1 m from NAD83(CSRS) in Ontario, by a grid (NTv2) this build does not have. Refused
    /// by <see cref="SourceCrs"/>: a source holding CSRS data under this label says so (EPSG:2958, not 26917).
    /// </summary>
    Nad83,
}

/// <summary>The ellipsoids the projections are computed on (GRS80 and WGS84 differ by 0.1 mm in a UTM northing).</summary>
public readonly record struct Spheroid(double A, double F)
{
    public static readonly Spheroid Grs80 = new(6_378_137.0, 1 / 298.257222101);
    public static readonly Spheroid Wgs84 = new(6_378_137.0, 1 / 298.257223563);

    public double E2 => F * (2 - F);

    public static Spheroid Of(GeoDatum datum) => datum == GeoDatum.Wgs84 ? Wgs84 : Grs80;
}

/// <summary>
/// Any transverse Mercator (#2195): UTM by zone, or any central meridian, scale and false origin, on GRS80 or WGS84.
/// Krüger's series to n⁶ (Karney 2011) both ways: within a few nanometres of the exact projection up to 3,900 km from
/// the central meridian, far beyond a UTM zone. Latitude and longitude are WGS84's; the datum is taken as WGS84
/// (<see cref="GeoDatum"/>).
/// </summary>
public sealed class TransverseMercatorSource : ISourceProjection
{
    private readonly double _lam0, _k0, _fe, _fn, _a, _e, _m0;
    private readonly double[] _alpha, _beta;

    public string Name { get; }

    public GeoDatum Datum { get; }

    public ISeaLevel SeaLevel { get; }

    public TransverseMercatorSource(string name, GeoDatum datum, double lat0Deg, double lon0Deg, double k0, double falseEasting, double falseNorthing, ISeaLevel seaLevel)
    {
        Name = name;
        Datum = datum;
        SeaLevel = seaLevel;
        var s = Spheroid.Of(datum);
        _lam0 = lon0Deg * Math.PI / 180;
        _k0 = k0;
        _fe = falseEasting;
        _fn = falseNorthing;
        _e = Math.Sqrt(s.E2);
        double n = s.F / (2 - s.F), n2 = n * n, n3 = n2 * n, n4 = n3 * n, n5 = n4 * n, n6 = n5 * n;
        _a = s.A / (1 + n) * (1 + n2 / 4 + n4 / 64 + n6 / 256);
        _alpha =
        [
            n / 2 - 2 * n2 / 3 + 5 * n3 / 16 + 41 * n4 / 180 - 127 * n5 / 288 + 7891 * n6 / 37800,
            13 * n2 / 48 - 3 * n3 / 5 + 557 * n4 / 1440 + 281 * n5 / 630 - 1983433 * n6 / 1935360,
            61 * n3 / 240 - 103 * n4 / 140 + 15061 * n5 / 26880 + 167603 * n6 / 181440,
            49561 * n4 / 161280 - 179 * n5 / 168 + 6601661 * n6 / 7257600,
            34729 * n5 / 80640 - 3418889 * n6 / 1995840,
            212378941 * n6 / 319334400,
        ];
        _beta =
        [
            n / 2 - 2 * n2 / 3 + 37 * n3 / 96 - n4 / 360 - 81 * n5 / 512 + 96199 * n6 / 604800,
            n2 / 48 + n3 / 15 - 437 * n4 / 1440 + 46 * n5 / 105 - 1118711 * n6 / 3870720,
            17 * n3 / 480 - 37 * n4 / 840 - 209 * n5 / 4480 + 5569 * n6 / 90720,
            4397 * n4 / 161280 - 11 * n5 / 504 - 830251 * n6 / 7257600,
            4583 * n5 / 161280 - 108847 * n6 / 3991680,
            20648693 * n6 / 638668800,
        ];
        _m0 = lat0Deg == 0 ? 0 : Forward(lat0Deg * Math.PI / 180, 0).Xi * _a;
    }

    /// <summary>UTM zone <paramref name="zone"/> (1-60), north or south.</summary>
    public static TransverseMercatorSource Utm(int zone, bool north, GeoDatum datum, ISeaLevel seaLevel)
    {
        if (zone is < 1 or > 60) throw new ArgumentOutOfRangeException(nameof(zone), zone, "UTM zones are 1-60");
        return new TransverseMercatorSource($"UTM {zone}{(north ? 'N' : 'S')} ({datum})", datum, 0, -183 + 6 * zone, 0.9996, 500_000, north ? 0 : 10_000_000, seaLevel);
    }

    private (double Xi, double Eta) Forward(double phi, double dlam)
    {
        double t = Math.Sinh(Math.Atanh(Math.Sin(phi)) - _e * Math.Atanh(_e * Math.Sin(phi)));
        double xi1 = Math.Atan2(t, Math.Cos(dlam));
        double eta1 = Math.Atanh(Math.Sin(dlam) / Math.Sqrt(1 + t * t));
        double xi = xi1, eta = eta1;
        for (int j = 1; j <= 6; j++)
        {
            xi += _alpha[j - 1] * Math.Sin(2 * j * xi1) * Math.Cosh(2 * j * eta1);
            eta += _alpha[j - 1] * Math.Cos(2 * j * xi1) * Math.Sinh(2 * j * eta1);
        }
        return (xi, eta);
    }

    public (double A, double B) FromLatLon(double latDeg, double lonDeg)
    {
        double dlam = lonDeg * Math.PI / 180 - _lam0;
        dlam = Math.IEEERemainder(dlam, 2 * Math.PI);
        var (xi, eta) = Forward(latDeg * Math.PI / 180, dlam);
        return (_fe + _k0 * _a * eta, _fn + _k0 * (_a * xi - _m0));
    }

    public (double LatDeg, double LonDeg) ToLatLon(double a, double b)
    {
        double xi = ((b - _fn) / _k0 + _m0) / _a, eta = (a - _fe) / (_k0 * _a);
        double xi1 = xi, eta1 = eta;
        for (int j = 1; j <= 6; j++)
        {
            xi1 -= _beta[j - 1] * Math.Sin(2 * j * xi) * Math.Cosh(2 * j * eta);
            eta1 -= _beta[j - 1] * Math.Cos(2 * j * xi) * Math.Sinh(2 * j * eta);
        }
        double sh = Math.Sinh(eta1), c = Math.Cos(xi1);
        double tau1 = Math.Sin(xi1) / Math.Sqrt(sh * sh + c * c);
        double lam = Math.Atan2(sh, c);
        // the conformal latitude's tangent back to the geodetic one (Karney's Newton, 2-3 rounds)
        double e2 = _e * _e, tau = tau1;
        for (int i = 0; i < 6; i++)
        {
            double sigma = Math.Sinh(_e * Math.Atanh(_e * tau / Math.Sqrt(1 + tau * tau)));
            double taui = tau * Math.Sqrt(1 + sigma * sigma) - sigma * Math.Sqrt(1 + tau * tau);
            double d = (tau1 - taui) / Math.Sqrt(1 + taui * taui) * (1 + (1 - e2) * tau * tau) / ((1 - e2) * Math.Sqrt(1 + tau * tau));
            tau += d;
            if (Math.Abs(d) < 1e-15) break;
        }
        return (Math.Atan(tau) * 180 / Math.PI, (lam + _lam0) * 180 / Math.PI);
    }
}

/// <summary>
/// Any Lambert conformal conic with two standard parallels (EPSG method 9802; #2195): Canada Atlas Lambert
/// (EPSG:3979), which every HRDEM product is in, and the like. Lambert-93 is one too (<see cref="Lambert93Source"/>
/// stays as it is, for the French sources' byte-identity). The inverse iterates the conformal latitude to 1e-12 rad.
/// </summary>
public sealed class LambertConformalSource : ISourceProjection
{
    private readonly double _e, _e2, _a, _n, _fc, _rho0, _lam0, _fe, _fn;

    public string Name { get; }

    public GeoDatum Datum { get; }

    public ISeaLevel SeaLevel { get; }

    public LambertConformalSource(string name, GeoDatum datum, double lat1Deg, double lat2Deg, double lat0Deg, double lon0Deg,
        double falseEasting, double falseNorthing, ISeaLevel seaLevel)
    {
        Name = name;
        Datum = datum;
        SeaLevel = seaLevel;
        var s = Spheroid.Of(datum);
        (_a, _e2) = (s.A, s.E2);
        _e = Math.Sqrt(_e2);
        double p1 = lat1Deg * Math.PI / 180, p2 = lat2Deg * Math.PI / 180, p0 = lat0Deg * Math.PI / 180;
        _n = lat1Deg == lat2Deg ? Math.Sin(p1) : (Math.Log(M(p1)) - Math.Log(M(p2))) / (Math.Log(T(p1)) - Math.Log(T(p2)));
        _fc = M(p1) / (_n * Math.Pow(T(p1), _n));
        _rho0 = _a * _fc * Math.Pow(T(p0), _n);
        _lam0 = lon0Deg * Math.PI / 180;
        (_fe, _fn) = (falseEasting, falseNorthing);
    }

    private double M(double p) => Math.Cos(p) / Math.Sqrt(1 - _e2 * Math.Sin(p) * Math.Sin(p));

    private double T(double p) => Math.Tan(Math.PI / 4 - p / 2) / Math.Pow((1 - _e * Math.Sin(p)) / (1 + _e * Math.Sin(p)), _e / 2);

    public (double A, double B) FromLatLon(double latDeg, double lonDeg)
    {
        double phi = latDeg * Math.PI / 180;
        double dlam = Math.IEEERemainder(lonDeg * Math.PI / 180 - _lam0, 2 * Math.PI);
        double rho = _a * _fc * Math.Pow(T(phi), _n);
        double th = _n * dlam;
        return (_fe + rho * Math.Sin(th), _fn + _rho0 - rho * Math.Cos(th));
    }

    public (double LatDeg, double LonDeg) ToLatLon(double a, double b)
    {
        double dx = a - _fe, dy = _rho0 - (b - _fn);
        double sign = Math.Sign(_n);
        double rho = sign * Math.Sqrt(dx * dx + dy * dy);
        double th = Math.Atan2(sign * dx, sign * dy);
        double t = Math.Pow(rho / (_a * _fc), 1 / _n);
        double phi = Math.PI / 2 - 2 * Math.Atan(t);
        for (int i = 0; i < 30; i++)
        {
            double s = _e * Math.Sin(phi);
            double next = Math.PI / 2 - 2 * Math.Atan(t * Math.Pow((1 - s) / (1 + s), _e / 2));
            if (Math.Abs(next - phi) < 1e-12) { phi = next; break; }
            phi = next;
        }
        return (phi * 180 / Math.PI, (th / _n + _lam0) * 180 / Math.PI);
    }
}

/// <summary>
/// Mean sea level the world over through <see cref="Egm2008"/> (#2195): the sea level of every source outside
/// Switzerland that states no better one. Canada's CGVD2013 is defined by CGG2013a, which differs from EGM2008 by
/// decimetres, smoothly (no seam inside a region); it is added only if a lake or a seam shows it (the plan's call).
/// </summary>
/// <remarks>
/// Gridded (<see cref="IGriddedSeaLevel"/>): bilinear in a 0.25° grid, so kinked at its lines (43° N crosses London);
/// <see cref="LeafTransform"/> interpolates the latitude and longitude and reads the grid at every point, so two frames
/// agree on a shared edge to a micrometre (interpolating the undulation itself missed by a few µm there). The longitude
/// is not continuous across ±180°: a leaf straddling the antimeridian (Fiji, Chukotka) needs it unwrapped first.
/// </remarks>
public sealed class Egm2008SeaLevel : IGriddedSeaLevel
{
    public static readonly Egm2008SeaLevel Instance = new();

    public double Undulation(double latDeg, double lonDeg) =>
        Egm2008.Available ? Egm2008.Undulation(latDeg, lonDeg) : throw new InvalidOperationException("the EGM2008 grid is not in this build");

    /// <summary>No smooth part: the grid is read at the latitude (a) and longitude (b).</summary>
    public (double Smooth, double A, double B) Split(double latDeg, double lonDeg) => (0, latDeg, lonDeg);

    public double Grid(double a, double b) => Undulation(a, b);
}

/// <summary>
/// A source's grid by its EPSG code or a parameter list (#2195): what <c>--geo-dem</c> and the fetchers name a raster
/// by. The datum is part of the code: NAD83(CSRS) (2955-2962, 3154-3160, 3761, 3979), WGS84 (326zz/327zz), ETRS89
/// (258zz) are taken as WGS84. The original NAD83 (269zz) is refused: state the datum the data is really in.
/// </summary>
public static class SourceCrs
{
    private static readonly int[] CsrsUtmCodes = [3154, 3155, 3156, 3157, 2955, 2956, 2957, 3158, 3159, 3160, 2958, 2959, 2960, 2961, 2962, 3761]; // zones 7-22 N

    /// <summary>
    /// <c>epsg:NNNN</c>, <c>utm:ZZ[n|s]:datum</c> (datum wgs84, csrs or etrs89) or
    /// <c>tm:lat0,lon0,k0,fe,fn:datum</c> / <c>lcc:lat1,lat2,lat0,lon0,fe,fn:datum</c>.
    /// </summary>
    public static ISourceProjection Parse(string spec, ISeaLevel? seaLevel = null)
    {
        var sea = seaLevel ?? Egm2008SeaLevel.Instance;
        string s = spec.Trim().ToLowerInvariant();
        if (s.StartsWith("epsg:", StringComparison.Ordinal) && int.TryParse(s[5..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int code))
            return FromEpsg(code, sea);
        var parts = s.Split(':');
        if (parts.Length == 3 && parts[0] == "utm")
        {
            string z = parts[1];
            bool north = !z.EndsWith('s');
            int zone = int.Parse(z.TrimEnd('n', 's'), CultureInfo.InvariantCulture);
            return TransverseMercatorSource.Utm(zone, north, Datum(parts[2]), sea);
        }
        if (parts.Length == 3 && parts[0] is "tm" or "lcc")
        {
            var v = parts[1].Split(',').Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray();
            var d = Datum(parts[2]);
            if (parts[0] == "tm" && v.Length == 5) return new TransverseMercatorSource($"TM {parts[1]} ({d})", d, v[0], v[1], v[2], v[3], v[4], sea);
            if (parts[0] == "lcc" && v.Length == 6) return new LambertConformalSource($"LCC {parts[1]} ({d})", d, v[0], v[1], v[2], v[3], v[4], v[5], sea);
        }
        throw new ArgumentException($"unknown grid '{spec}': epsg:NNNN, utm:17n:csrs, tm:lat0,lon0,k0,fe,fn:datum or lcc:lat1,lat2,lat0,lon0,fe,fn:datum");
    }

    public static GeoDatum Datum(string s) => s.ToLowerInvariant() switch
    {
        "wgs84" => GeoDatum.Wgs84,
        "csrs" or "nad83csrs" or "nad83(csrs)" => GeoDatum.Nad83Csrs,
        "etrs89" => GeoDatum.Etrs89,
        "nad83" => throw NoNad83("this grid"),
        _ => throw new ArgumentException($"unknown datum '{s}' (wgs84, csrs, etrs89)"),
    };

    public static ISourceProjection FromEpsg(int code, ISeaLevel? seaLevel = null)
    {
        var sea = seaLevel ?? Egm2008SeaLevel.Instance;
        if (code == 3979)
            return new LambertConformalSource("NAD83(CSRS) / Canada Atlas Lambert (EPSG:3979)", GeoDatum.Nad83Csrs, 49, 77, 49, -95, 0, 0, sea);
        if (Array.IndexOf(CsrsUtmCodes, code) is var k and >= 0)
            return TransverseMercatorSource.Utm(7 + k, true, GeoDatum.Nad83Csrs, sea);
        if (code is > 32600 and <= 32660) return TransverseMercatorSource.Utm(code - 32600, true, GeoDatum.Wgs84, sea);
        if (code is > 32700 and <= 32760) return TransverseMercatorSource.Utm(code - 32700, false, GeoDatum.Wgs84, sea);
        if (code is >= 25828 and <= 25838) return TransverseMercatorSource.Utm(code - 25800, true, GeoDatum.Etrs89, sea);
        if (code is >= 26901 and <= 26923) throw NoNad83($"EPSG:{code}");
        throw new ArgumentException($"EPSG:{code} is not known to the build (3979, NAD83(CSRS) UTM, WGS84 UTM 326zz/327zz, ETRS89 UTM 258zz)");
    }

    private static ArgumentException NoNad83(string what) => new(
        $"{what} is in the original NAD83, about a metre from NAD83(CSRS) by a grid this build does not have. "
        + "If the data is really NAD83(CSRS) (the Ontario DTM's ImageServer labels CSRS data EPSG:26917), name the CSRS grid instead "
        + "(UTM 17N: epsg:2958, or utm:17n:csrs).");
}
