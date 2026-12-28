using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// The ground floor lifted to the street (#2271). The preprocessor seats every solid 0.8 m under its footprint's median
/// ground and never grades the terrain, so a facade's storeys, counted from <see cref="Building.MinY"/>, put the ground-floor
/// windows under the pavement on a level street and a whole storey under it uphill. Each building's
/// <see cref="Building.FloorLift"/> is the walked ground (the collision floor: the tile's heights with the road blend at
/// clearance 0) along its street-facing base, its median, over the base: never below it, at most a storey. The facade's
/// rows, its storey count, the doors' sills and the interior all start from <see cref="Building.FloorY"/>; under it the
/// wall is a plain plinth. Applied once per tile at the top of every peer's chain (<see cref="CachingChunkSource"/>), from
/// the tile's own grid and roads, so the server and every client agree with nothing on the wire.
/// </summary>
public static class FloorLift
{
    /// <summary><c>--no-floorlift</c>: every floor at its solid's base, as before #2271 (the probes' and shots' "before").</summary>
    public static bool Off { get; internal set; } = Core.CmdArgs.Has("--no-floorlift");

    /// <summary>A base sample faces a street when the road blend reaches this close to it, m.</summary>
    public const float StreetReachM = 4f;

    /// <summary>Sets every building's lift from the stride-1 grid and the tile's roads; nothing without a grid.</summary>
    public static void Apply(BuildingTile tile, ChunkGrid? grid, RoadTile? roads)
    {
        if (Off || grid == null || grid.Stride != 1) return;
        var walk = new Walk(grid, roads != null ? TerrainMeshBuilder.SharedRoadBlend(roads) : null);
        foreach (var b in tile.Buildings) { b.FloorLift = 0f; b.FloorLift = LiftOf(b, walk); }
    }

    /// <summary>The lift of one building over the walked ground.</summary>
    public static float LiftOf(Building b, Walk walk)
    {
        var (storeyH, count) = BuildingMeshBuilder.Storeys(b);
        if (count <= 0) return 0f;
        float floor = StreetWalk(b, walk, out _);
        return float.IsNaN(floor) ? 0f : Math.Clamp(floor - b.MinY, 0f, storeyH);
    }

    /// <summary>
    /// The median walked ground along a building's base edges that face a street (all of them when none does), or NaN;
    /// <paramref name="onStreet"/> says which.
    /// </summary>
    public static float StreetWalk(Building b, Walk walk, out bool onStreet)
    {
        var street = new List<float>();
        var all = new List<float>();
        var t = b.Triangles;
        int reach = (int)MathF.Ceiling(StreetReachM);
        for (int i = 0; i + 8 < t.Length; i += 9)
            for (int k = 0; k < 3; k++)
            {
                int a = i + k * 3, c = i + (k + 1) % 3 * 3;
                // a base edge of a wall: both ends on the base; its ends and middle are sampled
                if (MathF.Abs(t[a + 1] - b.MinY) > 0.05f || MathF.Abs(t[c + 1] - b.MinY) > 0.05f) continue;
                for (int m = 0; m <= 2; m++)
                {
                    float x = t[a] + (t[c] - t[a]) * m * 0.5f, z = t[a + 2] + (t[c + 2] - t[a + 2]) * m * 0.5f;
                    float w = walk.Sample(x, z);
                    if (float.IsNaN(w)) continue;
                    all.Add(w);
                    if (walk.NearStreet(x, z, reach)) street.Add(w);
                }
            }
        onStreet = street.Count > 0;
        var use = onStreet ? street : all;
        if (use.Count == 0) return float.NaN;
        use.Sort();
        return use[use.Count / 2];
    }

    /// <summary>
    /// The walked ground of one tile: its stride-1 heights with the road blend at clearance 0, as the collision floor
    /// (<see cref="TerrainMeshBuilder.BuildCollisionMap"/>) has them, read cell by cell. No tile-wide map: every peer
    /// lifts every building tile it loads, and a 4 MB float map plus a set of every blended cell per load grew a generated
    /// world's check from 3.3 GB past 6.4 GB (#2271). The blend's cells are sorted once, a binary search per cell read.
    /// </summary>
    public sealed class Walk
    {
        private readonly ChunkGrid _grid;
        private readonly TerrainMeshBuilder.RoadBlend? _blend;
        private readonly int[] _cells, _index;
        private readonly double _clearance;
        public int Size { get; }

        /// <param name="clearance">0: the walked ground (the collision floor); <see cref="TerrainMeshBuilder.VisualBlendClearance"/>:
        /// the drawn ground, which village paths are laid on (#2570).</param>
        public Walk(ChunkGrid grid, TerrainMeshBuilder.RoadBlend? blend, double clearance = 0)
        {
            _grid = grid;
            _blend = blend;
            _clearance = clearance;
            Size = grid.Size;
            var sorted = blend != null ? Sorted.GetValue(blend, SortCells) : null;
            _cells = sorted?.Item1 ?? [];
            _index = sorted?.Item2 ?? [];
        }

        // a blend's cells sorted for the lookups, once while it is held (#3238): the floor lift and the buildings' ground lines
        // walk the same blend, and sorting 10^5 cells cost each of them tens of ms
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TerrainMeshBuilder.RoadBlend, Tuple<int[], int[]>> Sorted = new();

        private static Tuple<int[], int[]> SortCells(TerrainMeshBuilder.RoadBlend blend)
        {
            int n = blend.Cells.Length;
            var cells = (int[])blend.Cells.Clone();
            var index = new int[n];
            for (int k = 0; k < n; k++) index[k] = k;
            Array.Sort(cells, index);
            return Tuple.Create(cells, index);
        }

        /// <summary>The walked height at a vertex (column, row).</summary>
        public float At(int c, int r)
        {
            float h = (float)_grid.HeightMetersAt(c, r);
            int k = _cells.Length > 0 ? Array.BinarySearch(_cells, r * Size + c) : -1;
            return k < 0 ? h : _clearance == 0 ? TerrainMeshBuilder.WalkHeight(h, _blend!, _index[k])
                : TerrainMeshBuilder.ClearedHeight(h, _blend!, _index[k], _clearance);
        }

        /// <summary>
        /// Whether a road, its pavements or a sidewalk corner is blended into any of the four vertices round (x, z), tile-local
        /// metres: where the walked ground is not the bare terrain.
        /// </summary>
        public bool OnRoad(float x, float z)
        {
            if (_cells.Length == 0 || x < 0 || z < 0 || x > Size - 1 || z > Size - 1) return false;
            int c = (int)MathF.Min(x, Size - 2), r = (int)MathF.Min(z, Size - 2);
            return Array.BinarySearch(_cells, r * Size + c) >= 0 || Array.BinarySearch(_cells, r * Size + c + 1) >= 0
                || Array.BinarySearch(_cells, (r + 1) * Size + c) >= 0 || Array.BinarySearch(_cells, (r + 1) * Size + c + 1) >= 0;
        }

        /// <summary>Bilinear between the four vertices round (x, z), tile-local metres; NaN off the tile.</summary>
        public float Sample(float x, float z)
        {
            if (x < 0 || z < 0 || x > Size - 1 || z > Size - 1) return float.NaN;
            float u = MathF.Min(x, Size - 1.001f), v = MathF.Min(z, Size - 1.001f);
            int c = (int)u, r = (int)v; float fu = u - c, fv = v - r;
            float a = At(c, r) + (At(c + 1, r) - At(c, r)) * fu;
            float d = At(c, r + 1) + (At(c + 1, r + 1) - At(c, r + 1)) * fu;
            return a + (d - a) * fv;
        }

        /// <summary>
        /// The height on the stride-1 terrain mesh's own triangles at (x, z), tile-local metres (each cell split along its
        /// (c+1, r)-(c, r+1) diagonal, as <see cref="TerrainMeshBuilder.BuildSurfaceCore"/> and Jolt split it); NaN off the tile.
        /// What a village path is laid on (#2570): bilinear differs from the drawn ground by tenths of a metre on a road's cut.
        /// </summary>
        public float Surface(float x, float z)
        {
            if (x < 0 || z < 0 || x > Size - 1 || z > Size - 1) return float.NaN;
            float u = MathF.Min(x, Size - 1.001f), v = MathF.Min(z, Size - 1.001f);
            int c = (int)u, r = (int)v; float fu = u - c, fv = v - r;
            if (fu + fv <= 1f)
            {
                float h00 = At(c, r);
                return h00 + (At(c + 1, r) - h00) * fu + (At(c, r + 1) - h00) * fv;
            }
            float h11 = At(c + 1, r + 1);
            return h11 + (At(c, r + 1) - h11) * (1f - fu) + (At(c + 1, r) - h11) * (1f - fv);
        }

        /// <summary>Whether a road's blend reaches within <paramref name="reach"/> cells of (x, z).</summary>
        public bool NearStreet(float x, float z, int reach)
        {
            if (_cells.Length == 0) return false;
            int c0 = (int)MathF.Round(x), r0 = (int)MathF.Round(z);
            // the circle row by row: whether any blended cell lies between the row's two ends, one search each (#2844)
            for (int r = Math.Max(0, r0 - reach); r <= Math.Min(Size - 1, r0 + reach); r++)
            {
                int left = reach * reach - (r - r0) * (r - r0), half = 0;
                while ((half + 1) * (half + 1) <= left) half++;
                int from = Math.Max(0, c0 - half), to = Math.Min(Size - 1, c0 + half);
                if (from > to) continue;
                int k = Array.BinarySearch(_cells, r * Size + from);
                if (k < 0) k = ~k;
                if (k < _cells.Length && _cells[k] <= r * Size + to) return true;
            }
            return false;
        }
    }
}
