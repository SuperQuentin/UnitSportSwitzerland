using System.Runtime.CompilerServices;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// Village ground (#2388, Street life S17): the preprocessor paves the open ground along every street dense enough to count as
/// urban (<see cref="CoverClass.TownPaving"/>, its <c>CoverStage</c>), and a village core is that dense at hand. So the stone
/// slabs of a town square covered farmyards, verges and slopes in villages. At load, in S1's villages, hamlets, mountain villages
/// and open country (<see cref="SettlementMap"/>), that paving becomes what a village has instead: yards round its buildings of
/// gravel, asphalt or grass (by the yard's place), and a grass verge further out. Towns keep their paving. The tile's own cover
/// is never changed (the source's cache keeps it); the remapped copy is cached against it, so a tile's LODs agree and pay once.
/// <para>
/// On a slope (#2532, S28) no surface is paved: a village yard steeper than <see cref="YardSlope"/> and any town paving steeper
/// than <see cref="BankSlope"/> is a grass bank. The preprocessor paved the banks between a sloping street and the houses below
/// it, and they read as grey wedges and slabs at the houses' feet.
/// </para>
/// </summary>
public static class VillageGround
{
    /// <summary>Ground within this of a building is its yard (m); past it, a verge.</summary>
    public const int YardM = 8;

    /// <summary>A yard's ground is hashed per square this big (m), so a farmyard reads as one surface, not a speckle.</summary>
    public const int PatchM = 14;

    /// <summary>Of the yards: this share gravel, the next asphalt, the rest grass.</summary>
    public const float GravelShare = 0.5f, AsphaltShare = 0.3f;

    /// <summary>A village yard is gravel or asphalt only on ground this gentle (rise over run); steeper, it is grass.</summary>
    public const float YardSlope = 0.15f;

    /// <summary>Town paving on ground steeper than this is a bank between levels, not a square: grass.</summary>
    public const float BankSlope = 0.25f;

    /// <summary>The remapped copy, and the stride of the grid its slopes were read from (a finer grid reads it again).</summary>
    private sealed record Remap_(byte[] Cover, int Stride);

    private static readonly ConditionalWeakTable<byte[], Remap_> Remapped = new();

    /// <summary>Whether a place keeps no town paving: anything short of a suburb.</summary>
    public static bool IsVillage(SettlementClass c) =>
        c is SettlementClass.OpenCountry or SettlementClass.Hamlet or SettlementClass.Village or SettlementClass.MountainVillage;

    /// <summary>
    /// The cover the game draws and walks on: <paramref name="cover"/> itself where no village paving lies in it, else a copy with
    /// that paving turned into yards and verges. <paramref name="buildings"/> is the tile's (null: every place reads as open country).
    /// <paramref name="grid"/> gives the slopes (null: none is steep). A remap read from a coarse grid is done again once the
    /// tile's full grid comes, so the near rings read the slopes the player walks on.
    /// </summary>
    public static byte[]? Apply(byte[]? cover, BuildingTile? buildings, TileId id, ChunkGrid? grid = null)
    {
        if (cover is null || Array.IndexOf(cover, (byte)CoverClass.TownPaving) < 0) return cover;
        int stride = grid?.Stride ?? int.MaxValue;
        lock (Remapped)
            if (Remapped.TryGetValue(cover, out var hit) && hit.Stride <= stride) return hit.Cover;
        var result = Remap(cover, SettlementMap.For(buildings, id), buildings is null ? null : new FootprintGrid(buildings), id, grid) ?? cover;
        lock (Remapped) Remapped.AddOrUpdate(cover, new Remap_(result, stride));
        return result;
    }

    /// <summary>
    /// The ground's slope (rise over run) at a lattice point, over two of the grid's stored spacings (2 m on a full grid), so
    /// one odd height does not make a bank.
    /// </summary>
    public static float Slope(ChunkGrid grid, int c, int r)
    {
        int n = ChunkFormat.GridSize, s = Math.Max(grid.Stride, 1);
        int c0 = Math.Max(c - s, 0), c1 = Math.Min(c + s, n - 1), r0 = Math.Max(r - s, 0), r1 = Math.Min(r + s, n - 1);
        if (c1 == c0 || r1 == r0) return 0f;
        double step = ChunkFormat.SpacingM;
        double gx = (grid.HeightMetersAt(c1, r) - grid.HeightMetersAt(c0, r)) / ((c1 - c0) * step);
        double gz = (grid.HeightMetersAt(c, r1) - grid.HeightMetersAt(c, r0)) / ((r1 - r0) * step);
        return (float)Math.Sqrt(gx * gx + gz * gz);
    }

    /// <summary>The remap itself (pure, for the tests): null when nothing in a village was paved.</summary>
    public static byte[]? Remap(byte[] cover, SettlementMap map, FootprintGrid? footprints, TileId id, ChunkGrid? grid = null)
    {
        int n = ChunkFormat.GridSize;
        if (cover.Length != n * n) return null;
        float step = (float)ChunkFormat.SpacingM;
        byte paving = (byte)CoverClass.TownPaving;
        bool any = false;
        var village = new bool[cover.Length];
        // a town's paving on a bank (a village's yards are judged below, against their gentler limit)
        var bank = new List<int>();
        for (int r = 0; r < n; r++)
            for (int c = 0; c < n; c++)
            {
                int i = r * n + c;
                if (cover[i] != paving) continue;
                if (!IsVillage(map.At(c * step, r * step)))
                {
                    if (grid != null && Slope(grid, c, r) > BankSlope) bank.Add(i);
                    continue;
                }
                village[i] = true;
                any = true;
            }
        if (!any && bank.Count == 0) return null;
        if (!any)
        {
            var banked = (byte[])cover.Clone();
            foreach (int i in bank) banked[i] = (byte)CoverClass.Open;
            return banked;
        }

        // how far each lattice point is from a building, in lattice steps (4-neighbour, up to the yard's reach)
        int reach = (int)MathF.Ceiling(YardM / step);
        var dist = new byte[cover.Length];
        Array.Fill(dist, byte.MaxValue);
        var queue = new Queue<int>();
        if (footprints is { Solids: > 0 })
            for (int r = 0; r < n; r++)
                for (int c = 0; c < n; c++)
                    if (footprints.Inside(c * step, r * step)) { dist[r * n + c] = 0; queue.Enqueue(r * n + c); }
        while (queue.Count > 0)
        {
            int i = queue.Dequeue();
            int d = dist[i] + 1;
            if (d > reach) continue;
            int r = i / n, c = i % n;
            if (c > 0 && dist[i - 1] > d) { dist[i - 1] = (byte)d; queue.Enqueue(i - 1); }
            if (c < n - 1 && dist[i + 1] > d) { dist[i + 1] = (byte)d; queue.Enqueue(i + 1); }
            if (r > 0 && dist[i - n] > d) { dist[i - n] = (byte)d; queue.Enqueue(i - n); }
            if (r < n - 1 && dist[i + n] > d) { dist[i + n] = (byte)d; queue.Enqueue(i + n); }
        }

        var copy = (byte[])cover.Clone();
        foreach (int i in bank) copy[i] = (byte)CoverClass.Open;
        for (int i = 0; i < copy.Length; i++)
        {
            if (!village[i]) continue;
            int r = i / n, c = i % n;
            if (dist[i] > reach || grid != null && Slope(grid, c, r) > YardSlope) { copy[i] = (byte)CoverClass.Open; continue; }
            // the yard's patch, hashed from its LV95 square so it is the same on every peer and every LOD
            var (ge, gn) = id.Global(c * step, r * step);
            int pe = (int)Math.Floor(ge / PatchM), pn = (int)Math.Floor(gn / PatchM);
            float h = Hash(pe, pn);
            copy[i] = (byte)(h < GravelShare ? CoverClass.Gravel : h < GravelShare + AsphaltShare ? CoverClass.PavedArea : CoverClass.Open);
        }
        return copy;
    }

    private static float Hash(int e, int n)
    {
        uint h = (uint)(e * 73856093) ^ (uint)(n * 19349663) ^ 0x2388u;
        h ^= h >> 13;
        h *= 0x85EBCA6B;
        h ^= h >> 16;
        return (h & 0xFFFFFF) / (float)0x1000000;
    }
}
