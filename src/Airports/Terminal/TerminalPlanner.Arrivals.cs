using Godot;
using N = UnitSport.Airports.Terminal.TerminalNorms;

namespace UnitSport.Airports.Terminal;

// The way of who lands under gates a storey up (#3177): down beside their gate, along a corridor under the lounges, to the cabin or through the border
// to the belts, not through the hall where the others wait.
public static partial class TerminalPlanner
{
    private sealed partial class Work
    {
        /// <summary>Who lands walks out through the departures' hall: there was no room for a way of their own.</summary>
        public bool Mixed { get; init; }
        /// <summary>A corridor is there, and no way down to it.</summary>
        public bool NoWayDown { get; private set; }

        /// <summary>How wide the corridor is, how far apart the ways down to it are, and the least length worth one, metres.</summary>
        private const float WayWide = 11, WayEvery = 45, WayLeast = 26;
        /// <summary>The least a corridor has where a pier gets one along both sides, and the staff's floor between them, metres. A pier too slim for it is all theirs.</summary>
        private const float WayNarrow = 9, WayBetween = 6;
        /// <summary>How much wider it is at most for a wall that is not quite along it, metres.</summary>
        private const float WaySlant = 4;
        /// <summary>Of a building's depth behind the belts: the border under the lounge and the floor before it.</summary>
        private const float WayBefore = 8;

        /// <summary>A stretch of corridor: its zone, the hall of the gates over it, and where people come down.</summary>
        private readonly List<(int Zone, int Above, List<Vector2> Downs, Vector2 To)> _corridors = [];
        /// <summary>The hall before the border on the floor under the gates; -1 where the border is on theirs.</summary>
        private int _landed = -1;

        /// <summary>
        /// The corridor under a pier: along the side with more of its gates, what sticks out there with it, and what is left of the floor. False where the pier is short or
        /// has hardly a gate.
        /// </summary>
        /// <param name="to">Where it leads, a point.</param>
        /// <param name="length">Which way it runs along, null for the longer side.</param>
        /// <param name="wideBy">How wide it is, 0 for <see cref="WayWide"/>.</param>
        private bool Corridor(Region pier, float yaw, IReadOnlyList<Vector2> gates, Vector2 to, out Region way, out List<Region> rest, out List<Vector2> downs, bool? length = null, float wideBy = 0)
        {
            (way, rest, downs) = (pier, [], []);
            if (Mixed || gates.Count < 2) return false;
            float width = wideBy > 0 ? wideBy : WayWide;
            var f = new Turn(Vector2.Zero, yaw);
            var here = pier.Map(f.In);
            var (lo, hi) = (here.Min, here.Max);
            bool wide = length ?? hi.X - lo.X >= hi.Y - lo.Y;
            Vector2 along = wide ? new(1, 0) : new(0, 1), across = wide ? new(0, 1) : new(1, 0);
            float u0 = along.Dot(lo), u1 = along.Dot(hi), v0 = across.Dot(lo), v1 = across.Dot(hi);
            if (u1 - u0 < WayLeast) return false;
            // the building without the walkways that stick out of it
            var held = new List<(float V, int N)>();
            for (float v = v0 + 0.5f; v < v1; v += 1)
            {
                int n = 0;
                for (float u = u0 + 1; u < u1; u += 2) if (here.Contains(along * u + across * v)) n++;
                held.Add((v, n));
            }
            int half = held.Max(h => h.N) / 2;
            float b0 = held.First(h => h.N >= half).V - 0.5f, b1 = held.Last(h => h.N >= half).V + 0.5f;
            var at = gates.Select(f.In).ToList();
            bool low = at.Count(g => across.Dot(g) < (b0 + b1) / 2) * 2 >= at.Count;
            // (a wall that is not quite along it takes no more of it than leaves the room for a stairwell, but for a notch here and there)
            var walls = new List<float>();
            for (float u = u0 + 1; u < u1; u += 2)
                for (float d = 0.5f; d < b1 - b0; d += 1)
                    if (here.Contains(along * u + across * (low ? b0 + d : b1 - d))) { walls.Add(d - 0.5f); break; }
            walls.Sort();
            float slant = walls.Count == 0 ? 0 : Math.Clamp(walls[walls.Count * 9 / 10] + HeadDeep + 3 - width, 0, WaySlant);
            if (wideBy == 0 && b1 - b0 >= width + slant + 5) width += slant;
            float line = MathF.Round(low ? b0 + width : b1 - width);
            // (what is left would be no room)
            if (b1 - b0 >= width + 5)
            {
                var side = low ? across : -across;
                var parts = here.ClipHalf(-side, -side.Dot(across * line));
                if (parts.Count == 0) return false;
                var its = parts.MaxBy(r => r.Area)!;
                rest = [.. parts.Where(r => r != its).Concat(here.ClipHalf(side, side.Dot(across * line))).Where(r => r.Area > 0.5f).Select(r => r.Map(f.Out))];
                way = its.Map(f.Out);
            }
            float middle = low ? Math.Min(line, b0 + width) - width / 2 : Math.Max(line, b1 - width) + width / 2;
            downs = Clusters(at.Select(along.Dot)).Select(u => f.Out(along * u + across * middle)).ToList();
            // the farthest first: those nearest the end make do with what is left
            downs = [.. downs.OrderByDescending(d => d.DistanceTo(to))];
            return true;
        }

        /// <summary>How wide a pier is across, without what sticks out of it.</summary>
        private static float Across(Region pier, float yaw, bool wide)
        {
            var here = pier.Map(new Turn(Vector2.Zero, yaw).In);
            float u0 = wide ? here.Min.X : here.Min.Y, u1 = wide ? here.Max.X : here.Max.Y;
            // (its area over its length would count the walkways: the half of the cuts across it are narrower)
            var cuts = new List<float>();
            for (float u = u0 + 1; u < u1; u += 2) cuts.Add((wide ? here.ClipRect(new Rect(u, float.NegativeInfinity, u + 0.5f, float.PositiveInfinity)) : here.ClipRect(new Rect(float.NegativeInfinity, u, float.PositiveInfinity, u + 0.5f))).Sum(p => p.Area) / 0.5f);
            cuts.Sort();
            return cuts.Count == 0 ? 0 : cuts[cuts.Count / 2];
        }

        /// <summary>The middles of the gates one way down is for, along a pier.</summary>
        private static List<float> Clusters(IEnumerable<float> along)
        {
            var us = along.Order().ToList();
            var middles = new List<float>();
            for (int i = 0; i < us.Count;)
            {
                int j = i;
                while (j + 1 < us.Count && us[j + 1] - us[i] <= WayEvery) j++;
                middles.Add((us[i] + us[j]) / 2);
                i = j + 1;
            }
            return middles;
        }

        /// <summary>The contact gates nearest one region of several.</summary>
        private List<Vector2> GatesOf(Region r, IReadOnlyList<Region> all) =>
            [.. _stands.Where(s => s.Contact).Select(s => s.Door).Where(d => all.MinBy(o => Away(o, d)) == r)];

        private static float Away(Region r, Vector2 p) => r.Contains(p) ? 0 : r.EdgeDistance(p);

        /// <summary>The ways down into the corridors, one for the gates of some metres of pier. Each ends towards where it leads.</summary>
        private void WaysDown()
        {
            Heads();
            // who has no stairwell at their gate takes the nearest of the ways down several gates share
            var all = _corridors.SelectMany(c => c.Downs).ToList();
            var need = _stands.Where(s => s.Contact && !_heads.Exists(h => h.Stand == s)).Select(s => all.Count == 0 ? default : all.MinBy(d => d.DistanceTo(s.Door))).ToHashSet();
            foreach (var (zone, above, downs, to) in _corridors)
            {
                int made = _heads.Count(h => h.Below == zone);
                // not where a gate's door is wanted, nor their landing there, unless there is no other place: moved along the wall its bridge may not reach it
                var doors = DoorsWanted(above);
                List<List<int>> Keep() => [.. doors.Select(d => Grid(above).Hold(new Rect(-3 - Landing, -4.5f, 3 + Landing, -0.3f), d))];
                foreach (var near in downs)
                {
                    if (made > 0 && !need.Contains(near)) continue;
                    var away = near - to;
                    float yaw = Grid(zone).Frame.Yaw;
                    int[] quarter = [.. Enumerable.Range(0, 4).OrderByDescending(q => new Turn(Vector2.Zero, yaw + q * MathF.PI / 2).AxisZ.Dot(away))];
                    var held = Keep();
                    int first = _links.Count;
                    bool put = Machines(zone, above, DownOnly, near, quarter, up: false);
                    foreach (var h in held) Grid(above).Release(h);
                    // (what was held of the floor at their head stays free)
                    foreach (var l in _links.Skip(first).ToList()) KeepFree(above, l.Frame.Out(new Vector2(0, l.Run)), l.Frame.AxisZ, l.Width + 0.6f);
                    if (put || Machines(zone, above, DownOnly, near, quarter, up: false)) made++;
                }
                // (the buses' hall has the stairs beside it too)
                NoWayDown |= made == 0 && _zones[zone].Kind == ZoneKind.WayOut;
            }
        }

        /// <summary>Where the contact gates of a hall would like their doors: the place on its outer walls nearest to each.</summary>
        private List<Turn> DoorsWanted(int hall)
        {
            var o = new List<Turn>();
            var walls = Facade(hall).Where(f => f.A.DistanceTo(f.B) >= 3).ToList();
            foreach (var s in _stands.Where(s => s.Contact))
            {
                float best = 25;
                Turn? at = null;
                foreach (var (a, b, outward) in walls)
                {
                    float len = a.DistanceTo(b), m = Math.Min(2.5f, len / 2);
                    var p = a + (b - a) / len * Math.Clamp((b - a).Dot(s.Door - a) / len, m, len - m);
                    if (p.DistanceTo(s.Door) is var d && d < best) (best, at) = (d, new Turn(p, Turn.Facing(outward)));
                }
                if (at is { } its) o.Add(its);
            }
            return o;
        }

        /// <summary>How far an escalator's landing reaches into the floor kept before a gate's door, metres.</summary>
        private const float Landing = 3.5f;
        private static readonly LinkKind[] DownOnly = [LinkKind.EscalatorDown, LinkKind.Stairs];

        /// <summary>Whether the border for who lands has room under the lounge, before the belts' hall that begins at <paramref name="belts"/>; where its booths are.</summary>
        private bool Below(float belts, out Rect booths)
        {
            var c = _core;
            float depth = c.Z1 - _z2, from = MathF.Round(Math.Max(_cut ?? c.X0, belts)), wide = MathF.Round(Math.Clamp(0.6f * depth, Strip, Math.Max(Strip, c.X1 - from - WayWide)));
            booths = new Rect(from, _z2, from + wide, _z2 + PassInDepth);
            return Border && Two && !Mixed && depth >= PassInDepth + WayBefore && c.X1 - booths.X1 >= WayWide;
        }

        /// <summary>
        /// The floor under the lounge of who comes from abroad (#3177): the booths right before the belts, the hall they are reached through, on to the corridors under
        /// the piers, and the bags' hall in what is left from <paramref name="from"/> on.
        /// </summary>
        private void Landed(int level, Rect booths, float from)
        {
            var c = _core;
            float z = booths.Z1 + WayBefore;
            _passIn = Hall(level, ZoneKind.PassportIn, Access.International, booths);
            // the piers that have a corridor, and where each meets this floor
            var ways = new List<(float X0, float X1)>();
            var over = new List<(Region Way, List<Region> Left, List<Vector2> Downs, Wing Of, Vector2 To)>();
            var regions = _wings.Select(g => g.Area).Append(new Region([new(c.X0, c.Z0), new(c.X1, c.Z0), new(c.X1, c.Z1), new(c.X0, c.Z1)])).ToList();
            foreach (var g in _wings.Where(g => g.Access == Access.International))
            {
                var to = new Vector2(Math.Clamp((g.Area.Min.X + g.Area.Max.X) / 2, booths.X1, c.X1), z);
                if (!Corridor(g.Area, g.Yaw, GatesOf(g.Area, regions), to, out var way, out var rest, out var downs)) continue;
                (float X0, float X1)? met = null;
                foreach (var (a, b) in way.Edges())
                {
                    if (Math.Abs(a.X - c.X1) < 0.05f && Math.Abs(b.X - c.X1) < 0.05f && Math.Min(c.Z1, Math.Max(a.Y, b.Y)) - Math.Max(_z2, Math.Min(a.Y, b.Y)) >= 4) met = (c.X1 - WayWide, c.X1);
                    else if (Math.Abs(a.Y - c.Z1) < 0.05f && Math.Abs(b.Y - c.Z1) < 0.05f && Math.Max(Math.Min(a.X, b.X), booths.X0) is var x0 && Math.Min(c.X1, Math.Max(a.X, b.X)) is var x1 && x1 - x0 >= 4)
                        met = (MathF.Round(Math.Max(x0, (x0 + x1 - WayWide) / 2)), MathF.Round(Math.Min(x1, (x0 + x1 + WayWide) / 2)));
                }
                if (met is not { } its || ways.Exists(w => w.X0 < its.X1 + 4 && its.X0 < w.X1 + 4 && w != its)) continue;
                if (!ways.Contains(its)) ways.Add(its);
                over.Add((way, rest, downs, g, to));
            }
            ways.Sort();
            List<Rect> hall = [new(booths.X1, _z2, c.X1, booths.Z1), new(booths.X0, booths.Z1, c.X1, z), .. ways.Select(w => new Rect(w.X0, z, w.X1, c.Z1))];
            _landed = Add(level, ZoneKind.WayOut, Access.International, [.. hall.SelectMany(Floor)], 0);
            float x = from;
            // the gates before the border have their own way beside it
            if (Common(level, from, booths.X0)) x = booths.X0;
            else Hall(level, ZoneKind.BaggageHall, Access.Staff, new Rect(from, _z2, booths.X0, z));
            foreach (var w in ways.Append((c.X1, c.X1)))
            {
                Hall(level, ZoneKind.BaggageHall, Access.Staff, new Rect(x, z, w.Item1, c.Z1));
                x = w.Item2;
            }
            foreach (var (way, rest, downs, g, to) in over)
            {
                int above = _zones.Find(o => o.Level == _top && o.IsHall && o.Pieces[0] == g.Area)!.Id;
                _corridors.Add((Add(level, ZoneKind.WayOut, Access.International, [way], g.Yaw), above, downs, to));
                foreach (var r in rest.Concat(g.Strips)) Add(level, ZoneKind.Staff, Access.Staff, [r], g.Yaw);
                _under.Add(g);
            }
        }

        /// <summary>The passage through the bags' floor from who lands without a border to the belts, metres wide; how far past the last gate the corridor goes.</summary>
        private const float ThroughWide = 8, PastGate = 12;
        /// <summary>The narrowest hall of bags beside it, metres.</summary>
        private const float BagsLeast = 4;
        /// <summary>The way of who lands at the common lounge's gates, before no passport; -1 for none.</summary>
        private int _common = -1;
        private Vector2 _commonOut;

        /// <summary>
        /// The floor under the common lounge from one place along the building to another (#3327): where only bags are there, the gates over it get a corridor along the apron
        /// too, and a passage through the bags straight to the way to the belts. The bags keep the rest. False, and nothing laid, where there is no gate or no room.
        /// </summary>
        private bool Common(int level, float from, float to)
        {
            var c = _core;
            int land = _down >= 0 ? _down : _reclaim;
            if (Mixed || land < 0) return false;
            float least = Math.Max(from, _zones[land].Pieces.Min(p => p.Min.X));
            if (to - least < ThroughWide) return false;
            var core = new Region([new(c.X0, c.Z0), new(c.X1, c.Z0), new(c.X1, c.Z1), new(c.X0, c.Z1)]);
            List<Region> regions = [.. _wings.Select(g => g.Area), core];
            int remote = _stands.Count(s => !s.Contact);
            var under = new List<(Region Way, List<Region> Left, List<Vector2> Downs, Wing Of, float X0, float X1)>();
            foreach (var g in _wings.Where(g => g.Access == Access.Airside && !_under.Contains(g)))
            {
                // (not the last floor the buses could have)
                if (_bus < 0 && remote > 0 && BusUnder(g) && !_wings.Exists(o => o != g && BusUnder(o) && !under.Exists(u => u.Of == o))) continue;
                // where the building meets the lounge, and where its corridor does: the passage has to be there
                (float X0, float X1) Met(Region r)
                {
                    float x0 = 0, x1 = 0;
                    foreach (var (a, b) in r.Edges())
                        if (Math.Abs(a.Y - c.Z1) < 0.05f && Math.Abs(b.Y - c.Z1) < 0.05f && Math.Max(Math.Min(a.X, b.X), from) is var l && Math.Min(Math.Max(a.X, b.X), to) is var r1 && r1 - l > x1 - x0) (x0, x1) = (l, r1);
                    return (x0, x1);
                }
                var whole = Met(g.Area);
                if (whole.X1 - whole.X0 < ThroughWide || !Corridor(g.Area, g.Yaw, GatesOf(g.Area, regions), new Vector2((whole.X0 + whole.X1) / 2, c.Z1), out var way, out var rest, out var downs)) continue;
                var (x0, x1) = Met(way);
                if (x1 - x0 < 4) continue;
                under.Add((way, rest, downs, g, x0, x1));
            }
            var own = GatesOf(core, regions).Where(p => p.X > from && p.X < to && p.Y > (_z2 + c.Z1) / 2).ToList();
            bool deep = c.Z1 - _z2 >= WayWide + 5;
            if (!deep) own.Clear();
            if (under.Count == 0 && own.Count == 0) return false;
            // one passage, as near the belts' end as the gates are; a strip along the apron side joins what is not right at it
            bool strip = own.Count > 0 || under.Count > 1 || Math.Min(under[0].X1, to) - Math.Max(under[0].X0, least) < ThroughWide;
            if (strip && !deep) return false;
            float p1 = MathF.Round(strip ? Math.Clamp(under.Select(u => u.X1).Concat(own.Select(o => o.X + PastGate)).Max(), least + ThroughWide, to) : Math.Min(under[0].X1, to)), p0 = p1 - ThroughWide;
            // (beside it no strip of bags nobody could get to)
            if (p0 - from < BagsLeast) p0 = from;
            if (to - p1 < BagsLeast) p1 = to;
            float zs = strip ? MathF.Round(c.Z1 - WayWide) : c.Z1, s0 = strip ? MathF.Round(Math.Max(from, Math.Min(p0, under.Select(u => u.X0).Concat(own.Select(o => o.X - PastGate)).Min()))) : p0;
            if (s0 - from < BagsLeast) s0 = from;
            List<Rect> floor = [new(p0, _z2, p1, zs)], bags = [new(from, _z2, p0, zs), new(p1, _z2, to, c.Z1)];
            if (strip) { floor.Add(new Rect(s0, zs, p1, c.Z1)); bags.Add(new Rect(from, zs, s0, c.Z1)); }
            _common = Add(level, ZoneKind.WayOut, Access.Airside, [.. floor.SelectMany(Floor)], 0);
            // (the bags' two sides of the passage are two halls)
            foreach (var side in new[] { bags.Where(b => b.X0 < p0), bags.Where(b => b.X0 >= p0) }) Add(level, ZoneKind.BaggageHall, Access.Staff, [.. side.SelectMany(Floor)], 0);
            var end = new Vector2(Math.Clamp((p0 + p1) / 2, least + 3.5f, Math.Max(least + 3.5f, p1 - 3.5f)), zs);
            _commonOut = new Vector2(end.X, _z2);
            if (own.Count > 0) _corridors.Add((_common, _lounge, [.. Clusters(own.Select(o => o.X)).Select(x => new Vector2(x, (zs + c.Z1) / 2)).OrderByDescending(d => d.DistanceTo(end))], end));
            foreach (var (way, rest, downs, g, _, _) in under)
            {
                int above = _zones.Find(o => o.Level == _top && o.IsHall && o.Pieces[0] == g.Area)!.Id;
                _corridors.Add((Add(level, ZoneKind.WayOut, Access.Airside, [way], g.Yaw), above, downs, end));
                foreach (var r in rest.Concat(g.Strips)) Add(level, ZoneKind.Staff, Access.Staff, [r], g.Yaw);
                _under.Add(g);
            }
            return true;
        }

        /// <summary>The wings whose floor under the gates is laid already.</summary>
        private readonly HashSet<Wing> _under = [];

        /// <summary>The booths' doors: in from the hall before them, out to the belts.</summary>
        private void BorderBelow()
        {
            var b = _zones[_passIn].Middle;
            Door(_landed, _passIn, DoorKind.OneWay, 8, new Vector2(b.X, _z2 + PassInDepth), true, 2.8f, "passport in");
            Door(_passIn, _down >= 0 ? _down : _reclaim, DoorKind.OneWay, 8, new Vector2(b.X, _z2), true, 2.8f, "exit");
        }
    }
}
