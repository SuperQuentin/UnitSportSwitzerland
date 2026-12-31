using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Junctions;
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

    private RoadSurfaces(List<RoadSegment> decks, IReadOnlyList<RoadTransition> transitions) =>
        _road = new TileRewriter.CarriagewayIndex(decks, null, transitions, null);

    /// <summary>
    /// The bridge decks of one layer as they are drawn (#3335): what a lamp on a deck of that layer may not stand on. The streets, rails
    /// and junction cores under it (or a deck over it) are not in it: in plan they cross the deck, in height they are another surface.
    /// </summary>
    public static RoadSurfaces DecksOf(RoadTile roads, int layer) => new(roads.Segments.Where(s =>
        (s.Flags & RoadFlags.Bridge) != 0 && (s.Flags & RoadFlags.Tunnel) == 0 && s.Attributes.Layer == layer).ToList(), roads.Transitions);

    /// <summary>As before #3357: a road is its segments' width, no transition and no junction (<c>--roadsidecheck</c>'s before, one mode at a time;
    /// <c>--roads-by-width</c> for a picture of before).</summary>
    public static bool WidthOnly = Environment.GetCommandLineArgs().Contains("--roads-by-width");

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<RoadTile, Lazy<RoadSurfaces>> Shared = new();

    /// <summary>
    /// The one instance of a road tile (islands are ground, bridges left out), built on first use and kept while the tile lives
    /// (#3357): the yards, the village dressing and whatever else asks of the same tile share it.
    /// </summary>
    public static RoadSurfaces Of(RoadTile roads) => Shared.GetValue(roads, static r => new Lazy<RoadSurfaces>(() =>
    {
        Interlocked.Increment(ref Built);
        return new RoadSurfaces(r);
    })).Value;

    /// <summary>How many shared instances were built so far (<c>--roadsidecheck</c>: one a leaf).</summary>
    public static int Built;

    /// <summary>
    /// Whether a disc round (x, z) touches a road, for what is parked or set down (#3357): the car roads as they are built
    /// (<see cref="OnRoad"/>), and by their width what this index leaves out: footpaths, tracks, rails, and what a bridge covers.
    /// Not an aerial line, nor a tunnel under the ground.
    /// </summary>
    public static bool Touches(RoadTile roads, double x, double z, double radius)
    {
        bool byWidth = WidthOnly;
        foreach (var s in roads.Segments)
        {
            if (RoadFormat.IsAerial(s.Class) || !byWidth && (s.Flags & RoadFlags.Tunnel) != 0) continue;
            if (!byWidth && PriorityPlanner.IsCarRoad(s.Class) && (s.Flags & RoadFlags.Bridge) == 0) continue;
            var p = s.Points;
            for (int k = 0; k + 1 < s.PointCount; k++)
            {
                double ax = p[k * 3], az = p[k * 3 + 2], dx = p[k * 3 + 3] - ax, dz = p[k * 3 + 5] - az, l2 = dx * dx + dz * dz;
                double t = l2 < 1e-6 ? 0 : Math.Clamp(((x - ax) * dx + (z - az) * dz) / l2, 0, 1);
                double ox = x - ax - dx * t, oz = z - az - dz * t, reach = s.Width * 0.5 + radius;
                if (ox * ox + oz * oz < reach * reach) return true;
            }
        }
        if (byWidth) return false;
        // the middle and eight points round it: the index answers for a point's own 20 m cell, so a wide margin could miss the next one's
        var on = Of(roads);
        if (on.OnRoad(x, z)) return true;
        for (int k = 0; k < 8 && radius > 0; k++)
            if (on.OnRoad(x + radius * Math.Cos(k * Math.PI / 4), z + radius * Math.Sin(k * Math.PI / 4))) return true;
        return false;
    }

    /// <summary>
    /// Whether (x, z) is on a carriageway or a junction core, or within <paramref name="margin"/> metres of one. For a small margin:
    /// the index answers from the point's own 20 m cell, so a road in the next cell can be missed, and a junction core counts to
    /// 1.5 m past its edge at most. For anything wide ask several points without a margin, as <see cref="Touches"/> does.
    /// </summary>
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
