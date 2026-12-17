using Godot;

namespace UnitSport.Interiors;

/// <summary>
/// The convention's rooms furnished like rooms (#2342, step 4): real tables with chairs round them, a counter at the kitchen's hatch, bunks a person can get into,
/// seating groups round a low table, bedrooms with a desk and a corner to sit in. Only <see cref="IsCon"/> plans come through here, so a building that is not the
/// convention's generates as it always did. Every piece a person uses stands with its back to a wall and its front to free floor (<see cref="InteriorValidator.Fixtures"/>).
/// </summary>
public static partial class InteriorGenerator
{
    /// <summary>
    /// A table's size, m: 2.4 long, 0.9 across, its top 0.78 m over the floor (its underside 0.73 m). A seated figure rests its hands on its lap, 0.33 m ahead of the hip and 0.67 m up: a tabletop's underside
    /// at 0.70 to 0.72 with the edge 0.22 m from the hip (the old table sets) put them into it.
    /// </summary>
    public const float ConTableLen = 2.4f, ConTableDep = 0.9f, ConTableH = 0.78f;

    /// <summary>A dining chair's footprint and height, m; <see cref="ChairStandoff"/> is the seat's middle from the table's edge.</summary>
    public const float ChairSize = 0.45f, ChairH = 0.92f, ChairStandoff = 0.12f + ChairSize / 2, ConSeatPitch = 0.6f;

    /// <summary>The way between two tables, and between a chair's back and a wall, m.</summary>
    private const float TableAisle = 1.2f, ChairWallAisle = 0.75f;

    /// <summary>The turns that put a piece's back to the wall <paramref name="s"/> and its front into the room.</summary>
    private static int WallTurns(Side s) => s switch { Side.Front => 0, Side.Left => 1, Side.Back => 2, _ => 3 };

    /// <summary>A point of a piece's own frame (x across, z toward its front) in the room's frame, for a piece turned <paramref name="turns"/> quarter turns.</summary>
    private static (float X, float Z) Rot(int turns, float x, float z) => (turns & 3) switch
    {
        0 => (x, z),
        1 => (z, -x),
        2 => (-x, -z),
        _ => (-z, x),
    };

    /// <summary>The rectangle a piece of size <paramref name="w"/> x <paramref name="d"/> takes at (x, z) turned <paramref name="turns"/> quarter turns.</summary>
    private static RectPlan FootRect(float x, float z, int turns, float w, float d)
    {
        float ew = turns % 2 == 0 ? w : d, ed = turns % 2 == 0 ? d : w;
        return new RectPlan(x - ew / 2, z - ed / 2, x + ew / 2, z + ed / 2);
    }

    /// <summary>A piece of one of a group: where it stands from the group's middle, in the group's own frame (its front +Z), how it is turned and its size.</summary>
    private readonly record struct GroupPart(FurnitureType Type, float X, float Z, int Turns, float W, float D, float H);

    // ---- tables and chairs -----------------------------------------------------------------------------

    /// <summary>
    /// One table of <paramref name="len"/> x <paramref name="dep"/> with its chairs, the long side along X (<paramref name="alongX"/>) or Z: a chair every 0.6 m on each long side,
    /// one at each end when <paramref name="heads"/>, every chair turned to the table and standing a hand off its edge. The rectangle all of it takes is the first of the result;
    /// the second is the pieces to put.
    /// </summary>
    private static (RectPlan Env, List<GroupPart> Parts) TableGroup(float len, float dep, bool alongX, bool heads, int perSide = -1)
    {
        var parts = new List<GroupPart> { new(FurnitureType.Table, 0, 0, alongX ? 0 : 1, len, dep, ConTableH) };
        int n = perSide >= 0 ? perSide : Math.Max(1, (int)(len / ConSeatPitch));
        float pitch = len / n, side = dep / 2 + ChairStandoff;
        // in the table's own frame: x along its length, z across; turned into the room's by the table's turn
        int t = alongX ? 0 : 1;
        void Chair(float lx, float lz, int facing) { var (x, z) = Rot(t, lx, lz); parts.Add(new(FurnitureType.ConChair, x, z, (facing + t) & 3, ChairSize, ChairSize, ChairH)); }
        for (int i = 0; i < n; i++)
        {
            float x = -len / 2 + pitch * (i + 0.5f);
            Chair(x, -side, 0);   // on the -z side, facing +z, towards the table
            Chair(x, side, 2);
        }
        float lenEnv = len;
        if (heads)
        {
            float end = len / 2 + ChairStandoff;
            Chair(-end, 0, 1);    // at the -x end, facing +x
            Chair(end, 0, 3);
            lenEnv += 2 * (ChairStandoff + ChairSize / 2);
        }
        float depEnv = dep + 2 * (ChairStandoff + ChairSize / 2);
        var env = alongX ? new RectPlan(-lenEnv / 2, -depEnv / 2, lenEnv / 2, depEnv / 2) : new RectPlan(-depEnv / 2, -lenEnv / 2, depEnv / 2, lenEnv / 2);
        return (env, parts);
    }

    /// <summary>Puts a group's parts down in the room with the group's middle at (<paramref name="cx"/>, <paramref name="cz"/>) turned <paramref name="turn"/> quarter turns.</summary>
    private static void PutGroup(InteriorLayout l, int f, RoomPlan r, IEnumerable<GroupPart> parts, float cx, float cz, int turn, List<RectPlan> placed)
    {
        foreach (var p in parts)
        {
            var (x, z) = Rot(turn, p.X, p.Z);
            // a rug that would reach a wall is left out
            if (p.Type == FurnitureType.Rug && !Free(r, FootRect(cx + x, cz + z, (p.Turns + turn) & 3, p.W, p.D), new List<RectPlan>(), new List<RectPlan>(), 0.05f)) continue;
            Put(l, f, p.Type, cx + x, cz + z, (p.Turns + turn) & 3, p.W, p.D, p.H, p.Type == FurnitureType.Rug ? new List<RectPlan>() : placed);
        }
    }

    /// <summary>Whether every part of a group fits where it would stand: inside the room, off the others and off what is kept clear.</summary>
    private static bool GroupFits(RoomPlan r, IEnumerable<GroupPart> parts, float cx, float cz, int turn, List<RectPlan> placed, List<RectPlan> blocked)
    {
        foreach (var p in parts)
        {
            if (p.Type == FurnitureType.Rug) continue;
            var (x, z) = Rot(turn, p.X, p.Z);
            if (!Free(r, FootRect(cx + x, cz + z, (p.Turns + turn) & 3, p.W, p.D), placed, blocked, 0f)) return false;
        }
        return true;
    }

    /// <summary>
    /// Tables with their chairs over the room, 1.2 m apart and 0.9 m off the walls, laid in the direction (along X or Z) and shifted by the half pitch that seats the most;
    /// each where it is free, off the lanes kept clear and leaving a way through.
    /// </summary>
    private static int BanquetTables(InteriorLayout l, int f, RoomPlan r, List<RectPlan> placed, List<RectPlan> blocked, float len, float dep, bool heads, bool commit = true)
    {
        var (env, _) = TableGroup(len, dep, true, heads);
        float mw = env.X1 - env.X0, md = env.Z1 - env.Z0;
        var best = new List<(float X, float Z, bool AlongX)>();
        foreach (bool alongX in new[] { true, false })
        {
            float ew = alongX ? mw : md, ed = alongX ? md : mw;
            float px = ew + TableAisle, pz = ed + TableAisle;
            foreach (var (sx, sz) in new[] { (0f, 0f), (px / 2, 0f), (0f, pz / 2), (px / 2, pz / 2), (-px / 2, 0f), (0f, -pz / 2) })
            {
                int nx = (int)((r.Width - 2 * ChairWallAisle - ew - Math.Abs(sx)) / px) + 1, nz = (int)((r.Depth - 2 * ChairWallAisle - ed - Math.Abs(sz)) / pz) + 1;
                if (nx < 1 || nz < 1) continue;
                float x0 = (r.X0 + r.X1) / 2 + sx / 2 - (nx - 1) * px / 2, z0 = (r.Z0 + r.Z1) / 2 + sz / 2 - (nz - 1) * pz / 2;
                var taken = new List<RectPlan>(placed);
                var spots = new List<(float, float, bool)>();
                var (e, parts) = TableGroup(len, dep, alongX, heads);
                for (int i = 0; i < nx; i++)
                    for (int k = 0; k < nz; k++)
                    {
                        float x = x0 + i * px, z = z0 + k * pz;
                        var rect = new RectPlan(x + e.X0, z + e.Z0, x + e.X1, z + e.Z1);
                        if (!Free(r, rect, taken, blocked, 0.3f) || !GroupFits(r, parts, x, z, 0, taken, blocked) || !KeepsWay(r, taken, rect)) continue;
                        taken.Add(rect);
                        spots.Add((x, z, alongX));
                    }
                if (spots.Count > best.Count) best = spots;
            }
        }
        if (!commit) return best.Count * (TableGroup(len, dep, true, heads).Parts.Count(q => q.Type == FurnitureType.ConChair));
        foreach (var (x, z, alongX) in best)
        {
            var (_, parts) = TableGroup(len, dep, alongX, heads);
            PutGroup(l, f, r, parts, x, z, 0, placed);
        }
        return best.Count;
    }

    // ---- seating groups ----------------------------------------------------------------------------------

    /// <summary>A sofa behind a low table, an armchair at each end of it, all turned to the table.</summary>
    private static readonly GroupPart[] SofaGroup =
    [
        new(FurnitureType.CoffeeTable, 0, 0, 0, 1.2f, 0.6f, 0.4f),
        new(FurnitureType.Sofa, 0, -1.2f, 0, 2.0f, 0.9f, 0.8f),
        new(FurnitureType.Armchair, -1.5f, 0, 1, 0.9f, 0.9f, 0.8f),
        new(FurnitureType.Armchair, 1.5f, 0, 3, 0.9f, 0.9f, 0.8f),
        new(FurnitureType.Rug, 0, -0.45f, 0, 3.4f, 2.6f, 0.02f),
    ];

    /// <summary>Two sofas facing across a low table, an armchair at one end.</summary>
    private static readonly GroupPart[] TwoSofaGroup =
    [
        new(FurnitureType.CoffeeTable, 0, 0, 0, 1.2f, 0.6f, 0.4f),
        new(FurnitureType.Sofa, 0, -1.2f, 0, 2.0f, 0.9f, 0.8f),
        new(FurnitureType.Sofa, 0, 1.2f, 2, 2.0f, 0.9f, 0.8f),
        new(FurnitureType.Armchair, 1.5f, 0, 3, 0.9f, 0.9f, 0.8f),
        new(FurnitureType.Rug, 0, 0, 0, 3.4f, 3.4f, 0.02f),
    ];

    /// <summary>A reading corner: two armchairs facing each other across a small table.</summary>
    private static readonly GroupPart[] Nook =
    [
        new(FurnitureType.CoffeeTable, 0, 0, 0, 0.7f, 0.7f, 0.4f),
        new(FurnitureType.Armchair, -1.0f, 0, 1, 0.9f, 0.9f, 0.8f),
        new(FurnitureType.Armchair, 1.0f, 0, 3, 0.9f, 0.9f, 0.8f),
    ];

    /// <summary>
    /// A seating group in the open floor of a room, as near <paramref name="prefX"/>, <paramref name="prefZ"/> as it fits, whole or not at all: its pieces free, the floor round it
    /// (<paramref name="margin"/> m: the way to walk) free too, off the doors' clearances, and the room still walkable. Returns whether it went in.
    /// </summary>
    private static bool Island(InteriorLayout l, int f, RoomPlan r, GroupPart[] parts, List<RectPlan> placed, List<RectPlan> blocked, float prefX, float prefZ, float margin = 0.8f)
    {
        var best = (Score: float.MaxValue, X: 0f, Z: 0f, Turn: 0);
        foreach (int turn in new[] { 0, 1 })
        {
            var env = Envelope(parts, turn);
            for (float x = r.X0 + 0.4f; x < r.X1; x += 0.25f)
                for (float z = r.Z0 + 0.4f; z < r.Z1; z += 0.25f)
                {
                    float score = (x - prefX) * (x - prefX) + (z - prefZ) * (z - prefZ);
                    if (score >= best.Score) continue;
                    var rect = new RectPlan(x + env.X0, z + env.Z0, x + env.X1, z + env.Z1);
                    if (!Free(r, rect.Grow(margin), placed, blocked, 0f) || !GroupFits(r, parts, x, z, turn, placed, blocked)) continue;
                    best = (score, x, z, turn);
                }
        }
        if (best.Score == float.MaxValue) return false;
        var chosen = Envelope(parts, best.Turn);
        if (!KeepsWay(r, placed, new RectPlan(best.X + chosen.X0, best.Z + chosen.Z0, best.X + chosen.X1, best.Z + chosen.Z1))) return false;
        PutGroup(l, f, r, parts, best.X, best.Z, best.Turn, placed);
        return true;
    }

    /// <summary>The rectangle a group's solid pieces take about its middle, when turned <paramref name="turn"/> quarter turns.</summary>
    private static RectPlan Envelope(IEnumerable<GroupPart> parts, int turn)
    {
        float x0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, z1 = float.MinValue;
        foreach (var p in parts)
        {
            if (p.Type == FurnitureType.Rug) continue;
            var (x, z) = Rot(turn, p.X, p.Z);
            var rect = FootRect(x, z, (p.Turns + turn) & 3, p.W, p.D);
            x0 = Math.Min(x0, rect.X0); z0 = Math.Min(z0, rect.Z0); x1 = Math.Max(x1, rect.X1); z1 = Math.Max(z1, rect.Z1);
        }
        return new RectPlan(x0, z0, x1, z1);
    }

    // ---- the hatch -----------------------------------------------------------------------------------------

    /// <summary>The unglazed window between a kitchen and the room it cooks for, in this room's wall.</summary>
    private static OpeningPlan? HatchOf(RoomPlan r) => r.Openings.FirstOrDefault(o => o.Kind == OpeningKind.Window && o.Open && o.Edge == null);

    /// <summary>
    /// A pass-through counter along the wall at a hatch, as wide as the hatch and a hand more, and the floor before it kept clear for <paramref name="lane"/> m (the queue, or the cook's
    /// way). Nothing else stands on it: it is placed before the room's other pieces.
    /// </summary>
    private static void ServeAtHatch(InteriorLayout l, int f, RoomPlan r, List<RectPlan> placed, List<RectPlan> blocked, float lane)
    {
        if (HatchOf(r) is not { } h) return;
        var (wx, wz) = WallPoint(r, h.Side, h.Center);
        var (ox, oz) = Dir(h.Side);
        const float depth = 0.6f, wall = WallInset + 0.02f;
        float width = h.Width + 0.4f;
        float x = wx - ox * (wall + depth / 2), z = wz - oz * (wall + depth / 2);
        int turns = WallTurns(h.Side);
        Put(l, f, FurnitureType.ServingCounter, x, z, turns, width, depth, 0.95f, placed);
        var lanes = FootRect(wx - ox * (wall + depth + lane / 2), wz - oz * (wall + depth + lane / 2), turns, width + 0.8f, lane);
        blocked.Add(UseAisle(lanes));
    }

    // ---- the rooms ---------------------------------------------------------------------------------------

    /// <summary>The kitchen: a counter at the hatch with the cook's way before it, then what a kitchen has (cook line, fridges, sink) round the walls.</summary>
    private static void ConKitchen(InteriorLayout l, int f, RoomPlan r, List<RectPlan> placed, List<RectPlan> blocked, Random rng)
    {
        ServeAtHatch(l, f, r, placed, blocked, 1.2f);
        // the ordinary kitchen's own layout (cook line, sink, fridges, counter, shelf), which TryPlace now keeps every fixture's front free for
        DiningLayout(l, f, r, placed, blocked, rng);
    }

    /// <summary>The dining hall: a counter at the hatch with floor to queue on, then rows of 2.4 m tables with chairs on both sides.</summary>
    private static void ConDining(InteriorLayout l, int f, RoomPlan r, List<RectPlan> placed, List<RectPlan> blocked, Random rng)
    {
        ServeAtHatch(l, f, r, placed, blocked, 1.4f);
        // with a chair at each end of a table or without: whichever seats more in this room
        bool heads = BanquetTables(l, f, r, placed, blocked, ConTableLen, ConTableDep, true, false) > BanquetTables(l, f, r, placed, blocked, ConTableLen, ConTableDep, false, false);
        BanquetTables(l, f, r, placed, blocked, ConTableLen, ConTableDep, heads);
        for (int i = 0; i < 2; i++) TryPlace(l, f, r, new Piece(FurnitureType.Plant, 0.5f, 0.5f, 1.4f, true), placed, blocked, rng);
    }

    /// <summary>The conference room: one long table of 2.4 m lengths end to end, a chair every 0.6 m on both sides and a head chair at each end, a board on the wall.</summary>
    private static void ConConference(InteriorLayout l, int f, RoomPlan r, List<RectPlan> placed, List<RectPlan> blocked, Random rng)
    {
        TryPlace(l, f, r, new Piece(FurnitureType.Whiteboard, 2.4f, 0.08f, 1.1f, true), placed, blocked, rng, [Side.Back, Side.Left, Side.Right, Side.Front]);
        TryPlace(l, f, r, new Piece(FurnitureType.CoffeeMachine, 0.5f, 0.45f, 1.25f, true), placed, blocked, rng, [Side.Left, Side.Right, Side.Back, Side.Front]);
        bool alongX = r.Width >= r.Depth;
        float cx = (r.X0 + r.X1) / 2, cz = (r.Z0 + r.Z1) / 2;
        float lengthAvail = (alongX ? r.Width : r.Depth) - 2 * (ChairWallAisle + ChairStandoff + ChairSize / 2);
        for (int modules = (int)(lengthAvail / ConTableLen); modules >= 1; modules--)
            foreach (float dep in new[] { 1.2f, ConTableDep })
            {
                var (env, parts) = TableGroup(modules * ConTableLen, dep, alongX, true);
                // the middle of the room, or as near it as the doors' lanes and the board leave
                foreach (var (dx, dz) in new[] { (0f, 0f), (0f, 0.5f), (0f, -0.5f), (0.5f, 0f), (-0.5f, 0f) })
                {
                    var rect = new RectPlan(cx + dx + env.X0, cz + dz + env.Z0, cx + dx + env.X1, cz + dz + env.Z1);
                    if (!Free(r, rect, placed, blocked, 0.3f) || !GroupFits(r, parts, cx + dx, cz + dz, 0, placed, blocked) || !KeepsWay(r, placed, rect)) continue;
                    PutGroup(l, f, r, parts, cx + dx, cz + dz, 0, placed);
                    for (int i = 0; i < 2; i++) TryPlace(l, f, r, new Piece(FurnitureType.Plant, 0.5f, 0.5f, 1.4f, true), placed, blocked, rng);
                    return;
                }
            }
        BanquetTables(l, f, r, placed, blocked, ConTableLen, ConTableDep, true);
    }

    /// <summary>The lobby: the con desk and, where the building is a shop, its till, a seating group in the open floor and plants.</summary>
    private static void ConLobby(InteriorLayout l, int f, RoomPlan r, List<RectPlan> placed, List<RectPlan> blocked, Random rng)
    {
        int before = l.Furniture.Count;
        foreach (float w in new[] { Math.Clamp(r.Width * 0.5f, 2.4f, 4.0f), 3.0f, 2.4f })
        {
            TryPlace(l, f, r, new Piece(FurnitureType.ConDesk, w, 0.9f, 1.1f, true), placed, blocked, rng, [Side.Back, Side.Left, Side.Right, Side.Front]);
            if (l.Furniture.Count > before) break;
        }
        // a shop's till stands in the lobby, where a person comes in: not the ballroom
        if (l.Shop != Loot.ShopType.None && f == l.Below)
            foreach (float w in new[] { 2.0f, 1.5f, 1.1f })
            {
                int n = l.Furniture.Count;
                TryPlace(l, f, r, new Piece(FurnitureType.ShopCounter, w, 0.6f, 1.0f, true), placed, blocked, rng, [Side.Left, Side.Right, Side.Back, Side.Front]);
                if (l.Furniture.Count > n) break;
            }
        for (int i = 0; i < 2; i++) TryPlace(l, f, r, new Piece(FurnitureType.Plant, 0.5f, 0.5f, 1.4f, true), placed, blocked, rng);
        // somewhere to wait: the big group, else the nook, else the same with a narrower way round, else a sofa on a wall
        float mx = (r.X0 + r.X1) / 2, mz = (r.Z0 + r.Z1) / 2;
        if (r.Area >= 45 && Island(l, f, r, SofaGroup, placed, blocked, mx, mz)) return;
        if (Island(l, f, r, Nook, placed, blocked, mx, mz) || Island(l, f, r, Nook, placed, blocked, mx, mz, 0.5f)) return;
        TryPlace(l, f, r, new Piece(FurnitureType.Sofa, 1.8f, 0.9f, 0.85f, true), placed, blocked, rng, [Side.Back, Side.Left, Side.Right, Side.Front]);
    }

    /// <summary>
    /// A fursuit lounge: standing fans and a hand dryer on the walls, benches and plants, then seating groups (a sofa, armchairs and a low table on a rug) in the open floor, so that
    /// there is somewhere to rest in a suit and room to walk round.
    /// </summary>
    private static void ConLounge(InteriorLayout l, int f, RoomPlan r, List<RectPlan> placed, List<RectPlan> blocked, Random rng)
    {
        for (int i = 0; i < 2; i++) TryPlace(l, f, r, new Piece(FurnitureType.StandingFan, 0.5f, 0.5f, 1.5f, true), placed, blocked, rng);
        int dryer = l.Furniture.Count;
        TryPlace(l, f, r, new Piece(FurnitureType.HandDryer, 0.3f, 0.2f, 0.32f, true), placed, blocked, rng, [Side.Left, Side.Right, Side.Back]);
        if (l.Furniture.Count > dryer) l.Furniture[^1].Lift = 1.05f;
        for (int i = 0; i < 2; i++) TryPlace(l, f, r, new Piece(FurnitureType.Bench, 1.6f, 0.5f, 0.45f, true), placed, blocked, rng);
        for (int i = 0; i < 2; i++) TryPlace(l, f, r, new Piece(FurnitureType.Plant, 0.5f, 0.5f, 1.4f, true), placed, blocked, rng);
        int groups = Math.Clamp((int)(r.Area / 22f), 1, 3), put = 0;
        for (int g = 0; g < groups; g++)
        {
            // the first nearest the middle, the others towards its ends
            float t = groups == 1 ? 0.5f : (g + 0.5f) / groups;
            bool alongX = r.Width >= r.Depth;
            float px = alongX ? r.X0 + r.Width * t : (r.X0 + r.X1) / 2, pz = alongX ? (r.Z0 + r.Z1) / 2 : r.Z0 + r.Depth * t;
            if (Island(l, f, r, g % 2 == 0 ? SofaGroup : TwoSofaGroup, placed, blocked, px, pz)) put++;
            else if (Island(l, f, r, Nook, placed, blocked, px, pz)) put++;
        }
        if (put == 0) TryPlace(l, f, r, new Piece(FurnitureType.Sofa, 2.0f, 0.9f, 0.8f, true), placed, blocked, rng);
    }

    /// <summary>
    /// A guest room: the bed with its head to a wall and a nightstand each side, a wardrobe, a desk with its chair, a reading corner when the room is big enough (no bookcase: its books are 3.5k vertices a piece and a hotel has a hundred bedrooms), a rug
    /// where the feet go. A room under 20 m2 has the bed, wardrobe, nightstands and desk only.
    /// </summary>
    private static void ConBedroom(InteriorLayout l, int f, RoomPlan r, List<RectPlan> placed, List<RectPlan> blocked, Random rng)
    {
        int before = l.Furniture.Count;
        TryPlace(l, f, r, new Piece(FurnitureType.Bed, 1.6f, 2.05f, 0.55f, true), placed, blocked, rng, [Side.Back, Side.Left, Side.Right, Side.Front]);
        if (l.Furniture.Count > before)
        {
            var bed = l.Furniture[^1];
            foreach (float s in new[] { -1f, 1f })
            {
                var (ox, oz) = Rot(bed.Turns, s * (bed.W / 2 + 0.05f + 0.225f), -bed.D / 2 + 0.2f);
                var rect = FootRect(bed.X + ox, bed.Z + oz, bed.Turns, 0.45f, 0.4f);
                if (Free(r, rect, placed, blocked, 0f)) Put(l, f, FurnitureType.Nightstand, bed.X + ox, bed.Z + oz, bed.Turns, 0.45f, 0.4f, 0.5f, placed);
            }
            var (rx, rz) = Rot(bed.Turns, 0, bed.D / 2 - 0.3f);
            if (Free(r, FootRect(bed.X + rx, bed.Z + rz, bed.Turns, 2.2f, 1.4f), new List<RectPlan>(), new List<RectPlan>(), 0.05f)) Put(l, f, FurnitureType.Rug, bed.X + rx, bed.Z + rz, bed.Turns, 2.2f, 1.4f, 0.02f, new List<RectPlan>());
        }
        TryPlace(l, f, r, new Piece(FurnitureType.Wardrobe, 1.4f, 0.6f, 2.0f, true), placed, blocked, rng);
        Desk(l, f, r, placed, blocked, rng);
        if (r.Area >= 30) Island(l, f, r, Nook, placed, blocked, (r.X0 + r.X1) / 2, (r.Z0 + r.Z1) / 2, 0.7f);
        TryPlace(l, f, r, new Piece(FurnitureType.Plant, 0.5f, 0.5f, 1.4f, true), placed, blocked, rng);
    }

    /// <summary>A desk on a wall with a chair at it, turned to it.</summary>
    private static void Desk(InteriorLayout l, int f, RoomPlan r, List<RectPlan> placed, List<RectPlan> blocked, Random rng)
    {
        int before = l.Furniture.Count;
        TryPlace(l, f, r, new Piece(FurnitureType.Desk, 1.2f, 0.6f, 0.75f, true), placed, blocked, rng, [Side.Left, Side.Right, Side.Back, Side.Front]);
        if (l.Furniture.Count == before) return;
        var desk = l.Furniture[^1];
        // the desk's own use strip (the last lane TryPlace kept) is where its chair goes
        var strip = blocked[^1];
        blocked.RemoveAt(blocked.Count - 1);
        var (ox, oz) = Rot(desk.Turns, 0, desk.D / 2 + ChairStandoff);
        var rect = FootRect(desk.X + ox, desk.Z + oz, desk.Turns, ChairSize, ChairSize);
        if (Free(r, rect, placed, blocked, 0f)) Put(l, f, FurnitureType.ConChair, desk.X + ox, desk.Z + oz, (desk.Turns + 2) & 3, ChairSize, ChairSize, ChairH, placed);
        blocked.Add(strip);
    }

    /// <summary>
    /// A dorm: bunks along the walls in a rhythm of one, a 0.75 m way in, two, a way in, two...: every bunk has a way in on one long side, whether the room fills or not. Two walls of bunks
    /// face each other only where 1.2 m is left between their feet. A wardrobe for every three bunks.
    /// </summary>
    private static void ConDorm(InteriorLayout l, int f, RoomPlan r, List<RectPlan> placed, List<RectPlan> blocked, Random rng)
    {
        const float bw = 0.9f, bl = 2.0f, way = 0.75f, inset = WallInset + 0.02f;
        int want = Math.Clamp((int)MathF.Round(r.Area / 7f), 2, 8), put = 0;
        bool alongX = r.Width >= r.Depth;
        // the long walls first: their bunks run across the room
        foreach (var side in alongX ? new[] { Side.Back, Side.Front, Side.Left, Side.Right } : new[] { Side.Left, Side.Right, Side.Back, Side.Front })
        {
            if (put >= want) break;
            bool along = side is Side.Front or Side.Back;
            float a0 = (along ? r.X0 : r.Z0) + inset, a1 = (along ? r.X1 : r.Z1) - inset;
            int turns = WallTurns(side);
            var (ix, iz) = (-Dir(side).X, -Dir(side).Z);
            // the rhythm: a bunk, then a way, two bunks, a way, two bunks...
            int[] rhythm = [1, 0, 2, 0, 2, 0, 2, 0, 2];
            float at = a0;
            for (int g = 0; g < rhythm.Length && put < want; g++)
            {
                if (rhythm[g] == 0) { at += way; continue; }
                for (int k = 0; k < rhythm[g] && put < want; k++)
                {
                    float c = at + bw / 2;
                    if (c + bw / 2 > a1 + 1e-3f) break;
                    var (wx, wz) = along ? (c, side == Side.Front ? r.Z0 + inset + bl / 2 : r.Z1 - inset - bl / 2) : (side == Side.Left ? r.X0 + inset + bl / 2 : r.X1 - inset - bl / 2, c);
                    var rect = FootRect(wx, wz, turns, bw, bl);
                    // 1.2 m must be left before its foot, so that two walls' bunks never meet nose to nose
                    var (fx, fz) = (ix * 1.2f, iz * 1.2f);
                    var reach = new RectPlan(Math.Min(rect.X0, rect.X0 + fx), Math.Min(rect.Z0, rect.Z0 + fz), Math.Max(rect.X1, rect.X1 + fx), Math.Max(rect.Z1, rect.Z1 + fz));
                    if (Free(r, rect, placed, blocked, 0f) && !placed.Any(q => q.Overlaps(reach)) && KeepsWay(r, placed, rect))
                    {
                        // and 0.7 m of free floor along a long side to get in by, kept free for good
                        RectPlan? inWay = null;
                        foreach (float sd in new[] { -1f, 1f })
                        {
                            var strip = along
                                ? new RectPlan(sd < 0 ? rect.X0 - InteriorValidator.BunkWayIn : rect.X1, rect.Z0, sd < 0 ? rect.X0 : rect.X1 + InteriorValidator.BunkWayIn, rect.Z1)
                                : new RectPlan(rect.X0, sd < 0 ? rect.Z0 - InteriorValidator.BunkWayIn : rect.Z1, rect.X1, sd < 0 ? rect.Z0 : rect.Z1 + InteriorValidator.BunkWayIn);
                            bool inside = strip.X0 >= r.X0 && strip.X1 <= r.X1 && strip.Z0 >= r.Z0 && strip.Z1 <= r.Z1;
                            if (inside && !placed.Any(q => q.Overlaps(strip, 0.02f)) && !blocked.Any(q => q.Overlaps(strip, 0.02f))) { inWay = strip; break; }
                        }
                        if (inWay != null)
                        {
                            Put(l, f, FurnitureType.BunkBed, wx, wz, turns, bw, bl, 1.7f, placed);
                            blocked.Add(inWay);
                            put++;
                        }
                    }
                    at += bw;
                }
            }
        }
        for (int i = 0; i < Math.Max(1, (put + 2) / 3); i++) TryPlace(l, f, r, new Piece(FurnitureType.Wardrobe, 1.2f, 0.6f, 1.9f, true), placed, blocked, rng);
        TryPlace(l, f, r, new Piece(FurnitureType.Plant, 0.5f, 0.5f, 1.4f, true), placed, blocked, rng);
    }
}
