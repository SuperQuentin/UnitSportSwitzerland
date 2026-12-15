using Godot;

namespace UnitSport.Interiors;

/// <summary>
/// The furry convention's hotel and hostel (#2342, <c>docs/notes/occasions/festival-furcon.md</c> "Insides (phase 2)"): the rooms the
/// convention needs, planned inside the real solids by the cored plan (<see cref="TryCored"/>: a stair-and-corridor core and the
/// rooms either side) from a recipe table, <see cref="ConRecipe"/>. Generated, not drawn: the recipe says which rooms, how big (the
/// public numbers of the phase 0 note: a dining room of 120 seats, a ballroom of about 250 m2, a lobby of 60 m2, a bar of 50 m2, two lounges
/// of 40 m2, a dealers' hall of 120 m2; a hostel's common room of 60 m2 and its dorms of 2 to 10 bunks), on which floor, and the treemap
/// of the cored plan sizes them to the side strips (a footprint too small scales every room down; the validator is the judge).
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
    public const int ConRules = 1;

    /// <summary>The recipe's numbers, m2 (public: the probe and the note read them).</summary>
    public static class ConSizes
    {
        public const float Lobby = 60, Dining = 150, Ballroom = 250, Bar = 50, Lounge = 40, Dealers = 120, Kitchen = 40, Office = 20, Wc = 14;
        public const float GuestRoom = 26, HostelCommon = 60, HostelKitchen = 25, Dorm = 26;
        /// <summary>The dealers' hall's stalls and rentable tables (FurconPlace.Stalls / Tables).</summary>
        public const int Stalls = 8, Tables = 8;
        /// <summary>The seats the dining hall aims for (the tables placed are what the room holds).</summary>
        public const int DiningSeats = 120;
    }

    /// <summary>Whether a building type is one of the convention's.</summary>
    public static bool IsCon(BuildingType t) => t is BuildingType.ConHotel or BuildingType.ConHostel;

    /// <summary>
    /// The rooms of a convention building floor by floor: <see cref="Program"/> is what <see cref="TryCored"/> hands its side strips, the
    /// items' weights being the rooms' target areas in m2.
    /// </summary>
    private sealed class ConRecipe
    {
        public BuildingType Type { get; private init; }

        /// <summary>The walkway of the core (m): wider than a house's, a hotel's corridor.</summary>
        public float Walk => 2.4f;

        public static ConRecipe? For(BuildingType t) => IsCon(t) ? new ConRecipe { Type = t } : null;

        public List<Item> Program(int level, int above, float sideArea, Random rng) =>
            Type == BuildingType.ConHotel ? Hotel(level, sideArea) : Hostel(level, sideArea, rng);

        private static List<Item> Hotel(int level, float sideArea)
        {
            if (level == 0)
                return
                [
                    new(RoomType.Lobby, ConSizes.Lobby), new(RoomType.ConBar, ConSizes.Bar), new(RoomType.FurLounge, ConSizes.Lounge),
                    new(RoomType.ConDining, ConSizes.Dining), new(RoomType.GastroKitchen, ConSizes.Kitchen), new(RoomType.Office, ConSizes.Office),
                    new(RoomType.WC, ConSizes.Wc), new(RoomType.DealersHall, ConSizes.Dealers), new(RoomType.Ballroom, ConSizes.Ballroom),
                ];
            // the upper floors: guest rooms, the second lounge on the first
            var p = new List<Item>();
            float left = sideArea;
            if (level == 1)
            {
                p.Add(new(RoomType.FurLounge, ConSizes.Lounge));
                left -= ConSizes.Lounge;
            }
            p.Add(new(RoomType.WC, 12));
            left -= 12;
            int rooms = Math.Clamp((int)MathF.Round(left / (ConSizes.GuestRoom * 1.6f)), 2, 22);   // the real hotel is some 100 rooms on its floors: bigger rooms and suites
            for (int i = 0; i < rooms; i++) p.Add(new(RoomType.Bedroom, ConSizes.GuestRoom));
            return p;
        }

        private static List<Item> Hostel(int level, float sideArea, Random rng)
        {
            var p = new List<Item>();
            float left = sideArea;
            if (level == 0)
            {
                p.Add(new(RoomType.FurLounge, ConSizes.HostelCommon));
                p.Add(new(RoomType.GastroKitchen, ConSizes.HostelKitchen));
                p.Add(new(RoomType.Office, 14));
                p.Add(new(RoomType.WC, 12));
                left -= ConSizes.HostelCommon + ConSizes.HostelKitchen + 14 + 12;
            }
            else
            {
                p.Add(new(RoomType.WC, 12));
                p.Add(new(RoomType.Bathroom, 12));
                left -= 24;
            }
            // dorms of 2 to 10 bunks: 5.2 m2 a bunk, so 10 to 52 m2 (the furnishing counts the bunks from the area)
            float[] sizes = [21f, 26f, 31f, 36f, 42f, 52f];
            int guard = 0;
            while (left > 12f && guard++ < 40)
            {
                float a = sizes[rng.Next(sizes.Length)];
                if (a > left) a = Math.Max(12f, left);
                p.Add(new(RoomType.Dorm, a));
                left -= a;
            }
            return p;
        }
    }

    // ---- furnishing ----------------------------------------------------------------------------------

    /// <summary>The convention's rooms are furnished by <see cref="ConFurnish"/>: the room's type, and for a lobby its not being the core.</summary>
    private static bool ConFurnish(InteriorLayout l, int f, int ri, RoomPlan r, List<RectPlan> placed, List<RectPlan> blocked, Random rng)
    {
        switch (r.Type)
        {
            case RoomType.Lobby when l.Type == BuildingType.ConHotel && ri != 0: ConLobby(l, f, r, placed, blocked, rng); return true;
            case RoomType.ConDining: ConDining(l, f, r, placed, blocked, rng); return true;
            case RoomType.Ballroom: ConBallroom(l, f, r, placed, blocked, rng); return true;
            case RoomType.ConBar: ConBar(l, f, r, placed, blocked, rng); return true;
            case RoomType.DealersHall: ConDealers(l, f, r, placed, blocked, rng); return true;
            case RoomType.FurLounge: ConLounge(l, f, r, placed, blocked, rng); return true;
            case RoomType.Dorm: ConDorm(l, f, r, placed, blocked, rng); return true;
            default: return false;
        }
    }

    /// <summary>The con desk by the door, a sofa and plants to wait on.</summary>
    private static void ConLobby(InteriorLayout l, int f, RoomPlan r, List<RectPlan> placed, List<RectPlan> blocked, Random rng)
    {
        TryPlace(l, f, r, new Piece(FurnitureType.ConDesk, Math.Clamp(r.Width * 0.5f, 2.4f, 4.0f), 0.9f, 1.1f, true), placed, blocked, rng);
        TryPlace(l, f, r, new Piece(FurnitureType.Sofa, 2.0f, 0.9f, 0.8f, true), placed, blocked, rng);
        TryPlace(l, f, r, new Piece(FurnitureType.Armchair, 0.9f, 0.9f, 0.8f, false), placed, blocked, rng);
        for (int i = 0; i < 2; i++) TryPlace(l, f, r, new Piece(FurnitureType.Plant, 0.5f, 0.5f, 1.4f, true), placed, blocked, rng);
    }

    /// <summary>
    /// The dining hall: a buffet counter on a wall and the tables across the floor, each a <see cref="FurnitureType.TableSet"/> (two long
    /// tables to a row seat six to eight), so a fondue or a raclette stands on any of them (<c>PotTables</c> reads a hall of this type
    /// like a venue's guest room).
    /// </summary>
    private static void ConDining(InteriorLayout l, int f, RoomPlan r, List<RectPlan> placed, List<RectPlan> blocked, Random rng)
    {
        TryPlace(l, f, r, new Piece(FurnitureType.Counter, Math.Clamp(r.Width * 0.3f, 2.4f, 4.0f), 0.55f, 0.95f, true), placed, blocked, rng);
        Tables(l, f, r, placed, blocked, 2.0f, 1.0f, 3.1f, 2.6f);
        for (int i = 0; i < 2; i++) TryPlace(l, f, r, new Piece(FurnitureType.Plant, 0.5f, 0.5f, 1.4f, true), placed, blocked, rng);
    }

    /// <summary>The raised main stage on the far wall with its apron kept clear, the dance floor before it, the DJ booth and speakers, benches along the sides.</summary>
    private static void ConBallroom(InteriorLayout l, int f, RoomPlan r, List<RectPlan> placed, List<RectPlan> blocked, Random rng)
    {
        float sw = Math.Clamp(r.Width * 0.5f, 6.0f, 11.0f);
        int before = l.Furniture.Count;
        foreach (float width in new[] { sw, sw * 0.7f, 4.0f })
        {
            TryPlace(l, f, r, new Piece(FurnitureType.Stage, width, 4.0f, 0.5f, true), placed, blocked, rng, [Side.Back, Side.Left, Side.Right]);
            if (l.Furniture.Count > before) break;
        }
        RectPlan? apron = null;
        if (l.Furniture.Count > before && l.Furniture[^1].Type == FurnitureType.Stage)
        {
            var st = l.Furniture[^1];
            var (fx, fz) = Facing(st.Turns);
            float across = st.Turns % 2 == 0 ? st.W : st.D, depth = st.Turns % 2 == 0 ? st.D : st.W;
            // the stage's front: a clear strip 4 m deep and a metre wider than the stage, for the contest and the show
            float cx = st.X + fx * (depth / 2 + 2.0f), cz = st.Z + fz * (depth / 2 + 2.0f);
            float hx = (fx != 0 ? 2.0f : across / 2 + 0.5f), hz = (fz != 0 ? 2.0f : across / 2 + 0.5f);
            apron = new RectPlan(cx - hx, cz - hz, cx + hx, cz + hz).Clip(r);
            blocked.Add(apron);
        }
        float fw = Math.Clamp(r.Width * 0.5f, 4.0f, 9.0f), fd = Math.Clamp(r.Depth * 0.4f, 4.0f, 7.0f);
        var floor = new RectPlan((r.X0 + r.X1 - fw) / 2, (r.Z0 + r.Z1 - fd) / 2, (r.X0 + r.X1 + fw) / 2, (r.Z0 + r.Z1 + fd) / 2);
        if (apron != null && floor.Overlaps(apron))
        {
            // moved away from the stage, towards the door
            var st = l.Furniture.Last(p => p.Floor == f && p.Type == FurnitureType.Stage);
            var (fx, fz) = Facing(st.Turns);
            float shift = 4.0f;
            floor = new RectPlan(floor.X0 + fx * shift, floor.Z0 + fz * shift, floor.X1 + fx * shift, floor.Z1 + fz * shift);
        }
        if (Free(r, floor, placed, blocked, 0f))
        {
            Put(l, f, FurnitureType.DanceFloor, (floor.X0 + floor.X1) / 2, (floor.Z0 + floor.Z1) / 2, 0, floor.X1 - floor.X0, floor.Z1 - floor.Z0, 0.02f, placed);
            blocked.Add(floor);
        }
        TryPlace(l, f, r, new Piece(FurnitureType.DjBooth, 2.4f, 1.3f, 1.3f, true), placed, blocked, rng, [Side.Left, Side.Right, Side.Front]);
        for (int i = 0; i < 2; i++) TryPlace(l, f, r, new Piece(FurnitureType.Loudspeaker, 0.5f, 0.45f, 1.3f, true), placed, blocked, rng, [Side.Back, Side.Left, Side.Right]);
        for (int i = 0; i < 6; i++) TryPlace(l, f, r, new Piece(FurnitureType.Bench, 1.6f, 0.5f, 0.45f, true), placed, blocked, rng, [Side.Left, Side.Right, Side.Front]);
        for (int i = 0; i < 3; i++) TryPlace(l, f, r, new Piece(FurnitureType.Plant, 0.5f, 0.5f, 1.4f, true), placed, blocked, rng);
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
    /// The dealers' hall: eight stalls (a <see cref="FurnitureType.ConDesk"/> each) along the walls, then tables in the middle for the
    /// players to rent (the first eight <see cref="FurnitureType.Table"/> placed). <see cref="ConPlaces"/> reads them in that order.
    /// </summary>
    private static void ConDealers(InteriorLayout l, int f, RoomPlan r, List<RectPlan> placed, List<RectPlan> blocked, Random rng)
    {
        int stalls = 0;
        foreach (var side in new[] { Side.Back, Side.Left, Side.Right, Side.Front, Side.Back, Side.Left, Side.Right, Side.Front })
        {
            if (stalls >= ConSizes.Stalls) break;
            int before = l.Furniture.Count;
            TryPlace(l, f, r, new Piece(FurnitureType.ConDesk, 2.0f, 0.9f, 0.95f, true), placed, blocked, rng, [side]);
            if (l.Furniture.Count > before) stalls++;
        }
        Tables(l, f, r, placed, blocked, 1.8f, 0.9f, 3.0f, 2.6f, FurnitureType.Table, 0.75f);
        TryPlace(l, f, r, new Piece(FurnitureType.Plant, 0.5f, 0.5f, 1.4f, true), placed, blocked, rng);
    }

    /// <summary>
    /// A fursuit lounge: sofas and benches round the walls to rest on, armchairs and a low table, two standing fans (their blades are nodes that
    /// turn), a hand dryer on the wall for a damp suit, plants and a rug.
    /// </summary>
    private static void ConLounge(InteriorLayout l, int f, RoomPlan r, List<RectPlan> placed, List<RectPlan> blocked, Random rng)
    {
        int sofas = Math.Clamp((int)(r.Area / 14f), 1, 4);
        for (int i = 0; i < sofas; i++) TryPlace(l, f, r, new Piece(FurnitureType.Sofa, 2.0f, 0.9f, 0.8f, true), placed, blocked, rng);
        for (int i = 0; i < 2; i++) TryPlace(l, f, r, new Piece(FurnitureType.Bench, 1.6f, 0.5f, 0.45f, true), placed, blocked, rng);
        for (int i = 0; i < 2; i++) TryPlace(l, f, r, new Piece(FurnitureType.StandingFan, 0.5f, 0.5f, 1.5f, true), placed, blocked, rng);
        int dryer = l.Furniture.Count;
        TryPlace(l, f, r, new Piece(FurnitureType.HandDryer, 0.3f, 0.2f, 0.32f, true), placed, blocked, rng, [Side.Left, Side.Right, Side.Back]);
        if (l.Furniture.Count > dryer) l.Furniture[^1].Lift = 1.05f;
        TryPlace(l, f, r, new Piece(FurnitureType.Rug, Math.Min(3.0f, r.Width - 1.2f), Math.Min(2.0f, r.Depth - 1.2f), 0.02f, false), placed, blocked, rng);
        for (int i = 0; i < 2; i++) TryPlace(l, f, r, new Piece(FurnitureType.Armchair, 0.9f, 0.9f, 0.8f, false), placed, blocked, rng);
        TryPlace(l, f, r, new Piece(FurnitureType.CoffeeTable, 1.0f, 0.6f, 0.4f, false), placed, blocked, rng);
        for (int i = 0; i < 2; i++) TryPlace(l, f, r, new Piece(FurnitureType.Plant, 0.5f, 0.5f, 1.4f, true), placed, blocked, rng);
    }

    /// <summary>A dorm: its bunks by area (2 to 10, 5.2 m2 a bunk) along the walls, a wardrobe.</summary>
    private static void ConDorm(InteriorLayout l, int f, RoomPlan r, List<RectPlan> placed, List<RectPlan> blocked, Random rng)
    {
        int bunks = Math.Clamp((int)MathF.Round(r.Area / 5.2f), 2, 10);   // a dorm of 2 to 10 bunks
        for (int i = 0; i < bunks; i++) TryPlace(l, f, r, new Piece(FurnitureType.BunkBed, 0.9f, 2.0f, 1.7f, true), placed, blocked, rng);
        TryPlace(l, f, r, new Piece(FurnitureType.Wardrobe, 1.2f, 0.6f, 1.9f, true), placed, blocked, rng);
    }

    /// <summary>The way a piece faces, from its quarter turns (a piece's back is -Z at 0 turns, so its front is +Z).</summary>
    private static (float X, float Z) Facing(int turns) => (MathF.Sin(turns * MathF.PI / 2), MathF.Cos(turns * MathF.PI / 2));

    /// <summary>The convention pieces at the sizes this file places them, for the model viewer.</summary>
    internal static readonly (FurnitureType Type, float W, float D, float H)[] ConPieces =
    {
        (FurnitureType.ConDesk, 3.2f, 0.9f, 1.1f), (FurnitureType.StandingFan, 0.5f, 0.5f, 1.5f),
    };
}

/// <summary>A place of the convention inside a plan, in the plan's frame: where its room or spot is, on which floor.</summary>
public readonly record struct ConSpot(string Place, int Floor, float X, float Z, float Radius = 0);

/// <summary>
/// The rooms and spots a convention building's plan holds that the programme names (<c>FurconPlace</c>): a pure reading of the stored plan, so
/// every peer and the server agree. The hotel: the lobby, dining hall, ballroom, the stage's front, the first lounge, the dealers' hall with its
/// stalls and tables, the bar; the hostel: its common room. A room the footprint could not hold has no spot.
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
                    case RoomType.Lobby when hotel && ri != 0 && ground: Once(spots, "hotel-lobby", f, cx, cz, rad); break;
                    case RoomType.ConDining when ground: Once(spots, "dining", f, cx, cz, rad); break;
                    case RoomType.Ballroom when ground:
                        Once(spots, "ballroom", f, cx, cz, rad);
                        if (l.Furniture.LastOrDefault(p => p.Floor == f && p.Type == FurnitureType.Stage && r.Holds(p.X, p.Z)) is { } stage)
                        {
                            // the stage's front, where it is watched from: 3 m out
                            float fx = MathF.Sin(stage.Turns * MathF.PI / 2), fz = MathF.Cos(stage.Turns * MathF.PI / 2);
                            float depth = stage.Turns % 2 == 0 ? stage.D : stage.W;
                            Once(spots, "stage", f, stage.X + fx * (depth / 2 + 3f), stage.Z + fz * (depth / 2 + 3f));
                        }
                        break;
                    case RoomType.ConBar when ground:
                        if (l.Furniture.FirstOrDefault(p => p.Floor == f && p.Type == FurnitureType.BarCounter && r.Holds(p.X, p.Z)) is { } bar)
                        {
                            float fx = MathF.Sin(bar.Turns * MathF.PI / 2), fz = MathF.Cos(bar.Turns * MathF.PI / 2);
                            float depth = bar.Turns % 2 == 0 ? bar.D : bar.W;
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
                            if (p.Type == FurnitureType.ConDesk && stalls < 8) spots.Add(new ConSpot("stall-" + ++stalls, f, p.X, p.Z));
                            else if (p.Type == FurnitureType.Table && tables < 8) spots.Add(new ConSpot("table-" + ++tables, f, p.X, p.Z));
                        }
                        break;
                    }
                }
            }
        }
        return spots;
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

    /// <summary>The seats of the dining hall: every seat of every table in a hall of the <see cref="RoomType.ConDining"/> type.</summary>
    public static int DiningSeats(InteriorLayout l)
    {
        int n = 0;
        foreach (var p in l.Furniture)
        {
            if (p.Floor < 0 || p.Floor >= l.Floors.Count || p.Type is not (FurnitureType.TableSet or FurnitureType.BanquetteSet or FurnitureType.HighTable)) continue;
            if (l.Floors[p.Floor].Rooms.Any(r => r.Type == RoomType.ConDining && r.Holds(p.X, p.Z))) n += ChairSeats.Of(p).Count();
        }
        return n;
    }
}
