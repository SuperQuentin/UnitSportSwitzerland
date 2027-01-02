using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// The heights under a point of the Earth, from every source in order (#1443, G1): swissALTI3D where
/// it has data, then the neighbours' DEMs (<see cref="ForeignDem"/>, their datum offset added, as the
/// LV95 build does). Heights come out LHN95-like; the tiler turns them into ellipsoidal heights
/// through <see cref="SwissGeodesy"/>, the same model both ways (core/swiss-geodesy).
/// </summary>
public sealed class CubeHeightSource
{
    /// <summary>swissALTI3D, finest first (0.5 m, then 2 m where 0.5 m has none).</summary>
    public readonly IReadOnlyList<SwissAltiSource> Swiss;
    public readonly IReadOnlyList<ForeignDem> Dems;

    /// <summary>
    /// Elevation models anywhere on Earth (#2195), asked by latitude and longitude in order, after the Swiss chain
    /// (they never meet it in a region: London's has none of it). Their heights are ellipsoidal through each one's own
    /// sea level, not LHN95.
    /// </summary>
    public readonly IReadOnlyList<GeoDem> Geo;

    /// <summary>Only <see cref="Geo"/> sources: the Swiss chain (LV95, LHN95) is skipped altogether.</summary>
    public bool GeoOnly => Swiss.Count == 0 && Dems.Count == 0 && Geo.Count > 0;

    public CubeHeightSource(IReadOnlyList<SwissAltiSource> swiss, IReadOnlyList<ForeignDem> dems, IReadOnlyList<GeoDem>? geo = null)
    {
        Swiss = swiss;
        Dems = dems;
        Geo = geo ?? Array.Empty<GeoDem>();
    }

    public sealed class Cursors
    {
        public readonly SwissAltiSource.Cursor[] Swiss = new SwissAltiSource.Cursor[4];
        public readonly ForeignDem.Cursor[] Dems;
        public readonly GeoDem.Cursor[] Geo = Enumerable.Range(0, 8).Select(_ => new GeoDem.Cursor()).ToArray();
        public Cursors(int dems) { Dems = new ForeignDem.Cursor[dems]; for (int i = 0; i < dems; i++) Dems[i] = new ForeignDem.Cursor(); }
    }

    /// <summary>
    /// The ellipsoidal height of the ground along a geodetic normal from the <see cref="Geo"/> sources, the first that has
    /// one, or NaN. The cube's normal is the geodetic normal, so the latitude and longitude do not move with the height:
    /// no fixed point, and a pure function of the normal (shared edges to the bit).
    /// </summary>
    public double GeoHeight(EcefPos normal, Cursors cur)
    {
        if (Geo.Count == 0) return double.NaN;
        double lat = Math.Asin(Math.Clamp(normal.Z, -1, 1)) * 180 / Math.PI, lon = Math.Atan2(normal.Y, normal.X) * 180 / Math.PI;
        for (int d = 0; d < Geo.Count; d++)
        {
            double h = Geo[d].EllipsoidalHeight(lat, lon, ref cur.Geo[d]);
            if (!double.IsNaN(h)) return h;
        }
        return double.NaN;
    }

    /// <summary>A DEM's grid coordinates of a WGS84 / ETRS89 latitude and longitude (radians).</summary>
    public static (double X, double Y) GridOf(DemCrs crs, double phi, double lam) => crs switch
    {
        DemCrs.Lambert93 => DemProjection.Lambert93(phi, lam),
        DemCrs.Utm32 => DemProjection.Utm(phi, lam, 9 * Math.PI / 180),
        _ => DemProjection.Laea3035(phi, lam),
    };

    /// <summary>swissALTI3D's LHN95 height at an LV95 point, the finest spacing that has one, or NaN.</summary>
    public double SwissHeight(double e, double n, Cursors cur)
    {
        for (int k = 0; k < Swiss.Count; k++)
        {
            double h = Swiss[k].Sample(e, n, ref cur.Swiss[k]);
            if (!double.IsNaN(h)) return h;
        }
        return double.NaN;
    }

    /// <summary>
    /// The height (LHN95, with each DEM's offset) at a point given by its LV95 position and its grid
    /// position in every DEM, or NaN where no source has data. <paramref name="demXy"/> holds x, y per DEM.
    /// </summary>
    public double Height(double e, double n, ReadOnlySpan<double> demXy, Cursors cur)
    {
        double hs = SwissHeight(e, n, cur);
        if (!double.IsNaN(hs)) return hs;
        for (int d = 0; d < Dems.Count; d++)
        {
            double h = Dems[d].Sample(demXy[2 * d], demXy[2 * d + 1], ref cur.Dems[d]);
            if (!double.IsNaN(h)) return h + Dems[d].OffsetZ;
        }
        return double.NaN;
    }

    /// <summary>
    /// The ellipsoidal height of the ground along a geodetic normal, rigorously: the point on the
    /// normal whose LHN95 height equals the sources' height at its own LV95 position (a fixed point:
    /// a metre of height moves the LV95 point 3e-5 m, so it converges in two or three rounds). A pure
    /// function of the normal, so the same lattice point from two tiles gets the same height to the bit.
    /// </summary>
    public double ExactHeight(EcefPos normal, Cursors cur)
    {
        if (GeoOnly) return GeoHeight(normal, cur);
        double swiss = SwissExactHeight(normal, cur);
        return double.IsNaN(swiss) && Geo.Count > 0 ? GeoHeight(normal, cur) : swiss;
    }

    private double SwissExactHeight(EcefPos normal, Cursors cur)
    {
        Span<double> xy = stackalloc double[Math.Max(2, Dems.Count * 2)];
        double h = 550;
        for (int it = 0; it < 8; it++)
        {
            var p = CubeSphere.OnEllipsoid(normal, h);
            var (e, n, hp) = SwissGeodesy.FromEcef(p);
            if (Dems.Count > 0)
            {
                var g = Ellipsoid.Wgs84.ToGeodetic(p);
                for (int d = 0; d < Dems.Count; d++)
                {
                    var (x, y) = GridOf(Dems[d].Crs, g.LatDeg * Math.PI / 180, g.LonDeg * Math.PI / 180);
                    xy[2 * d] = x;
                    xy[2 * d + 1] = y;
                }
            }
            double hs = Height(e, n, xy, cur);
            if (double.IsNaN(hs)) return double.NaN;
            double step = hs - hp;
            h += step;
            if (Math.Abs(step) < 1e-5) break;
        }
        return h;
    }
}
