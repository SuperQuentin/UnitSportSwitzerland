using System.Runtime.CompilerServices;
using Godot;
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
/// <para>
/// One cover for a bank (#3166): a town's other paved ground (paved areas, car parks, rest areas) on a bank is grass too, a
/// leaf's slope is the steeper of its bare and its walked ground (the road blend makes the shoulders a bank), and paving almost
/// as steep (<see cref="BankEdge"/>) one step beside a bank goes with it, so a bank does not read as stripes of paving and grass.
/// What is walked or driven on stays paved: the ground before a door (<see cref="PavingGrade.FootM"/>: its steps), and a
/// car park's or paved area's ground within <see cref="AccessM"/> of a road (its entrance, a ramp).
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

    /// <summary>Paving steeper than this share of <see cref="BankSlope"/> one lattice step beside a bank is part of it (#3166).</summary>
    public const float BankEdge = 0.7f;

    /// <summary>A car park's or paved area's ground this near a road (m) is its way in: paved however steep (#3166).</summary>
    public const float AccessM = 4f;

    /// <summary>The cover classes a town's paving is drawn with: the ones a bank turns into grass.</summary>
    public static bool IsPaved(byte c) => c is (byte)CoverClass.TownPaving or (byte)CoverClass.PavedArea
        or (byte)CoverClass.ParkingPublic or (byte)CoverClass.ParkingPrivate or (byte)CoverClass.RestArea;

    private static bool AnyPaved(byte[] cover)
    {
        foreach (byte b in cover) if (IsPaved(b)) return true;
        return false;
    }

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
        if (cover is null || !AnyPaved(cover)) return cover;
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
        const float step = (float)ChunkFormat.SpacingM;
        return Remap(cover, map, footprints, new Lattice(ChunkFormat.GridSize, step, (c, r) => new Vector2(c * step, r * step),
            grid != null ? (c, r) => Slope(grid, c, r) : null,
            // the yard's patch from its LV95 square, so it is the same on every peer and every LOD
            (c, r) =>
            {
                var (ge, gn) = id.Global(c * step, r * step);
                return ((int)Math.Floor(ge / PatchM), (int)Math.Floor(gn / PatchM));
            }));
    }

    /// <summary>
    /// An earth leaf's cover (#2676), on its own lattice (row-major from its south-west corner): as <see cref="Apply"/> does a
    /// tile's, with the settlement map and the footprints of its stand-in's buildings. <paramref name="vertices"/> are its bare
    /// ground's (anchor frame), as a tile's slopes are its own grid's; a yard's patches go by the cube face's lattice, so they
    /// run on across a leaf's edge. <paramref name="walked"/> (null: the bare ground) is the ground as walked, road blend and
    /// pads in: a point's slope is the steeper of the two (#3166). <paramref name="doors"/> (the tile's frame, x and z) keep the
    /// paving before them. The cover itself where nothing changes (or on another country's street look).
    /// </summary>
    public static byte[]? OnLeaf(byte[]? cover, BuildingTile? buildings, CubeKey leaf, TileId id, float[] vertices, int side,
        float[]? walked = null, IReadOnlyList<Vector2>? doors = null)
    {
        if (cover is null || cover.Length != side * side || !AnyPaved(cover)
            || buildings != null && RulesProfile.Of(buildings.Profile).Street != StreetLook.Swiss) return cover;
        const float shift = (float)Leaves.LeafStandIn.Offset;
        if (walked != null && walked.Length != vertices.Length) walked = null;
        Vector3 V(int c, int r) => At(vertices, c, r);
        Vector3 At(float[] v, int c, int r) { int k = (r * side + c) * 3; return new Vector3(v[k], v[k + 1], v[k + 2]); }
        float step = V(0, side / 2).DistanceTo(V(side - 1, side / 2)) / (side - 1);
        if (!float.IsFinite(step) || step <= 0) step = 1.2f;
        int patch = Math.Max(1, (int)MathF.Round(PatchM / step));
        long i0 = (long)leaf.X * (side - 1), j0 = (long)leaf.Y * (side - 1);
        return Remap(cover, SettlementMap.For(buildings, id), buildings is null ? null : new FootprintGrid(buildings),
            new Lattice(side, step, (c, r) => { var v = V(c, r); return new Vector2(v.X + shift, v.Z + shift); }, LeafSlope,
                (c, r) => ((int)((i0 + c) / patch), (int)((j0 + r) / patch)), walked is null ? null : Road, doors)) ?? cover;

        // a road's (or a pad's) ground: where the blend moved the bare ground
        bool Road(int c, int r) { int k = (r * side + c) * 3 + 1; return MathF.Abs(walked![k] - vertices[k]) > 0.01f; }

        float LeafSlope(int c, int r) => walked is null ? SlopeOf(vertices, c, r) : MathF.Max(SlopeOf(vertices, c, r), SlopeOf(walked, c, r));

        float SlopeOf(float[] v, int c, int r)
        {
            var dx = At(v, Math.Min(c + 1, side - 1), r) - At(v, Math.Max(c - 1, 0), r);
            var dz = At(v, c, Math.Min(r + 1, side - 1)) - At(v, c, Math.Max(r - 1, 0));
            float gx = dx.Y / new Vector2(dx.X, dx.Z).Length(), gz = dz.Y / new Vector2(dz.X, dz.Z).Length();
            float slope = MathF.Sqrt(gx * gx + gz * gz);
            return float.IsNaN(slope) ? 0f : slope;   // beside a hole in the data
        }
    }

    /// <summary>
    /// The points a cover raster lies on: how many a side and how far apart (m), and by column and row a point's place in the
    /// tile's frame, its ground's slope (null: none is steep), the yard patch it is in, and whether it is a road's (null: none known).
    /// </summary>
    private readonly record struct Lattice(int Side, float Step, Func<int, int, Vector2> At, Func<int, int, float>? Slope, Func<int, int, (int, int)> Patch,
        Func<int, int, bool>? Road = null, IReadOnlyList<Vector2>? Doors = null);

    private static byte[]? Remap(byte[] cover, SettlementMap map, FootprintGrid? footprints, Lattice on)
    {
        int n = on.Side;
        if (cover.Length != n * n) return null;
        float step = on.Step;
        byte paving = (byte)CoverClass.TownPaving;
        bool any = false;
        var village = new bool[cover.Length];
        // a town's paving on a bank (a village's yards are judged below, against their gentler limit); its other paved
        // ground too (#3166), and paving almost as steep at a bank's edge goes with it
        var bank = new List<int>();
        // the doors in squares as big as the ground kept before them, so a point looks at the doors of nine squares only
        Dictionary<(int, int), List<Vector2>>? doorCells = null;
        if (on.Doors is { Count: > 0 })
        {
            doorCells = [];
            foreach (var d in on.Doors)
            {
                var cell = ((int)MathF.Floor(d.X / PavingGrade.FootM), (int)MathF.Floor(d.Y / PavingGrade.FootM));
                if (!doorCells.TryGetValue(cell, out var list)) doorCells[cell] = list = [];
                list.Add(d);
            }
        }
        float[]? slopes = on.Slope is null ? null : new float[cover.Length];
        var isBank = new bool[cover.Length];
        for (int r = 0; r < n; r++)
            for (int c = 0; c < n; c++)
            {
                int i = r * n + c;
                if (!IsPaved(cover[i])) continue;
                var at = on.At(c, r);
                if (cover[i] != paving || !IsVillage(map.At(at.X, at.Y)))
                {
                    if (slopes is null) continue;
                    slopes[i] = on.Slope!(c, r);
                    if (slopes[i] > BankSlope && Grassable(i)) { bank.Add(i); isBank[i] = true; }
                    continue;
                }
                village[i] = true;
                any = true;
            }
        if (slopes != null && bank.Count > 0)
        {
            // the paving one step beside a bank and nearly as steep goes with it, once (not grown on over a gentle forecourt)
            int banked0 = bank.Count;
            for (int b = 0; b < banked0; b++)
            {
                int i = bank[b], r = i / n, c = i % n;
                if (c > 0) Edge(i - 1);
                if (c < n - 1) Edge(i + 1);
                if (r > 0) Edge(i - n);
                if (r < n - 1) Edge(i + n);
            }

            void Edge(int o)
            {
                if (isBank[o] || village[o] || !IsPaved(cover[o]) || slopes![o] <= BankEdge * BankSlope || !Grassable(o)) return;
                isBank[o] = true;
                bank.Add(o);
            }
        }

        // whether a paved point may become a bank's grass: not at a building's foot, and a car park's not at its way in
        bool Grassable(int i)
        {
            int r = i / n, c = i % n;
            var at = on.At(c, r);
            if (doorCells != null)
            {
                int ce = (int)MathF.Floor(at.X / PavingGrade.FootM), cn = (int)MathF.Floor(at.Y / PavingGrade.FootM);
                for (int de = -1; de <= 1; de++)
                    for (int dn = -1; dn <= 1; dn++)
                        if (doorCells.TryGetValue((ce + de, cn + dn), out var near))
                            foreach (var d in near)
                                if (d.DistanceSquaredTo(at) < PavingGrade.FootM * PavingGrade.FootM) return false;
            }
            if (cover[i] == paving || on.Road is null) return true;
            int reachRoad = (int)MathF.Ceiling(AccessM / step);
            for (int dr = -reachRoad; dr <= reachRoad; dr++)
                for (int dc = -reachRoad; dc <= reachRoad; dc++)
                {
                    int rr = r + dr, cc = c + dc;
                    if (rr < 0 || rr >= n || cc < 0 || cc >= n || (dr * dr + dc * dc) * step * step > AccessM * AccessM) continue;
                    if (on.Road(cc, rr)) return false;
                }
            return true;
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
                    if (on.At(c, r) is var at && footprints.Inside(at.X, at.Y)) { dist[r * n + c] = 0; queue.Enqueue(r * n + c); }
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
            if (dist[i] > reach || on.Slope?.Invoke(c, r) > YardSlope) { copy[i] = (byte)CoverClass.Open; continue; }
            var (pe, pn) = on.Patch(c, r);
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
