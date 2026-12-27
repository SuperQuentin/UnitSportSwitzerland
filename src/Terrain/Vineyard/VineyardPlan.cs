using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Vineyard;

/// <summary>
/// A traced dry-stone terrace wall (#2530): its face's foot line <see cref="Front"/> on the lower terrace, its top's back line
/// <see cref="Back"/> on the upper one (tile-local plan, x east, z south), the ground at the face's foot and at the top's back. The face
/// stands on the front line from <see cref="Foot"/> up to <see cref="Top"/>; the top covers the riser the lattice draws behind it.
/// </summary>
public sealed record TerraceWall(Vector2[] Front, Vector2[] Back, float[] Foot, float[] Top)
{
    public int Count => Front.Length;

    /// <summary>Its length along the front line, m.</summary>
    public float Length()
    {
        float l = 0;
        for (int i = 1; i < Front.Length; i++) l += Front[i].DistanceTo(Front[i - 1]);
        return l;
    }
}

/// <summary>
/// One vine row module (#2530): <see cref="VineyardPlan.ModulePlants"/> plants on their stakes from <see cref="A"/> to <see cref="B"/>
/// (tile-local, on the ground), a parcel's <see cref="Tone"/> (0..255) and whether it is drawn mirrored.
/// </summary>
public readonly record struct VineRow(Vector3 A, Vector3 B, byte Tone, bool Flip);

/// <summary>Concrete steps up one stretch of a steep vineyard footpath (#2530), like a mountain village's (#2283): the stretch's
/// middle <see cref="At"/>, its low end's ground <see cref="Y"/>, its uphill direction <see cref="Up"/> (unit, plan), its length, rise
/// and width (m).</summary>
public readonly record struct VineSteps(Vector2 At, float Y, Vector2 Up, float Length, float Rise, float Width);

/// <summary>What a tile's vineyards hold: its terrace walls, its vine row modules, the steps up its steep paths.</summary>
public sealed record VineyardLayout(List<TerraceWall> Walls, List<VineRow> Rows, List<VineSteps> Steps, int VineyardCells)
{
    public static readonly VineyardLayout Empty = new([], [], [], 0);
}

/// <summary>
/// The vineyards of one tile (#2530, Street life S26): a pure function of the tile's 1 m lattice, its land cover (TLM's Reben,
/// <see cref="CoverClass.Vineyard"/>), its roads and its buildings' plan boxes, so every peer (the server too, for the walls'
/// collision) lays the same walls.
///
/// <para>
/// <b>Terrace walls.</b> swissALTI3D draws Lavaux's terraces as risers a metre or two wide between flatter treads. A lattice cell is a
/// riser where the ground is steeper than <see cref="RiserSlope"/> and the ground three metres up and down the fall line is less than
/// <see cref="TreadShare"/> as steep (a step, not a steep slope), it drops <see cref="MinStep"/> or more across, and it lies in or
/// beside a vineyard and clear of ways and buildings. The riser cells are thinned to lines (Zhang-Suen), traced into chains,
/// simplified, and each point is pushed down the fall line to where the riser ends (the face's foot) and up to where it ends (the
/// top's back). TLM's own walls (<c>tlm_bauten_mauer</c>) map none of Lavaux's: the lattice is all there is.
/// </para>
/// <para>
/// <b>Vine rows.</b> The vineyard is cut into <see cref="ParcelM"/> m parcels; each runs its rows along its contour (square to its
/// mean fall line; a flat parcel by its hash), <see cref="RowSpacing"/> apart with a hashed phase, clipped to the vineyard, clear of the
/// risers, ways and buildings, cut into modules of about <see cref="ModuleM"/> m.
/// </para>
/// </summary>
public static class VineyardPlan
{
    /// <summary>A riser is steeper than this (m/m, 29 degrees).</summary>
    public const float RiserSlope = 0.55f;
    /// <summary>... and the treads three metres either side less than this share of its slope.</summary>
    public const float TreadShare = 0.55f;
    /// <summary>... and it steps at least this much (m) over four metres across it.</summary>
    public const float MinStep = 0.7f;
    /// <summary>A wall's face is kept from this tall (m); taller than <see cref="MaxWall"/> it is a cliff or a cut, not a terrace.</summary>
    public const float MinWall = 0.45f, MaxWall = 6f;
    /// <summary>A traced wall shorter than this (m) is dropped.</summary>
    public const float MinWallRun = 3f;
    /// <summary>Walls keep this far (m) off a way's edge (its cuts and banks are RoadGen's), vines this far.</summary>
    public const float WallWayClear = 2.0f, VineWayClear = 0.7f;
    /// <summary>Clear of a building's plan box, m.</summary>
    public const float BuildingClear = 1.2f;
    /// <summary>A parcel's side, m.</summary>
    public const float ParcelM = 24f;
    /// <summary>Row spacing, m: a parcel's is between this and +0.4 m by its hash.</summary>
    public const float RowSpacing = 1.5f;
    /// <summary>A module's length, m, and its plants.</summary>
    public const float ModuleM = 6f;
    public const int ModulePlants = 6;
    /// <summary>A stretch of free row shorter than this (m) has no vines.</summary>
    public const float MinRun = 4.5f;
    /// <summary>A footpath climbing this (m/m) or more has steps.</summary>
    public const float StepsGrade = 0.22f;

    private const int S = ChunkFormat.GridSize;
    private const byte FVine = 1, FNearVine = 2, FRiser = 4, FWayWide = 8, FWayNear = 16, FBuilding = 32, FRiserNear = 64;

    /// <summary>The inputs: the 1 m lattice (stride 1), the cover raster, the roads, and the buildings' plan boxes (middle, long axis,
    /// width along it, depth across).</summary>
    public sealed record Input(TileId Id, ChunkGrid Grid, byte[] Cover, RoadTile? Roads,
        IReadOnlyList<(Vector2 Center, Vector2 AxisU, float Width, float Depth)>? Boxes = null)
    {
        /// <summary>The ground the tile owns: no wall, vine or step past it (an earth leaf's is smaller than its stand-in's square, #2676).</summary>
        public Leaves.TileArea Area { get; init; } = Leaves.TileArea.Square;

        /// <summary>Only the walls (the server's collision): no rows, no steps.</summary>
        public bool WallsOnly { get; init; }
    }

    /// <summary>Vineyard cells in the cover raster (1 m²).</summary>
    public static int VineyardCells(byte[] cover)
    {
        int n = 0;
        foreach (byte b in cover) if (b == (byte)CoverClass.Vineyard) n++;
        return n;
    }

    /// <summary>The tile's vineyards; <see cref="VineyardLayout.Empty"/> with fewer than 200 m² of them.</summary>
    public static VineyardLayout Plan(Input input)
    {
        var grid = input.Grid;
        grid.RequireFull("vineyards");
        if (input.Cover.Length != S * S) return VineyardLayout.Empty;
        int vines = VineyardCells(input.Cover);
        if (vines < 200) return VineyardLayout.Empty;

        var h = new float[S * S];
        for (int r = 0; r < S; r++)
            for (int c = 0; c < S; c++) h[r * S + c] = (float)grid.HeightMetersAt(c, r);
        var flags = Masks(input, h);
        var walls = Walls(h, flags);
        if (input.WallsOnly) return new VineyardLayout(walls, [], [], vines);
        var rows = Rows(input.Id, h, flags);
        var steps = Steps(input.Roads, flags);
        return new VineyardLayout(walls, rows, steps, vines);
    }

    // ---- masks ------------------------------------------------------------------------------------------------------------------

    private static byte[] Masks(Input input, float[] h)
    {
        var f = new byte[S * S];
        var cover = input.Cover;
        for (int i = 0; i < f.Length; i++)
            if (cover[i] == (byte)CoverClass.Vineyard) f[i] = FVine;
        // within 3 m of a vineyard: a terrace's riser often sits on the cover's edge
        Dilate(f, FVine, FNearVine, 3);
        if (input.Area != Leaves.TileArea.Square)
            for (int r = 0; r < S; r++)
                for (int c = 0; c < S; c++)
                    if (f[r * S + c] != 0 && !input.Area.Contains(new Vector2(c, r))) f[r * S + c] = 0;
        if (input.Roads != null)
            foreach (var s in input.Roads.Segments)
            {
                if ((s.Flags & RoadFlags.Tunnel) != 0) continue;
                if (s.Class is RoadClass.DryStoneWall or RoadClass.Wall or RoadClass.AvalancheBarrier or RoadClass.TorrentWorks) continue;
                float half = Math.Max(s.Width, 1f) * 0.5f;
                for (int k = 0; k + 1 < s.PointCount; k++)
                {
                    var a = new Vector2(s.Points[k * 3], s.Points[k * 3 + 2]);
                    var b = new Vector2(s.Points[k * 3 + 3], s.Points[k * 3 + 5]);
                    Capsule(f, a, b, half + WallWayClear, FWayWide);
                    Capsule(f, a, b, half + VineWayClear, FWayNear);
                }
            }
        if (input.Boxes != null)
            foreach (var (c, u, w, d) in input.Boxes)
                OrientedBox(f, c, u, w * 0.5f + BuildingClear, d * 0.5f + BuildingClear, FBuilding);

        // the risers
        for (int r = 4; r < S - 4; r++)
            for (int c = 4; c < S - 4; c++)
            {
                int i = r * S + c;
                // risers beside ways count too: the vines keep off them; only the walls leave a way's banks to the road
                if ((f[i] & FNearVine) == 0) continue;
                var g = Gradient(h, c, r);
                float s = g.Length();
                if (s < RiserSlope) continue;
                var up = g / s;
                float sUp = SlopeAt(h, c + up.X * 3f, r + up.Y * 3f), sDown = SlopeAt(h, c - up.X * 3f, r - up.Y * 3f);
                if ((sUp + sDown) * 0.5f >= TreadShare * s || Math.Max(sUp, sDown) >= 0.85f * s) continue;
                if (Bilinear(h, c + up.X * 2f, r + up.Y * 2f) - Bilinear(h, c - up.X * 2f, r - up.Y * 2f) < MinStep) continue;
                f[i] |= FRiser;
            }
        // vines keep a metre off a riser
        Dilate(f, FRiser, FRiserNear, 1);
        return f;
    }

    private static void Dilate(byte[] f, byte from, byte to, int radius)
    {
        var src = new bool[S * S];
        for (int i = 0; i < f.Length; i++) src[i] = (f[i] & from) != 0;
        int r2 = radius * radius;
        for (int r = 0; r < S; r++)
            for (int c = 0; c < S; c++)
            {
                if (!src[r * S + c]) continue;
                for (int dr = -radius; dr <= radius; dr++)
                {
                    int rr = r + dr;
                    if ((uint)rr >= S) continue;
                    for (int dc = -radius; dc <= radius; dc++)
                    {
                        int cc = c + dc;
                        if ((uint)cc >= S || dr * dr + dc * dc > r2) continue;
                        f[rr * S + cc] |= to;
                    }
                }
            }
    }

    private static void Capsule(byte[] f, Vector2 a, Vector2 b, float radius, byte flag)
    {
        int c0 = Math.Max(0, (int)MathF.Floor(Math.Min(a.X, b.X) - radius)), c1 = Math.Min(S - 1, (int)MathF.Ceiling(Math.Max(a.X, b.X) + radius));
        int r0 = Math.Max(0, (int)MathF.Floor(Math.Min(a.Y, b.Y) - radius)), r1 = Math.Min(S - 1, (int)MathF.Ceiling(Math.Max(a.Y, b.Y) + radius));
        var ab = b - a;
        float len2 = Math.Max(ab.LengthSquared(), 1e-6f), rr = radius * radius;
        for (int r = r0; r <= r1; r++)
            for (int c = c0; c <= c1; c++)
            {
                var p = new Vector2(c, r);
                float t = Math.Clamp((p - a).Dot(ab) / len2, 0f, 1f);
                if ((a + ab * t).DistanceSquaredTo(p) <= rr) f[r * S + c] |= flag;
            }
    }

    private static void OrientedBox(byte[] f, Vector2 c, Vector2 u, float hu, float hv, byte flag)
    {
        if (u.LengthSquared() < 1e-6f) return;
        u = u.Normalized();
        var v = new Vector2(-u.Y, u.X);
        float reach = MathF.Sqrt(hu * hu + hv * hv);
        int c0 = Math.Max(0, (int)(c.X - reach)), c1 = Math.Min(S - 1, (int)(c.X + reach) + 1);
        int r0 = Math.Max(0, (int)(c.Y - reach)), r1 = Math.Min(S - 1, (int)(c.Y + reach) + 1);
        for (int r = r0; r <= r1; r++)
            for (int cc = c0; cc <= c1; cc++)
            {
                var d = new Vector2(cc, r) - c;
                if (Math.Abs(d.Dot(u)) <= hu && Math.Abs(d.Dot(v)) <= hv) f[r * S + cc] |= flag;
            }
    }

    // ---- the lattice -----------------------------------------------------------------------------------------------------------

    /// <summary>The uphill gradient at a lattice point (m/m, x east, y = z south), central differences over a metre each way.</summary>
    private static Vector2 Gradient(float[] h, int c, int r)
    {
        c = Math.Clamp(c, 1, S - 2);
        r = Math.Clamp(r, 1, S - 2);
        return new Vector2((h[r * S + c + 1] - h[r * S + c - 1]) * 0.5f, (h[(r + 1) * S + c] - h[(r - 1) * S + c]) * 0.5f);
    }

    private static float SlopeAt(float[] h, float x, float z) => Gradient(h, (int)MathF.Round(x), (int)MathF.Round(z)).Length();

    /// <summary>The ground at a tile-local point, bilinear on the lattice (clamped to the tile).</summary>
    public static float Bilinear(float[] h, float x, float z)
    {
        x = Math.Clamp(x, 0f, S - 1.001f);
        z = Math.Clamp(z, 0f, S - 1.001f);
        int c = (int)x, r = (int)z;
        float fx = x - c, fz = z - r;
        float a = h[r * S + c], b = h[r * S + c + 1], d = h[(r + 1) * S + c], e = h[(r + 1) * S + c + 1];
        return (a + (b - a) * fx) * (1 - fz) + (d + (e - d) * fx) * fz;
    }

    private static byte FlagAt(byte[] f, Vector2 p)
    {
        int c = (int)MathF.Round(p.X), r = (int)MathF.Round(p.Y);
        return (uint)c < S && (uint)r < S ? f[r * S + c] : (byte)0;
    }

    // ---- terrace walls -----------------------------------------------------------------------------------------------------------

    private static List<TerraceWall> Walls(float[] h, byte[] f)
    {
        var skel = new bool[S * S];
        int any = 0;
        for (int i = 0; i < f.Length; i++)
            if ((f[i] & (FRiser | FWayWide | FBuilding)) == FRiser) { skel[i] = true; any++; }
        var walls = new List<TerraceWall>();
        if (any == 0) return walls;
        Thin(skel);
        foreach (var chain in Chains(skel))
        {
            var pts = Simplify(chain, 0.6f);
            pts = Resample(pts, 2.5f);
            if (pts.Count < 2) continue;
            int n = pts.Count;
            var front = new Vector2[n];
            var back = new Vector2[n];
            var a = new float[n];
            var b = new float[n];
            var ups = new Vector2[n];
            for (int i = 0; i < n; i++)
            {
                var p = pts[i];
                var g = Gradient(h, (int)MathF.Round(p.X), (int)MathF.Round(p.Y)) + Gradient(h, (int)MathF.Round(p.X) + 1, (int)MathF.Round(p.Y))
                    + Gradient(h, (int)MathF.Round(p.X), (int)MathF.Round(p.Y) + 1);
                var up = g.LengthSquared() > 1e-6f ? g.Normalized() : Vector2.Zero;
                ups[i] = up;
                a[i] = Reach(h, p, -up);
                b[i] = Reach(h, p, up);
            }
            // a three-point average: the reaches jitter with the lattice
            var a2 = (float[])a.Clone();
            var b2 = (float[])b.Clone();
            for (int i = 1; i + 1 < n; i++)
            {
                a2[i] = (a[i - 1] + a[i] + a[i + 1]) / 3f;
                b2[i] = (b[i - 1] + b[i] + b[i + 1]) / 3f;
            }
            var foot = new float[n];
            var top = new float[n];
            var ok = new bool[n];
            for (int i = 0; i < n; i++)
            {
                front[i] = pts[i] - ups[i] * a2[i];
                back[i] = pts[i] + ups[i] * b2[i];
                foot[i] = Bilinear(h, front[i].X, front[i].Y);
                top[i] = Bilinear(h, back[i].X, back[i].Y);
                float tall = top[i] - foot[i];
                ok[i] = ups[i] != Vector2.Zero && tall >= MinWall && tall <= MaxWall
                    && (FlagAt(f, front[i]) & (FWayNear | FBuilding)) == 0 && (FlagAt(f, back[i]) & (FWayNear | FBuilding)) == 0;
            }
            // runs of good points
            int start = -1;
            for (int i = 0; i <= n; i++)
            {
                bool good = i < n && ok[i];
                if (good && start < 0) start = i;
                if (good || start < 0) continue;
                int end = i;   // exclusive
                if (end - start >= 2)
                {
                    var w = new TerraceWall(front[start..end], back[start..end], foot[start..end], top[start..end]);
                    if (w.Length() >= MinWallRun) walls.Add(w);
                }
                start = -1;
            }
        }
        return walls;
    }

    /// <summary>How far from a riser's middle along <paramref name="dir"/> the riser goes on (m): to where the ground is under 0.4 m/m.</summary>
    private static float Reach(float[] h, Vector2 p, Vector2 dir)
    {
        if (dir == Vector2.Zero) return 1f;
        for (float k = 0f; k <= 3f; k += 0.25f)
        {
            var q0 = p + dir * k;
            var q1 = p + dir * (k + 0.5f);
            float slope = Math.Abs(Bilinear(h, q1.X, q1.Y) - Bilinear(h, q0.X, q0.Y)) / 0.5f;
            if (slope < 0.4f) return Math.Clamp(k + 0.25f, 0.4f, 3f);
        }
        return 3f;
    }

    /// <summary>Zhang-Suen thinning, in place: one-cell-wide lines down the middle of the risers.</summary>
    internal static void Thin(bool[] m)
    {
        var del = new List<int>();
        bool changed = true;
        for (int pass = 0; changed && pass < 40; pass++)
        {
            changed = false;
            for (int sub = 0; sub < 2; sub++)
            {
                del.Clear();
                for (int r = 1; r < S - 1; r++)
                    for (int c = 1; c < S - 1; c++)
                    {
                        int i = r * S + c;
                        if (!m[i]) continue;
                        bool p2 = m[i - S], p3 = m[i - S + 1], p4 = m[i + 1], p5 = m[i + S + 1], p6 = m[i + S], p7 = m[i + S - 1], p8 = m[i - 1], p9 = m[i - S - 1];
                        int bCount = (p2 ? 1 : 0) + (p3 ? 1 : 0) + (p4 ? 1 : 0) + (p5 ? 1 : 0) + (p6 ? 1 : 0) + (p7 ? 1 : 0) + (p8 ? 1 : 0) + (p9 ? 1 : 0);
                        if (bCount < 2 || bCount > 6) continue;
                        int aCount = (!p2 && p3 ? 1 : 0) + (!p3 && p4 ? 1 : 0) + (!p4 && p5 ? 1 : 0) + (!p5 && p6 ? 1 : 0)
                            + (!p6 && p7 ? 1 : 0) + (!p7 && p8 ? 1 : 0) + (!p8 && p9 ? 1 : 0) + (!p9 && p2 ? 1 : 0);
                        if (aCount != 1) continue;
                        if (sub == 0 ? (p2 && p4 && p6) || (p4 && p6 && p8) : (p2 && p4 && p8) || (p2 && p6 && p8)) continue;
                        del.Add(i);
                    }
                foreach (int i in del) m[i] = false;
                if (del.Count > 0) changed = true;
            }
        }
    }

    private static readonly (int Dc, int Dr)[] Around = [(1, 0), (0, 1), (-1, 0), (0, -1), (1, 1), (-1, 1), (-1, -1), (1, -1)];

    /// <summary>The thinned lines as chains of lattice points: from every end first, then whatever is left (loops).</summary>
    internal static List<List<Vector2>> Chains(bool[] m)
    {
        var seen = new bool[S * S];
        var chains = new List<List<Vector2>>();
        var cells = new List<int>();
        for (int i = 0; i < m.Length; i++) if (m[i]) cells.Add(i);
        int Neighbours(int i)
        {
            int n = 0, c = i % S, r = i / S;
            foreach (var (dc, dr) in Around)
            {
                int cc = c + dc, rr = r + dr;
                if ((uint)cc < S && (uint)rr < S && m[rr * S + cc]) n++;
            }
            return n;
        }
        void Walk(int start)
        {
            var chain = new List<Vector2>();
            int cur = start, prev = -1;
            while (true)
            {
                seen[cur] = true;
                chain.Add(new Vector2(cur % S, cur / S));
                int next = -1, joined = -1;
                int c = cur % S, r = cur / S;
                foreach (var (dc, dr) in Around)
                {
                    int cc = c + dc, rr = r + dr;
                    if ((uint)cc >= S || (uint)rr >= S) continue;
                    int j = rr * S + cc;
                    if (!m[j] || j == prev) continue;
                    if (!seen[j]) { next = j; break; }
                    if (joined < 0 && chain.Count > 2) joined = j;
                }
                if (next < 0)
                {
                    // closes on a junction already traced: the wall meets it
                    if (joined >= 0) chain.Add(new Vector2(joined % S, joined / S));
                    break;
                }
                prev = cur;
                cur = next;
            }
            if (chain.Count >= 3) chains.Add(chain);
        }
        foreach (int i in cells)
            if (!seen[i] && Neighbours(i) == 1) Walk(i);
        foreach (int i in cells)
            if (!seen[i]) Walk(i);
        return chains;
    }

    /// <summary>Douglas-Peucker.</summary>
    internal static List<Vector2> Simplify(List<Vector2> pts, float tolerance)
    {
        if (pts.Count < 3) return [.. pts];
        var keep = new bool[pts.Count];
        keep[0] = keep[^1] = true;
        var stack = new Stack<(int, int)>();
        stack.Push((0, pts.Count - 1));
        while (stack.Count > 0)
        {
            var (i0, i1) = stack.Pop();
            float worst = 0;
            int at = -1;
            var a = pts[i0];
            var ab = pts[i1] - a;
            float len = ab.Length();
            for (int i = i0 + 1; i < i1; i++)
            {
                float d = len < 1e-4f ? pts[i].DistanceTo(a) : Math.Abs(ab.Cross(pts[i] - a)) / len;
                if (d > worst) { worst = d; at = i; }
            }
            if (at < 0 || worst <= tolerance) continue;
            keep[at] = true;
            stack.Push((i0, at));
            stack.Push((at, i1));
        }
        var result = new List<Vector2>();
        for (int i = 0; i < pts.Count; i++) if (keep[i]) result.Add(pts[i]);
        return result;
    }

    /// <summary>Points added so no step is longer than <paramref name="max"/>.</summary>
    internal static List<Vector2> Resample(List<Vector2> pts, float max)
    {
        var result = new List<Vector2>();
        for (int i = 0; i < pts.Count; i++)
        {
            if (i > 0)
            {
                float d = pts[i].DistanceTo(pts[i - 1]);
                int n = (int)MathF.Ceiling(d / max);
                for (int k = 1; k < n; k++) result.Add(pts[i - 1].Lerp(pts[i], k / (float)n));
            }
            result.Add(pts[i]);
        }
        return result;
    }

    // ---- vine rows --------------------------------------------------------------------------------------------------------------

    private static List<VineRow> Rows(TileId id, float[] h, byte[] f)
    {
        var rows = new List<VineRow>();
        int parcels = (int)MathF.Ceiling((S - 1) / ParcelM);
        const float step = 0.5f;
        for (int pz = 0; pz < parcels; pz++)
            for (int px = 0; px < parcels; px++)
            {
                var lo = new Vector2(px * ParcelM, pz * ParcelM);
                var hi = new Vector2(Math.Min(lo.X + ParcelM, S - 1), Math.Min(lo.Y + ParcelM, S - 1));
                // the parcel's vineyard and its mean fall line
                int count = 0;
                var g = Vector2.Zero;
                for (int r = (int)lo.Y; r < (int)hi.Y; r += 2)
                    for (int c = (int)lo.X; c < (int)hi.X; c += 2)
                    {
                        if ((f[r * S + c] & FVine) == 0) continue;
                        count++;
                        g += Gradient(h, c, r);
                    }
                if (count < 12) continue;   // under ~50 m²
                uint seed = Hash(id, px, pz);
                g /= count;
                Vector2 along;
                if (g.Length() >= 0.06f) along = new Vector2(-g.Y, g.X).Normalized();
                else
                {
                    float angle = (seed & 1023) / 1024f * MathF.PI;
                    along = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
                }
                var across = new Vector2(-along.Y, along.X);
                float spacing = RowSpacing + ((seed >> 10) & 255) / 255f * 0.4f;
                float phase = ((seed >> 18) & 255) / 255f * spacing;
                byte tone = (byte)((seed >> 26) * 4 + ((seed >> 3) & 3));
                var mid = (lo + hi) * 0.5f;
                float reach = ParcelM * 0.75f;
                for (float o = -reach + phase; o <= reach; o += spacing)
                {
                    var origin = mid + across * o;
                    // walk the row through the parcel in half-metre steps, collect the free runs
                    float runStart = float.NaN;
                    int samples = (int)(2 * reach / step);
                    for (int k = 0; k <= samples + 1; k++)
                    {
                        float t = -reach + k * step;
                        var p = origin + along * t;
                        bool free = k <= samples && p.X >= lo.X && p.X < hi.X && p.Y >= lo.Y && p.Y < hi.Y
                            && (FlagAt(f, p) & (FVine | FRiserNear | FWayNear | FBuilding)) == FVine;
                        if (free && float.IsNaN(runStart)) runStart = t;
                        if (free || float.IsNaN(runStart)) continue;
                        float runEnd = t - step;
                        float len = runEnd - runStart;
                        if (len >= MinRun)
                        {
                            int n = Math.Max(1, (int)MathF.Round(len / ModuleM));
                            float each = len / n;
                            for (int m = 0; m < n; m++)
                            {
                                var a = origin + along * (runStart + m * each);
                                var b = origin + along * (runStart + (m + 1) * each);
                                bool flip = ((seed >> (m % 16)) & 1) != 0;
                                rows.Add(new VineRow(new Vector3(a.X, Bilinear(h, a.X, a.Y), a.Y), new Vector3(b.X, Bilinear(h, b.X, b.Y), b.Y),
                                    tone, flip));
                            }
                        }
                        runStart = float.NaN;
                    }
                }
            }
        return rows;
    }

    private static uint Hash(TileId id, int px, int pz)
    {
        var (e, n) = id;
        uint x = (uint)(e * 73856093) ^ (uint)(n * 19349663) ^ (uint)(px * 83492791) ^ (uint)(pz * 2654435761u);
        x ^= x >> 16; x *= 0x7feb352d; x ^= x >> 15; x *= 0x846ca68b; x ^= x >> 16;
        return x;
    }

    // ---- steps --------------------------------------------------------------------------------------------------------------------

    private static List<VineSteps> Steps(RoadTile? roads, byte[] f)
    {
        var steps = new List<VineSteps>();
        if (roads == null) return steps;
        foreach (var s in roads.Segments)
        {
            if ((s.Flags & (RoadFlags.Tunnel | RoadFlags.Bridge)) != 0) continue;
            if (s.Class != RoadClass.Path && (s.Flags & RoadFlags.Stairs) == 0) continue;
            for (int k = 0; k + 1 < s.PointCount; k++)
            {
                var a = new Vector3(s.Points[k * 3], s.Points[k * 3 + 1], s.Points[k * 3 + 2]);
                var b = new Vector3(s.Points[k * 3 + 3], s.Points[k * 3 + 4], s.Points[k * 3 + 5]);
                var flat = new Vector2(b.X - a.X, b.Z - a.Z);
                float len = flat.Length();
                if (len < 1f || Math.Abs(b.Y - a.Y) < StepsGrade * len) continue;
                var mid = new Vector2((a.X + b.X) * 0.5f, (a.Z + b.Z) * 0.5f);
                if ((FlagAt(f, mid) & FNearVine) == 0) continue;
                var dir = flat / len;
                var up = b.Y >= a.Y ? dir : -dir;
                steps.Add(new VineSteps(mid, Math.Min(a.Y, b.Y), up, len, Math.Abs(b.Y - a.Y), Math.Max(s.Width, 1f)));
            }
        }
        return steps;
    }
}
