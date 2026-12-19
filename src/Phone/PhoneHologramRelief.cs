using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;

namespace UnitSport.Phone;

/// <summary>
/// The relief model under the phone's hologram (#1827): a square of the Earth, on an oblique stereographic
/// projection centred on it (<see cref="MapProjection"/>, the projection the adventure and phone maps draw on,
/// <c>EarthMapView</c>), as a height grid and its mesh. Heights are real (metres above sea level) times ONE
/// uniform vertical factor; nothing is raised place by place. The country comes from the 500 m relief lattice
/// (<c>ProceduralWorld.Relief</c>, the one <c>MapRelief</c> shades), and the ground round the player from heights
/// the client already has (<see cref="LocalHeights"/>, sampled on the main thread), blended into the lattice over
/// a ring so there is no seam or step.
///
/// <para>
/// Pure data: <see cref="Build"/> runs on any thread (a worker), <see cref="ToMesh"/> on the main thread. Model
/// units: x east, y up, z south, <see cref="Units"/> model metres per map metre; the square's middle is the origin
/// and its lowest ground is y 0. Kept apart from the phone so the VR table-top map (#535) can take it as it is.
/// Docs: <c>docs/notes/ui/phone-hologram.md</c>.
/// </para>
/// </summary>
public sealed class HologramRelief
{
    /// <summary>The one vertical factor for every height at every zoom: real heights times this (the owner's "real heights", #1827).</summary>
    public const float DefaultVerticalFactor = 3f;

    /// <summary>What to build: the square's centre, its half side in map metres, the cells a side, the vertical factor, model metres per map metre.</summary>
    public readonly record struct Area(double LatDeg, double LonDeg, double HalfM, int Grid, float Factor, float Units, bool Lattice = true);

    /// <summary>
    /// Heights the client has round the player (#1827, as <c>XrMap</c> did for 3 km): a world-space grid sampled on the
    /// main thread from the ground (<c>IWorldGround.TryGetHeight</c>), and the affine that takes this area's map
    /// metres to world x and z near it (fitted from three points through the real conversions, so the area's
    /// projection and the world agree to well under a metre over a few kilometres).
    /// </summary>
    public sealed class LocalHeights
    {
        /// <summary>Samples a side, the world-space spacing (m), and the grid's north-west corner (world x, z).</summary>
        public int Nodes;
        public float Cell;
        public float X0, Z0;
        /// <summary>Ground height above sea level per sample, row-major along +z; NaN where the client has none.</summary>
        public float[] H = [];
        /// <summary>Where the detail blends out into the lattice: full within <see cref="Inner"/> metres of (CX, CZ), none past <see cref="Outer"/>.</summary>
        public float CX, CZ, Inner, Outer;
        /// <summary>Map metres to world x, z: x = Wx + A11 mx + A12 my, z = Wz + A21 mx + A22 my.</summary>
        public double Wx, Wz, A11, A12, A21, A22;
        /// <summary>A key of what was sampled: which samples had ground (a rebuild when it changes).</summary>
        public int Have;

        /// <summary>The ground at world (x, z) between samples, NaN where any of the four is missing.</summary>
        public float At(float x, float z)
        {
            float fx = (x - X0) / Cell, fz = (z - Z0) / Cell;
            int i = (int)MathF.Floor(fx), j = (int)MathF.Floor(fz);
            if (i < 0 || j < 0 || i >= Nodes - 1 || j >= Nodes - 1) return float.NaN;
            float u = fx - i, v = fz - j;
            float a = H[j * Nodes + i], b = H[j * Nodes + i + 1], c = H[(j + 1) * Nodes + i], d = H[(j + 1) * Nodes + i + 1];
            return (a + (b - a) * u) * (1 - v) + (c + (d - c) * u) * v;
        }
    }

    public Area Of { get; private init; }
    public MapProjection Projection { get; private init; } = null!;
    /// <summary>Ground height above sea level at each grid node (row-major, row 0 the north edge), NaN where nothing is known.</summary>
    public float[] Heights { get; private init; } = [];
    /// <summary>The lowest known ground, m: the model's y 0.</summary>
    public float BaseM { get; private init; }
    /// <summary>The highest known ground, m.</summary>
    public float TopM { get; private init; }
    /// <summary>How many nodes took the client's own heights (part or whole).</summary>
    public int LocalNodes { get; private init; }

    private Vector3[] _vertices = [], _normals = [];
    private Color[] _colours = [];
    private int[] _indices = [];

    public int Grid => Of.Grid;
    public double CellM => 2 * Of.HalfM / Of.Grid;
    /// <summary>Model metres per map metre.</summary>
    public float Units => Of.Units;
    /// <summary>The square's half side in model metres.</summary>
    public float HalfModel => (float)(Of.HalfM * Of.Units);

    /// <summary>
    /// Builds the grid and the mesh arrays. Any thread; the relief lattice loads on first use (about half a second).
    /// <paramref name="fine"/>: the terrain tiles' own heights at an LV95 point, metres above sea level, NaN where none
    /// (<see cref="TileHeights"/>): the ridges, gullies and valley floors the 500 m lattice smooths away, for the closest band.
    /// </summary>
    public static HologramRelief Build(Area a, LocalHeights? local, Func<double, double, float>? fine = null)
    {
        int n = a.Grid + 1;
        var proj = new MapProjection(a.LatDeg, a.LonDeg);
        var heights = new float[n * n];
        var lake = new float[n * n];
        var detail = new float[n * n];
        var relief = a.Lattice ? ProceduralWorld.Relief.Instance : null;
        var fineH = fine != null && a.Lattice ? new float[n * n] : null;
        double cell = 2 * a.HalfM / a.Grid;
        for (int j = 0; j < n; j++)
        {
            double y = a.HalfM - j * cell;
            for (int i = 0; i < n; i++)
            {
                double x = -a.HalfM + i * cell;
                int k = j * n + i;
                float h = float.NaN;
                if (relief != null || fineH != null)
                {
                    var (lat, lon) = proj.Inverse(x, y);
                    var (e, nn) = SwissGeodesy.ToLv95(lat, lon);
                    if (relief != null)
                    {
                        if (relief.InsideM(e, nn) >= 0)
                        {
                            h = (float)relief.Macro(e, nn);
                            if (relief.LakeWeight(e, nn, out double level) > 0.5)
                            {
                                h = (float)level;
                                lake[k] = 1f;
                            }
                        }
                    }
                    if (fineH != null) fineH[k] = fine!(e, nn);
                }
                heights[k] = h;
            }
        }
        // the tiles' ground where they have it; the lattice's lakes stay flat at their level
        if (fineH != null)
            for (int k = 0; k < heights.Length; k++)
                if (!float.IsNaN(fineH[k]) && lake[k] == 0f) heights[k] = fineH[k];
        float low = float.MaxValue, high = float.MinValue;
        int localNodes = 0;
        for (int j = 0; j < n; j++)
        {
            double y = a.HalfM - j * cell;
            for (int i = 0; i < n; i++)
            {
                double x = -a.HalfM + i * cell;
                int k = j * n + i;
                float h = heights[k];
                if (local != null)
                {
                    float wx = (float)(local.Wx + local.A11 * x + local.A12 * y), wz = (float)(local.Wz + local.A21 * x + local.A22 * y);
                    float d = MathF.Sqrt((wx - local.CX) * (wx - local.CX) + (wz - local.CZ) * (wz - local.CZ));
                    float w = 1f - SmoothStep(local.Inner, local.Outer, d);
                    float g = w > 0f ? local.At(wx, wz) : float.NaN;
                    if (!float.IsNaN(g))
                    {
                        // the lattice's lakes are flat at their level; the client's ground keeps them where it has its own water
                        h = float.IsNaN(h) ? g : h + (g - h) * w;
                        detail[k] = w;
                        localNodes++;
                    }
                }
                heights[k] = h;
                if (!float.IsNaN(h)) { low = MathF.Min(low, h); high = MathF.Max(high, h); }
            }
        }
        if (low > high) low = high = 0f;
        var r = new HologramRelief
        {
            Of = a, Projection = proj, Heights = heights, BaseM = low, TopM = high, LocalNodes = localNodes, FineNodes = fineH == null ? 0 : CountReal(fineH),
        };
        r.MakeArrays(lake, detail);
        return r;
    }

    /// <summary>The nodes the terrain tiles gave (checks, the build's log line).</summary>
    public int FineNodes { get; private init; }

    /// <summary>
    /// The terrain tiles under an area (#1827), for <see cref="Build"/>'s <c>fine</c>: their coarse companions (a node every
    /// 20 m), or the full tile decimated where a region has none. Asked on the calling thread (the main one: the tile source's),
    /// awaited anywhere; a tile that fails or is missing is left out. Null with no tile at all.
    /// </summary>
    public static async Task<Func<double, double, float>?> TileHeights(List<Task<ChunkGrid?>> loads)
    {
        var grids = new Dictionary<TileId, ChunkGrid>();
        foreach (var load in loads)
        {
            try
            {
                if (await load.ConfigureAwait(false) is { } g) grids[g.Id] = g.Stride == 1 ? g.Decimate(ChunkFormat.CoarseStride) : g;
            }
            catch (Exception)
            {
                // a tile that failed: the lattice stands there
            }
        }
        if (grids.Count == 0) return null;
        return (e, n) => grids.TryGetValue(TileId.FromLv95(e, n), out var g) ? (float)g.SampleMeshHeight(e, n) : float.NaN;
    }

    /// <summary>The terrain tiles within <paramref name="halfM"/> of an area's centre (a round in LV95, its box from the square's corners and edge middles).</summary>
    public static List<TileId> TilesOf(Area a, double halfM)
    {
        var proj = new MapProjection(a.LatDeg, a.LonDeg);
        double minE = double.MaxValue, minN = double.MaxValue, maxE = double.MinValue, maxN = double.MinValue;
        for (int sx = -1; sx <= 1; sx++)
            for (int sy = -1; sy <= 1; sy++)
            {
                var (lat, lon) = proj.Inverse(sx * halfM, sy * halfM);
                var (e, n) = SwissGeodesy.ToLv95(lat, lon);
                minE = Math.Min(minE, e); maxE = Math.Max(maxE, e); minN = Math.Min(minN, n); maxN = Math.Max(maxN, n);
            }
        var ids = new List<TileId>();
        var (loE, loN) = TileId.FromLv95(minE, minN);
        var (hiE, hiN) = TileId.FromLv95(maxE, maxN);
        // the disc's round, not its square (a fifth fewer): a tile whose middle is, on the map, within the radius and a half diagonal
        double reach = halfM + 710;
        for (int te = loE; te <= hiE; te++)
            for (int tn = loN; tn <= hiN; tn++)
            {
                var id = new TileId(te, tn);
                var (me, mn) = id.Centre;
                var g = Ellipsoid.Wgs84.ToGeodetic(SwissGeodesy.ToEcef(me, mn, 0));
                var (x, y) = proj.Forward(g.LatDeg, g.LonDeg);
                if (x * x + y * y <= reach * reach) ids.Add(id);
            }
        return ids;
    }

    private static int CountReal(float[] hs)
    {
        int c = 0;
        foreach (float h in hs) if (!float.IsNaN(h)) c++;
        return c;
    }

    private static float SmoothStep(float from, float to, float x)
    {
        float t = Math.Clamp((x - from) / Math.Max(to - from, 1e-3f), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    /// <summary>The model's height of a node, metres above <see cref="BaseM"/> in model units; the base where nothing is known.</summary>
    private float ModelY(int i, int j)
    {
        int n = Of.Grid + 1;
        float h = Heights[Math.Clamp(j, 0, Of.Grid) * n + Math.Clamp(i, 0, Of.Grid)];
        return float.IsNaN(h) ? 0f : (h - BaseM) * Of.Factor * Of.Units;
    }

    private void MakeArrays(float[] lake, float[] detail)
    {
        int g = Of.Grid, n = g + 1;
        float step = (float)(CellM * Of.Units), half = HalfModel;
        _vertices = new Vector3[n * n];
        _normals = new Vector3[n * n];
        _colours = new Color[n * n];
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                int k = j * n + i;
                _vertices[k] = new Vector3(-half + i * step, ModelY(i, j), -half + j * step);
                float dx = (ModelY(i + 1, j) - ModelY(i - 1, j)) / (2 * step), dz = (ModelY(i, j + 1) - ModelY(i, j - 1)) / (2 * step);
                _normals[k] = new Vector3(-dx, 1f, -dz).Normalized();
                float h = Heights[k];
                // r: height above sea level / 5000 m, g: lake, b: the client's own ground, a: known (0 is cut out by the shader)
                _colours[k] = new Color(float.IsNaN(h) ? 0f : Math.Clamp(h / 5000f, 0f, 1f), lake[k], detail[k], float.IsNaN(h) ? 0f : 1f);
            }
        _indices = new int[g * g * 6];
        int t = 0;
        for (int j = 0; j < g; j++)
            for (int i = 0; i < g; i++)
            {
                int a = j * n + i, b = a + 1, c = a + n, d = c + 1;
                _indices[t++] = a; _indices[t++] = b; _indices[t++] = d;
                _indices[t++] = a; _indices[t++] = d; _indices[t++] = c;
            }
    }

    /// <summary>The mesh (main thread). Built once per relief; what turns, zooms and pans is the node.</summary>
    public ArrayMesh ToMesh()
    {
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = _vertices;
        arrays[(int)Mesh.ArrayType.Normal] = _normals;
        arrays[(int)Mesh.ArrayType.Color] = _colours;
        arrays[(int)Mesh.ArrayType.Index] = _indices;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        Core.ShowcaseTrace.Mark();
        return mesh;
    }

    // ---- places on the model --------------------------------------------------------------------

    /// <summary>A place's map metres (x east, y north) on this relief's projection.</summary>
    public (double X, double Y) MapOf(Core.GlobalPos at) => Projection.Forward(at.Ecef);

    /// <summary>Map metres to the model's x and z (no height).</summary>
    public Vector2 ModelXZ(double x, double y) => new((float)(x * Of.Units), (float)(-y * Of.Units));

    /// <summary>The model's x, z to map metres.</summary>
    public (double X, double Y) MapOfModel(float mx, float mz) => (mx / Of.Units, -mz / Of.Units);

    /// <summary>The ground's height above sea level at model (x, z), bilinear between nodes; NaN where unknown or off the square.</summary>
    public float HeightAtModel(float mx, float mz)
    {
        float step = (float)(CellM * Of.Units), half = HalfModel;
        float fx = (mx + half) / step, fz = (mz + half) / step;
        int i = (int)MathF.Floor(fx), j = (int)MathF.Floor(fz), n = Of.Grid + 1;
        if (i < 0 || j < 0 || i >= Of.Grid || j >= Of.Grid) return float.NaN;
        float u = fx - i, v = fz - j;
        float a = Heights[j * n + i], b = Heights[j * n + i + 1], c = Heights[(j + 1) * n + i], d = Heights[(j + 1) * n + i + 1];
        return (a + (b - a) * u) * (1 - v) + (c + (d - c) * u) * v;
    }

    /// <summary>The model's y of the ground at model (x, z): 0 where it is unknown.</summary>
    public float ModelYAt(float mx, float mz)
    {
        float h = HeightAtModel(mx, mz);
        return float.IsNaN(h) ? 0f : (h - BaseM) * Of.Factor * Of.Units;
    }

    /// <summary>
    /// Where a ray (in model space) first meets the ground: marched in steps of a third of a cell, then halved down
    /// to a hundredth of one. Null when it misses within <paramref name="radius"/> of (<paramref name="cx"/>, <paramref name="cz"/>).
    /// </summary>
    public Vector3? Hit(Vector3 from, Vector3 dir, float cx, float cz, float radius)
    {
        dir = dir.Normalized();
        float top = (TopM - BaseM) * Of.Factor * Of.Units + 1e-4f;
        // start where the ray comes down through the top of the relief, stop below the base
        float t0 = 0f, t1;
        if (Mathf.Abs(dir.Y) < 1e-6f) return null;
        if (from.Y > top) t0 = (top - from.Y) / dir.Y;
        t1 = (-1e-4f - from.Y) / dir.Y;
        if (t1 < t0) (t0, t1) = (t1, t0);
        t0 = MathF.Max(t0, 0f);
        if (t1 <= t0) return null;
        float step = (float)(CellM * Of.Units) / 3f;
        Vector3 prev = from + dir * t0;
        float prevAbove = prev.Y - ModelYAt(prev.X, prev.Z);
        for (float t = t0 + step; t <= t1 + step; t += step)
        {
            var p = from + dir * MathF.Min(t, t1);
            float above = p.Y - ModelYAt(p.X, p.Z);
            if (above <= 0f && prevAbove > 0f)
            {
                // halve between the last point above and this one below
                Vector3 a = prev, b = p;
                for (int k = 0; k < 12; k++)
                {
                    var m = (a + b) * 0.5f;
                    if (m.Y - ModelYAt(m.X, m.Z) > 0f) a = m; else b = m;
                }
                var hit = (a + b) * 0.5f;
                float dx = hit.X - cx, dz = hit.Z - cz;
                if (dx * dx + dz * dz > radius * radius || float.IsNaN(HeightAtModel(hit.X, hit.Z))) return null;
                return hit;
            }
            prev = p;
            prevAbove = above;
        }
        return null;
    }
}
