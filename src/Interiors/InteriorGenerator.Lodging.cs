using UnitSport.Terrain.Format;

namespace UnitSport.Interiors;

/// <summary>
/// The convention's hotel and hostel planned as lodgings (#2342, <see cref="LodgingRules"/>): the wings of the real outline, a corridor along each
/// with the rooms off it, the same stair on every floor. This half turns the rules' rectangles into a plan: rooms with their doorways cut on both
/// sides, the flights round their half landing, the toilets (<see cref="PublicToilets"/>), a doorway for each street door and the windows. The
/// rooms stay rectangles: they are not grown to the outline (<c>FitOutline</c>), so a piece against a wall is against the wall that is drawn.
/// </summary>
public static partial class InteriorGenerator
{
    /// <summary>A public way's headroom and a room door's, m (under the ceiling less a lintel).</summary>
    private const float PublicTop = 2.3f, PrivateTop = 2.05f;

    /// <summary>Plans a lodging in the building's wings, else in the one behind the main door, else in its box; false when none of them holds one.</summary>
    private static bool TryLodging(InteriorLayout l, Footprint fp, Building b, int floors)
    {
        var doors = fp.Doors.Where(d => !d.Vehicle && d.Width > 0).OrderBy(d => d.Slot != fp.Door.Slot).ThenBy(d => d.Slot).ToList();
        var street = doors.Select(d =>
        {
            var at = new Godot.Vector2(d.Position.X, d.Position.Z) - fp.Center;
            var o = new Godot.Vector2(d.Outward.X, d.Outward.Z);
            return new LodgeStreetDoor(d.Slot, at.Dot(fp.AxisU), at.Dot(fp.AxisV), o.Dot(fp.AxisU), o.Dot(fp.AxisV), d.Width);
        }).ToList();
        var box = new LodgeRect(-fp.Width / 2, -fp.Depth / 2, fp.Width / 2, fp.Depth / 2);
        var wings = PlanOutline.Wings(b, fp.Center, fp.AxisU, fp.Width, fp.Depth)?.Select(r => new LodgeRect(r.X0, r.Z0, r.X1, r.Z1)).ToList() ?? [box];
        var tries = new List<List<LodgeRect>> { wings };
        // one wing alone: the biggest first
        tries.AddRange(wings.Count > 1 ? wings.OrderByDescending(w => w.Area).Select(w => new List<LodgeRect> { w }) : []);
        tries.Add([box]);
        foreach (var t in tries)
        {
            if (LodgingRules.Build(l.Type == BuildingType.ConHostel, t, street, floors, l.StoreyHeight, StableHash(l.Key)) is not { } plan) continue;
            Lodge(l, fp, plan, doors);
            if (InteriorValidator.Validate(l).Count == 0) return true;
        }
        l.Floors.Clear();
        l.InnerDoors.Clear();
        l.Entrances.Clear();
        return false;
    }

    /// <summary>
    /// The street doors (<see cref="DoorSpot.Slot"/>) a convention building's plan has a doorway for, null when it is not planned as a lodging. The plan of
    /// <see cref="TryLodging"/>, which no door but the main one shapes: a door it leaves out opened on a staff or sleeping room, or on a piece of the outline no
    /// wing covers, so <see cref="BuildingFootprint"/> does not make it and neither a bot nor a person finds it locked.
    /// </summary>
    internal static HashSet<int>? LodgeServes(Footprint fp, Building b, BuildingType type)
    {
        var (h, n) = Storeys(b);
        var l = new InteriorLayout { Key = fp.Key.ToString(), Kind = b.Kind, Type = type, Width = fp.Width, Depth = fp.Depth, StoreyHeight = h, EntryX = fp.EntryX, DoorHeight = fp.Door.Height };
        if (!TryLodging(l, fp, b, n)) return null;
        return fp.Doors.Where(d => l.EntranceOf(new DoorKey(fp.Key, d.Slot).ToString()) != null).Select(d => d.Slot).ToHashSet();
    }

    private static RoomType LodgeRoomType(LodgeUse u) => u switch
    {
        LodgeUse.Corridor or LodgeUse.Passage => RoomType.Corridor,
        LodgeUse.Stair => RoomType.Stairwell,
        LodgeUse.Lobby => RoomType.Lobby,
        LodgeUse.Dining => RoomType.ConDining,
        LodgeUse.Kitchen => RoomType.GastroKitchen,
        LodgeUse.Ballroom => RoomType.Ballroom,
        LodgeUse.Den => RoomType.DealersHall,
        LodgeUse.Bar => RoomType.ConBar,
        LodgeUse.Lounge => RoomType.FurLounge,
        LodgeUse.Conference => RoomType.Conference,
        LodgeUse.Washroom => RoomType.WC,
        LodgeUse.Showers => RoomType.Bathroom,
        LodgeUse.Office => RoomType.Office,
        LodgeUse.Bedroom => RoomType.Bedroom,
        LodgeUse.Dorm => RoomType.Dorm,
        _ => RoomType.Storage,
    };

    private static void Lodge(InteriorLayout l, Footprint fp, LodgePlan p, List<DoorSpot> doors)
    {
        l.Below = 0;
        l.Floors.Clear();
        l.Lifts.Clear();
        l.InnerDoors.Clear();
        l.Entrances.Clear();
        for (int f = 0; f < p.Floors.Count; f++)
        {
            var floor = new FloorPlan();
            l.Floors.Add(floor);
            foreach (var r in p.Floors[f].Rooms)
                floor.Rooms.Add(new RoomPlan { X0 = r.R.X0, Z0 = r.R.Z0, X1 = r.R.X1, Z1 = r.R.Z1, Type = LodgeRoomType(r.Use), Span = r.Span });
            float clear = l.StoreyHeight - Slab;
            foreach (var d in p.Floors[f].Doors)
            {
                if (d.Hatch)
                {
                    foreach (var (a, b, side) in new[] { (d.A, d.B, (Side)d.Wall), (d.B, d.A, Opposite((Side)d.Wall)) })
                        floor.Rooms[a].Openings.Add(new OpeningPlan { Side = side, Center = d.Center, Width = d.Width, Bottom = 1.0f, Top = Math.Min(2.1f, clear - 0.2f), Kind = OpeningKind.Window, Other = b, Open = true });
                    continue;
                }
                Opening(floor.Rooms, d.A, (Side)d.Wall, d.B, d.Center, d.Width, Math.Min(d.Width > LodgingRules.Private ? PublicTop : PrivateTop, clear - 0.2f), d.Arch ? OpeningKind.Arch : OpeningKind.Door);
            }
            foreach (var s in p.Stairs) LodgeFlights(floor, s, f, p.Floors.Count);
        }
        for (int f = 0; f < p.Floors.Count; f++) LodgeToilets(l, p, f);

        // the street doors' doorways, the main door's first
        foreach (var e in p.Entries)
        {
            var d = doors.First(x => x.Slot == e.Slot);
            var room = l.Floors[0].Rooms[e.Room];
            var side = (Side)e.Wall;
            room.Openings.Add(new OpeningPlan { Side = side, Center = e.Center, Width = e.Width, Top = Math.Min(Math.Max(d.Height, 1.95f), l.ClearOf(room) - 0.15f), Kind = OpeningKind.Entry });
            var (x, z) = WallPoint(room, side, e.Center);
            var (dx, dz) = Dir(side);
            l.Entrances.Add(new EntrancePlan
            {
                Door = new DoorKey(fp.Key, d.Slot).ToString(), X = x, Z = z, InX = -dx, InZ = -dz, Width = e.Width,
                DoorX = d.Position.X, DoorY = d.Position.Y, DoorZ = d.Position.Z, DoorOutX = d.Outward.X, DoorOutZ = d.Outward.Z,
                DoorWidth = d.Width, DoorHeight = d.Height, Hang = d.Hang, Vehicle = d.Vehicle,
            });
        }
        l.EntryX = l.Entrances[0].X;
        l.EntryWidth = l.Entrances[0].Width;
        for (int f = 0; f < p.Floors.Count; f++) LodgeWindows(l, p.Wings, f);
    }

    /// <summary>The stair on floor <paramref name="f"/>: up lane A to the half landing, back over lane B (<see cref="Stair"/>'s way, wider, and along either axis).</summary>
    private static void LodgeFlights(FloorPlan floor, LodgeStair s, int f, int floors)
    {
        float r0 = Math.Min(s.Turn, s.End), r1 = Math.Max(s.Turn, s.End), h0 = Math.Min(s.Foot, s.End), h1 = Math.Max(s.Foot, s.End);
        RectPlan Rect(float a0, float c0, float a1, float c1) => s.AlongX ? new(a0, c0, a1, c1) : new(c0, a0, c1, a1);
        if (f < floors - 1)
        {
            var up = new FlightPlan { X0 = s.A0, X1 = s.A1, ZBottom = s.Foot, ZTop = s.Turn, From = 0, To = 0.5f, Parapet = +1, AlongX = s.AlongX };
            if (floor.Flight == null) floor.Flight = up; else floor.Flights.Add(up);
            floor.Flights.Add(new FlightPlan { X0 = s.B0, X1 = s.B1, ZBottom = s.Turn, ZTop = s.Foot, From = 0.5f, To = 1, Parapet = -1, AlongX = s.AlongX });
            var g = Rect(r0, s.A0, r1, s.B1);
            floor.Landings.Add(new LandingPlan { X0 = g.X0, Z0 = g.Z0, X1 = g.X1, Z1 = g.Z1, Level = 0.5f });
        }
        if (f == 0) return;
        floor.Holes.Add(Rect(h0, s.A0, h1, s.B1));
        if (f == floors - 1) floor.Rails.Add(Rect(s.Foot, s.A0, s.Foot, s.B0));
    }

    /// <summary>The washrooms laid in the strips the rules kept for them, off the corridor; what is left past them a store.</summary>
    private static void LodgeToilets(InteriorLayout l, LodgePlan p, int f)
    {
        var floor = l.Floors[f];
        var rules = p.Floors[f].Rooms;
        for (int i = 0; i < rules.Count; i++)
        {
            if (rules[i].Use != LodgeUse.Washroom) continue;
            var r = rules[i].R;
            var strip = new RectPlan(r.X0, r.Z0, r.X1, r.Z1);
            for (int h = 0; h < rules.Count; h++)
            {
                if (rules[h].Use != LodgeUse.Corridor || Shared(strip, new RectPlan(rules[h].R.X0, rules[h].R.Z0, rules[h].R.X1, rules[h].R.Z1)) is not { } sh || sh.Hi - sh.Lo < 1f) continue;
                int people = f > 0 ? ToiletSizing.SharedFrom : LodgingRules.People(l.Type == BuildingType.ConHostel);
                var (_, left) = PublicToilets(l, floor, h, strip, sh.Side, (r.X0, r.Z0), people, reuse: i);
                if (left != null)
                {
                    int store = Add(floor.Rooms, new RoomPlan { X0 = left.X0, Z0 = left.Z0, X1 = left.X1, Z1 = left.Z1, Type = RoomType.Storage });
                    Opening(floor.Rooms, store, sh.Side, h, AlongX(sh.Side) ? (left.X0 + left.X1) / 2 : (left.Z0 + left.Z1) / 2, InnerDoor, PrivateTop, OpeningKind.Door);
                }
                break;
            }
        }
    }

    /// <summary>Windows on every stretch of wall no other wing stands against (<see cref="AddWindows"/>'s sizes; a corridor's end is lit too).</summary>
    private static void LodgeWindows(InteriorLayout l, List<LodgeRect> wings, int f)
    {
        float clear = l.StoreyHeight - Slab;
        foreach (var r in l.Floors[f].Rooms)
        {
            if (ToiletRoom(r.Type) || r.Type == RoomType.Stairwell) continue;
            for (int s = 0; s < 4; s++)
            {
                var side = (Side)s;
                if (LodgingRules.FacadeFree(wings, new LodgeRect(r.X0, r.Z0, r.X1, r.Z1), (LodgeWall)s, 1.2f) is not var (lo, hi)) continue;
                float len = hi - lo;
                var (width, bottom, top, spacing) = WindowSize(r.Type, false, clear, len);
                if (top - bottom < 0.4f || len < width + 0.6f) continue;
                int count = Math.Max(1, (int)(len / spacing));
                for (int k = 0; k < count; k++)
                {
                    float a = lo + len * k / count + width / 2 + 0.2f, b = lo + len * (k + 1) / count - width / 2 - 0.2f, c = (a + b) / 2;
                    for (float step = 0.3f; Blocked(r, side, c, width) && step < len; step += 0.3f)
                        foreach (float at in new[] { (a + b) / 2 - step, (a + b) / 2 + step })
                            if (at >= a && at <= b && !Blocked(r, side, at, width)) { c = at; break; }
                    if (!Blocked(r, side, c, width))
                        r.Openings.Add(new OpeningPlan { Side = side, Center = c, Width = width, Bottom = bottom, Top = top, Kind = OpeningKind.Window });
                }
            }
        }
    }
}
