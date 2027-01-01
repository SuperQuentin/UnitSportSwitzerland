using UnitSport.Terrain.Format;

namespace UnitSport.Interiors;

/// <summary>
/// A shop's or a bank's ground floor without the corridor through it (#3301): the street door opens into one front
/// room across the whole width, the staff rooms stand behind it, and the stair has a small lobby of its own at the
/// back, so upper floors never lie behind a staff door. The core keeps its place; only the ground floor changes.
/// </summary>
public static partial class InteriorGenerator
{
    /// <summary>
    /// The ground plan without the corridor: where the front room ends, which plan it is, and for a side office which
    /// side of the core is open to it.
    /// </summary>
    private sealed record OpenPlan(float Split, GroundStyle Plan, bool OpenRight = false);

    /// <summary>A side office's wall between the hall and the shop must open at least this wide, m.</summary>
    private const float SideArch = 1.5f;

    /// <summary>
    /// The plan without the corridor for this footprint, or null: the corridor plan, as a minority and wherever no
    /// other fits (<see cref="InteriorLayout.CorridorWhy"/> says why).
    /// </summary>
    private static OpenPlan? OpenGroundOf(InteriorLayout l, Footprint fp, float split, bool stair, float runZ0, float c0, float c1)
    {
        float hw = l.Width / 2, hd = l.Depth / 2;
        bool left = c0 + hw >= 2.0f, right = hw - c1 >= 2.0f;
        var extra = fp.Extra.Select(d =>
        {
            var p = new Godot.Vector2(d.Position.X, d.Position.Z) - fp.Center;
            return (U: p.Dot(fp.AxisU), V: p.Dot(fp.AxisV), d.Unit);
        }).ToList();

        OpenPlan? plan = null;
        // staff rooms across the back: 3.5 m of front room (the clear floor inside the door and a served counter), and no
        // other street door that would arrive at the back
        if (split + hd >= 3.5f && hd - split >= 2.2f && l.Width >= 3.5f && (!stair || left || right)
            && !extra.Any(d => d.Unit || d.V > split - 1.2f))
            plan = new OpenPlan(split, !stair ? GroundStyle.Small
                : !(left && right) || Core.Fnv.Unit(l.Key + "|backcorner") < 0.45 ? GroundStyle.CornerOffice : GroundStyle.OpenFront);
        else if (!left || !right)
            l.CorridorWhy = "no room on both sides of the core";
        else
        {
            // too shallow for rooms behind: the front is the core and one side joined, the other side the staff room.
            // No wall opens beside a stair run, so only the walkway side (right) is free over the whole depth
            bool leftOk = (stair ? runZ0 + hd : l.Depth) - 0.4f >= SideArch, rightOk = l.Depth - 0.4f >= SideArch;
            // the wider side is the shop or the hall, unless a second street door would then arrive in the staff room
            bool wider = hw - c1 >= c0 + hw;
            foreach (bool openRight in new[] { wider, !wider })
                if ((openRight ? rightOk : leftOk) && !extra.Any(d => d.Unit || (openRight ? d.U < c0 : d.U > c1)))
                {
                    plan = new OpenPlan(-hd, GroundStyle.SideOffice, openRight);
                    break;
                }
            if (plan == null) l.CorridorWhy = !leftOk && !rightOk ? "no wall to open 1.5 m wide" : "a second street door on the staff side";
        }
        if (plan == null) return null;
        l.OpenFits = true;
        // the corridor stays as a minority
        if (Core.Fnv.Unit(l.Key + "|groundplan") >= 0.22) return plan;
        l.CorridorWhy = "the dice";
        return null;
    }

    /// <summary>
    /// A shallow building's ground floor (the core, room 0, keeps its full depth, the street door and the stair): the
    /// shop or bank hall on one side, open to it through a wide arch, the staff room on the other behind a door.
    /// </summary>
    private static void SideOffice(InteriorLayout l, FloorPlan floor, OpenPlan plan, bool bank, List<(float, float)> walkLeft,
        List<(float, float)> walkRight, float c0, float c1, float clear)
    {
        float hw = l.Width / 2, hd = l.Depth / 2;
        var left = new RectPlan(-hw, -hd, c0, hd);
        var right = new RectPlan(c1, -hd, hw, hd);
        var rooms = floor.Rooms;
        RoomPlan Room(RectPlan r, RoomType type) => new() { X0 = r.X0, Z0 = r.Z0, X1 = r.X1, Z1 = r.Z1, Type = type, Unit = bank ? -1 : 0 };
        rooms.Add(Room(plan.OpenRight ? right : left, bank ? RoomType.BankHall : RoomType.Shop));
        rooms.Add(Room(plan.OpenRight ? left : right, bank ? RoomType.Vault : RoomType.Storage));

        var (a0, a1) = (plan.OpenRight ? walkRight : walkLeft)[0];
        AddDoor(rooms, new Edge(0, 1, plan.OpenRight ? Side.Right : Side.Left, a0, a1), clear);
        foreach (var o in new[] { rooms[0].Openings[^1], rooms[1].Openings[^1] })
        {
            o.Kind = OpeningKind.Arch;
            (o.Center, o.Width, o.Top) = ((a0 + a1) / 2, a1 - a0 - 0.4f, Math.Min(2.4f, clear - 0.15f));
        }
        // the staff door as far back as the wall lets it
        var (s0, s1) = (plan.OpenRight ? walkLeft : walkRight)[0];
        AddDoor(rooms, new Edge(0, 2, plan.OpenRight ? Side.Left : Side.Right, Math.Max(s0, s1 - 1.8f), s1), clear);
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
            bool open = plan.Plan == GroundStyle.CornerOffice && i == 1;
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
