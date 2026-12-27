using Godot;
using UnitSport.Airports.Terminal;
using UnitSport.Terrain.Format;

namespace UnitSport.Interiors;

/// <summary>
/// A terminal's rooms (#2579): each shop, restaurant, toilet and office of a <see cref="TerminalPlan"/> as an interior of
/// one room in its own frame, planned and furnished by the same rules as any building's.
/// </summary>
public static partial class InteriorGenerator
{
    /// <summary>What a room of a zone's kind is furnished as; the choice among several from the room's own key.</summary>
    private static RoomType TerminalType(TerminalZone z, uint roll) => z.Kind switch
    {
        ZoneKind.Food => (roll % 5) switch { 0 => RoomType.BarRoom, 1 => RoomType.FastFoodRoom, 2 => RoomType.Pizzeria, _ => RoomType.CafeRoom },
        ZoneKind.Shop or ZoneKind.DutyFree => RoomType.Shop,
        ZoneKind.KidsArea => RoomType.Playroom,
        ZoneKind.Lounge => RoomType.CafeRoom,
        ZoneKind.Staff => (roll % 4) switch { 0 => RoomType.BreakRoom, 1 => RoomType.LockerRoom, _ => RoomType.Office },
        _ => RoomType.Lobby,
    };

    /// <summary>
    /// The layout of a terminal's room in the room's frame (its <see cref="TerminalZone.Room"/>'s own x and z), and for
    /// toilets the strip its real rooms are in: the hall they open on is only there to be planned against.
    /// </summary>
    internal static (InteriorLayout Layout, bool Toilets) TerminalRoom(TerminalPlan plan, TerminalZone z)
    {
        var r = z.Room!.Value;
        string key = $"terminal|{plan.Key}|{z.Id}";
        uint roll = (uint)StableHash(key);
        var l = new InteriorLayout
        {
            Key = key, InPlace = true, Kind = BuildingKind.Commercial, Type = BuildingType.None,
            Width = r.W, Depth = r.D, StoreyHeight = z.Clear + Slab,
        };
        var floor = new FloorPlan();
        l.Floors.Add(floor);
        var doors = plan.Doors.Where(d => d.Level == z.Level && (d.From == z.Id || d.To == z.Id)).ToList();
        if (z.Kind == ZoneKind.Toilets && doors.Count > 0)
        {
            var (side, at, _) = OnSide(doors[0]);
            var strip = new RectPlan(r.X0, r.Z0, r.X1, r.Z1);
            var host = side switch
            {
                Side.Front => new RectPlan(r.X0, r.Z0 - 4, r.X1, r.Z0),
                Side.Back => new RectPlan(r.X0, r.Z1, r.X1, r.Z1 + 4),
                Side.Left => new RectPlan(r.X0 - 4, r.Z0, r.X0, r.Z1),
                _ => new RectPlan(r.X1, r.Z0, r.X1 + 4, r.Z1),
            };
            var hall = new RoomPlan { Type = RoomType.Lobby };
            SetRect(hall, host);
            floor.Rooms.Add(hall);
            var (set, rest) = PublicToilets(l, floor, 0, strip, side, (r.X0, r.Z0), Math.Max(20, (int)(r.Area * 5)));
            if (set.Set != ToiletSet.None)
            {
                if (rest != null)
                {
                    var store = new RoomPlan { Type = RoomType.Storage };
                    SetRect(store, rest);
                    floor.Rooms.Add(store);
                }
                Furnish(l, new Random((int)(roll & 0x7fffffff)));
                return (l, true);
            }
            floor.Rooms.Clear();
        }
        var room = new RoomPlan { X0 = r.X0, Z0 = r.Z0, X1 = r.X1, Z1 = r.Z1, Type = TerminalType(z, roll) };
        floor.Rooms.Add(room);
        foreach (var d in doors)
        {
            var (side, at, across) = OnSide(d);
            float lo = (across ? r.X0 : r.Z0) + 0.15f, hi = (across ? r.X1 : r.Z1) - 0.15f;
            float a = Math.Max(lo, at - d.Width / 2), b = Math.Min(hi, at + d.Width / 2);
            room.Openings.Add(new OpeningPlan { Side = side, Center = (a + b) / 2, Width = b - a, Top = Math.Min(d.Height, z.Clear - 0.2f), Kind = OpeningKind.Arch });
        }
        // what a counter hall's desks leave is not a lobby's sofas: those rooms get theirs with the terminal's furniture
        if (z.Kind is not (ZoneKind.TicketOffice or ZoneKind.CarRental or ZoneKind.Prayer)) Furnish(l, new Random((int)(roll & 0x7fffffff)));
        return (l, false);

        (Side Side, float At, bool Across) OnSide(TerminalDoor d)
        {
            var p = z.Frame.In(d.At);
            float front = Math.Abs(p.Y - r.Z0), back = Math.Abs(p.Y - r.Z1), left = Math.Abs(p.X - r.X0), right = Math.Abs(p.X - r.X1);
            float m = Math.Min(Math.Min(front, back), Math.Min(left, right));
            return m == front ? (Side.Front, p.X, true) : m == back ? (Side.Back, p.X, true) : m == left ? (Side.Left, p.Y, false) : (Side.Right, p.Y, false);
        }
    }
}
