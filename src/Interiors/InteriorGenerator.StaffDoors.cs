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
            if (!stock && (staff.Type is not (RoomType.Office or RoomType.WC) || l.GroundPlan == GroundPlan.Corridor)) continue;
            // one way in, or it is not a staff room but a way through: locking it would shut off what lies behind
            if (staff.Openings.Count(o => o.Kind is OpeningKind.Door or OpeningKind.Arch) != 1) continue;
            foreach (var o in staff.Openings)
            {
                if (o.Kind != OpeningKind.Door || o.Other < 0 || o.Other >= rooms.Count) continue;
                var from = rooms[o.Other];
                bool shop = from.Type is RoomType.Shop or RoomType.BankHall;
                // a commercial building's corridor plan: its stockroom or vault off the corridor
                if (!shop && !(stock && (l.Kind == BuildingKind.Commercial || l.GroundPlan != GroundPlan.Corridor) && from.Type is not (RoomType.Storage or RoomType.Vault))) continue;

                var lockKind = LockFor(l, rooms, shop ? from : null);
                int at = l.InnerDoors.FindIndex(d => d.Floor == l.Below && Math.Abs(d.Center - o.Center) < 0.01f && (d.Room == i || d.Room == o.Other));
                var leaf = at >= 0 ? l.InnerDoors[at] : new InnerDoorPlan();
                (leaf.Floor, leaf.Room, leaf.Side, leaf.Center, leaf.Width, leaf.Top, leaf.Unit, leaf.Lock)
                    = (l.Below, i, o.Side, o.Center, o.Width, o.Top, shop ? from.Unit : staff.Unit, lockKind);
                if (at < 0) l.InnerDoors.Add(leaf);
            }
        }
    }

    private static DoorLock LockFor(InteriorLayout l, List<RoomPlan> rooms, RoomPlan? shop)
    {
        if (l.IsBank || rooms.Any(r => r.Type == RoomType.BankHall)) return DoorLock.Card;
        shop ??= rooms.FirstOrDefault(r => r.Type == RoomType.Shop);
        if (shop == null) return DoorLock.Key;
        return shop.Front is ShopFrontKind.Bank or ShopFrontKind.Grocery or ShopFrontKind.Drugstore or ShopFrontKind.Electronics
            or ShopFrontKind.Post || (shop.X1 - shop.X0) * (shop.Z1 - shop.Z0) >= CardArea ? DoorLock.Card : DoorLock.Key;
    }
}
