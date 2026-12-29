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
/// What is walked or driven on stays paved: the ground before a door and a strip along its facade (<see cref="DoorFeet"/>),
/// and a car park's or paved area's ground within <see cref="AccessM"/> of a road (its entrance, a ramp). Ground under a
/// road, a kerb or a sidewalk is never a bank. A bank is decided per paved patch (4-connected, bounded by roads, kerbs and
/// unpaved ground): one mostly steep and walked to by nothing is grass whole; in any other a clear bank of at least
/// <see cref="ClearBankPoints"/> is grass; then a paved point left alone in the grass goes with it (away from doors).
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

    /// <summary>A paved point alone in a bank's grass stays paved this near a door (m) (#3166).</summary>
    public const float LoneDoorM = 2f;

    /// <summary>A bank inside a paved patch that stays paved turns to grass from this many lattice points together (#3166).</summary>
    public const int ClearBankPoints = 12;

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
        var result = Remap(cover, SettlementMap.For(buildings, id), () => buildings is null ? null : new FootprintGrid(buildings), id, grid) ?? cover;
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
    public static byte[]? Remap(byte[] cover, SettlementMap map, FootprintGrid? footprints, TileId id, ChunkGrid? grid = null) =>
        Remap(cover, map, () => footprints, id, grid);

    /// <summary>As above, the footprints built only if a village's yards need them (a town's banks do not, #3166).</summary>
    private static byte[]? Remap(byte[] cover, SettlementMap map, Func<FootprintGrid?> footprints, TileId id, ChunkGrid? grid)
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
    /// paving before them, a strip along their facade (<see cref="DoorFeet"/>). The cover itself where nothing changes (or on another country's street look).
    /// </summary>
    public static byte[]? OnLeaf(byte[]? cover, BuildingTile? buildings, CubeKey leaf, TileId id, float[] vertices, int side,
        float[]? walked = null, IReadOnlyList<DoorFoot>? doors = null, Func<float, float, bool>? underRoad = null)
    {
        if (cover is null || cover.Length != side * side || !AnyPaved(cover)
            || buildings != null && RulesProfile.Of(buildings.Profile).Street != StreetLook.Swiss) return cover;
        const float shift = (float)Leaves.LeafStandIn.Offset;
        if (walked != null && walked.Length != vertices.Length) walked = null;
        if (MainRule) { walked = null; doors = null; underRoad = null; }
        Vector3 V(int c, int r) => At(vertices, c, r);
        Vector3 At(float[] v, int c, int r) { int k = (r * side + c) * 3; return new Vector3(v[k], v[k + 1], v[k + 2]); }
        float step = V(0, side / 2).DistanceTo(V(side - 1, side / 2)) / (side - 1);
        if (!float.IsFinite(step) || step <= 0) step = 1.2f;
        int patch = Math.Max(1, (int)MathF.Round(PatchM / step));
        long i0 = (long)leaf.X * (side - 1), j0 = (long)leaf.Y * (side - 1);
        return Remap(cover, SettlementMap.For(buildings, id), () => buildings is null ? null : new FootprintGrid(buildings),
            new Lattice(side, step, (c, r) => { var v = V(c, r); return new Vector2(v.X + shift, v.Z + shift); }, LeafSlope,
                (c, r) => ((int)((i0 + c) / patch), (int)((j0 + r) / patch)), walked is null ? null : Road, doors is { Count: > 0 } ? () => new DoorFeet(AllDoors ? doors : OnThisLeaf(doors)) : null,
                underRoad is null ? null : (c, r) => { int k = (r * side + c) * 3; return underRoad(vertices[k], vertices[k + 2]); })) ?? cover;

        // the doors whose feet can reach the leaf (#3454): a tile's buildings hold the doors of far more ground than a leaf. A
        // foot reaches FootM from its door, a strip between two doors GapM along the wall, so a door further than both off
        // the leaf's lattice (its rim, in plan) changes nothing on it
        IReadOnlyList<DoorFoot> OnThisLeaf(IReadOnlyList<DoorFoot> all)
        {
            float x0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, z1 = float.MinValue;
            for (int t = 0; t < side; t++)
                foreach (var (c, r) in (ReadOnlySpan<(int, int)>)[(t, 0), (t, side - 1), (0, t), (side - 1, t)])
                {
                    var v = V(c, r);
                    if (!float.IsFinite(v.X) || !float.IsFinite(v.Z)) continue;
                    x0 = MathF.Min(x0, v.X + shift); x1 = MathF.Max(x1, v.X + shift);
                    z0 = MathF.Min(z0, v.Z + shift); z1 = MathF.Max(z1, v.Z + shift);
                }
            const float reach = DoorFeet.GapM + 2 * PavingGrade.FootM + LoneDoorM + 1f;
            var near = new List<DoorFoot>();
            foreach (var d in all)
                if (d.At.X >= x0 - reach && d.At.X <= x1 + reach && d.At.Y >= z0 - reach && d.At.Y <= z1 + reach) near.Add(d);
            return near;
        }

        // a road's (or a pad's) ground: where the blend moved the bare ground
        bool Road(int c, int r) { int k = (r * side + c) * 3 + 1; return MathF.Abs(walked![k] - vertices[k]) > 0.01f; }

        // the walked ground's slope only where it is not the bare ground's: beside a road or a pad
        float LeafSlope(int c, int r)
        {
            int xa = ((r * side) + Math.Max(c - 1, 0)) * 3, xb = ((r * side) + Math.Min(c + 1, side - 1)) * 3;
            int za = (Math.Max(r - 1, 0) * side + c) * 3, zb = (Math.Min(r + 1, side - 1) * side + c) * 3;
            float bare = SlopeOf(vertices, xa, xb, za, zb);
            if (walked is null || walked[xa + 1] == vertices[xa + 1] && walked[xb + 1] == vertices[xb + 1]
                && walked[za + 1] == vertices[za + 1] && walked[zb + 1] == vertices[zb + 1]) return bare;
            return MathF.Max(bare, SlopeOf(walked, xa, xb, za, zb));
        }

        static float SlopeOf(float[] v, int xa, int xb, int za, int zb)
        {
            float xx = v[xb] - v[xa], xy = v[xb + 1] - v[xa + 1], xz = v[xb + 2] - v[xa + 2];
            float zx = v[zb] - v[za], zy = v[zb + 1] - v[za + 1], zz = v[zb + 2] - v[za + 2];
            float slope = MathF.Sqrt(xy * xy / (xx * xx + xz * xz) + zy * zy / (zx * zx + zz * zz));
            return float.IsFinite(slope) ? slope : 0f;   // beside a hole in the data
        }
    }

    /// <summary>
    /// The points a cover raster lies on: how many a side and how far apart (m), and by column and row a point's place in the
    /// tile's frame, its ground's slope (null: none is steep), the yard patch it is in, and whether it is a road's (null: none known).
    /// </summary>
    private readonly record struct Lattice(int Side, float Step, Func<int, int, Vector2> At, Func<int, int, float>? Slope, Func<int, int, (int, int)> Patch,
        Func<int, int, bool>? Road = null, Func<DoorFeet>? Doors = null, Func<int, int, bool>? Under = null);

    /// <summary>
    /// The rule before #3166, for <c>--bankcovercheck</c>'s cost line only: the bare slope, town paving alone, each steep point
    /// on its own. The check runs it and this one in turn on the same leaves.
    /// </summary>
    internal static bool MainRule;

    /// <summary>For <c>--bankcovercheck</c> only: every door of the tile's buildings, not those that can reach the leaf, to show
    /// the cover the same point for point (#3454).</summary>
    internal static bool AllDoors;
    private static byte[]? Remap(byte[] cover, SettlementMap map, Func<FootprintGrid?> footprintsOf, Lattice on)
    {
        int n = on.Side;
        if (cover.Length != n * n) return null;
        float step = on.Step;
        byte paving = (byte)CoverClass.TownPaving;
        bool any = false;
        var village = new bool[cover.Length];
        // a town's paved ground on a bank (a village's yards are judged below, against their gentler limit), decided per
        // patch (#3166): see Patches
        var bank = new List<int>();
        float[]? slopes = on.Slope is null ? null : new float[cover.Length];
        var isBank = new bool[cover.Length];
        bool[]? open = slopes is null ? null : new bool[cover.Length];
        bool anySteep = false;
        DoorFeet? feet = null;
        bool[]? nearRoad = null;
        sbyte[]? kept = null;
        for (int r = 0; r < n; r++)
            for (int c = 0; c < n; c++)
            {
                int i = r * n + c;
                if (!IsPaved(cover[i])) continue;
                var at = on.At(c, r);
                if (cover[i] != paving || !IsVillage(map.At(at.X, at.Y)))
                {
                    if (slopes is null || MainRule && cover[i] != paving) continue;
                    // under a road, a kerb or a sidewalk: never seen as a bank, and grass there bleeds green into the kerb
                    if (on.Under?.Invoke(c, r) == true) continue;
                    slopes[i] = on.Slope!(c, r);
                    open![i] = true;
                    if (slopes[i] > BankSlope)
                    {
                        anySteep = true;
                        if (MainRule) { bank.Add(i); isBank[i] = true; }
                    }
                    continue;
                }
                village[i] = true;
                any = true;
            }
        if (anySteep && !MainRule) Patches();

        // A paved patch (4-connected, bounded by roads, kerbs and unpaved ground) is grass as a whole when most of it is bank
        // and nothing on it is walked or driven to (a door's foot, a way in, a car park's bays): its border is the kerb, the
        // road's edge or the wall round it, not a line along the slope. Any other patch stays paved but for a clear bank in it:
        // its steep points opened by one step (a fringe one point wide, a ragged edge go), at least ClearBankPoints together.
        void Patches()
        {
            var patchOf = new int[cover.Length];
            var state = new byte[cover.Length];   // 1 steep and free, 2 still so one step in, 3 the bank grown back, 5 its edge
            var pts = new List<int>();
            var stack = new Stack<int>();
            int id = 0;
            for (int i0 = 0; i0 < cover.Length; i0++)
            {
                // only patches with a slope: a flood starts at a steep point (most paving is flat and never visited)
                if (!open![i0] || patchOf[i0] != 0 || slopes![i0] <= BankSlope) continue;
                id++;
                pts.Clear();
                int steep = 0;
                bool bays = false;
                patchOf[i0] = id;
                stack.Push(i0);
                while (stack.Count > 0)
                {
                    int i = stack.Pop(), r = i / n, c = i % n;
                    pts.Add(i);
                    if (slopes![i] > BankSlope) steep++;
                    if (cover[i] is (byte)CoverClass.ParkingPublic or (byte)CoverClass.ParkingPrivate) bays = true;
                    if (c > 0) Visit(i - 1);
                    if (c < n - 1) Visit(i + 1);
                    if (r > 0) Visit(i - n);
                    if (r < n - 1) Visit(i + n);
                }
                if (steep == 0) continue;
                // a small patch between paved ground would be a green speck: it turns only beside a lawn
                bool whole = steep * 2 > pts.Count && !bays && (pts.Count >= ClearBankPoints || Lawn());
                if (whole)
                    foreach (int i in pts)
                        if (Kept(i)) { whole = false; break; }
                if (whole)
                {
                    foreach (int i in pts) { isBank[i] = true; bank.Add(i); }
                    continue;
                }
                if (steep < ClearBankPoints) continue;
                // the clear bank: steep and free, then one step in (a neighbour in the patch not so, and it goes), then one
                // step back out over ground nearly as steep
                foreach (int i in pts) if (slopes![i] > BankSlope && !Kept(i)) state[i] = 1;
                foreach (int i in pts)
                {
                    if (state[i] != 1) continue;
                    int r = i / n, c = i % n;
                    int held = (Holds(c > 0 ? i - 1 : -1) ? 1 : 0) + (Holds(c < n - 1 ? i + 1 : -1) ? 1 : 0)
                        + (Holds(r > 0 ? i - n : -1) ? 1 : 0) + (Holds(r < n - 1 ? i + n : -1) ? 1 : 0);
                    if (held >= 3) state[i] = 2;
                }
                foreach (int i in pts)
                {
                    if (state[i] != 2) continue;
                    int r = i / n, c = i % n;
                    if (c > 0) Grow(i - 1, 1);
                    if (c < n - 1) Grow(i + 1, 1);
                    if (r > 0) Grow(i - n, 1);
                    if (r < n - 1) Grow(i + n, 1);
                }
                // and its edge: one step more over paving nearly as steep, once (not grown on over a gentle forecourt)
                foreach (int i in pts)
                {
                    if (state[i] is not (2 or 3)) continue;
                    int r = i / n, c = i % n;
                    if (c > 0) Grow(i - 1, 0);
                    if (c < n - 1) Grow(i + 1, 0);
                    if (r > 0) Grow(i - n, 0);
                    if (r < n - 1) Grow(i + n, 0);
                }
                // each piece of it big enough is grass
                foreach (int i0b in pts)
                {
                    if (state[i0b] is not (2 or 3 or 5)) continue;
                    int start = bank.Count;
                    state[i0b] = 4;
                    stack.Push(i0b);
                    while (stack.Count > 0)
                    {
                        int i = stack.Pop(), r = i / n, c = i % n;
                        bank.Add(i);
                        if (c > 0) Join(i - 1);
                        if (c < n - 1) Join(i + 1);
                        if (r > 0) Join(i - n);
                        if (r < n - 1) Join(i + n);
                    }
                    if (bank.Count - start < ClearBankPoints) bank.RemoveRange(start, bank.Count - start);
                    else for (int k = start; k < bank.Count; k++) isBank[bank[k]] = true;
                }
                foreach (int i in pts) state[i] = 0;
            }

            bool Lawn()
            {
                foreach (int i in pts)
                {
                    int r = i / n, c = i % n;
                    if (c > 0 && Unpaved(i - 1, c - 1, r) || c < n - 1 && Unpaved(i + 1, c + 1, r)
                        || r > 0 && Unpaved(i - n, c, r - 1) || r < n - 1 && Unpaved(i + n, c, r + 1)) return true;
                }
                return false;
            }
            void Visit(int o)
            {
                if (!open![o] || patchOf[o] != 0) return;
                patchOf[o] = id;
                stack.Push(o);
            }
            bool Unpaved(int o, int c, int r) => !IsPaved(cover[o]) && on.Under?.Invoke(c, r) != true;
            bool Holds(int o) => o < 0 || patchOf[o] != id || state[o] != 0;
            void Grow(int o, byte from)
            {
                if (patchOf[o] == id && state[o] == from && slopes![o] > BankEdge * BankSlope && !Kept(o)) state[o] = from == 1 ? (byte)3 : (byte)5;
            }
            void Join(int o)
            {
                if (patchOf[o] != id || state[o] is not (2 or 3 or 5)) return;
                state[o] = 4;
                stack.Push(o);
            }
        }

        // then a paved point left alone in the bank's grass (grass on two opposite sides or on three) goes with it, never
        // within LoneDoorM of a door nor at a way in
        if (bank.Count > 0 && !MainRule)
        {
            int banked1 = bank.Count;
            var lone = new List<int>();
            var isLone = new bool[cover.Length];
            for (int b = 0; b < banked1; b++)
            {
                int i = bank[b], r = i / n, c = i % n;
                if (c > 0) Lone(i - 1);
                if (c < n - 1) Lone(i + 1);
                if (r > 0) Lone(i - n);
                if (r < n - 1) Lone(i + n);
            }
            foreach (int i in lone) { isBank[i] = true; bank.Add(i); }

            void Lone(int o)
            {
                if (isBank[o] || !open![o] || isLone[o]) return;
                int r = o / n, c = o % n;
                bool w = c > 0 && isBank[o - 1], e = c < n - 1 && isBank[o + 1], s = r > 0 && isBank[o - n], nn = r < n - 1 && isBank[o + n];
                int grass = (w ? 1 : 0) + (e ? 1 : 0) + (s ? 1 : 0) + (nn ? 1 : 0);
                if (grass < 3 && !(w && e) && !(s && nn)) return;
                if (on.Doors != null && (feet ??= on.Doors()).Near(on.At(c, r), LoneDoorM)) return;
                if (WayIn(o)) return;
                lone.Add(o);
                isLone[o] = true;
            }
        }

        // whether a paved point may become a bank's grass: not at a building's foot, and a car park's not at its way in
        // the ground within AccessM of a road, by a 4-neighbour distance pass from the road's points (built on first need)
        bool[] NearRoad()
        {
            int reachRoad = (int)MathF.Ceiling(AccessM / step);
            var d = new byte[cover.Length];
            Array.Fill(d, byte.MaxValue);
            var q = new Queue<int>();
            for (int r = 0; r < n; r++)
                for (int c = 0; c < n; c++)
                    if (on.Road!(c, r)) { d[r * n + c] = 0; q.Enqueue(r * n + c); }
            while (q.Count > 0)
            {
                int i = q.Dequeue(), k = d[i] + 1;
                if (k > reachRoad) continue;
                int r = i / n, c = i % n;
                if (c > 0 && d[i - 1] > k) { d[i - 1] = (byte)k; q.Enqueue(i - 1); }
                if (c < n - 1 && d[i + 1] > k) { d[i + 1] = (byte)k; q.Enqueue(i + 1); }
                if (r > 0 && d[i - n] > k) { d[i - n] = (byte)k; q.Enqueue(i - n); }
                if (r < n - 1 && d[i + n] > k) { d[i + n] = (byte)k; q.Enqueue(i + n); }
            }
            var near = new bool[cover.Length];
            for (int i = 0; i < near.Length; i++) near[i] = d[i] <= reachRoad;
            return near;
        }

        // kept paved however steep: a door's foot (its steps), and a car park's or paved area's way in
        bool Kept(int i)
        {
            kept ??= new sbyte[cover.Length];
            if (kept[i] != 0) return kept[i] > 0;
            int r = i / n, c = i % n;
            bool k = on.Doors != null && (feet ??= on.Doors()).Contains(on.At(c, r)) || WayIn(i);
            kept[i] = (sbyte)(k ? 1 : -1);
            return k;
        }
        bool WayIn(int i) => cover[i] != paving && on.Road != null && (nearRoad ??= NearRoad())[i];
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
        var footprints = footprintsOf();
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
