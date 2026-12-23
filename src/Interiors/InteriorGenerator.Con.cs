using Godot;

namespace UnitSport.Interiors;

/// <summary>
/// The furry convention's hotel and hostel (#2342, <c>docs/notes/occasions/festival-furcon.md</c> "Insides (phase 2)"): the rooms the
/// convention needs, planned inside the real solids as a lodging (<see cref="TryLodging"/>, <see cref="LodgingRules"/>): which rooms, how big and how
/// wide the ways between them are is there. This file furnishes them.
/// <para>
/// Their furniture comes from the existing kit (tables with chairs, the bar and its stools, the stage and the DJ booth, sofas, benches,
/// bunks) and two new pieces, the con desk and the lounge's standing fan (<see cref="InteriorMeshBuilder"/>'s <c>ConPiece</c>). The fans'
/// blades are not in the merged mesh: <see cref="InteriorNode"/> adds them as nodes that turn. <see cref="ConPlaces"/> reads the rooms and the
/// spots a plan holds (the stage's front, the bar, the dealers' stalls and tables) for the programme to find.
/// </para>
/// </summary>
public static partial class InteriorGenerator
{
    /// <summary>Bumped when these rules change, so stored plans of the convention's buildings are planned again.</summary>
    public const int ConRules = 10;

    /// <summary>How far in from a street door a lounge is kept clear of furniture, m: people coming in spread out there.</summary>
    private const float ConWayIn = 4.5f;

    /// <summary>Whether a building type is one of the convention's.</summary>
    public static bool IsCon(BuildingType t) => t is BuildingType.ConHotel or BuildingType.ConHostel;

    // ---- furnishing ----------------------------------------------------------------------------------

    /// <summary>Furnishes one of the convention's own rooms, by its type.</summary>
    private static bool ConFurnish(InteriorLayout l, int f, RoomPlan r, List<RectPlan> placed, List<RectPlan> blocked, Random rng)
    {
        switch (r.Type)
        {
            case RoomType.Lobby: ConLobby(l, f, r, placed, blocked, rng); return true;
            case RoomType.ConDining: ConDining(l, f, r, placed, blocked, rng); return true;
            case RoomType.Ballroom: ConBallroom(l, f, r, placed, blocked, rng); return true;
            case RoomType.ConBar: ConBar(l, f, r, placed, blocked, rng); return true;
            case RoomType.DealersHall: ConDealers(l, f, r, placed, blocked, rng); return true;
            case RoomType.FurLounge: ConLounge(l, f, r, placed, blocked, rng); return true;
            case RoomType.Conference: ConConference(l, f, r, placed, blocked, rng); return true;
            case RoomType.Dorm: ConDorm(l, f, r, placed, blocked, rng); return true;
            case RoomType.Bedroom: ConBedroom(l, f, r, placed, blocked, rng); return true;
            case RoomType.GastroKitchen: ConKitchen(l, f, r, placed, blocked, rng); return true;
            default: return false;
        }
    }

    /// <summary>The raised main stage on the far wall with its apron kept clear, the dance floor before it, the DJ booth and speakers, benches along the sides.</summary>
    private static void ConBallroom(InteriorLayout l, int f, RoomPlan r, List<RectPlan> placed, List<RectPlan> blocked, Random rng)
    {
        // in a long room at an end of it, so that the floor is before the stage and not beside it
        bool wide = r.Width > r.Depth * 1.4f;
        float sw = Math.Clamp(wide ? r.Depth * 0.7f : r.Width * 0.5f, 6.0f, 11.0f);
        int before = l.Furniture.Count;
        Side[] ends = wide ? [Side.Right, Side.Left, Side.Back] : [Side.Back, Side.Left, Side.Right];
        foreach (float width in new[] { sw, sw * 0.7f, 4.0f })
        {
            TryPlace(l, f, r, new Piece(FurnitureType.Stage, width, 4.0f, 0.5f, true), placed, blocked, rng, ends, wide ? (r.Z0 + r.Z1) / 2 : float.NaN);
            if (l.Furniture.Count > before) break;
        }
        RectPlan? apron = null;
        if (l.Furniture.Count > before && l.Furniture[^1].Type == FurnitureType.Stage)
        {
            var st = l.Furniture[^1];
            var (fx, fz) = Facing(st.Turns);
            float across = st.W, depth = st.D;   // the piece's own, whichever way it faces
            // the stage's front: a clear strip 4 m deep and a metre wider than the stage, for the contest and the show
            float cx = st.X + fx * (depth / 2 + 2.0f), cz = st.Z + fz * (depth / 2 + 2.0f);
            // by the turns, not fx != 0: sin(pi) is 1e-16, and a stage on the back wall had an apron 4 m wide instead of the stage's width and a metre
            bool facesX = st.Turns % 2 != 0;
            float hx = facesX ? 2.0f : across / 2 + 0.5f, hz = facesX ? across / 2 + 0.5f : 2.0f;
            apron = new RectPlan(cx - hx, cz - hz, cx + hx, cz + hz).Clip(r);
            blocked.Add(apron);
        }
        // the DJ booth and the speakers beside the stage (on its own wall, else on the walls either side of it as near its end as they fit), before the
        // floor: the party faces one end of the room, where the lights hang, the music comes from and the contest dances (#2342, playtest of 18 Dec 2026)
        var stage = l.Furniture.LastOrDefault(p => p.Floor == f && p.Type == FurnitureType.Stage && r.Holds(p.X, p.Z));
        void Beside(Piece piece)
        {
            int count = l.Furniture.Count;
            if (stage != null)
            {
                bool facesX = stage.Turns % 2 != 0;
                var own = stage.Turns switch { 0 => Side.Front, 1 => Side.Left, 2 => Side.Back, _ => Side.Right };
                TryPlace(l, f, r, piece, placed, blocked, rng, [own], facesX ? stage.Z : stage.X);
                if (l.Furniture.Count > count) return;
                TryPlace(l, f, r, piece, placed, blocked, rng, facesX ? [Side.Back, Side.Front] : [Side.Left, Side.Right], facesX ? stage.X : stage.Z);
                if (l.Furniture.Count > count) return;
            }
            TryPlace(l, f, r, piece, placed, blocked, rng, [Side.Left, Side.Right, Side.Front]);
        }
        Beside(new Piece(FurnitureType.DjBooth, 2.4f, 1.3f, 1.3f, true));
        for (int i = 0; i < 2; i++) Beside(new Piece(FurnitureType.Loudspeaker, 0.5f, 0.45f, 1.3f, true));
        if (DanceFloorRect(r, placed, blocked, apron) is { } floor)
        {
            Put(l, f, FurnitureType.DanceFloor, (floor.X0 + floor.X1) / 2, (floor.Z0 + floor.Z1) / 2, 0, floor.X1 - floor.X0, floor.Z1 - floor.Z0, 0.02f, placed);
            blocked.Add(floor);
        }
        for (int i = 0; i < 6; i++) TryPlace(l, f, r, new Piece(FurnitureType.Bench, 1.6f, 0.5f, 0.45f, true), placed, blocked, rng, [Side.Left, Side.Right, Side.Front]);
        for (int i = 0; i < 3; i++) TryPlace(l, f, r, new Piece(FurnitureType.Plant, 0.5f, 0.5f, 1.4f, true), placed, blocked, rng);
    }

    /// <summary>
    /// A ballroom alone, furnished as in a hotel (checks and pictures without tiles): the real hotel's is 22.5 x 11.1 m and 6.7 m high with its stage at one end, facing
    /// along the room, where every hotel the checks plan from a box has it on the back wall.
    /// </summary>
    public static InteriorLayout BallroomAlone(float width, float depth, float clear)
    {
        var room = new RoomPlan { X0 = -width / 2, Z0 = -depth / 2, X1 = width / 2, Z1 = depth / 2, Type = RoomType.Ballroom, Clear = clear };
        var l = new InteriorLayout { Key = "0_0_0", Type = BuildingType.ConHotel, Width = width, Depth = depth, StoreyHeight = clear + Slab, Floors = [new FloorPlan { Rooms = [room] }] };
        ConBallroom(l, 0, room, [], [], new Random(1));
        return l;
    }

    /// <summary>The ground floor's rooms the public walks, which show the way out with exit signs.</summary>
    private static bool ConPublic(RoomType t) => t is RoomType.Lobby or RoomType.Corridor or RoomType.Ballroom or RoomType.ConDining or RoomType.ConBar
        or RoomType.DealersHall or RoomType.FurLounge or RoomType.Conference;

    /// <summary>
    /// Exit signs (the green running man of <see cref="FurnitureType.ExitSign"/>) over the way out of every public room of the ground floor: over each
    /// street door, and in a room without one over the doorway that is the fewest rooms from one, so a guest follows them to the nearest exit
    /// (playtest of 18 Dec 2026, note 7: "you should put exit signs"). A doorway that leads only deeper in has none. Placed last, over the doorways,
    /// so they take no floor and nothing else moves.
    /// </summary>
    private static void ConExitSigns(InteriorLayout l)
    {
        int f = l.Below;
        if (f < 0 || f >= l.Floors.Count) return;
        var rooms = l.Floors[f].Rooms;
        var hops = Enumerable.Repeat(int.MaxValue, rooms.Count).ToArray();
        var queue = new Queue<int>();
        for (int i = 0; i < rooms.Count; i++)
            if (rooms[i].Openings.Any(o => o.Kind == OpeningKind.Entry)) { hops[i] = 0; queue.Enqueue(i); }
        while (queue.Count > 0)
        {
            int i = queue.Dequeue();
            foreach (var o in rooms[i].Openings)
                if (o.Kind is OpeningKind.Door or OpeningKind.Arch && o.Other >= 0 && o.Other < rooms.Count && hops[o.Other] == int.MaxValue)
                {
                    hops[o.Other] = hops[i] + 1;
                    queue.Enqueue(o.Other);
                }
        }
        var unused = new List<RectPlan>();
        for (int i = 0; i < rooms.Count; i++)
        {
            var r = rooms[i];
            if (!ConPublic(r.Type) || hops[i] == int.MaxValue) continue;
            var ways = hops[i] == 0
                ? r.Openings.Where(o => o.Kind == OpeningKind.Entry)
                : r.Openings.Where(o => o.Kind is OpeningKind.Door or OpeningKind.Arch && o.Other >= 0 && o.Other < rooms.Count && hops[o.Other] == hops[i] - 1).OrderByDescending(o => o.Width).Take(1);
            foreach (var o in ways)
            {
                if (o.Edge != null) continue;
                // just over the doorway, under the ceiling (a hotel's ground floor leaves 0.23 m over a 2.3 m door: the sign fills it)
                float lift = Math.Min(o.Top + 0.08f, l.ClearOf(r) - ExitSignH - 0.01f);
                if (lift < o.Top - 0.01f) continue;
                lift = Math.Max(lift, o.Top);
                var (wx, wz) = WallPoint(r, o.Side, o.Center);
                var (dx, dz) = Dir(o.Side);
                float inset = WallInset + 0.05f;
                int turns = o.Side switch { Side.Front => 0, Side.Left => 1, Side.Back => 2, _ => 3 };
                Put(l, f, FurnitureType.ExitSign, wx - dx * inset, wz - dz * inset, turns, ExitSignW, ExitSignD, ExitSignH, unused, lift);
            }
        }
    }

    /// <summary>An exit sign's size, m (the cinema's).</summary>
    public const float ExitSignW = 0.45f, ExitSignD = 0.08f, ExitSignH = 0.22f;

    /// <summary>The ring kept along a ballroom's walls round its dance floor, m: a bench (0.5) and a way past it (0.7).</summary>
    public const float DanceRing = 1.2f;

    /// <summary>How far the dance floor keeps off a piece standing in the room (the booth, a speaker, the stage), m.</summary>
    private const float DanceOffPiece = 0.6f;

    /// <summary>
    /// The dance floor: the biggest rectangle in the room less <see cref="DanceRing"/> along its walls that keeps off every piece already placed (by
    /// <see cref="DanceOffPiece"/>) and every way kept clear (the doors' clearances) but the stage's apron: on a party night the floor before the
    /// stage is where people dance, and the contest's dancer has it all the same (it is paint on the floor). Its edges are tried at the room's and the
    /// obstacles' edges, every combination (a dozen obstacles: some ten thousand rectangles, once per plan). Null when none is 4 x 4 m.
    /// </summary>
    private static RectPlan? DanceFloorRect(RoomPlan r, List<RectPlan> placed, List<RectPlan> blocked, RectPlan? apron)
    {
        var bound = new RectPlan(r.X0 + DanceRing, r.Z0 + DanceRing, r.X1 - DanceRing, r.Z1 - DanceRing);
        var off = placed.Select(p => p.Grow(DanceOffPiece)).Concat(blocked.Where(b => b != apron)).Where(o => o.Overlaps(bound)).ToList();
        var xs0 = off.Select(o => o.X1).Append(bound.X0).Where(x => x >= bound.X0 && x < bound.X1).Distinct().ToList();
        var xs1 = off.Select(o => o.X0).Append(bound.X1).Where(x => x <= bound.X1 && x > bound.X0).Distinct().ToList();
        var zs0 = off.Select(o => o.Z1).Append(bound.Z0).Where(z => z >= bound.Z0 && z < bound.Z1).Distinct().ToList();
        var zs1 = off.Select(o => o.Z0).Append(bound.Z1).Where(z => z <= bound.Z1 && z > bound.Z0).Distinct().ToList();
        RectPlan? best = null;
        float bestArea = 0;
        foreach (float x0 in xs0)
            foreach (float x1 in xs1)
            {
                if (x1 - x0 < 4.0f) continue;
                foreach (float z0 in zs0)
                    foreach (float z1 in zs1)
                    {
                        if (z1 - z0 < 4.0f || (x1 - x0) * (z1 - z0) <= bestArea) continue;
                        var c = new RectPlan(x0, z0, x1, z1);
                        if (off.Any(o => o.Overlaps(c))) continue;
                        best = c;
                        bestArea = (x1 - x0) * (z1 - z0);
                    }
            }
        return best != null && Free(r, best, placed, blocked.Where(b => b != apron).ToList(), 0f) ? best : null;
    }

    /// <summary>The bar's counter with its stools (and the bartender the venue pieces bring), high tables for standing.</summary>
    private static void ConBar(InteriorLayout l, int f, RoomPlan r, List<RectPlan> placed, List<RectPlan> blocked, Random rng)
    {
        int before = l.Furniture.Count;
        foreach (float len in new[] { Math.Clamp(r.Width * 0.6f, 4.0f, 9.0f), 3.0f, 2.4f })
        {
            TryPlace(l, f, r, new Piece(FurnitureType.BarCounter, len, 2.2f, 2.2f, true), placed, blocked, rng, [Side.Back, Side.Left, Side.Right]);
            if (l.Furniture.Count > before) break;
        }
        if (l.Furniture.Count > before) Stools(l, f, r, l.Furniture[^1], placed, blocked);
        Tables(l, f, r, placed, blocked, 1.4f, 1.4f, 2.4f, 2.4f, FurnitureType.HighTable, 1.05f);
        TryPlace(l, f, r, new Piece(FurnitureType.Plant, 0.5f, 0.5f, 1.4f, true), placed, blocked, rng);
    }

    /// <summary>
    /// The dealers' hall (<see cref="LodgeDen"/>): the dealers' desks (a <see cref="FurnitureType.ConDesk"/> each) then the players' tables (a
    /// <see cref="FurnitureType.Table"/> each), every one with its seller's room behind it and people's before it. <see cref="ConPlaces"/> reads them in that order.
    /// </summary>
    private static void ConDealers(InteriorLayout l, int f, RoomPlan r, List<RectPlan> placed, List<RectPlan> blocked, Random rng)
    {
        // the hall from its corridor: a along that wall, b away from it
        var near = r.Openings.First(o => o.Kind == OpeningKind.Door).Side;
        bool alongX = AlongX(near);
        float a0 = alongX ? r.X0 : r.Z0, len = alongX ? r.Width : r.Depth, depth = alongX ? r.Depth : r.Width;
        var (inX, inZ) = Dir(Opposite(near));
        var doors = r.Openings.Where(o => o.Kind is OpeningKind.Door or OpeningKind.Entry && (o.Side == near || o.Side == Opposite(near)))
            .Select(o => new LodgeDen.Door(o.Center - a0, o.Width, o.Side != near)).ToList();
        int n = 0;
        foreach (var p in LodgeDen.Lay(len, depth, doors))
        {
            var (wx, wz) = WallPoint(r, near, a0 + p.A);
            var (fx, fz) = p.Out ? (inX, inZ) : (-inX, -inZ);
            int turns = fz > 0.5f ? 0 : fx > 0.5f ? 1 : fz < -0.5f ? 2 : 3;
            bool dealer = n++ < LodgeDen.Dealers;
            Put(l, f, dealer ? FurnitureType.ConDesk : FurnitureType.Table, wx + inX * p.B, wz + inZ * p.B, turns, LodgeDen.Desk, LodgeDen.DeskDepth, dealer ? 0.95f : 0.75f, placed);
        }
    }

    /// <summary>The way a piece faces, from its quarter turns (a piece's back is -Z at 0 turns, so its front is +Z).</summary>
    private static (float X, float Z) Facing(int turns) => (MathF.Sin(turns * MathF.PI / 2), MathF.Cos(turns * MathF.PI / 2));

    /// <summary>The convention pieces at the sizes this file places them, for the model viewer.</summary>
    private static readonly Piece[] ConPieces =
    {
        new(FurnitureType.ConDesk, 3.2f, 0.9f, 1.1f, true), new(FurnitureType.StandingFan, 0.5f, 0.5f, 1.5f, true),
        new(FurnitureType.ConChair, ChairSize, ChairSize, ChairH, false), new(FurnitureType.ServingCounter, 3.4f, 0.6f, 0.95f, true),
    };
}

/// <summary>A place of the convention inside a plan, in the plan's frame: where its room or spot is, on which floor.</summary>
public readonly record struct ConSpot(string Place, int Floor, float X, float Z, float Radius = 0);

/// <summary>
/// The rooms and spots a convention building's plan holds that the programme names (<c>FurconPlace</c>): a pure reading of the stored plan, so
/// every peer and the server agree. The hotel: the lobby, dining hall, ballroom, the stage's front, the first lounge, the dealers' hall with its
/// stalls and tables, the bar, the conference room; the hostel: its common room, its canteen and its conference room. A room the footprint could not hold has no spot.
/// </summary>
public static class ConPlaces
{
    public static List<ConSpot> Of(InteriorLayout l)
    {
        var spots = new List<ConSpot>();
        if (!InteriorGenerator.IsCon(l.Type)) return spots;
        bool hotel = l.Type == BuildingType.ConHotel;
        for (int f = 0; f < l.Floors.Count; f++)
        {
            var rooms = l.Floors[f].Rooms;
            for (int ri = 0; ri < rooms.Count; ri++)
            {
                var r = rooms[ri];
                float cx = (r.X0 + r.X1) / 2, cz = (r.Z0 + r.Z1) / 2;
                float rad = MathF.Sqrt(r.Width * r.Width + r.Depth * r.Depth) / 2;   // a room place reaches its walls
                bool ground = f == l.Below;
                switch (r.Type)
                {
                    case RoomType.Lobby when hotel && ground: Once(spots, "hotel-lobby", f, cx, cz, rad); break;
                    case RoomType.ConDining when ground: Once(spots, hotel ? "dining" : "hostel-canteen", f, cx, cz, rad); break;
                    case RoomType.Conference when ground: Once(spots, hotel ? "conference" : "hostel-conference", f, cx, cz, rad); break;
                    case RoomType.Ballroom when ground:
                        Once(spots, "ballroom", f, cx, cz, rad);
                        if (l.Furniture.LastOrDefault(p => p.Floor == f && p.Type == FurnitureType.Stage && r.Holds(p.X, p.Z)) is { } stage)
                        {
                            // the stage's front, where it is watched from: 3 m out
                            float fx = MathF.Sin(stage.Turns * MathF.PI / 2), fz = MathF.Cos(stage.Turns * MathF.PI / 2);
                            float depth = stage.D;
                            Once(spots, "stage", f, stage.X + fx * (depth / 2 + 3f), stage.Z + fz * (depth / 2 + 3f));
                        }
                        break;
                    case RoomType.ConBar when ground:
                        if (l.Furniture.FirstOrDefault(p => p.Floor == f && p.Type == FurnitureType.BarCounter && r.Holds(p.X, p.Z)) is { } bar)
                        {
                            float fx = MathF.Sin(bar.Turns * MathF.PI / 2), fz = MathF.Cos(bar.Turns * MathF.PI / 2);
                            float depth = bar.D;   // the piece's own, whichever way it faces
                            Once(spots, "bar", f, bar.X + fx * (depth / 2 + 1.0f), bar.Z + fz * (depth / 2 + 1.0f));
                        }
                        else Once(spots, "bar", f, cx, cz, rad);
                        break;
                    case RoomType.FurLounge when ground: Once(spots, hotel ? "lounge-hotel" : "hostel-common", f, cx, cz, rad); break;
                    case RoomType.DealersHall when ground:
                    {
                        Once(spots, "dealers-hall", f, cx, cz, rad);
                        int stalls = 0, tables = 0;
                        foreach (var p in l.Furniture)
                        {
                            if (p.Floor != f || !r.Holds(p.X, p.Z)) continue;
                            if (p.Type == FurnitureType.ConDesk && stalls < LodgeDen.Dealers) spots.Add(new ConSpot("stall-" + ++stalls, f, p.X, p.Z));
                            else if (p.Type == FurnitureType.Table && tables < LodgeDen.Tables) spots.Add(new ConSpot("table-" + ++tables, f, p.X, p.Z));
                        }
                        break;
                    }
                }
            }
        }
        return spots;
    }

    /// <summary>How far before a desk of the den its customer stands, m.</summary>
    private const float CustomerAt = 0.8f;

    /// <summary>Where a visitor stands to a spot: before a stall or a table of the den, on the aisle and never in the seller's strip behind it; any other spot itself.</summary>
    public static ConSpot FrontOf(InteriorLayout l, ConSpot s)
    {
        if (l.Furniture.FirstOrDefault(p => p.Floor == s.Floor && p.Type is FurnitureType.ConDesk or FurnitureType.Table && p.X == s.X && p.Z == s.Z) is not { } desk) return s;
        float a = desk.Turns * MathF.PI / 2, d = desk.D / 2 + CustomerAt;
        return s with { X = s.X + MathF.Sin(a) * d, Z = s.Z + MathF.Cos(a) * d };
    }

    private static void Once(List<ConSpot> spots, string place, int floor, float x, float z, float radius = 0)
    {
        if (spots.TrueForAll(s => s.Place != place)) spots.Add(new ConSpot(place, floor, x, z, radius));
    }

    /// <summary>
    /// The ballroom's main stage with its ballroom (#2342, phase 4): the stage's frame (<see cref="UnitSport.Occasions.Festivals.Furcon.StageGeo"/>), the floor
    /// and the room's rectangle. Null for a plan without one (the hostel, a footprint that could not hold it). A pure reading of the stored plan.
    /// </summary>
    public static (UnitSport.Occasions.Festivals.Furcon.StageGeo Geo, int Floor, RoomPlan Room)? StageOf(InteriorLayout l)
    {
        if (!InteriorGenerator.IsCon(l.Type)) return null;
        for (int f = 0; f < l.Floors.Count; f++)
            foreach (var r in l.Floors[f].Rooms)
            {
                if (r.Type != RoomType.Ballroom) continue;
                var stage = l.Furniture.LastOrDefault(p => p.Floor == f && p.Type == FurnitureType.Stage && r.Holds(p.X, p.Z));
                if (stage == null) continue;
                return (UnitSport.Occasions.Festivals.Furcon.StageGeo.Of(stage.X, stage.Z, stage.W, stage.D, stage.Turns, stage.Lift + stage.H), f, r);
            }
        return null;
    }

    /// <summary>The standing fans of a plan (floor, x, z), for the lounge's cooling and the blades.</summary>
    public static IEnumerable<FurniturePlan> Fans(InteriorLayout l) => l.Furniture.Where(p => p.Type == FurnitureType.StandingFan);

    /// <summary>The ballroom's dance floor, or null when its plan has none.</summary>
    public static FurniturePlan? DanceFloorOf(InteriorLayout l) =>
        l.Furniture.FirstOrDefault(p => p.Type == FurnitureType.DanceFloor && p.Floor >= 0 && p.Floor < l.Floors.Count
            && l.Floors[p.Floor].Rooms.Any(r => r.Type == RoomType.Ballroom && r.Holds(p.X, p.Z)));

    /// <summary>The ballroom's DJ booth, or null.</summary>
    public static FurniturePlan? BoothOf(InteriorLayout l) =>
        l.Furniture.FirstOrDefault(p => p.Type == FurnitureType.DjBooth && p.Floor >= 0 && p.Floor < l.Floors.Count
            && l.Floors[p.Floor].Rooms.Any(r => r.Type == RoomType.Ballroom && r.Holds(p.X, p.Z)));

    /// <summary>Where one stands to talk to the DJ: a metre before the booth's middle.</summary>
    public static (int Floor, float X, float Z)? BoothFront(InteriorLayout l) =>
        BoothOf(l) is { } p ? (p.Floor, p.X + MathF.Sin(p.Turns * MathF.PI / 2) * (p.D / 2 + 1f), p.Z + MathF.Cos(p.Turns * MathF.PI / 2) * (p.D / 2 + 1f)) : null;

    /// <summary>The seats of the dining hall: every seat of every table in a hall of the <see cref="RoomType.ConDining"/> type.</summary>
    public static int DiningSeats(InteriorLayout l)
    {
        int n = 0;
        foreach (var p in l.Furniture)
        {
            if (p.Floor < 0 || p.Floor >= l.Floors.Count || p.Type is not (FurnitureType.TableSet or FurnitureType.BanquetteSet or FurnitureType.HighTable or FurnitureType.ConChair)) continue;
            if (l.Floors[p.Floor].Rooms.Any(r => r.Type == RoomType.ConDining && r.Holds(p.X, p.Z))) n += ChairSeats.Of(p).Count();
        }
        return n;
    }
}
