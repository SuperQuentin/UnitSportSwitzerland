using Godot;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;
using UnitSport.Terrain.Leaves;

namespace UnitSport.Airports.Airfield;

/// <summary>
/// The ground under an airport's plan, in the airport's own frame (x east, y up, z south, metres from
/// <see cref="AirportSite.Origin"/>): the very triangles of the leaves' lattice, so paint laid on it neither sinks nor floats.
/// One worker's: it keeps the leaves it read. Ground that is not there yet is counted (<see cref="Missing"/>), and what was read is told
/// from what is there later by <see cref="Read"/>.
/// </summary>
public sealed class AirfieldSurvey(AirportSite site, Func<CubeKey, CubeTile?> heights, LeafChanges changes)
{
    private readonly EnuFrame _frame = site.Frame();
    private readonly Dictionary<CubeKey, CubeTile?> _tiles = [];
    private readonly int _from = changes.Count;
    private double _last;

    /// <summary>What it has read so far.</summary>
    public LeafRead Read => new(changes, _from, [.. _tiles.Keys]);

    public int Asked { get; private set; }
    public int Missing { get; private set; }

    /// <summary>A plan point on the ground, <paramref name="up"/> metres above it.</summary>
    public Vector3 At(SitePoint p, double up = 0)
    {
        Asked++;
        var flat = _frame.ToEcef(p.X, 0, -p.Y);
        var (face, u, v, _) = CubeSphere.FromEcef(flat);
        double h;
        if (Height(face, u, v) is { } real) h = _last = real;
        else { Missing++; h = _last; }   // the last height known: a hole in the data is not a pit
        var g = Ellipsoid.Wgs84.ToGeodetic(flat);
        var (x, y, z) = _frame.ToLocal(Ellipsoid.Wgs84.ToEcef(new Geodetic(g.LatDeg, g.LonDeg, h + up)));
        return new((float)x, (float)y, (float)z);
    }

    private double? Height(int face, double u, double v)
    {
        var key = CubeKey.FromFace(face, u, v, LeafFrames.LeafLevel);
        if (!_tiles.TryGetValue(key, out var tile)) _tiles[key] = tile = heights(key);
        if (tile == null) return null;
        int n = tile.Side - 1;
        double fi = (u - key.U0) / key.Size * n, fj = (v - key.V0) / key.Size * n;
        int i = Math.Clamp((int)fi, 0, n - 1), j = Math.Clamp((int)fj, 0, n - 1);
        double x = Math.Clamp(fi - i, 0, 1), y = Math.Clamp(fj - j, 0, 1);
        // each cell is cut from (i, j) to (i+1, j+1), as it is drawn
        double a = tile.HeightAt(i, j), c = tile.HeightAt(i + 1, j + 1);
        double b = x >= y ? tile.HeightAt(i + 1, j) : tile.HeightAt(i, j + 1);
        double h = x >= y ? a + (b - a) * x + (c - b) * y : a + (b - a) * y + (c - b) * x;
        return double.IsFinite(h) ? h : null;
    }
}
