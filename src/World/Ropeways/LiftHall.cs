using System;
using System.Collections.Generic;
using System.Linq;

namespace UnitSport.World.Ropeways;

/// <summary>A hall's walls as seen from its end, looking up the line: <see cref="Line"/> is the one the carriers go out through.</summary>
public enum LiftWall : byte { Right, Behind, Left, Line }

public enum LiftOpens : byte { Window, Door, Mouth }

/// <summary>Which face of a hall's room a part is; <see cref="None"/>: none of it.</summary>
public enum LiftRoom : byte { None, Floor, Wall, Ceiling }

/// <summary>
/// What a face inside a hall is made of, by the numbers of the shader that lights a room from a table (#3350); <see cref="None"/>: it is
/// outside, or lights itself, or is glass. The Ropeway role does not read it.
/// </summary>
public enum LiftFinish : byte { None, Stone, Carpet, Paint, Ceiling, Metal, Frame, Rubber, Plastic, Fabric, Wood, Tile, Concrete, Screen }

/// <summary>What daylight comes into a hall through: its middle, facing into the hall, its half width and half height, and whether there is no glass in it (the carriers' way, a door).</summary>
public readonly record struct LiftWindow(LiftSpot Middle, float HalfWidth, float HalfHeight, bool Open);

/// <summary>A bay of the carriers' way through a building: its outer faces, and how high it is inside, m above the station's ground.</summary>
public readonly record struct LiftBay(LiftRect Area, float High);

/// <summary>A room in a hall, the control cabin: its middle on its floor, its half sizes, its yaw (0: square to the line), and how high it is inside, m.</summary>
public readonly record struct LiftHallRoom(LiftSpot Middle, float HalfRight, float HalfUp, float Yaw, float Height);

/// <summary>An opening in a hall's wall: from and to along it (metres up the line on a side wall, to the right on the others), its sill and its head.</summary>
public readonly record struct LiftOpening(LiftWall Wall, float From, float To, float Y0, float Y1, LiftOpens Kind);

/// <summary>
/// A hall's door: its middle on the outer face at the floor's height, facing out, and how wide it is, m. Where the rest of a large building
/// stands before the hall's wall, the sill is at the end of a passage through it, so long from that wall.
/// </summary>
public readonly record struct LiftDoor(LiftSpot Sill, float Width, float Passage = 0);

/// <summary>
/// A closed station's hall (#3383, R6): the building round a <see cref="LiftStationPlan"/>, one design a kind of lift, as large as the real
/// building (<c>RopewayInfo.Hall0</c>). Its openings and lamps are data, not only a mesh, so that what lights the room can read them.
/// Pure, in the plan's frame.
/// </summary>
public sealed class LiftHall
{
    /// <summary>A wall's thickness, and what a person's door is wide and high, m.</summary>
    public const float Thick = 0.3f, DoorWide = 2.4f, DoorHigh = 2.5f;
    /// <summary>Between a hall's walls and what passes or stands in it, m.</summary>
    public const float Clear = 0.35f;

    /// <summary>Its walls' outer faces.</summary>
    public LiftRect Area { get; }
    /// <summary>The room between them.</summary>
    public LiftRect Inside => Area.Grown(-Thick);
    /// <summary>The floor and the ceiling's underside, m above the station's ground.</summary>
    public float Floor { get; }
    public float Ceiling { get; }
    public IReadOnlyList<LiftOpening> Openings { get; }
    public IReadOnlyList<LiftDoor> Doors { get; }
    /// <summary>The ceiling lamps' middles, hanging just under it; each <see cref="LampLong"/> m along the line.</summary>
    public IReadOnlyList<LiftSpot> Lamps { get; }
    public const float LampLong = 1.5f, LampWide = 0.24f;
    /// <summary>Where along the line its frames stand, from wall to wall: columns at the side walls and a beam under the ceiling.</summary>
    public IReadOnlyList<float> Frames { get; }

    /// <summary>The shortest queue, and the way round its end to a door, m.</summary>
    public const float ShortQueue = 1.2f, RoundIt = 1.6f;

    /// <summary>
    /// What a hall must hold: the platform with the carriers' turn, the control cabin, a short queue and room to walk round it; a building
    /// with less stays open.
    /// </summary>
    public static LiftRect Needs(LiftStationPlan plan)
    {
        var door = plan.BoothPlaces[0].Door;
        var b = plan.Bounds.Over(plan.BoothPlaces[0].Area).Over(new LiftRect(door.Right - 0.4f, door.Up - 0.4f, door.Right + 0.4f, door.Up + 0.4f));
        if (plan.Lane is { } lane) b = b.Over(lane);
        // the carriers' turn, and the drive's cover over it
        float reach = Math.Max(plan.WheelRadius + plan.HalfWidth, plan.WheelRadius > 0 ? plan.WheelRadius + 0.7f : 0) + 0.1f, side = Math.Max(plan.HalfWidth, 0.8f);
        b = b.Over(LiftRect.Between(-plan.Line.Side - side, 0, side, plan.Past * reach));
        if (plan.Queue is { } q)
        {
            LiftSpot one = q.Back(0, -q.Width / 2), other = q.Back(ShortQueue + RoundIt, q.Width / 2);
            b = b.Over(LiftRect.Between(one.Right, one.Up, other.Right, other.Up));
        }
        return b.Grown(Thick + Clear + 0.02f);
    }

    /// <param name="area">The building's outer faces.</param>
    /// <param name="doors">Its doors as (wall, metres along it, metres of passage before it) in turn; empty: where the queue begins and where the way out goes.</param>
    public LiftHall(LiftStationPlan plan, LiftRect area, IReadOnlyList<float> doors)
    {
        Area = area;
        Floor = plan.Floor;
        var line = plan.Line;
        int past = plan.Past;
        // over the drive's cover, or a cable car's rails and motors, a beam's depth and a hand
        float over = line.Shuttle ? 3f : line.Kind == RopewayKind.Chair && !line.Detachable ? 1.4f : 3.1f;
        Ceiling = plan.Cable + over + BeamDeep + 0.3f;
        RoofTop = Ceiling + (line.Kind == RopewayKind.Gondola ? 0.8f : 0.7f + Gable(area));

        var opens = new List<LiftOpening>();
        // the carriers' way out, as high as the cable has climbed at the wall
        float edge = past < 0 ? area.Up1 : area.Up0, end = plan.Top ? line.Length : 0;
        float climb = Math.Max(0, line.Rail(Math.Clamp(end + edge, 0, line.Length)) - line.Rail(end));
        float half = plan.HalfWidth + Clear;
        opens.Add(new LiftOpening(LiftWall.Line, -line.Side - half, half, 0, Math.Min(Ceiling - 0.2f, plan.Cable + (line.Shuttle ? 1.7f : 1f) + climb), LiftOpens.Mouth));

        // on through the rest of a large building, as high as the cable has climbed there
        var ahead = new List<LiftBay>();
        for (float from = 0, all = line.Ahead(plan.Top); from < all; from += AheadStep)
        {
            float to = Math.Min(all, from + AheadStep), u0 = edge - past * from, u1 = edge - past * to;
            // (a carrier is some metres long and hangs level under a steep cable)
            float High(float up) => plan.Cable + (line.Shuttle ? 1.7f : 1f) + Math.Max(line.Rail(Math.Clamp(end + up - 4, 0, line.Length)), line.Rail(Math.Clamp(end + up + 4, 0, line.Length))) - line.Rail(end);
            ahead.Add(new LiftBay(LiftRect.Between(-line.Side - half - Thick, u0, half + Thick, u1), Math.Max(High(u0), High(u1))));
        }
        Ahead = ahead;

        // where people come in and go out
        var spots = new List<LiftDoor>();
        var room = Inside;
        void Door(LiftWall wall, float at, float wide = DoorWide, float passage = 0)
        {
            bool side = wall is LiftWall.Right or LiftWall.Left;
            float lo = side ? room.Up0 : room.Right0, hi = side ? room.Up1 : room.Right1, r = wide / 2 + 0.3f;
            at = Math.Clamp(at, lo + r, Math.Max(lo + r, hi - r));
            if (opens.Exists(o => o.Wall == wall && o.Kind != LiftOpens.Window && at - wide / 2 - 0.8f < o.To && at + wide / 2 + 0.8f > o.From)) return;
            opens.Add(new LiftOpening(wall, at - wide / 2, at + wide / 2, Floor, Floor + DoorHigh, LiftOpens.Door));
            var sill = wall switch
            {
                LiftWall.Right => new LiftSpot(area.Right1, at, Floor, 1, 0),
                LiftWall.Left => new LiftSpot(area.Right0, at, Floor, -1, 0),
                LiftWall.Line => new LiftSpot(at, edge, Floor, 0, -past),   // beside the carriers' way out
                _ => new LiftSpot(at, past < 0 ? area.Up0 : area.Up1, Floor, 0, past),
            };
            spots.Add(new LiftDoor(sill.Moved(sill.FaceRight * passage, sill.FaceUp * passage), wide, passage));
        }
        // off a chairlift straight on, on skis
        if (plan.Exit is { } exit && doors.Count == 0) Door(LiftWall.Behind, 0, Math.Min(exit.Width, 6f));
        for (int i = 0; i + 2 < doors.Count; i += 3) Door((LiftWall)(int)doors[i], doors[i + 1], DoorWide, doors[i + 2]);
        if (spots.Count == 0)
        {
            if (plan.Queue is { } q)
            {
                var tail = q.Back(q.Length);
                if (tail.FaceRight != 0) Door(tail.FaceRight < 0 ? LiftWall.Right : LiftWall.Left, tail.Up);
                else Door(LiftWall.Behind, tail.Right);
            }
            if (plan.WayOut is { } way) Door(LiftWall.Behind, way.Right);
        }
        Doors = spots;

        // frames, one about every five metres, and the windows between them
        int bays = Math.Max(1, (int)MathF.Round(room.Depth / 5f));
        Frames = [.. Enumerable.Range(0, bays + 1).Select(i => room.Up0 + ColumnDeep / 2 + (room.Depth - ColumnDeep) * i / bays)];
        void Window(LiftWall wall, float from, float to, float y0, float y1)
        {
            if (to - from < 0.6f || y1 - y0 < 0.5f || opens.Exists(o => o.Wall == wall && o.From - 0.3f < to && o.To + 0.3f > from && o.Y0 - 0.3f < y1 && o.Y1 + 0.3f > y0)) return;
            opens.Add(new LiftOpening(wall, from, to, y0, y1, LiftOpens.Window));
        }
        // (few and long, each costs whatever lights the room by them): one band of glass a wall, between its doors
        float sill = Floor + 1f, head = Math.Min(sill + 2.2f, Ceiling - 1.2f);
        void Band(LiftWall wall, float from, float to, float y0, float y1)
        {
            foreach (var o in opens.Where(o => o.Wall == wall && o.Kind == LiftOpens.Door).OrderBy(o => o.From).ToList())
            {
                Window(wall, from, o.From - 0.4f, y0, y1);
                from = o.To + 0.4f;
            }
            Window(wall, from, to, y0, y1);
        }
        foreach (var wall in new[] { LiftWall.Right, LiftWall.Left }) Band(wall, room.Up0 + 0.6f, room.Up1 - 0.6f, sill, head);
        Band(LiftWall.Behind, room.Right0 + 0.6f, room.Right1 - 0.6f, Floor + 0.5f, Floor + DoorHigh + 0.9f);
        // beside the carriers' way out
        foreach (var (a, b) in new[] { (room.Right0 + 0.5f, -line.Side - half - 0.5f), (half + 0.5f, room.Right1 - 0.5f) }) Window(LiftWall.Line, a, b, sill, head);
        Openings = opens;

        var lamps = new List<LiftSpot>();
        int rows = Math.Max(2, (int)MathF.Round(room.Width / 4.5f));
        for (int i = 0; i < bays; i++)
            for (int k = 0; k < rows; k++)
                lamps.Add(new LiftSpot(room.Right0 + room.Width * (k + 0.5f) / rows, (Frames[i] + Frames[i + 1]) / 2, Ceiling - 0.05f, 0, 1));
        Lamps = lamps;

        Windows = [.. opens.Select(o =>
        {
            var (_, _, face, way) = Of(o.Wall, past);
            float mid = (o.From + o.To) / 2, y = (o.Y0 + o.Y1) / 2, at = face - way * Thick;
            var middle = o.Wall is LiftWall.Right or LiftWall.Left ? new LiftSpot(at, mid, y, -way, 0) : new LiftSpot(mid, at, y, 0, -way);
            return new LiftWindow(middle, (o.To - o.From) / 2, (o.Y1 - o.Y0) / 2, o.Kind != LiftOpens.Window);
        })];
        var (right, up) = plan.Booth.Area.Centre;
        Rooms = [new LiftHallRoom(new LiftSpot(right, up, Floor + 0.06f, 0, 1), plan.Booth.Area.Width / 2, plan.Booth.Area.Depth / 2, 0, plan.Booth.Height)];
    }

    /// <summary>The openings as what lights the room reads them, in the station's frame, each on the wall's inner face.</summary>
    public IReadOnlyList<LiftWindow> Windows { get; }
    /// <summary>The rooms in it: the control cabin.</summary>
    public IReadOnlyList<LiftHallRoom> Rooms { get; }
    /// <summary>How high a passage is inside, and all of it with its roof, m.</summary>
    public const float PassageHigh = DoorHigh + 0.2f, PassageTop = PassageHigh + 0.2f;

    /// <summary>A passage's outer faces, from the hall's wall to its door.</summary>
    public static LiftRect Way(in LiftDoor d)
    {
        var s = d.Sill;
        float half = d.Width / 2 + Thick, r = Math.Abs(s.FaceUp) * half, u = Math.Abs(s.FaceRight) * half;
        return LiftRect.Between(s.Right - r - s.FaceRight * d.Passage, s.Up - u - s.FaceUp * d.Passage, s.Right + r, s.Up + u);
    }

    /// <summary>The carriers' way through the rest of a large building, from the hall's wall outwards: its outer faces, bay by bay, and its height inside.</summary>
    public IReadOnlyList<LiftBay> Ahead { get; }
    private const float AheadStep = 2.5f;
    /// <summary>How thick its ceiling is, m.</summary>
    public const float BayRoof = 0.2f;

    /// <summary>The top of its roof over the station's ground, m.</summary>
    public float RoofTop { get; }

    /// <summary>From the platform to the ceiling, m.</summary>
    public float Height => Ceiling - Floor;


    /// <summary>The carriers' strips of a hall's floor, at the ground's height: from behind their turn out through the wall.</summary>
    public List<LiftRect> Strips(LiftStationPlan plan)
    {
        if (plan.Lane is not { } lane) return [];
        lane = plan.Top ? lane with { Up0 = Area.Up0 } : lane with { Up1 = Area.Up1 };
        // people stand between a cable car's two strips
        return plan.Line is { Shuttle: true, Island: true } ? [lane with { Right1 = plan.Bounds.Right0 }, lane with { Right0 = plan.Bounds.Right1 }] : [lane];
    }

    /// <summary>
    /// Whether one gets from a door to the queue's tail and to every place people get off at, round the control cabin and the queue's
    /// rails and never over the carriers' strip, where a cabin may stand: for the data stage, which moves doors, and the control cabin's place.
    /// </summary>
    public bool Leads(LiftStationPlan plan, in LiftDoor door)
    {
        const float step = 0.25f, body = 0.35f;
        var room = Inside.Grown(-body);
        var solid = new List<LiftRect> { plan.Booth.Area.Grown(body) };
        foreach (var strip in Strips(plan)) solid.Add(strip.Grown(body - 0.1f));   // (it is that much wider than the cabins)
        var goals = plan.Unloading.Select(b => b.Stand).ToList();
        if (plan.Line.Shuttle)
        {
            var (x0, x1, back, front) = plan.Portal;
            foreach (float x in new[] { x0, x1 })
                foreach (float up in new[] { back, front }) solid.Add(new LiftRect(x, up, x, up).Grown(0.45f + body));
        }
        if (plan.Queue is { } queue)
        {
            solid.Add(queue.Area.Grown(body));
            goals.Add(queue.Back(queue.Length + body + 2 * step));
        }
        var from = door.Sill;
        float inside = door.Passage + Thick + body + step;
        from = from.Moved(-from.FaceRight * inside, -from.FaceUp * inside);
        bool Free(float r, float u) => room.Contains(r, u) && !solid.Exists(s => s.Contains(r, u));
        if (!Free(from.Right, from.Up)) return false;
        var seen = new HashSet<(int, int)> { (0, 0) };
        var open = new Queue<(int, int)>([(0, 0)]);
        while (open.TryDequeue(out var c))
            foreach (var (i, k) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                if (Free(from.Right + (c.Item1 + i) * step, from.Up + (c.Item2 + k) * step) && seen.Add((c.Item1 + i, c.Item2 + k))) open.Enqueue((c.Item1 + i, c.Item2 + k));
        return goals.TrueForAll(g => seen.Any(c => Math.Abs(from.Right + c.Item1 * step - g.Right) < 2 * step && Math.Abs(from.Up + c.Item2 * step - g.Up) < 2 * step));
    }

    /// <summary>How high a gable over a hall is, m.</summary>
    public static float Gable(LiftRect area) => Math.Min(area.Width * 0.2f, 4.5f);

    public const float ColumnDeep = 0.3f, BeamDeep = 0.5f;

    /// <summary>The wall's ends along it, its outer face across it, and the way out of it: across is right for a side wall, up the line for the others.</summary>
    public (float From, float To, float Face, int Out) Of(LiftWall wall, int past) => wall switch
    {
        LiftWall.Right => (Area.Up0, Area.Up1, Area.Right1, 1),
        LiftWall.Left => (Area.Up0, Area.Up1, Area.Right0, -1),
        LiftWall.Behind => (Area.Right0, Area.Right1, past < 0 ? Area.Up0 : Area.Up1, past),
        _ => (Area.Right0, Area.Right1, past < 0 ? Area.Up1 : Area.Up0, -past),
    };
}
