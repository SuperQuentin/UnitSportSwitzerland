using System.Globalization;
using Godot;

namespace UnitSport.Airports.Terminal;

/// <summary>
/// A terminal of two countries (#3027): the building is cut in two, each part is planned by the same rules as any terminal, and
/// the two are put together again with a wall between them. So the sector has its own entrance, desks, security, gates and belt, and nothing
/// here says what a terminal is. The wall has two doors: one before security, one past it, where a flight of the other part is reached.
/// </summary>
public static partial class TerminalPlanner
{
    /// <summary>The door in the border: as wide as this, metres.</summary>
    private const float BorderDoor = 4, BorderDoorHigh = 2.8f;

    /// <summary>The plan of both parts, or null and why the building stays one country's.</summary>
    private static TerminalPlan? Two(TerminalInput input, bool toilets, out string? why, bool flat = false, bool mixed = false)
    {
        var whole = new Work(input) { Flat = flat };
        why = whole.Halve(out var ours, out var theirs);
        if (why != null) return null;
        var (a, b) = (new Work(ours!) { ToiletsFirst = toilets, Flat = flat, Mixed = mixed }, new Work(theirs!) { ToiletsFirst = toilets, Flat = flat, Mixed = mixed });
        if ((a.Begin() ?? b.Begin() ?? Work.Join(a, b)) is { } bad) { why = bad; return null; }
        var both = whole.Together(a, b, input.Second!);
        // (both parts have the same floors: what one has no way up to, neither has)
        if (!flat && (a.CutOff || b.CutOff)) return Two(input, toilets, out why, flat: true, mixed: true);
        return !mixed && (a.NoWayDown || b.NoWayDown) ? Two(input, toilets, out why, flat, mixed: true) : both;
    }

    private sealed partial class Work
    {
        /// <summary>What the airport's own part keeps for a border strip of its own, metres of its processor's width.</summary>
        private const float OwnLeast = 68;
        /// <summary>The narrowest sector on one floor; on two it is <see cref="MinStackW"/>. And the most of the processor it gets.</summary>
        private const float SectorLeast = 30, SectorMost = 0.25f;

        private readonly List<(int Zone, Vector2 At, Vector2 Out)> _border = [];

        /// <summary>
        /// The building in two: the sector gets the end its stands are at. Of the processor a quarter at most, of what lies behind it as much as
        /// reaches past its last gate, to where the building is least deep before the next one. Both parts in the plan's frame.
        /// </summary>
        public string? Halve(out TerminalInput? ours, out TerminalInput? theirs)
        {
            ours = theirs = null;
            if (_in.Role != TerminalRole.Main || _in.Outline.Count < 3) return "no terminal with a street";
            if ((FrameUp() ?? FindCore()) is { } none) return none;
            var its = _stands.Where(s => s.Second && s.Contact).ToList();
            var rest = _stands.Where(s => !s.Second && s.Contact).ToList();
            if (its.Count == 0 || rest.Count == 0) return "no gate for one of the two";
            // here the sector is always to the left
            bool right = its.Average(s => s.Door.X) > rest.Average(s => s.Door.X);
            Vector2 Here(Vector2 p) => right ? Flip(p) : p;
            var floor = right ? _outline.Map(Flip) : _outline;
            var c = right ? new Rect(-_core.X1, _core.Z0, -_core.X0, _core.Z1) : _core;
            int floors = Floors();
            float least = floors == 2 ? MinStackW : SectorLeast, own = Math.Max(least, _in.Country.Border == BorderRule.None ? 0 : OwnLeast);
            if (floors == 2 && c.D < MinStackD) return "too shallow for two on two floors";
            float width = MathF.Round(Math.Max(least, c.W * SectorMost));
            if (c.W - width < own) return "too narrow for two";
            float last = its.Max(s => Here(s.Door).X), next = rest.Min(s => Here(s.Door).X);
            if (next - last < 8) return "its gates lie among the others";
            // behind the processor: where the least floor is cut
            float middle = (last + next) / 2, best = float.MaxValue, back = middle;
            for (float x = MathF.Ceiling(last + 3); x <= next - 3; x += 1)
            {
                float cut = 0;
                for (float z = c.Z1 + 0.5f; z < floor.Max.Y; z += 1) if (floor.Contains(new Vector2(x + 0.01f, z))) cut += 1;
                float cost = cut + 0.02f * Math.Abs(x - middle);
                if (cost < best) (best, back) = (cost, x);
            }
            float front = c.X0 + width;
            // no floor behind it: one straight cut, past the gates
            if (best < 2) front = back = Math.Clamp(back, front, Math.Max(front, c.X1 - own));
            var (lo, hi) = (floor.Min - new Vector2(10, 10), floor.Max + new Vector2(10, 10));
            foreach (var (dx, dz) in new[] { (0f, 0f), (1, 0), (0, 1), (-1, 0), (0, -1), (1, 1), (2, 0), (0, 2) })
            {
                float x0 = front + dx, x1 = back + dx, z = c.Z1 + dz;
                Vector2[] end = x0 == x1 ? [lo, new(x0, lo.Y), new(x0, hi.Y), new(lo.X, hi.Y)] : [lo, new(x0, lo.Y), new(x0, z), new(x1, z), new(x1, hi.Y), new(lo.X, hi.Y)];
                Vector2[] other = x0 == x1 ? [new(x0, lo.Y), new(hi.X, lo.Y), hi, new(x0, hi.Y)] : [new(x0, lo.Y), new(hi.X, lo.Y), hi, new(x1, hi.Y), new(x1, z), new(x0, z)];
                if (floor.Minus(new Region(other)) is not { } sector || floor.Minus(new Region(end)) is not { } main) continue;
                if (sector.Count == 0 || main.Count == 0) continue;
                var (p, q) = (sector.MaxBy(r => r.Area)!, main.MaxBy(r => r.Area)!);
                // (a corner that falls off belongs to nobody: another line)
                if (p.Area + q.Area < floor.Area - 2) continue;
                // exactly on the line, both of them: a hair beside it is a strip of floor nobody sees
                Vector2 On(Vector2 v) => new(Math.Abs(v.X - x0) < 0.002f ? x0 : Math.Abs(v.X - x1) < 0.002f ? x1 : v.X, Math.Abs(v.Y - z) < 0.002f ? z : v.Y);
                (p, q) = (p.Map(On), q.Map(On));
                if (right) (p, q) = (p.Map(Flip), q.Map(Flip));
                ours = Part(q, p, false, floors);
                theirs = Part(p, q, true, floors);
                return null;
            }
            return "no line cuts the building in two";
        }

        /// <summary>One part as a building of its own. What stands beyond the wall is no outside: no window and no door looks at it.</summary>
        private TerminalInput Part(Region floor, Region other, bool second, int floors)
        {
            // from the work's frame, mirrored or not, to the plan's
            Vector2 P(Vector2 p) => _mirror ? Flip(p) : p;
            Region R(Region r) => _mirror ? r.Map(Flip) : r;
            var (mine, beyond) = (R(floor), R(other));
            return _in with
            {
                Outline = mine.Outer, Holes = mine.Holes, Towers = [.. _in.Towers.Select(t => t.Map(_frame.In)), beyond],
                Lifts = [.. _in.Lifts.Select(l => new TowerLift(_frame.In(l.At), _frame.In(l.At + l.Out) - _frame.In(l.At))).Where(l => mine.Contains(l.At + l.Out))],
                Rim = [.. _in.Rim.Select(r => r with { At = _frame.In(r.At) })], Beside = [.. _in.Beside.Select(r => r.Map(_frame.In))],
                Stands = [.. _stands.Where(s => s.Second == second).Select(s => s with { Door = P(s.Door) })],
                BusWalls = [.. _in.BusWalls.Select(w => new TerminalBusWall(_frame.In(w.At), _frame.In(w.At + w.Out) - _frame.In(w.At)))],
                Kerb = _in.Kerb is { } k ? _frame.In(k) : null, Station = _in.Station is { } st && !second ? _frame.In(st) : null, Upper = [.. _in.Upper.Select(r => r with { At = _frame.In(r.At) })], UpperDecks = [.. _in.UpperDecks.Select(r => r.Map(_frame.In))],
                UpperWall = [.. _in.UpperWall.Select(r => r with { At = _frame.In(r.At) })], Landside = new Vector2(0, -1),
                Pois = [.. _in.Pois.Select(o => o with { At = _frame.In(o.At) }).Where(o => mine.Contains(o.At))],
                Levels = floors, Raised = _in.Uphill == UphillSide.Apron && Raises(_in.Storey, 4.2f), Turned = true, Second = null, Through = second ? 0 : _in.Through, Ways = second ? [] : _in.Ways,
                Country = second ? _in.Country with { Border = BorderRule.None } : _in.Country,
            };
        }

        private Vector2 Seen(Vector2 p) => _mirror ? Flip(p) : p;

        /// <summary>The doors in the wall between two parts whose halls are there: one from hall to hall of the street's side, one past security. Their floor is kept free.</summary>
        public static string? Join(Work a, Work b)
        {
            foreach (var side in new[] { Access.Landside, Access.Airside })
            {
                // past security as far from the gates' doors as there is room: their lounges are before them
                float Apart(Vector2 at) => a._stands.Select(s => a.Seen(s.Door)).Concat(b._stands.Select(s => b.Seen(s.Door))).Min(d => d.DistanceTo(at));
                float best = float.MaxValue;
                (int A, int B, Vector2 At, Vector2 Out) door = default;
                foreach (var p in a.Halls(side))
                    foreach (var q in b.Halls(side))
                        foreach (var r in p.Pieces.Select(r => r.Map(a.Seen)))
                            foreach (var s in q.Pieces.Select(s => s.Map(b.Seen)))
                                foreach (var (from, to, len) in Region.SharedRuns(r, s))
                                {
                                    if (len < BorderDoor + 1) continue;
                                    var d = (to - from) / len;
                                    var o = new Vector2(d.Y, -d.X);
                                    for (float u = BorderDoor / 2 + 0.5f; u <= len - BorderDoor / 2 - 0.5f; u += 0.5f)
                                    {
                                        var at = from + d * u;
                                        bool free = true;
                                        for (float w = -BorderDoor / 2; w <= BorderDoor / 2 && free; w += 1)
                                            foreach (float deep in new[] { 0.4f, 1.6f, 3 })
                                                free &= p.Holds(a.Seen(at + d * w - o * deep)) && q.Holds(b.Seen(at + d * w + o * deep));
                                        if (!free) continue;
                                        // (the desks and their lines are at the far end of the street's halls)
                                        float cost = side == Access.Landside ? Math.Abs(at.Y - (a._core.Z0 + 0.35f * (a._z1 - a._core.Z0))) : -Math.Min(30, Apart(at)) - 0.05f * len + 0.01f * Math.Abs(u - len / 2);
                                        if (cost < best) (best, door) = (cost, (p.Id, q.Id, at, o));
                                    }
                                }
                if (best == float.MaxValue) return $"no wall between the two {(side == Access.Landside ? "before" : "past")} security";
                a.Doorway(door.A, a.Seen(door.At), a.Seen(-door.Out));
                b.Doorway(door.B, b.Seen(door.At), b.Seen(door.Out));
                a._border.Add((door.A, door.At, door.Out));
                b._border.Add((door.B, door.At, door.Out));
            }
            return null;
        }

        private List<TerminalZone> Halls(Access side) => _zones.Where(z => z.IsHall && z.Level == _top && z.Access == side && !Control(z.Kind)).ToList();

        /// <summary>Room to walk through, and beside it for who looks after it.</summary>
        private void Doorway(int zone, Vector2 at, Vector2 into) => KeepFree(zone, at, into, BorderDoor + 6, 4);

        /// <summary>Both parts furnished and put together as this building's plan: the sector's zones after the others, its desks, belts and doors counted on.</summary>
        public TerminalPlan Together(Work a, Work b, SecondCountry second)
        {
            a.Fit();
            b.number = a.number;
            b.Fit();
            var (p, q) = (a.Finish(), b.Finish());
            Region Out(Region r) => _mirror ? r.Map(Flip) : r;
            int zones = p.Zones.Count, doors = p.Doors.Count;
            int Zone(int z) => z < 0 ? z : z + zones;
            int Most(AnchorKind one, AnchorKind? two = null) => p.Anchors.Count(x => x.Kind == one || x.Kind == two);
            int desks = Most(AnchorKind.Desk, AnchorKind.BagDrop), belts = Most(AnchorKind.Belt), lanes = Most(AnchorKind.Lane), entrances = p.Doors.Count(d => d.Kind == DoorKind.Entrance && !d.Upper), uppers = p.Doors.Count(d => d.Upper);
            string? Named(TerminalAnchor x) => x.Kind switch
            {
                AnchorKind.Desk or AnchorKind.BagDrop => On(x.Ref, desks), AnchorKind.Lane => On(x.Ref, lanes), AnchorKind.Belt => On(x.Ref, belts),
                AnchorKind.Board or AnchorKind.Queue when x.Ref?.StartsWith("desks ", StringComparison.Ordinal) == true => On(x.Ref, desks),
                AnchorKind.Board when x.Ref?.StartsWith("belt ", StringComparison.Ordinal) == true => On(x.Ref, belts),
                _ => x.Ref,
            };
            var plan = new TerminalPlan
            {
                Key = _in.Key, Role = _in.Role, Frame = _frame, Outline = Out(_outline), BaseY = _in.BaseY, Height = _in.RoofY - _in.BaseY, Border = p.Border, Second = second,
                PeakPassengers = p.PeakPassengers + q.PeakPassengers, Storey = _storey, Uphill = _in.Uphill, Rim = p.Rim, Beside = p.Beside, Towers = [.. _in.Towers.Select(r => r.Map(_frame.In))],
                Levels = p.Levels.Count >= q.Levels.Count ? p.Levels : q.Levels, Notes = [.. p.Notes, .. q.Notes.Select(n => $"{second.Country}: {n}")], Stations = p.Stations,
                Zones = [.. p.Zones, .. q.Zones.Select(z => new TerminalZone
                {
                    Id = Zone(z.Id), Kind = z.Kind, Access = z.Access, Level = z.Level, Parent = Zone(z.Parent), Patch = z.Patch, Pieces = z.Pieces, Frame = z.Frame, Room = z.Room,
                    Clear = z.Clear, Arms = z.Arms, Body = z.Body, Name = z.Name, Mapped = z.Mapped, Land = second.Country,
                })],
                Doors = [.. p.Doors, .. q.Doors.Select(d => d with { From = Zone(d.From), To = Zone(d.To), Ref = d.Kind == DoorKind.Entrance ? On(d.Ref, d.Upper ? uppers : entrances) : d.Ref })],
                Links = [.. p.Links, .. q.Links.Select(l => l with { LowerZone = Zone(l.LowerZone), UpperZone = Zone(l.UpperZone) })],
                Anchors = [.. p.Anchors, .. q.Anchors.Select(x => x with { Zone = Zone(x.Zone), Ref = Named(x) })],
                Gates = [.. p.Gates, .. q.Gates.Select(g => g with { Zone = Zone(g.Zone), Door = g.Door < 0 ? g.Door : g.Door + doors })],
            };
            for (int i = 0; i < a._border.Count; i++)
            {
                var (from, at, o) = a._border[i];
                int to = Zone(b._border[i].Zone), level = LevelOf(from);
                plan.Doors.Add(new TerminalDoor(DoorKind.Opening, level, from, to, at, o, BorderDoor, BorderDoorHigh, false, TerminalPlan.Between));
                // over it, from either side, the country behind it; before security the customs' bench beside it, on the sector's side
                plan.Anchors.Add(new TerminalAnchor(AnchorKind.Sign, from, level, at - o * 0.25f, Turn.Facing(-o), BorderDoor, 0.1f, BorderDoorHigh + 0.1f, $"land {second.Country}"));
                plan.Anchors.Add(new TerminalAnchor(AnchorKind.Sign, to, level, at + o * 0.25f, Turn.Facing(o), BorderDoor, 0.1f, BorderDoorHigh + 0.1f, $"land {second.Home}"));
                if (plan.Zones[from].Access != Access.Landside) continue;
                var bench = new TerminalAnchor(AnchorKind.CustomsBench, to, level, at + o * 0.9f + new Vector2(-o.Y, o.X) * (BorderDoor / 2 + 1.5f), Turn.Facing(o), 2.4f, 0.8f, Solid: true);
                if (TerminalFootprint.Solids(bench).All(r => new[] { new Vector2(r.X0, r.Z0), new(r.X1, r.Z0), new(r.X0, r.Z1), new(r.X1, r.Z1) }.All(v => plan.Zones[to].Holds(bench.Frame.Out(v))))) plan.Anchors.Add(bench);
            }
            return plan;

            int LevelOf(int z) => plan.Zones[z].Level;
            // every number in a name counted on
            static string? On(string? name, int by)
            {
                if (name == null || by == 0) return name;
                int from = name.LastIndexOf(' ') + 1;
                return name[..from] + string.Join('-', name[from..].Split('-').Select(n => int.TryParse(n, NumberStyles.None, CultureInfo.InvariantCulture, out int k) ? (k + by).ToString(CultureInfo.InvariantCulture) : n));
            }
        }
    }
}
