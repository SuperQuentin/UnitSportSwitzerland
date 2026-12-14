namespace UnitSport.Terrain.Format;

/// <summary>
/// Where a tile's buildings stand, in plan (#2252): every solid's upward faces (its roof, seen from above: the footprint
/// with its walls) rasterised into a <see cref="Cell"/> bit grid over the tile, row 0 north, column 0 west. Built on a worker
/// when street furniture is placed (a 1 km tile: 4 M bits, 0.5 MB, a few ms), then dropped. <see cref="Inside"/> answers
/// whether a point is under a building, <see cref="Facade"/> how far a ray runs to the first wall.
/// </summary>
public sealed class FootprintGrid
{
    /// <summary>Grid spacing, metres.</summary>
    public const float Cell = 0.5f;

    /// <summary>Cells per tile side.</summary>
    public const int Side = (int)(1000 / Cell);

    private readonly ulong[] _bits = new ulong[Side * Side / 64];

    /// <summary>Solids rasterised (a tile with none answers "outside" everywhere).</summary>
    public int Solids { get; }

    public FootprintGrid(BuildingTile? tile)
    {
        if (tile == null) return;
        foreach (var b in tile.Buildings)
        {
            var t = b.Triangles;
            bool any = false;
            float mid = (b.MinY + b.MaxY) * 0.5f;
            bool flat = b.MaxY - b.MinY <= 1;
            for (int i = 0; i + 8 < t.Length; i += 9)
            {
                float ax = t[i], ay = t[i + 1], az = t[i + 2], bx = t[i + 3], by = t[i + 4], bz = t[i + 5], cx = t[i + 6], cy = t[i + 7], cz = t[i + 8];
                float area = (bx - ax) * (cz - az) - (bz - az) * (cx - ax);
                if (MathF.Abs(area) < 0.05f) continue;   // a wall, edge-on from above
                if (!flat && (ay + by + cy) / 3 < mid) continue;   // a floor: the roof covers the same plan
                Fill(ax, az, bx, bz, cx, cz);
                any = true;
            }
            if (any) Solids++;
        }
    }

    /// <summary>Whether the tile-local point (x east, z south) is under a building.</summary>
    public bool Inside(float x, float z)
    {
        int c = (int)MathF.Floor(x / Cell), r = (int)MathF.Floor(z / Cell);
        if ((uint)c >= Side || (uint)r >= Side) return false;
        int i = r * Side + c;
        return (_bits[i >> 6] & (1UL << (i & 63))) != 0;
    }

    /// <summary>Whether anything stands within <paramref name="radius"/> of the point (its middle and eight points round it).</summary>
    public bool Near(float x, float z, float radius)
    {
        if (Inside(x, z)) return true;
        for (int k = 0; k < 8; k++)
        {
            float a = k * MathF.PI / 4;
            if (Inside(x + MathF.Cos(a) * radius, z + MathF.Sin(a) * radius)) return true;
        }
        return false;
    }

    /// <summary>
    /// How far from (<paramref name="x"/>, <paramref name="z"/>) along the plan direction (<paramref name="dx"/>, <paramref name="dz"/>)
    /// the first building stands, in <see cref="Cell"/>/2 steps up to <paramref name="max"/>; NaN if none does (or the ray leaves the tile).
    /// </summary>
    public float Facade(float x, float z, float dx, float dz, float max)
    {
        const float step = Cell * 0.5f;
        for (float d = 0; d <= max; d += step)
        {
            float px = x + dx * d, pz = z + dz * d;
            if (px < 0 || pz < 0 || px >= 1000 || pz >= 1000) return float.NaN;
            if (Inside(px, pz)) return d;
        }
        return float.NaN;
    }

    private void Fill(float ax, float az, float bx, float bz, float cx, float cz)
    {
        float minX = MathF.Min(ax, MathF.Min(bx, cx)), maxX = MathF.Max(ax, MathF.Max(bx, cx));
        float minZ = MathF.Min(az, MathF.Min(bz, cz)), maxZ = MathF.Max(az, MathF.Max(bz, cz));
        int c0 = Math.Max(0, (int)MathF.Floor(minX / Cell)), c1 = Math.Min(Side - 1, (int)MathF.Floor(maxX / Cell));
        int r0 = Math.Max(0, (int)MathF.Floor(minZ / Cell)), r1 = Math.Min(Side - 1, (int)MathF.Floor(maxZ / Cell));
        float area = (bx - ax) * (cz - az) - (bz - az) * (cx - ax);
        float s = area > 0 ? 1 : -1;
        // a cell is in when its middle is
        for (int r = r0; r <= r1; r++)
            for (int c = c0; c <= c1; c++)
            {
                float px = (c + 0.5f) * Cell, pz = (r + 0.5f) * Cell;
                float d0 = ((bx - ax) * (pz - az) - (bz - az) * (px - ax)) * s;
                float d1 = ((cx - bx) * (pz - bz) - (cz - bz) * (px - bx)) * s;
                float d2 = ((ax - cx) * (pz - cz) - (az - cz) * (px - cx)) * s;
                if (d0 < 0 || d1 < 0 || d2 < 0) continue;
                int i = r * Side + c;
                _bits[i >> 6] |= 1UL << (i & 63);
            }
    }
}
