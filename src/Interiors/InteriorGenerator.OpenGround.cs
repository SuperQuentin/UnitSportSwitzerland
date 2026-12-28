using UnitSport.Terrain.Format;

namespace UnitSport.Interiors;

/// <summary>
/// A shop's or a bank's ground floor without the corridor through it (#3301): the street door opens into one front
/// room across the whole width, the staff rooms stand behind it, and the stair has a small lobby of its own at the
/// back, so upper floors never lie behind a staff door. The core keeps its place; only the ground floor changes.
/// </summary>
public static partial class InteriorGenerator
{
    /// <summary>Where the front room ends, which plan it is, and whether one back corner is left open to the front.</summary>
    private sealed record OpenPlan(float Split, GroundPlan Plan);

    /// <summary>The open plan for this footprint, or null: the corridor plan, as a minority and wherever this one does not fit.</summary>
    private static OpenPlan? OpenGroundOf(InteriorLayout l, Footprint fp, float split, bool stair, float c0, float c1)
    {
        float hw = l.Width / 2, hd = l.Depth / 2;
        bool left = c0 + hw >= 2.0f, right = hw - c1 >= 2.0f;
        // 3.5 m of front room: the clear floor inside the door and a served counter
        if (split + hd < 3.5f || hd - split < 2.2f || l.Width < 3.5f || stair && !left && !right) return null;
        // another street door at the back or in a side's back would arrive in a staff room
        foreach (var d in fp.Extra)
        {
            var p = new Godot.Vector2(d.Position.X, d.Position.Z) - fp.Center;
            if (p.Dot(fp.AxisV) > split - 1.2f || d.Unit) return null;
        }
        l.OpenFits = true;
        // the corridor stays as a minority
        if (Core.Fnv.Unit(l.Key + "|groundplan") < 0.22) return null;
        var plan = !stair ? GroundPlan.Small
            : !(left && right) || Core.Fnv.Unit(l.Key + "|backcorner") < 0.45 ? GroundPlan.CornerOffice : GroundPlan.OpenFront;
        return new OpenPlan(split, plan);
    }

    /// <summary>
    /// The rooms round the stair's lobby (already room 0 when there is a stair): the front room, then the staff rooms
    /// behind it, each with its one door off the front. A corner office has one staff room; the other back corner is
    /// open to the front through a wide arch.
    /// </summary>
    private static void OpenGround(InteriorLayout l, FloorPlan floor, OpenPlan plan, bool bank, bool stair, float c0, float c1,
        float entry, float doorway, float clear)
    {
        float hw = l.Width / 2, hd = l.Depth / 2, z = plan.Split;
        l.EntryX = entry;
        l.EntryWidth = doorway;
        var rooms = floor.Rooms;
        var backs = new List<(float X0, float X1)>();
        if (!stair) backs.Add((-hw, hw));
        else
        {
            // a back side too thin for a room joins the stair's lobby
            if (c0 + hw >= 2.0f) backs.Add((-hw, c0)); else rooms[0].X0 = -hw;
            if (hw - c1 >= 2.0f) backs.Add((c1, hw)); else rooms[0].X1 = hw;
            backs.Sort((a, b) => (b.X1 - b.X0).CompareTo(a.X1 - a.X0));
        }

        var front = new RoomPlan { X0 = -hw, Z0 = -hd, X1 = hw, Z1 = z, Type = bank ? RoomType.BankHall : RoomType.Shop, Unit = bank ? -1 : 0 };
        front.Openings.Add(new OpeningPlan
        {
            Side = Side.Front, Center = entry, Width = doorway, Bottom = 0, Top = Math.Min(2.2f, clear - 0.15f), Kind = OpeningKind.Entry,
        });

        void Join(int at, float x0, float x1) => AddDoor(rooms, new Edge(rooms.IndexOf(front), at, Side.Back, x0, x1), clear);

        if (!stair)
        {
            // the staff room is room 0 here: a room 0 of two has no windows on the street side
            rooms.Add(new RoomPlan { X0 = -hw, Z0 = z, X1 = hw, Z1 = hd, Type = bank ? RoomType.Vault : RoomType.Storage, Unit = front.Unit });
            rooms.Add(front);
            Join(0, -hw, hw);
            return;
        }
        rooms.Add(front);
        var lobby = rooms[0];
        Join(0, lobby.X0, lobby.X1);
        for (int i = 0; i < backs.Count; i++)
        {
            var (x0, x1) = backs[i];
            bool open = plan.Plan == GroundPlan.CornerOffice && i == 1;
            var type = bank ? i == 0 ? RoomType.Vault : RoomType.Office
                : i == 0 ? RoomType.Storage : open ? RoomType.Lobby : x1 - x0 < 2.6f ? RoomType.WC : RoomType.Office;
            rooms.Add(new RoomPlan { X0 = x0, Z0 = z, X1 = x1, Z1 = hd, Type = type, Unit = front.Unit });
            int at = rooms.Count - 1;
            Join(at, x0, x1);
            if (!open) continue;
            // a wide opening instead of a door
            foreach (var room in new[] { front, rooms[at] })
                foreach (var o in room.Openings)
                    if (o.Kind == OpeningKind.Door && (room == rooms[at] ? o.Other == 1 : o.Other == at))
                    {
                        o.Kind = OpeningKind.Arch;
                        o.Width = x1 - x0 - 0.4f;
                        o.Center = (x0 + x1) / 2;
                        o.Top = Math.Min(2.4f, clear - 0.15f);
                    }
        }
    }
}
