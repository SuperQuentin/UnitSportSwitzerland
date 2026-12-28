using Godot;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;

// Plain C# over Godot maths: linked into the unit tests (docs/notes/general/testing.md).

namespace UnitSport.Farming;

/// <summary>
/// The ground of one tile a herd may graze (#3279): off every road, path, track, junction core and marked bay, off the buildings,
/// on open land cover, out of a town's blocks and on the tile itself, all with <see cref="Clear"/> metres to spare, since a cow
/// stands up to 2.6 m off its spot and is itself over 2 m long. In the tile's frame (x east, z south). Worked out cell by
/// cell as it is asked, so a tile with one small pasture costs one small pasture. One thread at a time.
/// </summary>
public sealed class HerdGround
{
    private const int Side = ChunkFormat.GridSize - 1, Cell = 4, Cells = Side / Cell;

    /// <summary>A spot keeps this far from anything a cow must not stand on, m.</summary>
    public const float Clear = 8f;

    /// <summary>And this far from a tile's edge, past which another tile's road may run: half a wide street more.</summary>
    public const float EdgeClear = 14f;

    private readonly RoadSurfaces? _road;
    private readonly RoadTile? _roads;
    private readonly byte[]? _cover;
    private readonly SettlementMap? _map;
    private readonly Func<float, float, bool>? _on;
    private readonly bool _countryOnly;
    /// <summary>Marked once: building footprints, ways that are no car road, bays.</summary>
    private readonly bool[] _solid = new bool[Cells * Cells];
    /// <summary>0 not asked, 1 free, 2 taken: the cell itself, and with the clearance round it.</summary>
    private readonly byte[] _raw = new byte[Cells * Cells], _wide = new byte[Cells * Cells];

    /// <param name="cover">The tile's cover raster (1 m, rows south from the north edge), or null: not read.</param>
    /// <param name="on">Whether a point lies on the ground this tile stands for (a leaf inside its stand-in's square); null: all of it.</param>
    /// <param name="countryOnly">Only open country and hamlets (land no field data says is grazed), else also a village's pastures.</param>
    public HerdGround(RoadTile? roads, BuildingTile? buildings, byte[]? cover, Func<float, float, bool>? on = null, bool countryOnly = false)
    {
        _roads = roads;
        _road = roads == null ? null : new RoadSurfaces(roads, islands: false, bridges: true);
        _cover = cover is { Length: >= ChunkFormat.GridSize * ChunkFormat.GridSize } ? cover : null;
        _map = buildings is { Buildings.Count: > 0 } ? SettlementMap.For(buildings, buildings.Id) : null;
        _on = on;
        _countryOnly = countryOnly;
        if (buildings != null)
            foreach (var b in buildings.Buildings)
                for (int o = 0; o + 8 < b.Triangles.Length; o += 9)
                    MarkTriangle(b.Triangles, o);
        if (roads == null) return;
        foreach (var s in roads.Segments)
        {
            if ((s.Flags & RoadFlags.Tunnel) != 0) continue;
            float half = MathF.Max(s.Width / 2, 1f);
            for (int k = 0; k + 5 < s.Points.Length; k += 3)
                MarkLine(s.Points[k], s.Points[k + 2], s.Points[k + 3], s.Points[k + 5], half);
        }
        foreach (var bay in roads.Parking) MarkLine(bay.X, bay.Z, bay.X, bay.Z, 3f);
    }

    /// <summary>Open land no field data says is grazed keeps this far from a town's blocks, m: a park or a yard there is no pasture.</summary>
    public const float TownClear = 100f;

    /// <summary>Whether (x, z) is country with no town within <see cref="TownClear"/>: where a herd may be put on open land alone.</summary>
    public bool Country(float x, float z)
    {
        if (_map == null) return true;
        if (_countryOnly && _map.At(x, z) is not (SettlementClass.OpenCountry or SettlementClass.Hamlet)) return false;
        for (int dz = -2; dz <= 2; dz++)
            for (int dx = -2; dx <= 2; dx++)
                if (dx * dx + dz * dz <= 5 && Settlement.IsTown(_map.At(Math.Clamp(x + dx * TownClear / 2, 0, Side), Math.Clamp(z + dz * TownClear / 2, 0, Side)))) return false;
        return true;
    }

    /// <summary>Whether a spot at (x, z) may be grazed, everything round it <see cref="Clear"/> metres off.</summary>
    public bool Free(float x, float z)
    {
        int cx = (int)MathF.Floor(x / Cell), cz = (int)MathF.Floor(z / Cell);
        if ((uint)cx >= Cells || (uint)cz >= Cells) return false;
        ref byte wide = ref _wide[cz * Cells + cx];
        if (wide == 0) wide = (byte)(Wide(cx, cz) ? 2 : 1);
        return wide == 1;
    }

    /// <summary>Whether a cow may walk straight from one spot to another: both ends free and all between.</summary>
    public bool FreeWay(float ax, float az, float bx, float bz)
    {
        float dx = bx - ax, dz = bz - az;
        int steps = Math.Max(1, (int)MathF.Ceiling(MathF.Sqrt(dx * dx + dz * dz) / 2f));
        for (int i = 0; i <= steps; i++)
            if (!Free(ax + dx * i / steps, az + dz * i / steps)) return false;
        return true;
    }

    /// <summary>
    /// The spots of a herd that may stay: free, and each in a straight free way of every other (a cow walks from any to any).
    /// <paramref name="spots"/> are metres east and north of (x, z), nearest its middle first is kept first.
    /// </summary>
    public List<Vector2> Keep(float x, float z, IEnumerable<Vector2> spots, int most)
    {
        var free = spots.Where(s => Free(x + s.X, z - s.Y)).OrderBy(s => s.LengthSquared()).ToList();
        // thinned evenly first, so what is kept spreads over the whole patch
        if (free.Count > most)
        {
            float step = free.Count / (float)most;
            free = Enumerable.Range(0, most).Select(i => free[(int)(i * step)]).ToList();
        }
        var kept = new List<Vector2>();
        foreach (var s in free)
            if (kept.TrueForAll(k => FreeWay(x + k.X, z - k.Y, x + s.X, z - s.Y))) kept.Add(s);
        return kept;
    }

    private bool Wide(int cx, int cz)
    {
        float x = (cx + 0.5f) * Cell, z = (cz + 0.5f) * Cell;
        foreach (var (dx, dz) in (ReadOnlySpan<(float, float)>)[(0, 0), (EdgeClear, EdgeClear), (-EdgeClear, EdgeClear), (EdgeClear, -EdgeClear), (-EdgeClear, -EdgeClear)])
            if (x + dx < 0 || z + dz < 0 || x + dx > Side || z + dz > Side || _on != null && !_on(x + dx, z + dz)) return true;
        if (_map != null)
        {
            var c = _map.At(x, z);
            if (Settlement.IsTown(c) || _countryOnly && c is not (SettlementClass.OpenCountry or SettlementClass.Hamlet)) return true;
        }
        const int R = (int)(Clear / Cell) + 1;
        for (int dz = -R; dz <= R; dz++)
            for (int dx = -R; dx <= R; dx++)
            {
                // the cells' nearest sides, not their middles: a corner of a taken one within the clearance counts
                float gx = Math.Max(0, Math.Abs(dx) - 1) * Cell, gz = Math.Max(0, Math.Abs(dz) - 1) * Cell;
                if (gx * gx + gz * gz >= Clear * Clear) continue;
                if (Taken(cx + dx, cz + dz)) return true;
            }
        return false;
    }

    private bool Taken(int cx, int cz)
    {
        if ((uint)cx >= Cells || (uint)cz >= Cells) return false;   // the edge's own rule
        ref byte raw = ref _raw[cz * Cells + cx];
        if (raw == 0) raw = (byte)(Read(cx, cz) ? 2 : 1);
        return raw == 2;
    }

    private bool Read(int cx, int cz)
    {
        if (_solid[cz * Cells + cx]) return true;
        float x = (cx + 0.5f) * Cell, z = (cz + 0.5f) * Cell;
        if (_cover != null)
            for (int k = 0; k < 4; k++)
            {
                int px = cx * Cell + 1 + (k & 1) * 2, pz = cz * Cell + 1 + (k >> 1) * 2;
                if (!Grazeable((CoverClass)_cover[pz * ChunkFormat.GridSize + px])) return true;
            }
        return _road != null && _road.OnRoad(x, z, Cell * 0.7f);
    }

    /// <summary>The covers a herd grazes on; trees, water, rock, paving, parks and works are not.</summary>
    private static bool Grazeable(CoverClass c) => c is CoverClass.Open or CoverClass.Orchard;

    private void MarkLine(float ax, float az, float bx, float bz, float half)
    {
        float dx = bx - ax, dz = bz - az, l = MathF.Sqrt(dx * dx + dz * dz);
        int steps = Math.Max(1, (int)MathF.Ceiling(l / (Cell / 2f)));
        for (int i = 0; i <= steps; i++)
        {
            float x = ax + dx * i / steps, z = az + dz * i / steps;
            for (int cz = (int)MathF.Floor((z - half) / Cell); cz <= (int)MathF.Floor((z + half) / Cell); cz++)
                for (int cx = (int)MathF.Floor((x - half) / Cell); cx <= (int)MathF.Floor((x + half) / Cell); cx++)
                    if ((uint)cx < Cells && (uint)cz < Cells) _solid[cz * Cells + cx] = true;
        }
    }

    // a face's outline and its inside, seen from above
    private void MarkTriangle(float[] t, int o)
    {
        float ax = t[o], az = t[o + 2], bx = t[o + 3], bz = t[o + 5], cx = t[o + 6], cz = t[o + 8];
        MarkLine(ax, az, bx, bz, 0);
        MarkLine(bx, bz, cx, cz, 0);
        MarkLine(cx, cz, ax, az, 0);
        int x0 = Math.Max(0, (int)(MathF.Min(ax, MathF.Min(bx, cx)) / Cell)), x1 = Math.Min(Cells - 1, (int)(MathF.Max(ax, MathF.Max(bx, cx)) / Cell));
        int z0 = Math.Max(0, (int)(MathF.Min(az, MathF.Min(bz, cz)) / Cell)), z1 = Math.Min(Cells - 1, (int)(MathF.Max(az, MathF.Max(bz, cz)) / Cell));
        for (int r = z0; r <= z1; r++)
            for (int c = x0; c <= x1; c++)
                if (TileInside((c + 0.5f) * Cell, (r + 0.5f) * Cell)) _solid[r * Cells + c] = true;

        bool TileInside(float x, float z)
        {
            float d1 = (x - bx) * (az - bz) - (ax - bx) * (z - bz), d2 = (x - cx) * (bz - cz) - (bx - cx) * (z - cz), d3 = (x - ax) * (cz - az) - (cx - ax) * (z - az);
            return !((d1 < 0 || d2 < 0 || d3 < 0) && (d1 > 0 || d2 > 0 || d3 > 0));
        }
    }

    // ---- an earth leaf --------------------------------------------------------------------------

    /// <summary>
    /// A leaf's farm fields in its stand-in tile's frame, metres east and north of its south-west corner as
    /// <see cref="FieldFormat.Rasterise"/> takes them: the leaf's own are x east and z south of its anchor.
    /// </summary>
    public static List<FieldPolygon> OnStandIn(IReadOnlyList<FieldPolygon> fields, float offset)
    {
        var list = new List<FieldPolygon>(fields.Count);
        foreach (var f in fields)
            list.Add(f with { Rings = f.Rings.Select(r =>
            {
                var o = new float[r.Length];
                for (int i = 0; i + 1 < r.Length; i += 2) { o[i] = r[i] + offset; o[i + 1] = (float)ChunkFormat.TileSizeM - offset - r[i + 1]; }
                return o;
            }).ToArray() });
        return list;
    }
}
