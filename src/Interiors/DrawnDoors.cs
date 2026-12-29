using UnitSport.Terrain.Format;

namespace UnitSport.Interiors;

/// <summary>
/// The street doors of a building whose interior is drawn (<see cref="HouseLayouts"/>, #3269): the drawing says what is inside.
/// A shop or a restaurant the map has there keeps its door, its front and its sign only where the drawing has a room for it on the
/// ground floor (a <c>Shop</c>; a restaurant, café, bar or club room, one venue a room); else its own door goes, and the main door
/// is a plain house door. The doors left keep their slots, so a door's key is the same wherever the drawing is not known.
/// </summary>
public static class DrawnDoors
{
    /// <summary>A room guests eat, drink or dance in: what a drawing marks a restaurant's room with.</summary>
    public static bool IsGuestRoom(RoomType t) => t is RoomType.Gaststube or RoomType.Pizzeria or RoomType.CafeRoom or RoomType.FastFoodRoom
        or RoomType.KebabRoom or RoomType.BarRoom or RoomType.PubRoom or RoomType.ClubRoom;

    /// <summary>Whether a unit's own door may open into a room of this type in a drawn house.</summary>
    public static bool Fits(DoorSpot d, RoomType room) => d.Venue > 0 ? IsGuestRoom(room) : room == RoomType.Shop;

    /// <summary>One building's doors, the main one first or left out, as its drawing leaves them.</summary>
    public static List<DoorSpot> Of(HouseLayout house, IEnumerable<DoorSpot> doors)
    {
        int guests = 0;
        bool shop = false;
        foreach (var r in house.Floors.Where(f => f.Level == 0).SelectMany(f => f.Rooms))
            if (Enum.TryParse<RoomType>(r.Type, out var t)) { if (IsGuestRoom(t)) guests++; shop |= t == RoomType.Shop; }
        var venues = new HashSet<int>();
        var kept = new List<DoorSpot>();
        foreach (var d in doors)
        {
            bool held = d.Venue > 0 ? venues.Contains(d.Venue) || venues.Count < guests && venues.Add(d.Venue)
                : !(d.Unit || d.Bank || d.Shop != Loot.ShopType.None || d.Span > 0) || shop && !d.Bank;
            if (held) kept.Add(d);
            else if (!d.Unit || d.Slot == 0)
                kept.Add(d with { Venue = 0, WholeHall = false, Bank = false, Shop = Loot.ShopType.None, Span = 0f, FrontTop = 0f, Front = ShopFrontKind.None });
        }
        return kept;
    }

    /// <summary>A tile's doors with those of its drawn houses as their drawings leave them (the same array when there is none).</summary>
    public static DoorSpot[] Openable(BuildingTile tile, DoorSpot[] doors)
    {
        Dictionary<int, HouseLayout>? drawn = null;
        foreach (var d in doors)
            if ((d.Unit || d.Venue > 0 || d.Span > 0 || d.Bank || d.Shop != Loot.ShopType.None) && d.Index >= 0 && d.Index < tile.Buildings.Count
                && drawn?.ContainsKey(d.Index) != true && tile.Buildings[d.Index].Egid is var egid and not 0
                // "": the planner could not use the drawing, and the building is as if it had none
                && HouseLayouts.HashFor(egid) != "" && HouseLayouts.For(egid) is { } h)
                (drawn ??= new())[d.Index] = h;
        if (drawn == null) return doors;
        var kept = new List<DoorSpot>(doors.Length);
        var done = new HashSet<int>();
        foreach (var d in doors)
            if (!drawn.TryGetValue(d.Index, out var h)) kept.Add(d);
            else if (done.Add(d.Index)) kept.AddRange(Of(h, doors.Where(x => x.Index == d.Index)));
        return kept.ToArray();
    }
}
