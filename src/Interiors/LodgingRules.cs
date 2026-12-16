// Plain C#, no Godot: linked into the unit tests (docs/notes/occasions/festival-furcon.md, "Insides").

namespace UnitSport.Interiors;

/// <summary>What a room of a lodging is for; <c>InteriorGenerator.Lodging</c> gives each its <c>RoomType</c>.</summary>
public enum LodgeUse
{
    Corridor, Passage, Stair, Lobby, Dining, Kitchen, Ballroom, Den, Bar, Lounge, Conference, Washroom, Showers, Office, Storage, Bedroom, Dorm,
}

/// <summary>A wall of a room, in the plan frame: the same order as <c>Side</c> (front is -Z, right is +X).</summary>
public enum LodgeWall { Front, Right, Back, Left }

/// <summary>A rectangle of the plan frame, m.</summary>
public readonly record struct LodgeRect(float X0, float Z0, float X1, float Z1)
{
    public float W => X1 - X0;
    public float D => Z1 - Z0;
    public float Area => W * D;
    public bool Overlaps(LodgeRect o, float eps = 0.01f) => X0 < o.X1 - eps && o.X0 < X1 - eps && Z0 < o.Z1 - eps && o.Z0 < Z1 - eps;
    public bool Holds(float x, float z) => x > X0 && x < X1 && z > Z0 && z < Z1;
}

/// <summary>A room; <see cref="Span"/> storeys tall.</summary>
public readonly record struct LodgeRoom(LodgeUse Use, LodgeRect R, int Span = 1);

/// <summary>A way between two rooms of a floor, in <see cref="Wall"/> of room <see cref="A"/>; an <see cref="Arch"/> has no leaf, a <see cref="Hatch"/> is an open counter window.</summary>
public readonly record struct LodgeDoor(int A, int B, LodgeWall Wall, float Center, float Width, bool Arch = false, bool Hatch = false);

/// <summary>A street door: where it stands on the facade, which way it faces, how wide it is.</summary>
public readonly record struct LodgeStreetDoor(int Slot, float X, float Z, float OutX, float OutZ, float Width);

/// <summary>A street door's doorway into a ground-floor room.</summary>
public readonly record struct LodgeEntry(int Slot, int Room, LodgeWall Wall, float Center, float Width);

/// <summary>
/// A stair round a half landing, the same on every floor: the flights run from <see cref="Foot"/> to <see cref="Turn"/> along X or Z, the half
/// landing from there to <see cref="End"/>; up lane A, back down the other way on lane B.
/// </summary>
public readonly record struct LodgeStair(LodgeRect Well, bool AlongX, float Foot, float Turn, float End, float A0, float A1, float B0, float B1);

public sealed class LodgeFloor
{
    public readonly List<LodgeRoom> Rooms = [];
    public readonly List<LodgeDoor> Doors = [];
}

public sealed class LodgePlan
{
    public readonly List<LodgeFloor> Floors = [];
    public readonly List<LodgeStair> Stairs = [];
    public readonly List<LodgeEntry> Entries = [];
    /// <summary>The ground-floor rooms the footprint was too small for.</summary>
    public readonly List<LodgeUse> Dropped = [];
    /// <summary>The wings used (bridged and filtered), for the windows: a wall against one of them is no facade.</summary>
    public List<LodgeRect> Wings = [];
    /// <summary>How good the layout is, lower better (the planner keeps the best of the ones it tries).</summary>
    public float Cost;
}

/// <summary>
/// The layout of a lodging, a hotel or a hostel (#2342): every wing is a corridor along its long axis with one row of rooms on each side (one
/// side only where a second row would be a closet), every bedroom has one door and it opens on that corridor, and the wings' corridors meet through
/// cross passages on every floor. The widths are for two people in fursuits passing: <see cref="Public"/> is two of about 0.8 m and 0.2 m between.
/// The ground floor holds the public rooms; what does not fit is dropped in <see cref="DropOrder"/>, never the lobby, the dining room, the washrooms or a stair.
/// Pure: rectangles in, rooms and doors out, the same for the same seed.
/// </summary>
public static class LodgingRules
{
    /// <summary>Clear widths, m: a corridor or passage, a public door or a stair flight, an arch between corridors, a private room's door.</summary>
    public const float Corridor = 2.4f, Public = 1.8f, Arch = 2.0f, Private = 1.0f;
    /// <summary>A stair: a flight's and a landing's least size (1.8 m and what the handrails take: 3 cm in a flight, 6 on the top landing), the well between the flights, the highest riser, a tread.</summary>
    public const float Flight = 1.9f, StairEye = 0.15f, RiserMax = 0.18f, Tread = 0.28f;
    /// <summary>The finish of a wall: a room's clear size is its rectangle less this on each side (<c>InteriorGenerator.WallInset</c>).</summary>
    public const float Finish = 0.06f;
    /// <summary>
    /// The least side of a room someone sleeps or sits in, m: a bed 2.05 m long, 1.8 m for two to pass at its foot, a wardrobe 0.6 m deep. It is the
    /// least depth of a row of rooms (a wing without room for two such rows has one) and the least width of a room along its corridor.
    /// </summary>
    public const float MinRoom = 4.5f, MinRow = MinRoom;
    /// <summary>The narrowest wing used, and the least width of an office or a kitchen.</summary>
    public const float MinWing = Corridor + MinRow, MinService = 3.2f;
    /// <summary>What a bedroom is made for, and the least and most of a dorm, m2: fewer, larger rooms rather than many small ones.</summary>
    public const float BedroomArea = 32, DormLeast = 32, DormMost = 50;

    /// <summary>The ground floor's public rooms' target areas, m2.</summary>
    public const float LobbyArea = 60, DiningArea = 150, CanteenArea = 90, KitchenArea = 32, BallroomArea = 250, BarArea = 56, LoungeArea = 54,
        CommonArea = 70, ConferenceArea = 60, OfficeArea = 20;

    /// <summary>What a footprint too small gives up, first to last.</summary>
    public static readonly LodgeUse[] DropOrder = [LodgeUse.Conference, LodgeUse.Bar, LodgeUse.Lounge, LodgeUse.Den, LodgeUse.Ballroom];

    /// <summary>How many people the ground floor's washrooms are for.</summary>
    public static int People(bool hostel) => hostel ? 60 : 120;

    public static bool Circulation(LodgeUse u) => u is LodgeUse.Corridor or LodgeUse.Passage or LodgeUse.Lobby or LodgeUse.Stair;

    /// <summary>The rooms anyone walks into: their doors are <see cref="Public"/> wide, and a street door may open into one.</summary>
    public static bool IsPublic(LodgeUse u) => u is LodgeUse.Lobby or LodgeUse.Dining or LodgeUse.Ballroom or LodgeUse.Den or LodgeUse.Bar
        or LodgeUse.Lounge or LodgeUse.Conference or LodgeUse.Corridor or LodgeUse.Passage;

    // ---- the frame --------------------------------------------------------------------------------------

    /// <summary>A wing in its own terms: <c>a</c> runs along its long axis, <c>c</c> across, both the plan's own coordinates.</summary>
    private sealed class Wing
    {
        public LodgeRect R;
        public bool X;              // the long axis is X
        public float A0, A1, C0, C1, K0, K1;
        public int Side;            // 0: rooms both sides; -1, +1: the corridor runs along that edge of the wing
        public float Wide => C1 - C0;
        public float Mid => (K0 + K1) / 2;
        public LodgeRect Rect(float a0, float a1, float c0, float c1) => X ? new(a0, c0, a1, c1) : new(c0, a0, c1, a1);
        /// <summary>The wall toward lower or higher <c>c</c>; toward lower or higher <c>a</c>.</summary>
        public LodgeWall Across(int s) => X ? (s < 0 ? LodgeWall.Front : LodgeWall.Back) : s < 0 ? LodgeWall.Left : LodgeWall.Right;
        public LodgeWall Along(int s) => X ? (s < 0 ? LodgeWall.Left : LodgeWall.Right) : s < 0 ? LodgeWall.Front : LodgeWall.Back;
    }

    private sealed class Row { public Wing W = null!; public int S; public float C0, C1; public float Depth => C1 - C0; }

    /// <summary>A stretch of a row taken by something: a room, a passage, a stair.</summary>
    private readonly record struct Cut(Row Row, float A0, float A1, LodgeUse Use);

    private readonly record struct Zone(Wing W, float A0, float A1, LodgeUse Use, int End, int Span);

    private readonly record struct Link(Wing A, Wing B, LodgeWall Wall, float Line, float At);

    private static LodgeWall Opposite(LodgeWall w) => (LodgeWall)(((int)w + 2) % 4);

    private static (float X, float Z) Dir(LodgeWall w) => w switch { LodgeWall.Front => (0, -1), LodgeWall.Right => (1, 0), LodgeWall.Back => (0, 1), _ => (-1, 0) };

    private static (float Line, float Lo, float Hi) Edge(LodgeRect r, LodgeWall w) => w switch
    {
        LodgeWall.Front => (r.Z0, r.X0, r.X1), LodgeWall.Back => (r.Z1, r.X0, r.X1), LodgeWall.Left => (r.X0, r.Z0, r.Z1), _ => (r.X1, r.Z0, r.Z1),
    };

    private static (float X, float Z) On(LodgeWall w, float line, float at) => w is LodgeWall.Front or LodgeWall.Back ? (at, line) : (line, at);

    /// <summary>Where two rectangles stand against each other: the wall of <paramref name="a"/>, and the stretch.</summary>
    private static (LodgeWall Wall, float Line, float Lo, float Hi)? Shared(LodgeRect a, LodgeRect b)
    {
        foreach (var w in Enum.GetValues<LodgeWall>())
        {
            var (la, a0, a1) = Edge(a, w);
            var (lb, b0, b1) = Edge(b, Opposite(w));
            float lo = Math.Max(a0, b0), hi = Math.Min(a1, b1);
            if (Math.Abs(la - lb) < 0.05f && hi - lo > 0.1f) return (w, la, lo, hi);
        }
        return null;
    }

    /// <summary>The wings worth planning: the thin ones left out, and one that stops up to 1.5 m short of its neighbour run up to it.</summary>
    internal static List<LodgeRect> Usable(IEnumerable<LodgeRect> wings)
    {
        var list = wings.Where(w => Math.Min(w.W, w.D) >= MinWing - 0.01f).ToList();
        for (int i = 0; i < list.Count; i++)
            for (int j = 0; j < list.Count; j++)
            {
                if (i == j || list[j].Area > list[i].Area || Shared(list[i], list[j]) != null) continue;
                var (a, b) = (list[i], list[j]);
                float oz = Math.Min(a.Z1, b.Z1) - Math.Max(a.Z0, b.Z0), ox = Math.Min(a.X1, b.X1) - Math.Max(a.X0, b.X0);
                var g = b;
                if (oz >= Corridor && b.X0 - a.X1 is > 0 and <= 1.5f) g = b with { X0 = a.X1 };
                else if (oz >= Corridor && a.X0 - b.X1 is > 0 and <= 1.5f) g = b with { X1 = a.X0 };
                else if (ox >= Corridor && b.Z0 - a.Z1 is > 0 and <= 1.5f) g = b with { Z0 = a.Z1 };
                else if (ox >= Corridor && a.Z0 - b.Z1 is > 0 and <= 1.5f) g = b with { Z1 = a.Z0 };
                if (g != b && !list.Where((_, k) => k != j).Any(o => o.Overlaps(g))) list[j] = g;
            }
        return list;
    }

    // ---- the plan ----------------------------------------------------------------------------------------

    /// <summary>
    /// The best layout of a hotel or a hostel in <paramref name="wings"/> (rectangles that do not overlap), its main door the first of
    /// <paramref name="doors"/>; null when not even the rooms never dropped fit.
    /// </summary>
    public static LodgePlan? Build(bool hostel, IReadOnlyList<LodgeRect> wings, IReadOnlyList<LodgeStreetDoor> doors, int floors, float storey, int seed)
    {
        var rects = Usable(wings);
        if (rects.Count == 0 || doors.Count == 0 || floors < 1) return null;
        if (Facade(rects, doors[0], float.MaxValue) is not { } main) return null;

        // the wings the main door's one reaches, wing after wing
        var reached = new List<int> { main.Wing };
        var joins = new List<(int A, int B)>();
        for (int k = 0; k < reached.Count; k++)
            foreach (int j in Enumerable.Range(0, rects.Count).Where(j => !reached.Contains(j))
                         .Where(j => Shared(rects[reached[k]], rects[j]) is { } s && s.Hi - s.Lo >= Corridor + 0.2f).ToList())
            {
                joins.Add((reached[k], j));
                reached.Add(j);
            }

        // a wing with one row of rooms has its corridor along either edge: every choice is tried, and every place for the big room
        var single = reached.Where(i => Math.Min(rects[i].W, rects[i].D) < 2 * MinRow + Corridor - 0.01f).ToList();
        LodgePlan? best = null;
        for (int mask = 0; mask < 1 << Math.Min(single.Count, 6); mask++)
            for (int big = -1; big < reached.Count * 2; big++)
            {
                var all = new Dictionary<int, Wing>();
                foreach (int i in reached)
                {
                    int bit = single.IndexOf(i);
                    all[i] = WingOf(rects[i], bit < 0 ? 0 : (mask >> bit & 1) == 0 ? -1 : 1);
                }
                var plan = new Layout(hostel, all, reached, joins, main, big, doors, floors, storey, seed).Plan();
                if (plan != null && (best == null || plan.Cost < best.Cost - 1e-3f)) best = plan;
            }
        return best;
    }

    private static Wing WingOf(LodgeRect r, int side)
    {
        bool x = r.W >= r.D;
        var w = new Wing { R = r, X = x, Side = side, A0 = x ? r.X0 : r.Z0, A1 = x ? r.X1 : r.Z1, C0 = x ? r.Z0 : r.X0, C1 = x ? r.Z1 : r.X1 };
        w.K0 = side switch { 0 => (w.C0 + w.C1 - Corridor) / 2, < 0 => w.C0, _ => w.C1 - Corridor };
        w.K1 = w.K0 + Corridor;
        return w;
    }

    /// <summary>The wing's wall a street door belongs to: the nearest one facing its way that is a facade there.</summary>
    private static (int Wing, LodgeWall Wall, float At, float Off)? Facade(IReadOnlyList<LodgeRect> wings, LodgeStreetDoor d, float reach)
    {
        (int, LodgeWall, float, float)? best = null;
        float least = float.MaxValue;
        float half = Math.Min(Public, d.Width) / 2 + 0.2f;
        for (int i = 0; i < wings.Count; i++)
            foreach (var w in Enum.GetValues<LodgeWall>())
            {
                var (dx, dz) = Dir(w);
                float facing = dx * d.OutX + dz * d.OutZ;
                if (facing < 0.4f) continue;
                var (line, lo, hi) = Edge(wings[i], w);
                bool alongX = w is LodgeWall.Front or LodgeWall.Back;
                float at = Math.Clamp(alongX ? d.X : d.Z, lo + half, hi - half), off = Math.Abs((alongX ? d.Z : d.X) - line) + Math.Abs((alongX ? d.X : d.Z) - at);
                var (px, pz) = On(w, line, at);
                if (off > reach || wings.Any(o => o.Holds(px + dx * 0.3f, pz + dz * 0.3f))) continue;
                float cost = off + (1 - facing) * 2;
                if (cost < least) { least = cost; best = (i, w, at, off); }
            }
        return best;
    }

    /// <summary>One layout being tried: which edge each narrow wing's corridor is on, and where the big room (a ballroom, a canteen) is.</summary>
    private sealed class Layout(bool hostel, Dictionary<int, Wing> wings, List<int> order, List<(int A, int B)> joins,
        (int Wing, LodgeWall Wall, float At, float Off) main, int big, IReadOnlyList<LodgeStreetDoor> doors, int floors, float storey, int seed)
    {
        private readonly LodgePlan _p = new();
        private readonly List<Row> _rows = [];
        private readonly List<Zone> _zones = [];
        private readonly List<Cut> _cuts = [];      // the ground floor's passages, lobby and public rooms
        private readonly List<Cut> _upper = [];     // the passages above, where the ground floor has the lobby
        private readonly List<Cut> _stairs = [];
        private readonly List<Link> _links = [];
        private (float X, float Z) _door;

        private float Run => MathF.Ceiling(storey / 2 / RiserMax - 1e-3f) * Tread;

        public LodgePlan? Plan()
        {
            foreach (int i in order)
            {
                var w = wings[i];
                if (w.K0 - w.C0 > 0.5f) _rows.Add(new Row { W = w, S = -1, C0 = w.C0, C1 = w.K0 });
                if (w.C1 - w.K1 > 0.5f) _rows.Add(new Row { W = w, S = 1, C0 = w.K1, C1 = w.C1 });
            }
            if (!Lobby() || !Links() || !BigRoom() || !Stairs() || !PublicRooms()) return null;
            for (int f = 0; f < floors; f++)
                if (!Floor(f)) return null;
            _p.Cost += 0.3f * _p.Floors.Sum(fl => fl.Rooms.Count(r => r.Use == LodgeUse.Storage)) / floors;
            Entries();
            _p.Wings = order.Select(i => wings[i].R).ToList();
            return _p;
        }

        // ---- the fixed parts -----------------------------------------------------------------------------

        /// <summary>The lobby behind the main door: the whole end of the wing, or a room of the row the door is in.</summary>
        private bool Lobby()
        {
            var w = wings[main.Wing];
            float area = hostel ? LobbyArea * 0.75f : LobbyArea;
            var (line, _, _) = Edge(w.R, main.Wall);
            _door = On(main.Wall, line, main.At);
            for (int e = -1; e <= 1; e += 2)
                if (main.Wall == w.Along(e))
                {
                    float len = Math.Clamp(area / w.Wide, 5.5f, 10f);
                    if (w.A1 - w.A0 < len + 8f) return false;
                    _zones.Add(e < 0 ? new Zone(w, w.A0, w.A0 + len, LodgeUse.Lobby, -1, 1) : new Zone(w, w.A1 - len, w.A1, LodgeUse.Lobby, 1, 1));
                    return true;
                }
            if (_rows.FirstOrDefault(r => r.W == w && main.Wall == w.Across(r.S)) is not { } row) return false;   // the door would open into the corridor's side
            float l = Math.Clamp(area / row.Depth, 5.5f, 14f);
            if (w.A1 - w.A0 < l) return false;
            float a0 = Math.Clamp(main.At - l / 2, w.A0, w.A1 - l);
            // no closet left beside it
            if (a0 - w.A0 < MinRoom) a0 = main.At + 1.1f <= w.A0 + l ? w.A0 : w.A0 + MinRoom;
            else if (w.A1 - a0 - l < MinRoom) a0 = main.At - 1.1f >= w.A1 - l ? w.A1 - l : w.A1 - l - MinRoom;
            if (a0 < w.A0 - 0.01f || a0 + l > w.A1 + 0.01f) return false;
            _cuts.Add(new Cut(row, a0, a0 + l, LodgeUse.Lobby));
            return true;
        }

        /// <summary>Where the wings' corridors meet: an end of a corridor, or a passage through a row of rooms, or the lobby.</summary>
        private bool Links()
        {
            foreach (var (ia, ib) in joins)
            {
                var (a, b) = (wings[ia], wings[ib]);
                var sh = Shared(a.R, b.R)!.Value;
                float lo = sh.Lo + Corridor / 2, hi = sh.Hi - Corridor / 2;
                var ends = new[] { (W: a, Wall: sh.Wall), (W: b, Wall: Opposite(sh.Wall)) };
                foreach (var (w, wall) in ends)
                    if (EndOf(w, wall) is int e && !_zones.Any(z => z.W == w && z.End == e))
                    {
                        if (w.Mid >= lo - 0.01f && w.Mid <= hi + 0.01f) { lo = hi = w.Mid; continue; }
                        // the corridor ends beside the next wing, not in it: a passage across the wing's end takes it there
                        var (a0, a1) = e < 0 ? (w.A0, w.A0 + Corridor) : (w.A1 - Corridor, w.A1);
                        if (_cuts.Any(c => c.Row.W == w && c.A0 < a1 && c.A1 > a0) || w.A1 - w.A0 < 3 * Corridor) return false;
                        _zones.Add(new Zone(w, a0, a1, LodgeUse.Passage, e, floors));
                        _p.Cost += 1.5f;
                    }
                if (lo > hi + 0.01f) return false;
                float at = float.NaN, least = float.MaxValue;
                for (int k = 0; k <= (int)((hi - lo) / 0.1f) + 1; k++)
                {
                    float p = Math.Min(hi, lo + k * 0.1f), cost = 0;
                    foreach (var (w, wall) in ends) cost += PassageCost(w, wall, p);
                    if (cost < least - 1e-4f) { least = cost; at = p; }
                }
                if (least >= 1000) return false;
                _links.Add(new Link(a, b, sh.Wall, sh.Line, at));
                _p.Cost += least;
                foreach (var (w, wall) in ends)
                {
                    if (RowAt(w, wall) is not { } row) continue;
                    var cut = new Cut(row, at - Corridor / 2, at + Corridor / 2, LodgeUse.Passage);
                    if (Into(w, row, at)) _upper.Add(cut);
                    else _cuts.Add(cut);
                }
            }
            return true;
        }

        private static int? EndOf(Wing w, LodgeWall wall) => wall == w.Along(-1) ? -1 : wall == w.Along(1) ? 1 : null;

        private Row? RowAt(Wing w, LodgeWall wall) => _rows.FirstOrDefault(r => r.W == w && wall == w.Across(r.S));

        /// <summary>Whether a link at <paramref name="p"/> opens straight into the lobby.</summary>
        private bool Into(Wing w, Row row, float p) =>
            _zones.Any(z => z.W == w && z.Use == LodgeUse.Lobby && p - Corridor / 2 >= z.A0 - 0.01f && p + Corridor / 2 <= z.A1 + 0.01f)
            || _cuts.Any(c => c.Row == row && c.Use == LodgeUse.Lobby && p - Corridor / 2 >= c.A0 - 0.01f && p + Corridor / 2 <= c.A1 + 0.01f);

        private float PassageCost(Wing w, LodgeWall wall, float p)
        {
            if (RowAt(w, wall) is not { } row)   // straight into the corridor's side or its end: not astride the lobby's wall
                return EndOf(w, wall) == null && _zones.Any(z => z.W == w && (Math.Abs(p - z.A0) < 1.2f || Math.Abs(p - z.A1) < 1.2f)) ? 1000 : 0;
            if (Into(w, row, p)) return 0;
            float lo = p - Corridor / 2, hi = p + Corridor / 2, left = lo - w.A0, right = w.A1 - hi;
            if (left < -0.01f || right < -0.01f) return 1000;
            foreach (var (z0, z1) in _zones.Where(z => z.W == w).Select(z => (z.A0, z.A1)).Concat(_cuts.Where(c => c.Row == row).Select(c => (c.A0, c.A1))))
            {
                if (z0 < hi - 0.01f && lo < z1 - 0.01f) return 1000;
                if (z1 <= lo + 0.01f) left = Math.Min(left, lo - z1); else right = Math.Min(right, z0 - hi);
            }
            float Waste(float x) => x < 0.05f ? 0 : x < MinRoom ? 1 + x : 0;
            return Waste(left) + Waste(right) + 0.02f * Math.Min(left, right);
        }

        /// <summary>The room across a whole end of a wing: the hotel's ballroom, two storeys high, or the hostel's canteen.</summary>
        private bool BigRoom()
        {
            if (big < 0)
            {
                if (!hostel) { _p.Dropped.Add(LodgeUse.Ballroom); _p.Cost += 40; }
                else _p.Cost += 4;
                return true;
            }
            var w = wings[order[big / 2]];
            int e = big % 2 == 0 ? -1 : 1;
            var use = hostel ? LodgeUse.Dining : LodgeUse.Ballroom;
            float target = hostel ? CanteenArea : BallroomArea, len = w.A1 - w.A0, room = Math.Max(hostel ? 7f : 8.5f, target / w.Wide);
            room = Math.Min(room, len * 0.45f);
            if (w.Wide < (hostel ? 7f : 9f) || room < (hostel ? 6f : 8f) || w.Wide * room < target * 0.5f) return false;
            if (_zones.Any(z => z.W == w && z.End == e)) return false;
            var (a0, a1) = e < 0 ? (w.A0, w.A0 + room) : (w.A1 - room, w.A1);
            // nothing already planned in it or cramped beside it, and no corridor ending there
            if (_links.Any(k => k.A == w && k.Wall == w.Along(e) || k.B == w && Opposite(k.Wall) == w.Along(e)
                                || (k.A == w || k.B == w) && EndOf(w, k.Wall) == null && k.At > a0 - Corridor / 2 && k.At < a1 + Corridor / 2)) return false;
            if (_cuts.Concat(_upper).Any(c => c.Row.W == w && c.A0 < a1 && c.A1 > a0)) return false;
            if (w.A1 - w.A0 - room - _zones.Where(z => z.W == w).Sum(z => z.A1 - z.A0) < 6f) return false;
            _zones.Add(new Zone(w, a0, a1, use, e, !hostel && floors >= 3 ? 2 : 1));
            float aspect = Math.Max(w.Wide / room, room / w.Wide);
            _p.Cost += 15 * Math.Max(0, 1 - w.Wide * room / target) + Math.Max(0, aspect - 1.8f) + 0.02f * Far(w, (a0 + a1) / 2, w.Mid);
            return true;
        }

        private float Far(Wing w, float a, float c)
        {
            var (x, z) = w.X ? (a, c) : (c, a);
            return MathF.Sqrt((x - _door.X) * (x - _door.X) + (z - _door.Z) * (z - _door.Z));
        }

        // ---- free stretches ----------------------------------------------------------------------------------

        private readonly record struct Gap(Row Row, float A0, float A1, bool PassageBefore, bool PassageAfter)
        {
            public float Len => A1 - A0;
        }

        /// <summary>What of the rows is free on a floor.</summary>
        private List<Gap> Free(int f)
        {
            var gaps = new List<Gap>();
            foreach (var row in _rows)
            {
                var taken = Taken(row, f).OrderBy(t => t.A0).ToList();
                float at = row.W.A0;
                bool before = false;
                foreach (var t in taken)
                {
                    if (t.A0 - at > 0.01f) gaps.Add(new Gap(row, at, t.A0, before, t.Passage));
                    at = Math.Max(at, t.A1);
                    before = t.Passage;
                }
                if (row.W.A1 - at > 0.01f) gaps.Add(new Gap(row, at, row.W.A1, before, false));
            }
            return gaps;
        }

        private IEnumerable<(float A0, float A1, bool Passage)> Taken(Row row, int f)
        {
            foreach (var z in _zones) if (z.W == row.W && f < z.Span) yield return (z.A0, z.A1, false);
            foreach (var s in _stairs) if (s.Row == row) yield return (s.A0, s.A1, false);
            foreach (var c in f == 0 ? _cuts : _cuts.Where(c => c.Use == LodgeUse.Passage).Concat(_upper))
                if (c.Row == row) yield return (c.A0, c.A1, c.Use == LodgeUse.Passage);
        }

        /// <summary>What a room of <paramref name="len"/> in a gap leaves: nothing, or a room's worth, or a passage grows over it; else it is waste.</summary>
        private static bool Leaves(Gap g, float len, bool atStart)
        {
            float rest = g.Len - len;
            return rest < 0.02f || rest >= MinRoom || (atStart ? g.PassageAfter : g.PassageBefore);
        }

        // ---- stairs ------------------------------------------------------------------------------------------

        /// <summary>A stair in every long wing, and one at least: the same place on every floor.</summary>
        private bool Stairs()
        {
            if (floors < 2) return true;
            var longOnes = order.Select(i => wings[i]).Where(w => w.A1 - w.A0 >= 24f).ToList();
            var tries = longOnes.Count > 0 ? longOnes : order.Select(i => wings[i]).OrderByDescending(w => w.A1 - w.A0).ToList();
            int placed = 0;
            foreach (var w in tries)
            {
                if (longOnes.Count == 0 && placed > 0) break;
                if (Stair(w)) placed++;
            }
            return placed > 0;
        }

        private bool Stair(Wing w)
        {
            const float lanes = 2 * Flight + StairEye + 2 * Finish;
            (Gap G, float A0, float A1, bool Along)? best = null;
            float least = float.MaxValue;
            var above = Enumerable.Range(0, floors).Select(Free).ToList();
            foreach (var g in above[0].Where(g => g.Row.W == w))
            {
                // the flights square to the corridor in a deep row, else along it
                bool along = g.Row.Depth < 2 * Flight + Run + 2 * Finish;
                if (along && g.Row.Depth < lanes) continue;
                float need = along ? LodgingRules.Public + 0.4f + Run + Flight + 2 * Finish : lanes;
                if (g.Len < need - 0.005f) continue;
                foreach (bool start in new[] { true, false })
                {
                    float len = g.Len - need < 1.0f ? g.Len : need;   // a sliver widens the stair
                    float a0 = start ? g.A0 : g.A1 - len, a1 = a0 + len;
                    if (!above.TrueForAll(fl => fl.Any(q => q.Row == g.Row && q.A0 <= a0 + 0.01f && q.A1 >= a1 - 0.01f))) continue;
                    float cost = (Leaves(g, len, start) ? 0 : 2) + 0.04f * Far(w, (a0 + a1) / 2, w.Mid) + 0.03f * len * g.Row.Depth;
                    if (cost < least - 1e-4f) { least = cost; best = (g, a0, a1, along); }
                }
            }
            if (best is not { } b) return false;
            var row = b.G.Row;
            _stairs.Add(new Cut(row, b.A0, b.A1, LodgeUse.Stair));
            var well = w.Rect(b.A0, b.A1, row.C0, row.C1);
            if (b.Along)
            {
                // the foot's landing toward the nearer way in
                bool up = Far(w, b.A0, w.Mid) <= Far(w, b.A1, w.Mid);
                float end = up ? b.A1 - Finish : b.A0 + Finish, turn = up ? end - Flight : end + Flight, foot = up ? turn - Run : turn + Run;
                _p.Stairs.Add(Lanes(well, w.X, foot, turn, end, row.C0 + Finish, row.C1 - Finish));
            }
            else
            {
                float end = row.S < 0 ? row.C0 + Finish : row.C1 - Finish, turn = end - row.S * Flight, foot = turn - row.S * Run;
                _p.Stairs.Add(Lanes(well, !w.X, foot, turn, end, b.A0 + Finish, b.A1 - Finish));
            }
            return true;
        }

        private static LodgeStair Lanes(LodgeRect well, bool alongX, float foot, float turn, float end, float lo, float hi)
        {
            float lane = (hi - lo - StairEye) / 2;
            return new LodgeStair(well, alongX, foot, turn, end, lo, lo + lane, hi - lane, hi);
        }

        // ---- the ground floor's public rooms -----------------------------------------------------------------

        private bool PublicRooms()
        {
            var list = hostel
                ? new List<LodgeUse> { LodgeUse.Dining, LodgeUse.Washroom, LodgeUse.Lounge, LodgeUse.Conference, LodgeUse.Office }
                : [LodgeUse.Dining, LodgeUse.Den, LodgeUse.Washroom, LodgeUse.Conference, LodgeUse.Bar, LodgeUse.Lounge, LodgeUse.Office];
            float cost = _p.Cost;
            int fixedCuts = _cuts.Count;
            foreach (var drop in new LodgeUse?[] { null }.Concat(DropOrder.Where(list.Contains).Select(u => (LodgeUse?)u)))
            {
                if (drop is { } d) { list.Remove(d); _p.Dropped.Add(d); cost += d switch { LodgeUse.Conference => 6, LodgeUse.Den => 25, _ => 12 }; }
                _cuts.RemoveRange(fixedCuts, _cuts.Count - fixedCuts);
                _p.Cost = cost;
                if (list.TrueForAll(Place)) return true;
            }
            return false;
        }

        private bool Place(LodgeUse use)
        {
            switch (use)
            {
                case LodgeUse.Dining:
                {
                    // the kitchen next to the room across the end; or the two side by side in a row
                    if (_zones.FirstOrDefault(z => z.Use == LodgeUse.Dining) is { W: not null } hall)
                        return Put(LodgeUse.Kitchen, KitchenArea * 0.8f, 14, (g, start) => g.Row.W == hall.W && Math.Abs((start ? g.A0 : g.A1) - (hall.End < 0 ? hall.A1 : hall.A0)) < 0.02f);
                    float target = hostel ? CanteenArea : DiningArea;
                    if (!Put(LodgeUse.Dining, target + KitchenArea, (target + KitchenArea) * 0.4f)) return false;
                    var both = _cuts[^1];
                    float k = Math.Max(MinService, (both.A1 - both.A0) * KitchenArea / (target + KitchenArea));
                    bool far = Far(both.Row.W, both.A0, both.Row.W.Mid) > Far(both.Row.W, both.A1, both.Row.W.Mid);
                    _cuts[^1] = far ? both with { A0 = both.A0 + k } : both with { A1 = both.A1 - k };
                    _cuts.Add(far ? new Cut(both.Row, both.A0, both.A0 + k, LodgeUse.Kitchen) : new Cut(both.Row, both.A1 - k, both.A1, LodgeUse.Kitchen));
                    return true;
                }
                case LodgeUse.Den: return Put(use, 0, 0);   // as long as its desks need
                case LodgeUse.Washroom: return Put(use, 0, 0);
                case LodgeUse.Conference: return Put(use, ConferenceArea, 36);
                case LodgeUse.Bar: return Put(use, BarArea, 34);
                case LodgeUse.Lounge: return Put(use, hostel ? CommonArea : LoungeArea, 32);
                default: Put(use, OfficeArea, 10); return true;   // nice to have
            }
        }

        /// <summary>A room of a row for <paramref name="use"/>, the best stretch for its area; false if none holds the least of it.</summary>
        private bool Put(LodgeUse use, float target, float min, Func<Gap, bool, bool>? where = null, int f = 0, List<Cut>? into = null)
        {
            (Cut Cut, float Cost)? best = null;
            foreach (var g in Free(f).Where(g => into == null || into.TrueForAll(c => c.Row != g.Row || c.A1 <= g.A0 + 0.01f || c.A0 >= g.A1 - 0.01f)))
                foreach (bool start in new[] { true, false })
                {
                    if (where != null && !where(g, start)) continue;
                    float depth = g.Row.Depth, len, cost;
                    if (use == LodgeUse.Washroom)
                    {
                        // two sexes and an accessible one where they fit, else the smaller set
                        int people = f > 0 ? ToiletSizing.SharedFrom : People(hostel);
                        var set = ToiletSizing.Choose(g.Len, depth, people);
                        if (set.Set is not (ToiletSet.Gendered or ToiletSet.Shared)) continue;
                        len = set.Length;
                        cost = (f == 0 && set.Set != ToiletSet.Gendered ? 4 : 0) + 0.02f * len * depth;
                    }
                    else if (use == LodgeUse.Den)
                    {
                        len = 6f;
                        while (len < g.Len && LodgeDen.Count(len, depth) < LodgeDen.Need) len += 0.2f;
                        len = Math.Min(len, g.Len);
                        int n = LodgeDen.Count(len, depth);
                        if (n < LodgeDen.Dealers) continue;
                        cost = 0.5f * Math.Max(0, LodgeDen.Need - n) + 0.004f * len * depth;
                    }
                    else
                    {
                        float least = use is LodgeUse.Office or LodgeUse.Kitchen or LodgeUse.Showers ? MinService : MinRoom;
                        len = Math.Min(g.Len, Math.Max(target / depth, least));
                        if (len * depth < min || len < least) continue;
                        cost = 2 * Math.Abs(len * depth - target) / target + 0.6f * Math.Max(0, Math.Max(len / depth, depth / len) - 1.8f);
                    }
                    if (!Leaves(g, len, start)) { cost += 0.15f * (g.Len - len); len = g.Len; }
                    float a0 = start ? g.A0 : g.A1 - len;
                    cost += 0.02f * Far(g.Row.W, a0 + len / 2, g.Row.W.Mid);
                    if (best == null || cost < best.Value.Cost - 1e-4f) best = (new Cut(g.Row, a0, a0 + len, use), cost);
                }
            if (best is not { } b) return false;
            (into ?? _cuts).Add(b.Cut);
            if (f == 0) _p.Cost += b.Cost;
            return true;
        }

        // ---- a floor's rooms and doors ------------------------------------------------------------------------

        private bool Floor(int f)
        {
            var floor = new LodgeFloor();
            _p.Floors.Add(floor);
            int Add(LodgeUse u, LodgeRect r, int span = 1) { floor.Rooms.Add(new LodgeRoom(u, r, span)); return floor.Rooms.Count - 1; }

            var halls = new Dictionary<Wing, int>();
            foreach (int i in order)
            {
                var w = wings[i];
                float a0 = w.A0, a1 = w.A1;
                foreach (var z in _zones.Where(z => z.W == w && f < z.Span)) { if (z.End < 0) a0 = z.A1; else a1 = z.A0; }
                halls[w] = Add(LodgeUse.Corridor, w.Rect(a0, a1, w.K0, w.K1));
            }
            foreach (var z in _zones.Where(z => f == 0 || z.Use == LodgeUse.Passage))
            {
                bool open = z.Use is LodgeUse.Lobby or LodgeUse.Passage;
                int room = Add(z.Use, z.W.Rect(z.A0, z.A1, z.W.C0, z.W.C1), z.Use == LodgeUse.Passage ? 1 : z.Span);
                floor.Doors.Add(new LodgeDoor(halls[z.W], room, z.W.Along(z.End), z.W.Mid, open ? Arch : LodgingRules.Public, open));
            }

            // what is planned, what is left filled, a gap beside a passage too small for a room made part of it
            var cells = _stairs.ToList();
            cells.AddRange(f == 0 ? _cuts : _cuts.Where(c => c.Use == LodgeUse.Passage).Concat(_upper));
            var extra = new List<Cut>();
            if (f > 0)
            {
                if (hostel)
                {
                    Put(LodgeUse.Washroom, 0, 0, null, f, extra);
                    Put(LodgeUse.Showers, 14, 8, null, f, extra);
                }
                else
                {
                    Put(LodgeUse.Washroom, 0, 0, null, f, extra);
                    if (f == 1) Put(LodgeUse.Lounge, LoungeArea, 32, null, f, extra);
                }
            }
            cells.AddRange(extra);
            var rng = new Random(seed + f * 977);
            foreach (var row in _rows)
            {
                var bounds = Taken(row, f).Select(t => (t.A0, t.A1)).Concat(extra.Where(c => c.Row == row).Select(c => (c.A0, c.A1))).OrderBy(t => t.A0).ToList();
                float at = row.W.A0;
                foreach (var (b0, b1) in bounds.Append((row.W.A1, row.W.A1)))
                {
                    if (b0 - at > 0.02f) Fill(cells, row, at, b0, f, rng);
                    at = Math.Max(at, b1);
                }
            }

            foreach (var c in cells.OrderBy(c => order.FindIndex(i => wings[i] == c.Row.W)).ThenBy(c => c.Row.S).ThenBy(c => c.A0))
            {
                var w = c.Row.W;
                int room = Add(c.Use, w.Rect(c.A0, c.A1, c.Row.C0, c.Row.C1));
                var wall = w.Across(c.Row.S);
                float len = c.A1 - c.A0, mid = (c.A0 + c.A1) / 2;
                void Door(float at, float width, bool arch = false) => floor.Doors.Add(new LodgeDoor(halls[w], room, wall, at, width, arch));
                switch (c.Use)
                {
                    case LodgeUse.Washroom: break;   // its own doors, by the toilet planner
                    case LodgeUse.Passage: Door(Math.Clamp(Link(c), c.A0 + Corridor / 2, c.A1 - Corridor / 2), Arch, true); break;
                    case LodgeUse.Lobby: Door(mid, Arch, true); break;
                    case LodgeUse.Stair:
                    {
                        var s = _p.Stairs.First(s => s.Well == w.Rect(c.A0, c.A1, c.Row.C0, c.Row.C1));
                        // along the corridor the way in is by the foot's landing
                        Door(s.AlongX != w.X ? mid : s.End > s.Foot ? (c.A0 + s.Foot) / 2 : (c.A1 + s.Foot) / 2, LodgingRules.Public, true);
                        break;
                    }
                    default:
                        if (!IsPublic(c.Use)) Door(c.A0 + Math.Min(len / 2, 0.95f), Private);
                        else if (len < LodgeDen.TwoDoors) Door(mid, LodgingRules.Public);
                        else { Door(c.A0 + len / 4, LodgingRules.Public); Door(c.A1 - len / 4, LodgingRules.Public); }
                        break;
                }
            }

            // the hatch from the kitchen to the room it cooks for
            if (f == 0)
            {
                int kitchen = floor.Rooms.FindIndex(r => r.Use == LodgeUse.Kitchen), hall = floor.Rooms.FindIndex(r => r.Use == LodgeUse.Dining);
                if (kitchen >= 0 && hall >= 0 && Shared(floor.Rooms[kitchen].R, floor.Rooms[hall].R) is { } s && s.Hi - s.Lo >= 2.4f)
                    floor.Doors.Add(new LodgeDoor(kitchen, hall, s.Wall, (s.Lo + s.Hi) / 2, Math.Min(3f, s.Hi - s.Lo - 1.2f), Hatch: true));
            }

            foreach (var k in _links)
            {
                var (dx, dz) = Dir(k.Wall);
                var (x, z) = On(k.Wall, k.Line, k.At);
                int a = floor.Rooms.FindIndex(r => r.R.Holds(x - dx * 0.2f, z - dz * 0.2f)), b = floor.Rooms.FindIndex(r => r.R.Holds(x + dx * 0.2f, z + dz * 0.2f));
                if (a < 0 || b < 0 || !Circulation(floor.Rooms[a].Use) || !Circulation(floor.Rooms[b].Use)) return false;
                floor.Doors.Add(new LodgeDoor(a, b, k.Wall, k.At, Arch, true));
            }
            return true;
        }

        private float Link(Cut c) => _links.First(k => (k.A == c.Row.W && k.Wall == c.Row.W.Across(c.Row.S) || k.B == c.Row.W && Opposite(k.Wall) == c.Row.W.Across(c.Row.S))
            && k.At > c.A0 && k.At < c.A1).At;

        /// <summary>A free stretch of a row made rooms: bedrooms or dorms with a window each, a store where there is no facade, or part of the passage beside it.</summary>
        private void Fill(List<Cut> cells, Row row, float a0, float a1, int f, Random rng)
        {
            float len = a1 - a0, depth = row.Depth;
            if (len < MinRoom - 0.01f)
            {
                int i = cells.FindIndex(c => c.Row == row && c.Use == LodgeUse.Passage && (Math.Abs(c.A1 - a0) < 0.02f || Math.Abs(c.A0 - a1) < 0.02f));
                if (i < 0) i = len >= 1.4f ? -1 : cells.FindIndex(c => c.Row == row && c.Use != LodgeUse.Stair && (Math.Abs(c.A1 - a0) < 0.02f || Math.Abs(c.A0 - a1) < 0.02f));
                if (i < 0) { cells.Add(new Cut(row, a0, a1, LodgeUse.Storage)); return; }
                cells[i] = Math.Abs(cells[i].A1 - a0) < 0.02f ? cells[i] with { A1 = a1 } : cells[i] with { A0 = a0 };
                return;
            }
            bool sleeps = !hostel || f > 0;
            var widths = new List<float>();
            if (hostel && sleeps)
            {
                for (float left = len; left > 0.01f;)
                {
                    float want = Math.Max(MinRoom, (DormLeast + (DormMost - DormLeast) * (float)rng.NextDouble()) / depth);
                    if (left - want < Math.Max(MinRoom, DormLeast / depth)) want = left >= 2 * Math.Max(MinRoom, DormLeast / depth) ? left / 2 : left;
                    widths.Add(want);
                    left -= want;
                }
            }
            else
            {
                float want = Math.Clamp((sleeps ? BedroomArea : 24) / depth, MinRoom, 7.2f);
                int n = Math.Max(1, (int)(len / want + 1e-3f));
                for (int i = 0; i < n; i++) widths.Add(len / n);
            }
            float at = a0;
            for (int i = 0; i < widths.Count; i++)
            {
                float to = i == widths.Count - 1 ? a1 : at + widths[i];
                bool lit = Lit(row.W.Rect(at, to, row.C0, row.C1));
                cells.Add(new Cut(row, at, to, sleeps && lit ? hostel ? LodgeUse.Dorm : LodgeUse.Bedroom : LodgeUse.Storage));
                at = to;
            }
        }

        private bool Lit(LodgeRect r) => Enum.GetValues<LodgeWall>().Any(w => FacadeFree(order.Select(i => wings[i].R), r, w, 1.6f) != null);

        // ---- the street doors ------------------------------------------------------------------------------------

        /// <summary>A doorway behind every street door that finds a public room near it, the main door's the lobby's.</summary>
        private void Entries()
        {
            var ground = _p.Floors[0];
            var rects = order.Select(i => wings[i].R).ToList();
            for (int k = 0; k < doors.Count; k++)
            {
                var d = doors[k];
                if (Facade(rects, d, k == 0 ? float.MaxValue : 6f) is not { } at) continue;
                var (dx, dz) = Dir(at.Wall);
                var (line, _, _) = Edge(rects[at.Wing], at.Wall);
                var (x, z) = On(at.Wall, line, at.At);
                int room = ground.Rooms.FindIndex(r => r.R.Holds(x - dx * 0.2f, z - dz * 0.2f));
                if (room < 0 || k > 0 && !IsPublic(ground.Rooms[room].Use)) continue;
                float width = Math.Min(LodgingRules.Public, d.Width), half = width / 2 + 0.15f;
                var (_, lo, hi) = Edge(ground.Rooms[room].R, at.Wall);
                float c = Math.Clamp(at.At, lo + half, hi - half);
                if (_p.Entries.Any(e => e.Wall == at.Wall && e.Room == room && Math.Abs(e.Center - c) < (e.Width + width) / 2 + 0.4f)) continue;
                _p.Entries.Add(new LodgeEntry(d.Slot, room, at.Wall, c, width));
            }
        }
    }

    /// <summary>The longest stretch of a room's wall that is a facade, no wing standing against it, or null when none is <paramref name="least"/> long.</summary>
    public static (float Lo, float Hi)? FacadeFree(IEnumerable<LodgeRect> wings, LodgeRect r, LodgeWall w, float least)
    {
        var (line, lo, hi) = Edge(r, w);
        var (dx, dz) = Dir(w);
        var all = wings as IReadOnlyList<LodgeRect> ?? wings.ToList();
        (float Lo, float Hi)? best = null;
        float from = float.NaN;
        for (float t = lo + 0.1f; ; t += 0.1f)
        {
            bool over = t > hi - 0.09f;
            var (x, z) = On(w, line, t);
            bool free = !over && !all.Any(o => o.Holds(x + dx * 0.3f, z + dz * 0.3f));
            if (free && float.IsNaN(from)) from = t - 0.1f;
            if (!free && !float.IsNaN(from))
            {
                float to = over ? hi : t - 0.1f;
                if (to - from >= least && (best == null || to - from > best.Value.Hi - best.Value.Lo)) best = (from, to);
                from = float.NaN;
            }
            if (over) return best;
        }
    }
}

/// <summary>
/// The dealers' den (#2342): where each desk stands in a hall of <c>len</c> along its corridor and <c>depth</c> from it. A module is a desk
/// 2.0 m wide, 0.9 m deep, with 1.0 m behind it for the seller and 0.6 m beside it for the way in; people get 2.6 m between two rows of desks,
/// 2.0 m before one; none stands within 1.5 m of a door. Dealers take the first places, the players' tables the next, and what does not fit is not placed.
/// </summary>
public static class LodgeDen
{
    public const float Desk = 2.0f, DeskDepth = 0.9f, Seller = 1.0f, WayIn = 0.6f, Module = Desk + WayIn;
    public const float Aisle = 2.6f, OneSided = 2.0f, IslandStrip = 1.4f, DoorClear = 1.5f;
    public const float Row = Seller + DeskDepth, Island = IslandStrip + 2 * DeskDepth;
    public const int Dealers = 5, Tables = 8, Need = Dealers + Tables;
    /// <summary>A public room this long has two doors onto its corridor.</summary>
    public const float TwoDoors = 10f;

    /// <summary>A desk's middle (<c>A</c> along the hall, <c>B</c> from the corridor's wall); <see cref="Out"/>: it faces away from the corridor.</summary>
    public readonly record struct Place(float A, float B, bool Out);

    /// <summary>A door in the corridor's wall or, <see cref="Far"/>, in the one across from it.</summary>
    public readonly record struct Door(float At, float Width, bool Far = false);

    /// <summary>How many desks a hall with the planner's own doors holds.</summary>
    public static int Count(float len, float depth) => Lay(len, depth, len < TwoDoors
        ? [new(len / 2, LodgingRules.Public)] : [new(len / 4, LodgingRules.Public), new(len * 3 / 4, LodgingRules.Public)]).Count;

    /// <summary>The desks of a hall, the best places first: at most <see cref="Need"/>.</summary>
    public static List<Place> Lay(float len, float depth, IReadOnlyList<Door> doors)
    {
        var best = new List<Place>();
        // a row against the far wall, with or without one against the corridor's, and as many islands between as the aisles leave
        foreach (bool near in new[] { true, false })
        {
            float front = near ? Row + Aisle : OneSided, room = depth - Row - Aisle - front;   // what islands and the aisles between them have
            if (near && depth < 2 * Row + Aisle || !near && depth < Row + OneSided) continue;
            int islands = Math.Max(0, (int)((room + Aisle + 1e-3f) / (Island + Aisle)));
            for (int n = 0; n <= islands; n++)
            {
                var places = Wall(len, depth - Seller - DeskDepth / 2, false, doors.Where(d => d.Far));
                float spare = n == 0 ? 0 : (room - n * Island - (n - 1) * Aisle) / (n + 1);
                for (int i = 0; i < n; i++)
                {
                    float b = front + spare + i * (Island + Aisle + spare);
                    places.AddRange(Line(OneSided, len - OneSided, b + DeskDepth / 2, false));
                    places.AddRange(Line(OneSided, len - OneSided, b + Island - DeskDepth / 2, true));
                }
                if (near) places.AddRange(Wall(len, Seller + DeskDepth / 2, true, doors.Where(d => !d.Far)));
                if (places.Count > Need) places.RemoveRange(Need, places.Count - Need);
                if (places.Count > best.Count) best = places;
            }
        }
        return best;
    }

    /// <summary>A row against a wall, broken round its doors.</summary>
    private static List<Place> Wall(float len, float b, bool outward, IEnumerable<Door> doors)
    {
        var places = new List<Place>();
        float at = WayIn / 2;
        foreach (var d in doors.OrderBy(d => d.At).Append(new Door(len - WayIn / 2 + DoorClear, 0)))
        {
            places.AddRange(Line(at, d.At - d.Width / 2 - DoorClear, b, outward));
            at = d.At + d.Width / 2 + DoorClear;
        }
        return places;
    }

    /// <summary>As many modules as fit between two points, in the middle of them.</summary>
    private static List<Place> Line(float a0, float a1, float b, bool outward)
    {
        int n = Math.Max(0, (int)((a1 - a0 + 1e-3f) / Module));
        float from = (a0 + a1 - n * Module) / 2 + Module / 2;
        return Enumerable.Range(0, n).Select(i => new Place(from + i * Module, b, outward)).ToList();
    }
}
