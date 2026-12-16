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
/// </summary>
public static class VillageGround
{
    /// <summary>Ground within this of a building is its yard (m); past it, a verge.</summary>
    public const int YardM = 8;

    /// <summary>A yard's ground is hashed per square this big (m), so a farmyard reads as one surface, not a speckle.</summary>
    public const int PatchM = 14;

    /// <summary>Of the yards: this share gravel, the next asphalt, the rest grass.</summary>
    public const float GravelShare = 0.5f, AsphaltShare = 0.3f;

    private static readonly ConditionalWeakTable<byte[], byte[]> Remapped = new();

    /// <summary>Whether a place keeps no town paving: anything short of a suburb.</summary>
    public static bool IsVillage(SettlementClass c) =>
        c is SettlementClass.OpenCountry or SettlementClass.Hamlet or SettlementClass.Village or SettlementClass.MountainVillage;

    /// <summary>
    /// The cover the game draws and walks on: <paramref name="cover"/> itself where no village paving lies in it, else a copy with
    /// that paving turned into yards and verges. <paramref name="buildings"/> is the tile's (null: every place reads as open country).
    /// </summary>
    public static byte[]? Apply(byte[]? cover, BuildingTile? buildings, TileId id)
    {
        if (cover is null || Array.IndexOf(cover, (byte)CoverClass.TownPaving) < 0) return cover;
        lock (Remapped)
            if (Remapped.TryGetValue(cover, out var hit)) return hit;
        var result = Remap(cover, SettlementMap.For(buildings, id), buildings is null ? null : new FootprintGrid(buildings), id) ?? cover;
        lock (Remapped) Remapped.AddOrUpdate(cover, result);
        return result;
    }

    /// <summary>The remap itself (pure, for the tests): null when nothing in a village was paved.</summary>
    public static byte[]? Remap(byte[] cover, SettlementMap map, FootprintGrid? footprints, TileId id)
    {
        int n = ChunkFormat.GridSize;
        if (cover.Length != n * n) return null;
        float step = (float)ChunkFormat.SpacingM;
        byte paving = (byte)CoverClass.TownPaving;
        bool any = false;
        var village = new bool[cover.Length];
        for (int r = 0; r < n; r++)
            for (int c = 0; c < n; c++)
            {
                int i = r * n + c;
                if (cover[i] != paving || !IsVillage(map.At(c * step, r * step))) continue;
                village[i] = true;
                any = true;
            }
        if (!any) return null;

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
        for (int i = 0; i < copy.Length; i++)
        {
            if (!village[i]) continue;
            int r = i / n, c = i % n;
            if (dist[i] > reach) { copy[i] = (byte)CoverClass.Open; continue; }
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
