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
    public static bool Off { get; } = Core.CmdArgs.Has("--no-floorlift");

    /// <summary>A base sample faces a street when the road blend reaches this close to it, m.</summary>
    public const float StreetReachM = 4f;

    /// <summary>Sets every building's lift from the stride-1 grid and the tile's roads; nothing without a grid.</summary>
    public static void Apply(BuildingTile tile, ChunkGrid? grid, RoadTile? roads)
    {
        if (Off || grid == null || grid.Stride != 1) return;
        var blend = roads != null ? TerrainMeshBuilder.ComputeRoadBlend(roads) : null;
        var walk = TerrainMeshBuilder.BuildCollisionMap(grid, null, blend);
        var touched = blend != null ? new HashSet<int>(blend.Cells) : [];
        int size = grid.Size;
        foreach (var b in tile.Buildings) { b.FloorLift = 0f; b.FloorLift = LiftOf(b, walk, touched, size); }
    }

    /// <summary>The lift of one building over a walk map (index row * size + col, 1 m cells, tile-local).</summary>
    public static float LiftOf(Building b, float[] walk, HashSet<int> touched, int size)
    {
        var (storeyH, count) = BuildingMeshBuilder.Storeys(b);
        if (count <= 0) return 0f;
        float floor = StreetWalk(b, walk, touched, size, out _);
        return float.IsNaN(floor) ? 0f : Math.Clamp(floor - b.MinY, 0f, storeyH);
    }

    /// <summary>
    /// The median walked ground along a building's base edges that face a street (all of them when none does), or NaN;
    /// <paramref name="onStreet"/> says which.
    /// </summary>
    public static float StreetWalk(Building b, float[] walk, HashSet<int> touched, int size, out bool onStreet)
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
                    float w = Sample(walk, size, x, z);
                    if (float.IsNaN(w)) continue;
                    all.Add(w);
                    if (NearStreet(touched, size, x, z, reach)) street.Add(w);
                }
            }
        onStreet = street.Count > 0;
        var use = onStreet ? street : all;
        if (use.Count == 0) return float.NaN;
        use.Sort();
        return use[use.Count / 2];
    }

    private static bool NearStreet(HashSet<int> touched, int size, float x, float z, int reach)
    {
        if (touched.Count == 0) return false;
        int c0 = (int)MathF.Round(x), r0 = (int)MathF.Round(z);
        for (int r = r0 - reach; r <= r0 + reach; r++)
            for (int c = c0 - reach; c <= c0 + reach; c++)
                if (r >= 0 && c >= 0 && r < size && c < size && (r - r0) * (r - r0) + (c - c0) * (c - c0) <= reach * reach
                    && touched.Contains(r * size + c)) return true;
        return false;
    }

    private static float Sample(float[] map, int size, float x, float z)
    {
        if (x < 0 || z < 0 || x > size - 1 || z > size - 1) return float.NaN;
        float u = MathF.Min(x, size - 1.001f), v = MathF.Min(z, size - 1.001f);
        int c = (int)u, r = (int)v; float fu = u - c, fv = v - r;
        float a = map[r * size + c] + (map[r * size + c + 1] - map[r * size + c]) * fu;
        float d = map[(r + 1) * size + c] + (map[(r + 1) * size + c + 1] - map[(r + 1) * size + c]) * fu;
        return a + (d - a) * fv;
    }
}
