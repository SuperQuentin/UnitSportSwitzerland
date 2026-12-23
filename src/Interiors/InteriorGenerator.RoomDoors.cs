using UnitSport.Core;

namespace UnitSport.Interiors;

/// <summary>
/// Leaves in the doorways between rooms (#2342, playtest of 22 Dec 2026, note 7: "add doors to rooms to hide the content of rooms and optimize it"):
/// a building with room doors has an <see cref="InnerDoorPlan"/> in every doorway of its plan, and draws only the rooms its open doors lead to
/// (<see cref="RoomSight"/>). Nothing here is the convention's own; it is switched on for its hotel alone (<see cref="HasRoomDoors"/>).
/// </summary>
public static partial class InteriorGenerator
{
    /// <summary><c>--roomdoors off</c>: the hotel as it was, no leaves and every room drawn, to measure against; <c>all</c>: every building has them (the checks, on a
    /// fixture that has no hotel).</summary>
    private static readonly string RoomDoors = CmdArgs.Value("--roomdoors") ?? "";

    /// <summary>The flag in a plan's fingerprint: a stored plan of a run without it is another plan.</summary>
    private static string RoomDoorsPrint => RoomDoors.Length > 0 ? $" roomdoors={RoomDoors}" : "";

    /// <summary>Whether the doorways inside a building have leaves, which shut by themselves and hide the rooms behind them.</summary>
    public static bool HasRoomDoors(InteriorLayout l) => RoomDoors == "all" || l.Type == BuildingType.ConHotel && RoomDoors != "off";

    /// <summary>
    /// A leaf (a pair in a public doorway) in every doorway between two rooms that has none yet, swinging into the room and never into the corridor. Arches
    /// (the lobby, the stairs, the passages between wings) stay open. After the furniture: every doorway's clearance (<see cref="Clearance"/>, 1.1 m) holds
    /// the swing already, so no piece moves.
    /// </summary>
    private static void AddRoomDoors(InteriorLayout l)
    {
        // a public toilet has its leaves already: one that would swing into a fitting hangs on the wall's other side
        foreach (var d in l.InnerDoors)
        {
            var rooms = l.Floors[d.Floor].Rooms;
            if (InTheSwing(l, d) == null || rooms[d.Room].Openings.Find(o => o.Kind == OpeningKind.Door && o.Side == d.Side && Math.Abs(o.Center - d.Center) < 0.01f) is not { Other: >= 0 } way) continue;
            var (room, side) = (d.Room, d.Side);
            (d.Room, d.Side) = (way.Other, Opposite(side));
            if (InTheSwing(l, d) != null) (d.Room, d.Side) = (room, side);
        }
        for (int f = 0; f < l.Floors.Count; f++)
        {
            var rooms = l.Floors[f].Rooms;
            for (int i = 0; i < rooms.Count; i++)
                foreach (var o in rooms[i].Openings)
                {
                    if (o.Kind != OpeningKind.Door || o.Edge != null || o.Other < 0 || o.Other >= rooms.Count) continue;
                    // each doorway is an opening of both its rooms: the leaf belongs to the one it swings into
                    var other = rooms[o.Other];
                    if (rooms[i].Type == RoomType.Elevator || other.Type == RoomType.Elevator) continue;   // a lift has its own doors
                    bool halls = Circulation(rooms[i].Type), theirs = Circulation(other.Type);
                    if (halls != theirs ? halls : (rooms[i].Area, i).CompareTo((other.Area, o.Other)) > 0) continue;
                    if (l.InnerDoors.Any(d => d.Floor == f && Math.Abs(d.Center - o.Center) < 0.01f
                            && (d.Room == i && d.Side == o.Side || d.Room == o.Other && d.Side == Opposite(o.Side)))) continue;
                    l.InnerDoors.Add(new InnerDoorPlan { Floor = f, Room = i, Side = o.Side, Center = o.Center, Width = o.Width, Top = o.Top, Unit = -1 });
                }
        }
    }

    /// <summary>What stands in the way of a room door's leaf as it swings into its room; null when nothing does.</summary>
    internal static FurniturePlan? InTheSwing(InteriorLayout l, InnerDoorPlan d)
    {
        var sweep = SwingOf(l, d);
        foreach (var p in l.Furniture)
        {
            if (p.Floor != d.Floor || p.Lift >= d.Top || p.Lift + p.H < 0.05f) continue;
            bool turned = p.Turns % 2 == 1;
            float w = (turned ? p.D : p.W) / 2, dp = (turned ? p.W : p.D) / 2;
            if (sweep.Overlaps(new RectPlan(p.X - w, p.Z - dp, p.X + w, p.Z + dp), 0.05f)) return p;
        }
        return null;
    }

    /// <summary>The floor a room door's leaf (or its pair) swings over, in the room it opens into.</summary>
    internal static RectPlan SwingOf(InteriorLayout l, InnerDoorPlan d)
    {
        var (at, outward) = InteriorManager.InnerDoorway(l, d);
        float reach = DoorLeaf.RoomLeafWidth(d.Width), half = d.Width / 2;
        bool alongX = outward.X == 0;
        float cx = at.X - outward.X * reach / 2, cz = at.Z - outward.Z * reach / 2, hx = alongX ? half : reach / 2, hz = alongX ? reach / 2 : half;
        return new RectPlan(cx - hx, cz - hz, cx + hx, cz + hz);
    }

    private static bool Circulation(RoomType t) => t is RoomType.Corridor or RoomType.Hall or RoomType.Lobby or RoomType.Stairwell;
}
