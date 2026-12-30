using Godot;
using N = UnitSport.Airports.Terminal.TerminalNorms;

namespace UnitSport.Airports.Terminal;

// The stairwell at a jet bridge's head (#3327): the bridge ends on a landing inside the building's own wall, with a door to the gate's lounge and one to the stairs
// and the lift down to the way of who lands.
public static partial class TerminalPlanner
{
    private sealed partial class Work
    {
        /// <summary>A gate with a stairwell of its own.</summary>
        /// <param name="Hall">The hall its lounge is in.</param>
        /// <param name="At">The gate's door in the outer wall.</param>
        /// <param name="Mouth">The landing's door to the lounge.</param>
        /// <param name="Facing">From the lounge onto the landing; the gate's own way out may be another one at the end of a walkway.</param>
        /// <param name="Below">The hall its stairs end in.</param>
        private sealed record Head(TerminalStand Stand, int Hall, Vector2 At, Vector2 Out, float Off, Vector2 Mouth, Vector2 Facing, int Landing, int Below);
        private readonly List<Head> _heads = [];

        /// <summary>How deep the two rooms are, from the outer wall in; the floor before the stairs; how wide the two doors are, metres.</summary>
        private const float HeadDeep = 5.5f, HeadStrip = 1.8f, HeadDoor = 2f, HeadStairsDoor = 1.8f;
        /// <summary>From the gate's door to the landing's ends, the most and the least; a narrower rest of floor beside the rooms goes to them.</summary>
        private const float HeadHalf = 2.9f, HeadLeast = 1.9f, HeadRest = 2f;
        /// <summary>How much less than its walkway's half a landing may be wide, beside a wall that is not quite square to it, metres.</summary>
        private const float HeadSkew = 0.2f;
        /// <summary>What the lounge keeps before the landing's door, across and deep: its line, some seats and a way past them.</summary>
        private const float HeadLounge = 7, HeadThrough = 7;
        private static readonly float[] HeadAside = [0, 2.4f, -2.4f];

        /// <summary>
        /// Gives every gate over the way of who lands a stairwell where both floors have the room for it. Before the ways down they share, which are for the gates left over.
        /// </summary>
        private void Heads()
        {
            if (Mixed || _top == 0) return;
            var wants = Wants([], null);
            var why = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var w in wants)
            {
                // not over the place another gate's door has
                var held = wants.Where(o => o.Stand != w.Stand && o.Zone == w.Zone && !_heads.Exists(h => h.Stand == o.Stand))
                    .Select(o => Grid(o.Zone).Hold(new Rect(-2.5f, -4, 2.5f, -0.3f), new Turn(o.At, Turn.Facing(o.Out)))).ToList();
                // at the end of a walkway: the landing is where it leaves the building, and the walkway is part of it
                var arm = Walkway(w.Zone, w.At - w.Out * 0.5f);
                string no = arm != null && wants.Exists(o => o.Stand != w.Stand && o.Zone == w.Zone && arm.Floor.Contains(o.At - o.Out * 0.5f)) ? "its walkway has another gate"
                    : HeadBeside(w.Stand, w.Zone, w.At, w.Out, arm);
                foreach (var h in held) Grid(w.Zone).Release(h);
                if (no.Length == 0) continue;
                if (!why.TryGetValue(no, out var l)) why[no] = l = [];
                l.Add(w.Stand.Gate ?? w.Stand.Ref);
            }
            if (_heads.Count > 0) _notes.Add($"stairwells at {_heads.Count} of {wants.Count} contact gates");
            foreach (var (no, l) in why) _notes.Add($"no stairwell, {no}: {string.Join(" ", l)}");
        }

        /// <summary>The walkway sticking out of a hall that holds a point, or null.</summary>
        private TerminalArm? Walkway(int hall, Vector2 p)
        {
            if (!_walkways.TryGetValue(hall, out var l))
                _walkways[hall] = l = [.. _zones[hall].Pieces.SelectMany(r => TerminalArm.Of(r, (a, b) => a.DistanceTo(b) < 0.02f || !_outline.Contains((a + b) / 2 + Outward(a, b) * 0.05f)).Arms)];
            return l.Find(a => a.Floor.Contains(p));
        }
        private readonly Dictionary<int, List<TerminalArm>> _walkways = [];

        /// <summary>What can be in the way of a stairwell, the first looked at first.</summary>
        private static readonly string[] HeadStops =
            ["the way of who lands is not under it", "no floor for it above", "no floor left for its lounge", "no floor for it below", "it would shut a way"];
        /// <summary>How far along its wall a gate's door may go to have a stairwell, metres: the bridge reaches a little further then.</summary>
        private const int HeadShift = 7;

        /// <summary>One gate's rooms with its door where it is nearest its aircraft, or else as little beside it as they need; or what is in their way at the best of those places.</summary>
        private string HeadBeside(TerminalStand stand, int hall, Vector2 at, Vector2 outward, TerminalArm? arm)
        {
            if (arm != null && arm.A.DistanceTo(arm.B) > TerminalArm.Widest) return "its walkway is too wide";
            var along = new Vector2(-outward.Y, outward.X);
            int stop = 0;
            for (int i = 0; i <= (arm == null ? 2 * HeadShift : 0); i++)
            {
                var door = at + along * ((i + 1) / 2 * (i % 2 == 1 ? 1 : -1));
                // still in the same wall
                if (i > 0 && new[] { -1.2f, 0, 1.2f }.Any(u => !_zones[hall].Holds(door + along * u - outward * 0.3f) || _outline.Contains(door + along * u + outward * 0.3f))) continue;
                int s = HeadAt(stand, hall, door, outward, door.DistanceTo(stand.Door), arm);
                if (s < 0) return "";
                stop = Math.Max(stop, s);
            }
            return HeadStops[stop];
        }

        /// <summary>One gate's rooms: -1 when they stand, or the last of <see cref="HeadStops"/> that was in their way.</summary>
        /// <param name="arm">The walkway its door is at the end of.</param>
        private int HeadAt(TerminalStand stand, int hall, Vector2 at, Vector2 outward, float off, TerminalArm? arm)
        {
            var h = _zones[hall];
            var (door, facing) = (at, outward);
            float open = 0;
            if (arm != null)
            {
                var mid = (arm.A + arm.B) / 2;
                var way = (arm.B - arm.A).Normalized();
                facing = new Vector2(way.Y, -way.X);
                if (facing.Dot((arm.Floor.Min + arm.Floor.Max) / 2 - mid) < 0) facing = -facing;
                (door, open) = (mid, arm.A.DistanceTo(arm.B));
            }
            var f = new Turn(door, Turn.Facing(facing));
            float rise = _levels[_top].Y - _levels[_top - 1].Y, run = N.TurnedRun(rise), well = HeadStrip + run + 0.1f;
            // (over the whole of a wide walkway)
            // (or no wider than its walkway, or a little less, where the wall goes on no further)
            float[] halves = open > 2 * HeadHalf ? [open / 2 + 0.1f] : arm != null && open / 2 >= HeadDoor / 2 + 0.3f ? [HeadHalf, 2.4f, HeadLeast, open / 2, open / 2 - HeadSkew] : [HeadHalf, 2.4f, HeadLeast];
            int no = 0;
            var under = _zones.Where(z => z.IsHall && z.Level == _top - 1 && (z.Kind == ZoneKind.WayOut || _corridors.Exists(c => c.Zone == z.Id))).ToList();
            foreach (float far in halves)
                foreach (float near in halves)
                    foreach (int s in new[] { 1, -1 })
                    {
                        if (Math.Min(near, far) < open / 2 - (open > 2 * HeadHalf ? 0.01f : HeadSkew + 0.01f)) continue;
                        Rect R(float a, float b, float z0 = -HeadDeep, float z1 = 0) => s > 0 ? new Rect(a, z0, b, z1) : new Rect(-b, z0, -a, z1);
                        // the stairs along the outer wall, the lift between them and the lounge
                        float x = near + HeadStrip, zs = -0.08f - N.TurnedWidth / 2, zl = -0.18f - N.TurnedWidth - 1.2f;
                        var (stairs, lift) = (R(x, x + run, zs - N.TurnedWidth / 2, zs + N.TurnedWidth / 2), R(x, x + 2.4f, zl - 1.2f, zl + 1.2f));
                        var (block, foot) = (R(x, x + run + 0.1f), R(x - 2.4f, x));
                        if (under.Find(z => Inside(z, f, R(x - 2.4f, x + run + 0.1f))) is not { } below) continue;
                        // a rest nobody could use goes to the rooms
                        float a = far + Rest(e => R(-far - e, -far)), b = near + well + Rest(e => R(near + well, near + well + e));
                        var (landing, room) = (R(-a, near), R(near, b));
                        var (gu, gl) = (Grid(hall), Grid(below.Id));
                        no = Math.Max(no, 1);
                        var all = R(-a, b);
                        if (!Inside(h, f, all) || !gu.Unbuilt(all, f, kept: false)) continue;
                        // (all to one side of the door in a corner)
                        no = Math.Max(no, 2);
                        if (!HeadAside.Any(d => new Rect(d - HeadLounge / 2, -HeadDeep - HeadThrough, d + HeadLounge / 2, -HeadDeep) is var lounge && Inside(h, f, lounge) && gu.Unbuilt(lounge, f))) continue;
                        no = Math.Max(no, 3);
                        if (!gl.Unbuilt(block, f, kept: false) || !gl.Unbuilt(foot, f)) continue;
                        no = Math.Max(no, 4);
                        if (!Joined(gu, all, new Vector2(0, -HeadDeep - 2)) || !Joined(gl, block, foot.Center)) continue;

                        int first = _zones.Count;
                        foreach (var (kind, r) in new[] { (ZoneKind.Landing, landing), (ZoneKind.Stairwell, room) })
                            _zones.Add(new TerminalZone
                            {
                                Id = _zones.Count, Kind = kind, Access = h.Access, Level = h.Level, Parent = hall, Frame = f, Room = r, Walkway = kind == ZoneKind.Landing ? arm?.Floor : null,
                                // (as high as the walkway, which would look over it into the hall)
                                Clear = Math.Min(HeadroomAt(hall, f.Out(r.Center)) - 0.05f, arm != null ? TerminalArm.Clear : 3),
                            });
                        gu.Mark(all, f, solid: true);
                        if (arm != null)
                        {
                            gu.Take(arm.Floor);
                            _doors.Add(new TerminalDoor(DoorKind.Opening, _top, first, first, door, facing, Math.Min(open, 2 * Math.Min(near, far)) - 0.1f, _zones[first].Clear - 0.1f));
                        }
                        gl.Mark(block, f, solid: true);
                        var mouth = f.Out(new Vector2(0, -HeadDeep));
                        KeepFree(hall, mouth, -facing, HeadDoor);
                        var into = f.AxisX * s;
                        KeepFree(below.Id, f.Out(new Vector2(s * x, -HeadDeep / 2)), -into, HeadDeep - 1, 2.4f);
                        _doors.Add(new TerminalDoor(DoorKind.Landing, _top, first, first + 1, f.Out(new Vector2(s * near, -2.4f)), into, HeadStairsDoor, 2.4f, true));
                        Turn At(float z) => new(f.Out(new Vector2(s * x, z)), Turn.Facing(into));
                        // the lower flight is the one by the lift
                        var up = At(zs);
                        _links.Add(new TerminalLink(LinkKind.Stairs, below.Level, _top, below.Id, first + 1, up, N.TurnedWidth, run, rise, true) { Turned = up.AxisX.Dot(facing) < 0 ? 1 : -1 });
                        _links.Add(new TerminalLink(LinkKind.Lift, below.Level, _top, below.Id, first + 1, At(zl), 2.4f, 2.4f, rise, true));
                        _heads.Add(new Head(stand, hall, at, outward, off, mouth, facing, first, below.Id));
                        return -1;

                        // how much is left between a side and the wall there; 0 where that is a room's worth
                        float Rest(Func<float, Rect> strip)
                        {
                            for (float e = 0.1f; e <= HeadRest; e += 0.1f)
                                if (!Inside(h, f, strip(e))) return MathF.Round((e - 0.1f) * 10) / 10;
                            return 0;
                        }
                    }
            return no;

            bool Joined(HallGrid g, Rect r, Vector2 mouth)
            {
                Vector2[] c = [new(r.X0, r.Z0), new(r.X1, r.Z0), new(r.X1, r.Z1), new(r.X0, r.Z1)];
                var q = c.Select(p => g.Frame.In(f.Out(p))).ToList();
                g.Joined.Add(g.Frame.In(f.Out(mouth)));
                bool ok = g.Joins(new Rect(q.Min(p => p.X), q.Min(p => p.Y), q.Max(p => p.X), q.Max(p => p.Y)));
                g.Joined.RemoveAt(g.Joined.Count - 1);
                return ok;
            }
        }
    }
}
