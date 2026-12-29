using System;
using System.Collections.Generic;
using System.Linq;

namespace UnitSport.World.Ropeways;

/// <summary>A hall's walls as seen from its end, looking up the line: <see cref="Line"/> is the one the carriers go out through.</summary>
public enum LiftWall : byte { Right, Behind, Left, Line }

public enum LiftOpens : byte { Window, Door, Mouth }

/// <summary>Which face of a hall's room a part is, for a shader that lights a room from a table (#3350); <see cref="None"/>: none of it.</summary>
public enum LiftRoom : byte { None, Floor, Wall, Ceiling }

/// <summary>An opening in a hall's wall: from and to along it (metres up the line on a side wall, to the right on the others), its sill and its head.</summary>
public readonly record struct LiftOpening(LiftWall Wall, float From, float To, float Y0, float Y1, LiftOpens Kind);

/// <summary>A hall's door: its middle on the wall's outer face at the floor's height, facing out, and how wide it is, m.</summary>
public readonly record struct LiftDoor(LiftSpot Sill, float Width);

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
    /// <param name="doors">Its doors as (wall, metres along it) in turn; empty: where the queue begins and where the way out goes.</param>
    public LiftHall(LiftStationPlan plan, LiftRect area, IReadOnlyList<float> doors)
    {
        Area = area;
        Floor = plan.Floor;
        var line = plan.Line;
        int past = plan.Past;
        // over the drive's cover, or a cable car's rails and motors, a beam's depth and a hand
        float over = line.Shuttle ? 3f : line.Kind == RopewayKind.Chair && !line.Detachable ? 1.4f : 3.1f;
        Ceiling = plan.Cable + over + BeamDeep + 0.3f;

        var opens = new List<LiftOpening>();
        // the carriers' way out, as high as the cable has climbed at the wall
        float edge = past < 0 ? area.Up1 : area.Up0, end = plan.Top ? line.Length : 0;
        float climb = Math.Max(0, line.Rail(Math.Clamp(end + edge, 0, line.Length)) - line.Rail(end));
        float half = plan.HalfWidth + Clear;
        opens.Add(new LiftOpening(LiftWall.Line, -line.Side - half, half, 0, Math.Min(Ceiling - 0.2f, plan.Cable + (line.Shuttle ? 1.7f : 1f) + climb), LiftOpens.Mouth));

        // where people come in and go out
        var spots = new List<LiftDoor>();
        var room = Inside;
        void Door(LiftWall wall, float at, float wide = DoorWide)
        {
            bool side = wall is LiftWall.Right or LiftWall.Left;
            float lo = side ? room.Up0 : room.Right0, hi = side ? room.Up1 : room.Right1, r = wide / 2 + 0.3f;
            at = Math.Clamp(at, lo + r, Math.Max(lo + r, hi - r));
            if (opens.Exists(o => o.Wall == wall && o.Kind == LiftOpens.Door && at - wide / 2 - 0.8f < o.To && at + wide / 2 + 0.8f > o.From)) return;
            opens.Add(new LiftOpening(wall, at - wide / 2, at + wide / 2, Floor, Floor + DoorHigh, LiftOpens.Door));
            spots.Add(new LiftDoor(wall switch
            {
                LiftWall.Right => new LiftSpot(area.Right1, at, Floor, 1, 0),
                LiftWall.Left => new LiftSpot(area.Right0, at, Floor, -1, 0),
                _ => new LiftSpot(at, past < 0 ? area.Up0 : area.Up1, Floor, 0, past),
            }, wide));
        }
        // off a chairlift straight on, on skis
        if (plan.Exit is { } exit) Door(LiftWall.Behind, 0, Math.Min(exit.Width, 6f));
        for (int i = 0; i + 1 < doors.Count; i += 2) Door((LiftWall)(int)doors[i], doors[i + 1]);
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
        float strip = Ceiling - 0.45f, sill = Floor + 1f, head = Math.Min(sill + 1.9f, strip - 1.5f);
        foreach (var wall in new[] { LiftWall.Right, LiftWall.Left })
            for (int i = 0; i < bays; i++)
            {
                float a = Frames[i] + ColumnDeep / 2 + 0.35f, b = Frames[i + 1] - ColumnDeep / 2 - 0.35f;
                Window(wall, a, b, sill, head);
                Window(wall, a, b, strip - 0.9f, strip);
            }
        // behind, glass over the doors and beside them
        foreach (var o in opens.Where(o => o is { Kind: LiftOpens.Door, Wall: LiftWall.Behind }).ToList()) opens.Add(o with { Y0 = o.Y1 + 0.3f, Y1 = o.Y1 + 1.5f, Kind = LiftOpens.Window });
        int panes = Math.Max(1, (int)MathF.Round(room.Width / 2.6f));
        for (int i = 0; i < panes; i++)
        {
            float a = room.Right0 + room.Width * i / panes + 0.15f, b = room.Right0 + room.Width * (i + 1) / panes - 0.15f;
            Window(LiftWall.Behind, a, b, Floor + 0.5f, Floor + DoorHigh + 1.5f);
        }
        // beside the carriers' way out
        foreach (var (a, b) in new[] { (room.Right0 + 0.5f, -line.Side - half - 0.5f), (half + 0.5f, room.Right1 - 0.5f) }) Window(LiftWall.Line, a, b, sill, head);
        Openings = opens;

        var lamps = new List<LiftSpot>();
        int rows = Math.Max(2, (int)MathF.Round(room.Width / 4.5f));
        for (int i = 0; i < bays; i++)
            for (int k = 0; k < rows; k++)
                lamps.Add(new LiftSpot(room.Right0 + room.Width * (k + 0.5f) / rows, (Frames[i] + Frames[i + 1]) / 2, Ceiling - 0.05f, 0, 1));
        Lamps = lamps;
    }

    /// <summary>The carriers' strips of a hall's floor, at the ground's height: from behind their turn out through the wall.</summary>
    public List<LiftRect> Strips(LiftStationPlan plan)
    {
        if (plan.Lane is not { } lane) return [];
        lane = plan.Top ? lane with { Up0 = Area.Up0 } : lane with { Up1 = Area.Up1 };
        // people stand between a cable car's two strips
        return plan.Line is { Shuttle: true, Island: true } ? [lane with { Right1 = plan.Bounds.Right0 }, lane with { Right0 = plan.Bounds.Right1 }] : [lane];
    }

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
