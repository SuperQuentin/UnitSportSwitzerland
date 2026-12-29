using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Rewrite;

// Plain C#, no Godot: linked into the unit tests (docs/notes/general/testing.md).

namespace UnitSport.Terrain;

/// <summary>
/// What of a road tile nothing may stand on (#3279, #3280): the car carriageways as they are drawn (transitions by their strips,
/// kerbs where they were shifted to) with the junction cores, from RoadGen's own index (<see cref="TileRewriter.CarriagewayIndex"/>),
/// and the crosswalks, yellow or white. In the tile's frame (x east, z south). Tunnels are left out: what is over one stands on
/// ground. Built once per tile on a worker; reading it is thread-safe.
/// </summary>
public sealed class RoadSurfaces
{
    /// <summary>What <see cref="TileRewriter.CarriagewayIndex.IsClear"/> adds to a radius.</summary>
    private const double IndexMargin = 0.2;

    private const float Cell = 20;

    private readonly TileRewriter.CarriagewayIndex _road;
    private readonly Dictionary<(int, int), List<Crossing>> _crossings = new();

    /// <summary>A crosswalk's box: its middle, its bars' direction and its half sizes along and across them.</summary>
    private readonly record struct Crossing(float X, float Z, float UX, float UZ, float HalfU, float HalfV);

    /// <param name="islands">Whether raised islands and corners are ground to stand on (a prop's) or part of the road (a cow's).</param>
    /// <param name="bridges">Whether a bridge's deck counts for what is under it.</param>
    public RoadSurfaces(RoadTile roads, bool islands = true, bool bridges = false)
    {
        var skip = RoadFlags.Tunnel | (bridges ? RoadFlags.None : RoadFlags.Bridge);
        _road = new TileRewriter.CarriagewayIndex(roads.Segments.Where(s => (s.Flags & skip) == 0).ToList(), roads.Junctions, roads.Transitions,
            islands ? roads.AreaProps : null);
        foreach (var p in roads.Paint) AddCrossing(p);
    }

    /// <summary>Whether (x, z) is on a carriageway or a junction core, or within <paramref name="margin"/> metres of one.</summary>
    public bool OnRoad(double x, double z, double margin = 0) => !_road.IsClear(x, z, Math.Max(margin, 0.001) - IndexMargin);

    /// <summary>Whether (x, z) is on a crosswalk, or within <paramref name="margin"/> metres of its box.</summary>
    public bool OnCrosswalk(float x, float z, float margin = 0)
    {
        if (!_crossings.TryGetValue(CellOf(x, z), out var near)) return false;
        foreach (var c in near)
        {
            float dx = x - c.X, dz = z - c.Z;
            if (MathF.Abs(dx * c.UX + dz * c.UZ) <= c.HalfU + margin && MathF.Abs(-dx * c.UZ + dz * c.UX) <= c.HalfV + margin) return true;
        }
        return false;
    }

    /// <summary>The crosswalks found (tests, the check).</summary>
    public int Crosswalks { get; private set; }

    /// <summary>The largest margin <see cref="OnCrosswalk"/> answers for.</summary>
    public const float CrosswalkReach = 2;

    // bars side by side, four corners each: how the allocator and RoadGen's furniture step know a zebra or a ladder
    private void AddCrossing(RoadPaint p)
    {
        if (p.Type is not (PaintType.YellowSolid or PaintType.WhiteSolid) || p.Shape != PaintShape.Triangles
            || p.Vertices.Length < 36 || p.Vertices.Length % 12 != 0) return;
        var v = p.Vertices;
        // the first bar's long side gives the box its direction
        float ax = v[3] - v[0], az = v[5] - v[2], bx = v[6] - v[3], bz = v[8] - v[5];
        if (bx * bx + bz * bz > ax * ax + az * az) (ax, az) = (bx, bz);
        float l = MathF.Sqrt(ax * ax + az * az);
        if (l < 0.1f) return;
        ax /= l;
        az /= l;
        float u0 = float.MaxValue, u1 = float.MinValue, v0 = float.MaxValue, v1 = float.MinValue;
        for (int i = 0; i + 2 < v.Length; i += 3)
        {
            float u = v[i] * ax + v[i + 2] * az, w = -v[i] * az + v[i + 2] * ax;
            u0 = MathF.Min(u0, u); u1 = MathF.Max(u1, u);
            v0 = MathF.Min(v0, w); v1 = MathF.Max(v1, w);
        }
        float cu = (u0 + u1) / 2, cv = (v0 + v1) / 2;
        var c = new Crossing(cu * ax - cv * az, cu * az + cv * ax, ax, az, (u1 - u0) / 2, (v1 - v0) / 2);
        Crosswalks++;
        float r = MathF.Sqrt(c.HalfU * c.HalfU + c.HalfV * c.HalfV) + CrosswalkReach * 1.5f;
        var (x0, z0) = CellOf(c.X - r, c.Z - r);
        var (x1, z1) = CellOf(c.X + r, c.Z + r);
        for (int cx = x0; cx <= x1; cx++)
            for (int cz = z0; cz <= z1; cz++)
                (_crossings.TryGetValue((cx, cz), out var list) ? list : _crossings[(cx, cz)] = []).Add(c);
    }

    private static (int, int) CellOf(float x, float z) => ((int)MathF.Floor(x / Cell), (int)MathF.Floor(z / Cell));
}
