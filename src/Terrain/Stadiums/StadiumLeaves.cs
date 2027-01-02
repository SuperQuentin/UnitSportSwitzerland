using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Leaves;

namespace UnitSport.Terrain.Stadiums;

/// <summary>
/// Stadiums on the cube leaves (#1723, G2 D2). A stadium is placed once on the Earth (<see cref="Placement"/>): its centre
/// spot on the ground the leaves draw there, its axes the pitch's true azimuth in the east-up-south at the spot. Every
/// leaf it reaches sweeps the whole bowl in its own anchor frame and keeps the triangles whose middle lies on it (the
/// cube's own <see cref="CubeKey.FromEcef"/>), so each triangle belongs to exactly one leaf: a bowl across a leaf edge is
/// neither cut off nor drawn twice (the pits' #1685). The data's buildings and trees inside a facade are dropped as a
/// leaf is read (<see cref="Clip"/>), as <see cref="StadiumClip"/> does for an LV95 tile. Any thread.
/// </summary>
public sealed class StadiumLeaves
{
    /// <summary>How far a leaf's anchor lies from any point of it at most, m (a level-14 leaf is ~610 m a side).</summary>
    private const double LeafReach = 600;

    /// <summary>The ground's ellipsoidal height under an Earth point (its own height ignored); null where nothing is known, NaN where it has not come yet.</summary>
    private readonly Func<EcefPos, double?> _groundAt;
    /// <summary>A leaf's content, for its roads; null without leaves.</summary>
    private readonly Func<CubeKey, CubeLeafContent?>? _leaves;
    /// <summary>Whether a leaf exists, come or not.</summary>
    private readonly Func<CubeKey, bool>? _has;

    private readonly ConditionalWeakTable<StadiumSpec, Placement> _placed = new();

    public StadiumLeaves(Func<EcefPos, double?> groundAt, Func<CubeKey, CubeLeafContent?>? leaves = null, Func<CubeKey, bool>? has = null) =>
        (_groundAt, _leaves, _has) = (groundAt, leaves, has);

    /// <summary>On no ground: every stadium's pitch at sea level (the check's, and before any leaf is read).</summary>
    public static readonly StadiumLeaves Level = new(_ => null);

    /// <summary>
    /// The ground from the leaves' own drawn meshes (<see cref="CubeGeometry.MeshHeightAt"/>), read as the leaf holding the
    /// point has it. Only asked while a leaf's collision is prepared, after its content is made, so it never waits on itself.
    /// A leaf that exists (<paramref name="has"/>) but has not come yet is not a zero: the stadium waits for it (#3144).
    /// </summary>
    public static StadiumLeaves OnLeaves(Func<CubeKey, CubeLeafContent?> leaves, Func<CubeKey, bool>? has = null)
    {
        var meshes = new ConcurrentDictionary<CubeKey, Lazy<(float[]? V, int N)>>();
        var order = new ConcurrentQueue<CubeKey>();
        return new StadiumLeaves(p =>
        {
            var key = CubeKey.FromEcef(p, LeafFrames.LeafLevel);
            bool added = false;
            var lazy = meshes.GetOrAdd(key, k =>
            {
                added = true;
                return new Lazy<(float[]?, int)>(() => leaves(k)?.Heights is { } h
                    ? (CubeGeometry.Vertices(k, h.Bits, h.Heights), (1 << h.Bits) + 1)
                    : (null, 0));
            });
            var (v, n) = lazy.Value;
            if (added && v != null)
            {
                // a stadium reaches a handful of leaves: keep the last few meshes, not every one ever asked
                order.Enqueue(key);
                while (meshes.Count > 8 && order.TryDequeue(out var old)) meshes.TryRemove(old, out _);
            }
            if (v == null)
            {
                // asked again next time
                meshes.TryRemove(new KeyValuePair<CubeKey, Lazy<(float[]?, int)>>(key, lazy));
                return has?.Invoke(key) == true ? double.NaN : null;
            }
            var anchor = key.Anchor;
            var (x, _, z) = anchor.ToLocal(p);
            var hint = (n / 2, n / 2);
            double y = CubeGeometry.MeshHeightAt(v, n, x, z, ref hint);
            return double.IsNaN(y) ? null : Ellipsoid.Wgs84.ToGeodetic(anchor.ToEcef(x, y, z)).H;
        }, leaves, has);
    }

    /// <summary>A stadium on the Earth: its pitch's centre spot on the ground and its frame's axes there, in ECEF.</summary>
    public sealed class Placement
    {
        public required StadiumSpec Spec { get; init; }

        /// <summary>The centre spot on the ground.</summary>
        public required EcefPos Origin { get; init; }

        /// <summary>Unit axes: u across the pitch (east when the true azimuth is 0), v along it, up.</summary>
        public required EcefPos U { get; init; }
        public required EcefPos V { get; init; }
        public required EcefPos Up { get; init; }

        /// <summary>The ground round the bowl over the pitch, at a point of the stadium frame.</summary>
        public Func<Vector2, float>? Outside { get; init; }

        /// <summary>How the bowl meets the ground (#3144); null for an open air.</summary>
        public StadiumGround? Ground { get; init; }

        /// <summary>A point of the stadium frame on the Earth.</summary>
        public EcefPos At(Vector2 uv, float y) => new(
            Origin.X + U.X * uv.X + V.X * uv.Y + Up.X * y,
            Origin.Y + U.Y * uv.X + V.Y * uv.Y + Up.Y * y,
            Origin.Z + U.Z * uv.X + V.Z * uv.Y + Up.Z * y);

        /// <summary>An Earth point in the stadium frame: (u, y, v).</summary>
        public Vector3 Local(EcefPos p)
        {
            double dx = p.X - Origin.X, dy = p.Y - Origin.Y, dz = p.Z - Origin.Z;
            return new Vector3((float)(dx * U.X + dy * U.Y + dz * U.Z), (float)(dx * Up.X + dy * Up.Y + dz * Up.Z),
                (float)(dx * V.X + dy * V.Y + dz * V.Z));
        }

        /// <summary>The stadium frame in a leaf's anchor frame (x east, y up, z south), worked in doubles.</summary>
        public Func<Vector2, float, Vector3> In(EnuFrame anchor)
        {
            var (ox, oy, oz) = anchor.ToLocal(Origin);
            var (ux, uy, uz) = anchor.DirectionToLocal(U);
            var (vx, vy, vz) = anchor.DirectionToLocal(V);
            var (wx, wy, wz) = anchor.DirectionToLocal(Up);
            return (uv, y) => new Vector3((float)(ox + ux * uv.X + vx * uv.Y + wx * y), (float)(oy + uy * uv.X + vy * uv.Y + wy * y),
                (float)(oz + uz * uv.X + vz * uv.Y + wz * y));
        }

        /// <summary>The stadium frame as a transform of a leaf's anchor frame (the rig's, the occluder's).</summary>
        public Transform3D TransformIn(EnuFrame anchor)
        {
            var f = In(anchor);
            var o = f(Vector2.Zero, 0);
            return new Transform3D(new Basis(f(Vector2.Right, 0) - o, f(Vector2.Zero, 1) - o, f(Vector2.Down, 0) - o), o);
        }
    }

    /// <summary>A stadium's placement on this ground, worked out once; while its ground has not come, the level one.</summary>
    public Placement Place(StadiumSpec s) => TryPlace(s) ?? Spot(s);

    /// <summary>The placement with its ground and its plan, or null while a leaf under it has not come (asked again).</summary>
    public Placement? TryPlace(StadiumSpec s)
    {
        if (_placed.TryGetValue(s, out var placed)) return placed;
        // two workers may both plan it: from the same ground, the same plan
        return Make(s) is { } made ? _placed.GetValue(s, _ => made) : null;
    }

    /// <summary>Whether every stadium reaching a leaf has its ground: the leaf is not prepared before (#3144).</summary>
    public bool Ready(CubeKey leaf) => StadiumCatalog.All.All(s => !Reaches(s, leaf) || TryPlace(s) != null);

    /// <summary>The bare ground round a stadium, sampled once on a 1 m grid: the plan and every leaf's build read the same.</summary>
    private const float Step = 1f, Margin = 24f + StadiumGround.EaseReach;

    /// <summary>A stadium's frame with its centre spot at <paramref name="h"/>, no ground read.</summary>
    private static Placement Framed(StadiumSpec s, double h)
    {
        var enu = new EnuFrame(s.Centre.Geodetic with { H = h });
        double a = s.AzimuthDeg * Math.PI / 180;
        // east-up-south: u = east cos a + south sin a, v = −east sin a + south cos a (south = −north)
        double c = Math.Cos(a), sn = Math.Sin(a);
        var u = new EcefPos(enu.East.X * c - enu.North.X * sn, enu.East.Y * c - enu.North.Y * sn, enu.East.Z * c - enu.North.Z * sn);
        var v = new EcefPos(-enu.East.X * sn - enu.North.X * c, -enu.East.Y * sn - enu.North.Y * c, -enu.East.Z * sn - enu.North.Z * c);
        return new Placement { Spec = s, Origin = enu.Origin, U = u, V = v, Up = enu.Up };
    }

    private static readonly ConditionalWeakTable<StadiumSpec, Placement> Spots = new();

    /// <summary>The level frame, once a stadium: what reaches a leaf and clips its data does not move with the ground.</summary>
    private static Placement Spot(StadiumSpec s) => Spots.GetValue(s, x => Framed(x, x.Centre.Geodetic.H));

    private Placement? Make(StadiumSpec s)
    {
        var spot = s.Centre;
        double h = _groundAt(spot.ToEcef()) ?? spot.Geodetic.H;
        if (double.IsNaN(h)) return null;
        var flat = Framed(s, h);

        // the grid round the bowl, out past the forecourt and any stair or ramp
        float depth = Math.Max(Math.Max(s.DepthNorth, s.DepthSouth), Math.Max(s.DepthEast, s.DepthWest));
        float hu = s.FrontHalfU + depth + Margin, hv = s.FrontHalfV + depth + Margin;
        int nu = (int)MathF.Ceiling(2 * hu / Step) + 1, nv = (int)MathF.Ceiling(2 * hv / Step) + 1;
        var ground = new float[nu * nv];
        for (int j = 0; j < nv; j++)
            for (int i = 0; i < nu; i++)
            {
                if (_groundAt(flat.At(new Vector2(i * Step - hu, j * Step - hv), 0)) is not { } gh) continue;
                if (double.IsNaN(gh)) return null;
                ground[i + j * nu] = (float)(gh - h);
            }
        float Raw(Vector2 uv)
        {
            float x = Math.Clamp((uv.X + hu) / Step, 0, nu - 1.001f), y = Math.Clamp((uv.Y + hv) / Step, 0, nv - 1.001f);
            int i = (int)x, j = (int)y;
            float fx = x - i, fy = y - j;
            return Mathf.Lerp(Mathf.Lerp(ground[i + j * nu], ground[i + 1 + j * nu], fx),
                Mathf.Lerp(ground[i + (j + 1) * nu], ground[i + 1 + (j + 1) * nu], fx), fy);
        }
        Func<Vector2, float>? road = null, building = null;
        if (s.Kind != VenueKind.OpenAir && _leaves != null)
        {
            // every peer plans from the same leaves: one still on its way is waited for
            var round = Round(flat, hu, hv);
            if (round.Any(r => r.Content == null && _has?.Invoke(r.Key) == true)) return null;
            road = Carriageways(flat, hu, hv, round);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            building = Buildings(flat, hu, hv, round, Raw);
            BuildingMs[s] = clock.Elapsed.TotalMilliseconds;
        }
        if (road != null) _roads.AddOrUpdate(s, road);
        if (building != null) _buildings.AddOrUpdate(s, building);
        return new Placement
        {
            Spec = s, Origin = flat.Origin, U = flat.U, V = flat.V, Up = flat.Up,
            Outside = Raw, Ground = StadiumBuilder.Plan(s, Raw, road, building),
        };
    }

    /// <summary>How far a solid stored in one leaf may reach into the next, m: half the largest building.</summary>
    private const float SolidReach = 150f;

    /// <summary>The leaves holding what may stand in or cross the ground round a bowl.</summary>
    private List<(CubeKey Key, CubeLeafContent? Content)> Round(Placement p, float hu, float hv)
    {
        hu += SolidReach;
        hv += SolidReach;
        var keys = new HashSet<CubeKey>();
        for (float y = -hv; y < hv + 100; y += 100)
            for (float x = -hu; x < hu + 100; x += 100)
                keys.Add(CubeKey.FromEcef(p.At(new Vector2(Math.Min(x, hu), Math.Min(y, hv)), 0), LeafFrames.LeafLevel));
        return keys.Select(k => (k, _leaves!(k))).ToList();
    }

    /// <summary>
    /// The distance from a point of the stadium frame to the nearest of the data's buildings standing on this ground, on a
    /// half-metre grid: a solid with a foot within 2.5 m of the ground and reaching over it (a roof or a bridge all above
    /// walking height does not count). The leaves are read without what the facade holds. Null without a building.
    /// </summary>
    private static Func<Vector2, float>? Buildings(Placement p, float hu, float hv, List<(CubeKey Key, CubeLeafContent? Content)> round,
        Func<Vector2, float> raw)
    {
        const float Cell = 0.5f;
        int nu = (int)MathF.Ceiling(2 * hu / Cell) + 1, nv = (int)MathF.Ceiling(2 * hv / Cell) + 1;
        var far = new float[nu * nv];
        Array.Fill(far, float.PositiveInfinity);
        bool any = false;
        void Mark(Vector2 at)
        {
            int i = (int)MathF.Round((at.X + hu) / Cell), j = (int)MathF.Round((at.Y + hv) / Cell);
            if (i < 0 || j < 0 || i >= nu || j >= nv) return;
            far[i + j * nu] = 0;
            any = true;
        }
        var solid = new List<Vector3>();
        foreach (var (key, content) in round)
        {
            if (content?.Buildings is not { } tile) continue;
            var anchor = key.Anchor;
            foreach (var b in tile.Buildings)
            {
                var t = b.Triangles;
                if (t.Length < 9) continue;
                var first = p.Local(anchor.ToEcef(t[0], t[1], t[2]));
                if (Math.Abs(first.X) > hu + SolidReach || Math.Abs(first.Z) > hv + SolidReach) continue;
                solid.Clear();
                bool foot = false, above = false;
                for (int k = 0; k + 2 < t.Length; k += 3)
                {
                    var q = p.Local(anchor.ToEcef(t[k], t[k + 1], t[k + 2]));
                    solid.Add(q);
                    float over = q.Y - raw(new Vector2(q.X, q.Z));
                    foot |= over <= 2.5f;
                    above |= over > 0.5f;
                }
                if (!foot || !above) continue;
                for (int k = 0; k + 2 < solid.Count; k += 3)
                {
                    Vector2 a = new(solid[k].X, solid[k].Z), c = new(solid[k + 1].X, solid[k + 1].Z), d = new(solid[k + 2].X, solid[k + 2].Z);
                    // a wall is a line from above: its edges; a roof or a floor: the cells inside too
                    foreach (var (from, to) in ((Vector2, Vector2)[])[(a, c), (c, d), (d, a)])
                    {
                        int steps = Math.Max(1, (int)MathF.Ceiling(from.DistanceTo(to) / (Cell / 2)));
                        for (int i = 0; i <= steps; i++) Mark(from.Lerp(to, (float)i / steps));
                    }
                    float det = (c - a).Cross(d - a);
                    if (Math.Abs(det) < 0.05f) continue;
                    var (min, max) = (a.Min(c).Min(d), a.Max(c).Max(d));
                    int i0 = Math.Max(0, (int)MathF.Ceiling((min.X + hu) / Cell)), i1 = Math.Min(nu - 1, (int)MathF.Floor((max.X + hu) / Cell));
                    int j0 = Math.Max(0, (int)MathF.Ceiling((min.Y + hv) / Cell)), j1 = Math.Min(nv - 1, (int)MathF.Floor((max.Y + hv) / Cell));
                    for (int j = j0; j <= j1; j++)
                        for (int i = i0; i <= i1; i++)
                        {
                            var q = new Vector2(i * Cell - hu, j * Cell - hv);
                            float u = (q - a).Cross(d - a) / det, v = (c - a).Cross(q - a) / det;
                            if (u >= 0 && v >= 0 && u + v <= 1) Mark(q);
                        }
                }
            }
        }
        if (!any) return null;
        // the distance to the nearest marked cell, in two passes over the grid
        const float Diagonal = Cell * 1.41421356f;
        for (int pass = 0; pass < 2; pass++)
        {
            int step = pass == 0 ? 1 : -1;
            for (int y = 0; y < nv; y++)
                for (int x = 0; x < nu; x++)
                {
                    int i = pass == 0 ? x : nu - 1 - x, j = pass == 0 ? y : nv - 1 - y;
                    float best = far[i + j * nu];
                    int pi = i - step, pj = j - step;
                    if (pi >= 0 && pi < nu) best = Math.Min(best, far[pi + j * nu] + Cell);
                    if (pj >= 0 && pj < nv)
                    {
                        best = Math.Min(best, far[i + pj * nu] + Cell);
                        if (pi >= 0 && pi < nu) best = Math.Min(best, far[pi + pj * nu] + Diagonal);
                        if (i + step >= 0 && i + step < nu) best = Math.Min(best, far[i + step + pj * nu] + Diagonal);
                    }
                    far[i + j * nu] = best;
                }
        }
        return at =>
        {
            int i = (int)MathF.Round((at.X + hu) / Cell), j = (int)MathF.Round((at.Y + hv) / Cell);
            if (i < 0 || j < 0 || i >= nu || j >= nv) return float.PositiveInfinity;
            // to the cell's edge rather than its middle
            return Math.Max(0f, far[i + j * nu] - Cell / 2);
        };
    }

    /// <summary>
    /// The distance from a point of the stadium frame to the nearest carriageway's edge, from the roads of the leaves round
    /// the bowl (the same on every peer); tunnels, bridges, railways, water and walls are not on this ground.
    /// </summary>
    private Func<Vector2, float>? Carriageways(Placement p, float hu, float hv, List<(CubeKey Key, CubeLeafContent? Content)> round)
    {
        var lines = new List<(Vector2 A, Vector2 B, float Half)>();
        foreach (var (key, content) in round)
        {
            if (content?.Roads is not { } roads) continue;
            var anchor = key.Anchor;
            foreach (var seg in roads.Segments)
            {
                if (seg.Class > RoadClass.Lane || (seg.Flags & (RoadFlags.Tunnel | RoadFlags.Bridge)) != 0) continue;
                Vector2 At(int i)
                {
                    var q = p.Local(anchor.ToEcef(seg.Points[i * 3], seg.Points[i * 3 + 1], seg.Points[i * 3 + 2]));
                    return new Vector2(q.X, q.Z);
                }
                for (int i = 0; i + 1 < seg.PointCount; i++)
                {
                    Vector2 a = At(i), b = At(i + 1);
                    float reach = seg.Width / 2 + StadiumGround.WidthMax + 2;
                    if (Math.Min(a.X, b.X) > hu + reach || Math.Max(a.X, b.X) < -hu - reach
                        || Math.Min(a.Y, b.Y) > hv + reach || Math.Max(a.Y, b.Y) < -hv - reach) continue;
                    lines.Add((a, b, seg.Width / 2));
                }
            }
        }
        RoadLines[p.Spec] = lines.Count;
        return at =>
        {
            float near = float.PositiveInfinity;
            foreach (var (a, b, half) in lines)
            {
                var ab = b - a;
                float t = Math.Clamp((at - a).Dot(ab) / Math.Max(1e-6f, ab.LengthSquared()), 0f, 1f);
                near = Math.Min(near, at.DistanceTo(a + ab * t) - half);
            }
            return near;
        };
    }

    private readonly ConditionalWeakTable<StadiumSpec, Func<Vector2, float>> _roads = new();

    /// <summary>The road distance a stadium's plan read, null without roads.</summary>
    public Func<Vector2, float>? RoadOf(StadiumSpec s) => _roads.TryGetValue(s, out var road) ? road : null;

    private readonly ConditionalWeakTable<StadiumSpec, Func<Vector2, float>> _buildings = new();

    /// <summary>The building distance a stadium's plan read, null without buildings.</summary>
    public Func<Vector2, float>? BuildingOf(StadiumSpec s) => _buildings.TryGetValue(s, out var building) ? building : null;

    /// <summary>The time each stadium's building grid took (on the load worker that planned it), for <c>--stadiumground</c>.</summary>
    public readonly ConcurrentDictionary<StadiumSpec, double> BuildingMs = new();

    /// <summary>How many carriageway pieces each stadium's plan read, for <c>--stadiumground</c>.</summary>
    public readonly ConcurrentDictionary<StadiumSpec, int> RoadLines = new();

    /// <summary>
    /// The stadiums' grading of a leaf's vertices (anchor frame, x y z; #3144), after the sites' pads: the pitch flat, the
    /// ground under the concourse floor and the forecourt. The collision's vertices and the drawn ones alike.
    /// </summary>
    public void Grade(CubeKey leaf, float[] vertices)
    {
        foreach (var s in StadiumCatalog.All)
        {
            if (!Reaches(s, leaf) || TryPlace(s) is not { Ground: { } plan } p) continue;
            var f = p.In(leaf.Anchor);
            Vector3 o = f(Vector2.Zero, 0), u = f(Vector2.Right, 0) - o, v = f(Vector2.Down, 0) - o, w = f(Vector2.Zero, 1) - o;
            float depth = Math.Max(Math.Max(s.DepthNorth, s.DepthSouth), Math.Max(s.DepthEast, s.DepthWest));
            float reach = new Vector2(s.FrontHalfU, s.FrontHalfV).Length() + depth + StadiumGround.WidthMax + StadiumGround.EaseReach + 4;
            for (int k = 0; k + 2 < vertices.Length; k += 3)
            {
                if (Math.Abs(vertices[k] - o.X) > reach || Math.Abs(vertices[k + 2] - o.Z) > reach || float.IsNaN(vertices[k + 1])) continue;
                var q = new Vector3(vertices[k], vertices[k + 1], vertices[k + 2]) - o;
                float y = q.Dot(w);
                float graded = plan.Graded(new Vector2(q.Dot(u), q.Dot(v)), y);
                // moved along the leaf's own up
                if (graded != y) vertices[k + 1] += (graded - y) / w.Y;
            }
        }
    }

    /// <summary>Whether a stadium can reach a leaf at all (its farthest part from the centre spot is under <see cref="StadiumCatalog.Reach"/>).</summary>
    public static bool Reaches(StadiumSpec s, CubeKey leaf)
    {
        // the level placement's spot: worked out once a stadium, its ground never read
        var c = Spot(s).Origin;
        var o = leaf.Anchor.Origin;
        double dx = c.X - o.X, dy = c.Y - o.Y, dz = c.Z - o.Z;
        double r = StadiumCatalog.Reach + LeafReach;
        return dx * dx + dy * dy + dz * dz < r * r;
    }

    /// <summary>Whether a point of a leaf's anchor frame lies on that leaf.</summary>
    public static bool OnLeaf(CubeKey leaf, EnuFrame anchor, Vector3 p) =>
        CubeKey.FromEcef(anchor.ToEcef(p.X, p.Y, p.Z), leaf.Level) == leaf;

    /// <summary>
    /// The stadiums' parts on a leaf, in its anchor frame: the triangles (drawn and collided) whose middle is on it.
    /// Null when no stadium reaches it or none of one lies on it.
    /// </summary>
    public StadiumBuilder.StadiumBuild? Build(CubeKey leaf, bool mesh, bool collision, StadiumSpec? only = null)
    {
        if (!mesh && !collision) return null;
        var anchor = leaf.Anchor;
        List<Vector3>? verts = null, faces = null;
        List<Color>? colors = null;
        List<int>? indices = null;
        List<Vector3>? litVerts = null;
        List<Color>? litColors = null;
        List<int>? litIndices = null;
        List<GateSign>? signs = null;
        int capacity = 0;
        // a mesh's triangles whose middle lies on this leaf, added to the lists
        void Keep(PierMeshBuilder.MeshData m, EnuFrame anchor, ref List<Vector3>? verts, ref List<Color>? colors, ref List<int>? indices)
        {
            verts ??= new(); colors ??= new(); indices ??= new();
            var remap = new Dictionary<int, int>();
            for (int k = 0; k + 2 < m.Indices.Length; k += 3)
            {
                int i0 = m.Indices[k], i1 = m.Indices[k + 1], i2 = m.Indices[k + 2];
                if (!OnLeaf(leaf, anchor, (m.Vertices[i0] + m.Vertices[i1] + m.Vertices[i2]) / 3f)) continue;
                foreach (int i in (ReadOnlySpan<int>)[i0, i1, i2])
                {
                    if (!remap.TryGetValue(i, out int j))
                    {
                        j = verts.Count;
                        remap[i] = j;
                        verts.Add(m.Vertices[i]);
                        colors.Add(m.Colors[i]);
                    }
                    indices.Add(j);
                }
            }
        }
        foreach (var s in StadiumCatalog.All)
        {
            if (only != null && s != only || !Reaches(s, leaf)) continue;
            if (TryPlace(s) is not { } p) continue;
            var built = StadiumBuilder.BuildIn(s, p.In(anchor), p.Outside, p.Ground, mesh, collision);
            if (OnLeaf(leaf, anchor, p.In(anchor)(Vector2.Zero, 0))) capacity += built.Capacity;
            if (built.Mesh is { } m) Keep(m, anchor, ref verts, ref colors, ref indices);
            if (built.Lit is { } l) Keep(l, anchor, ref litVerts, ref litColors, ref litIndices);
            // a sign whole, on the leaf its middle lies on
            foreach (var sign in built.Signs ?? [])
                if (OnLeaf(leaf, anchor, sign.At.Origin)) (signs ??= new()).Add(sign);
            faces ??= new();
            var f = built.Faces;
            for (int k = 0; k + 2 < f.Length; k += 3)
                if (OnLeaf(leaf, anchor, (f[k] + f[k + 1] + f[k + 2]) / 3f))
                {
                    faces.Add(f[k]); faces.Add(f[k + 1]); faces.Add(f[k + 2]);
                }
        }
        bool anyMesh = indices is { Count: > 0 }, anyFaces = faces is { Count: > 0 };
        bool anyLit = litIndices is { Count: > 0 };
        if (!anyMesh && !anyFaces && !anyLit && signs == null) return null;
        return new StadiumBuilder.StadiumBuild(anyMesh ? new PierMeshBuilder.MeshData(verts!.ToArray(), colors!.ToArray(), indices!.ToArray()) : null,
            faces?.ToArray() ?? [], capacity,
            anyLit ? new PierMeshBuilder.MeshData(litVerts!.ToArray(), litColors!.ToArray(), litIndices!.ToArray()) : null, signs);
    }

    /// <summary>
    /// A leaf's roads without the streets inside a bowl's facade (<see cref="StadiumClip.CutRoads"/>, anchor frame), as they
    /// are read: the ground, the traffic and the plan see the same. The tile itself, changed in place: fresh from its bytes.
    /// </summary>
    public static RoadTile CutRoads(CubeKey leaf, RoadTile roads)
    {
        var bowls = StadiumCatalog.All.Where(s => s.Kind != VenueKind.OpenAir && Reaches(s, leaf)).ToList();
        if (bowls.Count > 0) StadiumClip.CutRoads(roads, bowls.Select(s => Outline(s, leaf.Anchor)).ToList());
        return roads;
    }

    /// <summary>A facade outline in a leaf's anchor frame (x, z), on the level placement: it does not move with the ground's height.</summary>
    private static Vector2[] Outline(StadiumSpec s, EnuFrame anchor)
    {
        var frame = Spot(s).In(anchor);
        return StadiumBuilder.OutlineUv(s).Select(uv => { var q = frame(uv, 0); return new Vector2(q.X, q.Z); }).ToArray();
    }

    /// <summary>
    /// A leaf's content without the data's buildings and trees inside a stadium's facade (anchor frame), as
    /// <see cref="StadiumClip"/> leaves an LV95 tile: the buildings in their order (an index names the same solid), an open
    /// air's only its trees. New lists where something goes, the content's own otherwise; its ground never read, so a leaf
    /// being read never waits on another. On the level placement: a stadium's outline does not move with its ground's height.
    /// </summary>
    public static void Clip(CubeLeafContent leaf)
    {
        if (leaf.Buildings is null && leaf.Trees is null && leaf.Roads is null) return;
        EnuFrame? anchor = null;
        foreach (var s in StadiumCatalog.All)
        {
            if (!Reaches(s, leaf.Key)) continue;
            anchor ??= leaf.Key.Anchor;
            var outline = Outline(s, anchor.Value);
            var (min, max) = StadiumClip.Bounds(outline);
            if (s.Kind != VenueKind.OpenAir && leaf.Buildings is { } tile)
            {
                List<Building>? clipped = null;
                for (int i = 0; i < tile.Buildings.Count; i++)
                    if (StadiumClip.Clip(tile.Buildings[i], outline, min, max) is { } kept)
                    {
                        clipped ??= new List<Building>(tile.Buildings);
                        clipped[i] = kept;
                    }
                if (clipped != null) leaf.Buildings = tile.With(clipped);
            }
            if (leaf.Trees is { } trees && trees.Any(t => In(t)))
                leaf.Trees = trees.Where(t => !In(t)).ToList();

            bool In(TreeInstance t) => t.X >= min.X && t.X <= max.X && t.Z >= min.Y && t.Z <= max.Y && StadiumClip.Inside(outline, new Vector2(t.X, t.Z));
        }
        // a real shooting range's clearing (#2407): the butt, the line of fire and the apron, in the anchor frame
        if (leaf.Trees is { Count: > 0 } standing)
        {
            var frame = leaf.Key.Anchor;
            var zones = ShootingRange.RangeClearing.Near(frame.Origin, 600)
                .Select(z => z.Corners.Select(c => { var q = frame.ToLocal(c); return new Vector2((float)q.X, (float)q.Z); }).ToArray()).ToList();
            if (zones.Count > 0 && standing.Any(Cleared)) leaf.Trees = standing.Where(t => !Cleared(t)).ToList();

            bool Cleared(TreeInstance t) => zones.Any(z => StadiumClip.Inside(z, new Vector2(t.X, t.Z)));
        }
        // and the mapped walls across its open lanes
        if (leaf.Roads is { } roads && roads.Segments.Any(s => RoadFormat.IsWall(s.Class)))
        {
            var frame = leaf.Key.Anchor;
            StadiumClip.CutWalls(roads, ShootingRange.RangeClearing.WallsNear(frame.Origin, 600)
                .Select(z => z.Corners.Select(c => { var q = frame.ToLocal(c); return new Vector2((float)q.X, (float)q.Z); }).ToArray()).ToList());
        }
    }
}
