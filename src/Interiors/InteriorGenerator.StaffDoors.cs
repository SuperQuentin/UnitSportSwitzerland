using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Interiors;

/// <summary>
/// The staff doors of shops and banks (#3301): every doorway into a staff room of the ground floor gets a leaf with a
/// lock on it (<see cref="DoorLock"/>), a card reader in banks and larger or chain-like shops, a key lock in the others.
/// The staff room is the leaf's room, so from inside it the door always opens (<see cref="StaffDoorLock"/>).
/// </summary>
public static partial class InteriorGenerator
{
    /// <summary>A shop front room this large has a card reader, m².</summary>
    private const float CardArea = 100f;

    private static void StaffDoors(InteriorLayout l)
    {
        if (l.Type is not (BuildingType.None or BuildingType.Bank) || l.Below >= l.Floors.Count) return;
        var rooms = l.Floors[l.Below].Rooms;
        for (int i = 0; i < rooms.Count; i++)
        {
            var staff = rooms[i];
            bool stock = staff.Type is RoomType.Storage or RoomType.Vault;
            // an office or a toilet is a staff room only behind a front room without a corridor
            if (!stock && (staff.Type is not (RoomType.Office or RoomType.WC) || l.GroundPlan == GroundStyle.Corridor)) continue;
            // one way in, or it is not a staff room but a way through: locking it would shut off what lies behind
            if (staff.Openings.Count(o => o.Kind is OpeningKind.Door or OpeningKind.Arch) != 1) continue;
            foreach (var o in staff.Openings)
            {
                if (o.Kind != OpeningKind.Door || o.Other < 0 || o.Other >= rooms.Count) continue;
                var from = rooms[o.Other];
                bool shop = from.Type is RoomType.Shop or RoomType.BankHall;
                // a commercial building's corridor plan: its stockroom or vault off the corridor
                if (!shop && !(stock && (staff.Type == RoomType.Vault || l.Kind == BuildingKind.Commercial || l.GroundPlan != GroundStyle.Corridor) && from.Type is not (RoomType.Storage or RoomType.Vault))) continue;

                var lockKind = LockFor(l, rooms, shop ? from : null);
                int at = l.InnerDoors.FindIndex(d => d.Floor == l.Below && Math.Abs(d.Center - o.Center) < 0.01f && (d.Room == i || d.Room == o.Other));
                var leaf = at >= 0 ? l.InnerDoors[at] : new InnerDoorPlan();
                (leaf.Floor, leaf.Room, leaf.Side, leaf.Center, leaf.Width, leaf.Top, leaf.Unit, leaf.Lock)
                    = (l.Below, i, o.Side, o.Center, o.Width, o.Top, shop ? from.Unit : staff.Unit, lockKind);
                if (at < 0) l.InnerDoors.Add(leaf);
            }
        }
    }

    /// <summary>
    /// The side of its doorway a staff door's reader or key plate hangs on: +1 the doorway frame's +X (up x the
    /// public side's way), -1 the other one, when the first is in a wall, behind furniture or over an opening.
    /// </summary>
    public static int LockSide(InteriorLayout l, InnerDoorPlan d) => LockClear(l, d, 1) || !LockClear(l, d, -1) ? 1 : -1;

    /// <summary>Whether that side has bare wall for it.</summary>
    public static bool LockClear(InteriorLayout l, InnerDoorPlan d, int side)
    {
        var rooms = l.Floors[d.Floor].Rooms;
        var staff = rooms[d.Room];
        // the doorway's middle on the wall, and the way out of the staff room
        var (mid, way) = d.Side switch
        {
            Side.Front => (new Vector2(d.Center, staff.Z0), new Vector2(0, -1)),
            Side.Back => (new Vector2(d.Center, staff.Z1), new Vector2(0, 1)),
            Side.Left => (new Vector2(staff.X0, d.Center), new Vector2(-1, 0)),
            _ => (new Vector2(staff.X1, d.Center), new Vector2(1, 0)),
        };
        var along = new Vector2(way.Y, -way.X) * side;
        var at = mid + along * (d.Width / 2 + LockOff) + way * 0.07f;
        // the public room it hangs in, its whole width clear of that room's side walls
        var room = rooms.FirstOrDefault(r => r != staff && r.Holds(at.X, at.Y));
        if (room == null) return false;
        foreach (float end in new[] { -0.05f - WallInset, 0.05f + WallInset })
        {
            var p = at + along * end;
            if (!room.Holds(p.X, p.Y)) return false;
        }
        bool acrossX = way.Y != 0;
        float wall = acrossX ? mid.Y : mid.X, spot = acrossX ? at.X : at.Y;
        foreach (var o in room.Openings)
        {
            if (o.Edge != null || (o.Side is Side.Front or Side.Back) != acrossX) continue;
            float line = o.Side switch { Side.Front => room.Z0, Side.Back => room.Z1, Side.Left => room.X0, _ => room.X1 };
            if (Math.Abs(line - wall) < 0.3f && Math.Abs(o.Center - spot) < o.Width / 2 + 0.05f) return false;
        }
        var front = at + way * 0.05f;
        return !l.Furniture.Any(f => f.Floor == d.Floor && f.Lift < 1.17f && f.Lift + f.H > 1.03f
            && Math.Abs(f.X - front.X) < ((f.Turns & 1) == 0 ? f.W : f.D) / 2 + 0.04f
            && Math.Abs(f.Z - front.Y) < ((f.Turns & 1) == 0 ? f.D : f.W) / 2 + 0.04f);
    }

    /// <summary>How far past the doorway's jamb the lock's middle is, m.</summary>
    public const float LockOff = 0.09f;

    private static DoorLock LockFor(InteriorLayout l, List<RoomPlan> rooms, RoomPlan? shop)
    {
        if (l.IsBank || rooms.Any(r => r.Type == RoomType.BankHall)) return DoorLock.Card;
        shop ??= rooms.FirstOrDefault(r => r.Type == RoomType.Shop);
        if (shop == null) return DoorLock.Key;
        return shop.Front is ShopFrontKind.Bank or ShopFrontKind.Grocery or ShopFrontKind.Drugstore or ShopFrontKind.Electronics
            or ShopFrontKind.Post || (shop.X1 - shop.X0) * (shop.Z1 - shop.Z0) >= CardArea ? DoorLock.Card : DoorLock.Key;
    }
}
