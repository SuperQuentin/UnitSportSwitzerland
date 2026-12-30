using Godot;

namespace UnitSport.Airports.Terminal;

/// <summary>
/// What must hold of any terminal plan, whatever its outline: the rules the unit tests, the survey and the game's own
/// check read. An empty list is a sound plan.
/// </summary>
public static class TerminalCheck
{
    public static List<string> Problems(TerminalPlan p, TerminalWalk? walk = null)
    {
        var o = new List<string>();
        Overlaps(p, o);
        walk ??= new TerminalWalk(p);
        string Name(int z) => $"{p.Zones[z].Kind} {z} (level {p.Zones[z].Level})";
        var gates = p.Doors.Where(d => d.Kind is DoorKind.Gate or DoorKind.Apron).ToList();
        Vector2 In(TerminalDoor d) => d.At - d.Out * 0.9f;
        bool satellite = p.Role == TerminalRole.Satellite;
        var streets = satellite ? p.Doors.Where(d => d.Ref == "link").ToList() : p.Doors.Where(d => d.Kind == DoorKind.Entrance).ToList();
        if (streets.Count == 0) { o.Add("no way in"); return o; }
        var street = streets[0];
        Vector2 start = In(street);

        // staff included, nothing is walled off
        var all = walk.From(street.Level, start, staff: true);
        // (a workshop entered from the apron, and what is reached from it)
        var apron = p.Doors.Where(d => d.Kind == DoorKind.Staff && d.To < 0).Select(d => walk.From(d.Level, In(d), staff: true)).ToList();
        // (a jet bridge's stairwell is come to from its landing only)
        var down = p.Doors.Where(d => d.Kind == DoorKind.Gate && p.Zones[d.From].Kind == ZoneKind.Landing).Select(d => walk.From(d.Level, In(d))).ToList();
        foreach (var z in p.Zones.Where(z => z.Kind == ZoneKind.Stairwell)) if (!down.Exists(f => f.Reaches(z.Id))) o.Add($"{Name(z.Id)} is not reached from its landing");
        // (nor does one come from the street to the way of who lands where every bridge over it has its stairwell)
        bool Landed(TerminalZone z) => (z.Kind == ZoneKind.WayOut || z.Parent >= 0 && p.Zones[z.Parent].Kind == ZoneKind.WayOut) && down.Exists(f => f.Reaches(z.Id));
        foreach (var z in p.Zones.Where(z => z.Kind != ZoneKind.Stairwell))
            if (!z.Patch && !all.Reaches(z.Id) && !Landed(z) && !apron.Any(f => f.Reaches(z.Id))) o.Add($"{Name(z.Id)} is not reached");
        // a passenger: from the street to every gate, and from every gate to the street
        var walker = walk.From(street.Level, start);
        foreach (var z in p.Zones)
            if (!z.Patch && z.Access != Access.Staff && z.Kind is not (ZoneKind.Staff or ZoneKind.Stairwell) && !walker.Reaches(z.Id) && !Landed(z)) o.Add($"{Name(z.Id)} is not reached by a passenger");
        foreach (var d in gates)
            if (!float.IsFinite(walker.To(d.Level, In(d)))) o.Add($"gate {d.Ref} is not reached from the street");
        foreach (var d in streets)
            if (!float.IsFinite(walker.To(d.Level, In(d)))) o.Add($"entrance {d.Ref} is cut off");
        foreach (var d in gates)
        {
            var back = walk.From(d.Level, In(d));
            if (!float.IsFinite(back.To(street.Level, start))) o.Add($"gate {d.Ref}: no way out to the street");
            foreach (var g in gates)
                if (g != d && !float.IsFinite(back.To(g.Level, In(g)))) { o.Add($"gate {d.Ref}: no connection to gate {g.Ref}"); break; }
        }
        if (satellite) return o;
        // to every cabin to another building past security, and from it to the street
        foreach (var s in p.Stations)
        {
            var d = p.Doors[s.Door];
            if (!float.IsFinite(walker.To(d.Level, In(d)))) o.Add($"the cabin to {s.Way.Name} is not reached from the street");
            if (!float.IsFinite(walk.From(d.Level, In(d)).To(street.Level, start))) o.Add($"the cabin to {s.Way.Name}: no way out to the street");
        }
        // security is the only way airside, for who comes from the street and for who has arrived
        var sneak = walk.From(street.Level, start, shut: z => z.Kind == ZoneKind.Security);
        foreach (var z in p.Zones)
            if (!z.Patch && z.Kind != ZoneKind.Security && z.Access is Access.Airside or Access.International && sneak.Reaches(z.Id)) o.Add($"{Name(z.Id)} is reached round security");
        foreach (var r in p.Zones.Where(z => z.Kind == ZoneKind.Reclaim && z.IsHall))
        {
            var door = p.Doors.First(d => d.From == r.Id && d.Ref == "customs");
            var arrived = walk.From(r.Level, In(door), shut: z => z.Kind == ZoneKind.Security);
            foreach (var z in p.Zones)
                if (!z.Patch && z.Kind != ZoneKind.Security && z.Access is Access.Airside or Access.International && arrived.Reaches(z.Id)) o.Add($"from reclaim back to {Name(z.Id)}");
        }
        // the border is crossed only at the border
        var abroad = p.Zones.Where(z => z.Access == Access.International && z.Kind != ZoneKind.PassportOut && z.IsHall).ToList();
        if (abroad.Count > 0)
        {
            var home = walk.From(street.Level, start, shut: z => z.Kind == ZoneKind.PassportOut);
            foreach (var z in abroad) if (home.Reaches(z.Id)) o.Add($"{Name(z.Id)} is reached round the border");
        }
        // of two countries: each has all a terminal has, and one goes over only by the doors between them (#3027)
        if (p.Second is { } two)
        {
            foreach (string? land in new[] { null, two.Country })
            {
                bool Its(int zone) => p.Zones[zone].Land == land;
                string name = land ?? two.Home;
                if (!p.Doors.Exists(d => d.Kind == DoorKind.Entrance && Its(d.From))) o.Add($"{name}: no entrance");
                foreach (var kind in new[] { AnchorKind.Desk, AnchorKind.Lane, AnchorKind.Belt }) if (!p.Anchors.Exists(a => a.Kind == kind && Its(a.Zone))) o.Add($"{name}: no {kind}");
                if (!p.Gates.Exists(g => Its(g.Zone))) o.Add($"{name}: no gate");
            }
            foreach (var d in p.Doors.Where(d => d.From >= 0 && d.To >= 0 && p.Zones[d.From].Land != p.Zones[d.To].Land))
                if (d.Ref != TerminalPlan.Between) o.Add($"{Name(d.From)} opens on {Name(d.To)} of another country");
            foreach (var side in new[] { Access.Landside, Access.Airside })
                if (!p.Doors.Exists(d => d.Ref == TerminalPlan.Between && p.Zones[d.From].Access == side && p.Zones[d.To].Access == side)) o.Add($"no door between the countries {(side == Access.Landside ? "before" : "past")} security");
        }
        return o;
    }

    private static void Overlaps(TerminalPlan p, List<string> o)
    {
        foreach (var level in p.Levels)
        {
            var halls = p.Zones.Where(z => z.Level == level.Index && z.IsHall).ToList();
            float sum = halls.Sum(z => z.Area);
            if (!level.Mezzanine && Math.Abs(sum - p.Outline.Area) > 0.02f * p.Outline.Area)
                o.Add(FormattableString.Invariant($"level {level.Index}: halls cover {sum:F0} m² of {p.Outline.Area:F0}"));
            var rooms = p.Zones.Where(z => z.Level == level.Index && !z.IsHall).ToList();
            for (int i = 0; i < rooms.Count; i++)
            {
                var a = rooms[i];
                var r = a.Room!.Value;
                foreach (var c in new[] { new Vector2(r.X0, r.Z0), new(r.X1, r.Z0), new(r.X1, r.Z1), new(r.X0, r.Z1) })
                {
                    var q = a.Frame.Out(c + (r.Center - c).Clamp(-0.1f, 0.1f));
                    if (!p.Zones[a.Parent].Holds(q)) { o.Add($"{a.Kind} {a.Id} stands outside its hall"); break; }
                }
                for (int j = i + 1; j < rooms.Count; j++)
                    if (TerminalPlanner.Meet(a.Frame, r.Grow(-0.26f), rooms[j].Frame, rooms[j].Room!.Value.Grow(-0.26f))) o.Add($"{a.Kind} {a.Id} overlaps {rooms[j].Kind} {rooms[j].Id}");
                foreach (var l in p.Links)
                    if (l.UpperZone != a.Id && (l.LowerLevel == level.Index || l.Hole && l.UpperLevel == level.Index)
                        && TerminalPlanner.Meet(a.Frame, r.Grow(-0.26f), l.Frame, new Rect(-l.Width / 2, 0, l.Width / 2, l.Run).Grow(-0.26f))) o.Add($"{a.Kind} {a.Id} stands on a {l.Kind}");
            }
        }
    }

    /// <summary>Of a passenger level's floor, how much belongs to a named use: rooms, lounges, controls, halls with something in them.</summary>
    public static float Used(TerminalPlan p)
    {
        float total = 0, idle = 0;
        foreach (var z in p.Zones.Where(z => z.IsHall && !p.Levels[z.Level].Mezzanine))
        {
            total += z.Area;
            // a big hall nothing stands in
            if (z.Access != Access.Staff && z.Area > 300 && !p.Anchors.Any(a => a.Zone == z.Id && a.Kind != AnchorKind.Speaker) && !p.Zones.Any(q => q.Parent == z.Id)) idle += z.Area;
        }
        return total > 0 ? 1 - idle / total : 0;
    }
}
