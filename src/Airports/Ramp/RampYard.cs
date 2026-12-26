using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Airports.Fleet;
using UnitSport.Airports.Flights;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Ramp;

// Plain C# (linked into the unit tests).

/// <summary>A roller door in a building's wall that the ramp's vehicles come out of (#2818): the wall there, looking out.</summary>
public readonly record struct RampGate(RampPose Wall)
{
    /// <summary>Whether something at a place, so long to either end, is behind the wall.</summary>
    public bool Hides(Vector2 at, float half) => (at - Wall.At).Dot(Wall.Ahead) < -half;
}

/// <summary>Where a vehicle of a stand waits between two aircraft: beside the stand, or behind a <see cref="Gate"/>.</summary>
/// <param name="Out">Its way from there to <paramref name="Exit"/>, whence it finds its own; and its way in from <paramref name="Entry"/>.</param>
public readonly record struct RampSlot(RampVehicle Vehicle, RampPose Pose, List<RampArc> Out, List<RampArc> In, RampPose Exit, RampPose Entry, RampGate? Gate = null)
{
    /// <summary>A vehicle behind a gate.</summary>
    public static RampSlot Behind(RampVehicle v, RampGate g)
    {
        var s = RampKit.Of(v);
        // as far out as its tail is clear of the wall
        const float clear = 1.5f;
        var inside = g.Wall.Move(-s.Front - 1);
        var exit = g.Wall.Move(s.Rear + clear);
        var entry = g.Wall.Move(s.Front + clear).Flipped();
        return new(v, inside, [new(s.Length + 1 + clear, 0, 1)], [new(s.Front + clear + s.Tail + 1, 0, 1)], exit, entry, g);
    }

    public RampBox Box => BoxAt(Vehicle, Pose);
    /// <summary>The whole of it, its carts straight behind it.</summary>
    public static RampBox BoxAt(RampVehicle v, in RampPose p)
    {
        var s = RampKit.Of(v);
        return new RampBox(p, s.Tail, s.Front, s.WidthMost);
    }
}

/// <summary>
/// A stand's own ground (#2818): what its vehicles may drive on and where they wait. A pure function of the airport's network, the same
/// on every peer; in the frame of an aircraft whose nose wheel is on the stand's stop, so that it changes with the wheelbase
/// (<see cref="Shift"/>).
/// </summary>
public sealed class RampYard
{
    public required SiteStand Stand { get; init; }
    /// <summary>The apron with the buildings and the aircraft on the stands beside, from the nose wheel's stop.</summary>
    public required RampGround Ground { get; init; }
    public required List<RampSlot> Slots { get; init; }
    /// <summary>Where what does not wait beside the stand comes from; null: no building is near, and it comes from the apron's far end.</summary>
    public RampGate? Gate { get; init; }

    private readonly Dictionary<(string, RampStand), RampLayout> _layouts = new();
    /// <summary>Where all stands round a type on this ground. Any thread.</summary>
    public RampLayout Layout(AircraftType t, RampStand gives)
    {
        lock (_layouts) return _layouts.TryGetValue((t.Code, gives), out var l) ? l : _layouts[(t.Code, gives)] = RampLayout.On(t, gives, Ground.Moved(new Vector2(0, t.Wheelbase)));
    }

    /// <summary>The vehicles a stand of a letter has: enough for every type that may come.</summary>
    public static List<RampVehicle> Fleet(AircraftCode size, RampStand stand)
    {
        var l = new List<RampVehicle>();
        bool under = size >= AircraftCode.C, wide = size > AircraftCode.C;
        l.Add(RampVehicle.Tug);
        // the small types get no bridge even where there is one
        if (!stand.Bridge || !wide) l.Add(RampVehicle.Gpu);
        l.Add(RampVehicle.BeltLoader);
        if (under) l.Add(RampVehicle.BeltLoader);
        l.Add(RampVehicle.BagTrain);
        if (under) l.Add(RampVehicle.BagTrain);
        if (wide) l.AddRange([RampVehicle.ContainerLoader, RampVehicle.ContainerLoader, RampVehicle.ContainerTrain, RampVehicle.ContainerTrain]);
        l.Add(stand.Hydrant ? RampVehicle.Dispenser : RampVehicle.Refueller);
        l.Add(RampVehicle.Catering);
        if (wide) l.Add(RampVehicle.Catering);
        l.AddRange([RampVehicle.CrewVan, RampVehicle.Lavatory, RampVehicle.Water]);
        return l;
    }

    /// <summary>The longest type a stand of a letter takes: it must have room there.</summary>
    public static AircraftType Largest(AircraftCode size)
    {
        var fit = AircraftTypes.All.Where(t => (int)t.Size <= (int)size).ToList();
        if (fit.Count == 0) return AircraftTypes.All.MinBy(t => t.Length)!;
        var most = fit.Max(t => t.Size);
        return fit.Where(t => t.Size == most).MaxBy(t => t.Length)!;
    }

    /// <summary>What a stand's aircraft and all that works round it take up, from the nose wheel's stop: nothing waits there.</summary>
    private static RampBox Room(AircraftCode size)
    {
        var t = Largest(size);
        float span = AircraftTypes.All.Where(a => a.Size == t.Size).Max(a => a.Span);
        return RampBox.Between(-span / 2 - 1, span / 2 + 1, t.NoseGear - t.Length - 5, t.NoseGear + 10);
    }

    /// <summary>Every stand's yard that passengers' or cargo aircraft use, one after the other so that no two wait in one place.</summary>
    /// <param name="solid">What else stands on the apron: the jet bridges (<see cref="Bridges.SiteBridges.Standing"/>).</param>
    public static List<RampYard> Of(AirportSite site, Func<SiteStand, RampStand> gives, IReadOnlyList<(SitePoint At, double Heading, float Half, float Across)>? solid = null)
    {
        var stands = site.Stands.Where(s => s.Use is ApronUse.Passenger or ApronUse.Cargo).OrderBy(s => s.Id, StringComparer.Ordinal).ToList();
        // each stand's ground and door first, none of which needs another's
        var grounds = new RampGround[stands.Count];
        var gates = new RampGate?[stands.Count];
        System.Threading.Tasks.Parallel.For(0, stands.Count, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(System.Environment.ProcessorCount / 4, 1, 4) }, i =>
        {
            grounds[i] = GroundOf(site, stands[i], solid ?? []);
            gates[i] = GateOf(site, stands[i], grounds[i]);
        });
        var yards = new List<RampYard>();
        var taken = new List<(SitePoint At, double Heading, RampVehicle V)>();
        var ways = new List<(SitePoint At, double Heading, float Rear, float Front, float Width)>();
        // nobody waits before a door
        for (int i = 0; i < stands.Count; i++)
            if (gates[i] is { } g) { var (at, heading) = new Frame(stands[i]).Out(g.Wall); ways.Add((at, heading, 0, 20, 5)); }
        for (int n = 0; n < stands.Count; n++)
        {
            var (stand, ground, gate) = (stands[n], grounds[n], gates[n]);
            var frame = new Frame(stand);
            // one set for places that lie over each other
            var parked = taken.Where(t => t.At.DistanceTo(stand.At) < RampGround.Reach).Select(t => (Box: RampSlot.BoxAt(t.V, frame.In(t.At, t.Heading)), t.V)).ToList();
            var driven = ways.Where(w => w.At.DistanceTo(stand.At) < RampGround.Reach + 10).Select(w => new RampBox(frame.In(w.At, w.Heading), w.Rear, w.Front, w.Width)).ToList();
            var slots = Slot(ground, stand.Size, Fleet(stand.Size, gives(stand)), Others(site, stand, frame), parked.Select(p => p.Box), driven, gate);
            foreach (var s in slots.Where(s => s.Gate == null)) { var (at, heading) = frame.Out(s.Pose); taken.Add((at, heading, s.Vehicle)); }
            foreach (var s in slots.Where(s => s.Gate == null))
                foreach (var (pose, size) in Along(s))
                {
                    var (at, heading) = frame.Out(pose);
                    ways.Add((at, heading, size.Rear, size.Front, size.WidthMost));
                }
            yards.Add(new RampYard { Stand = stand, Ground = ground, Slots = slots, Gate = gate });
        }
        // what waits for the others stands in the way
        foreach (var y in yards)
        {
            var frame = new Frame(y.Stand);
            var own = y.Slots.Select(s => frame.Out(s.Pose).At).ToHashSet();
            foreach (var t in taken)
                if (!own.Contains(t.At) && t.At.DistanceTo(y.Stand.At) < RampGround.Reach + 20) y.Ground.Shut(RampSlot.BoxAt(t.V, frame.In(t.At, t.Heading)), 0.1f);
        }
        return yards;
    }

    private static List<RampBox> Others(AirportSite site, SiteStand stand, Frame frame) =>
        [.. site.Stands.Where(o => o != stand && o.At.DistanceTo(stand.At) < RampGround.Reach + 60).Select(o =>
        {
            var p = frame.In(o.At, o.Heading);
            var r = Room(o.Size);
            return new RampBox(p.Move(r.At.Y, r.At.X).At, p.Ahead, r.Half, r.Across);
        })];

    /// <summary>A yard on an open apron: for tests, and where nothing is known of the ground.</summary>
    public static RampYard Empty(AircraftCode size, RampStand gives)
    {
        var ground = new RampGround(open: true);
        // a wall across the apron, right of the nose
        var gate = new RampGate(new RampPose(new Vector2(95, 20), -MathF.PI / 2));
        return new RampYard { Stand = new SiteStand { Size = size }, Ground = ground, Slots = Slot(ground, size, Fleet(size, gives), [], [], [], gate), Gate = gate };
    }

    /// <summary>A slot's vehicle all along its ways to and from the street.</summary>
    private static IEnumerable<(RampPose Pose, RampSize Size)> Along(RampSlot s)
    {
        var size = RampKit.Of(s.Vehicle);
        var p = s.Pose;
        foreach (var a in s.Out)
        {
            for (float d = 0; d < a.Length; d += 1.5f) yield return (p.Drive(d * a.Gear, a.Bend), size);
            p = p.Drive(a.Length * a.Gear, a.Bend);
        }
        yield return (p, size);
        // the way in from its end, for that is known
        p = s.Pose;
        for (int i = s.In.Count - 1; i >= 0; i--)
        {
            var a = s.In[i];
            for (float d = 0; d < a.Length; d += 1.5f) yield return (p.Drive(-d * a.Gear, a.Bend), size);
            p = p.Drive(-a.Length * a.Gear, a.Bend);
        }
        yield return (p, size);
    }

    /// <summary>Looking at the aircraft first.</summary>
    private static readonly float[] Turns = [MathF.PI, MathF.PI / 2, -MathF.PI / 2, 0];

    private static List<RampSlot> Slot(RampGround ground, AircraftCode size, List<RampVehicle> fleet, List<RampBox> others, IEnumerable<RampBox> parked, List<RampBox> driven, RampGate? gate)
    {
        var wait = new RampGround(ground);
        var room = Room(size);
        wait.Shut(room);
        foreach (var o in others) wait.Shut(o);
        foreach (var p in parked) wait.Shut(p, 0.6f);
        foreach (var d in driven) wait.Shut(d, 0.4f);
        // nearest to the nose's right first
        var from = new Vector2(room.Across * 0.6f, room.At.Y + room.Half);
        const int step = 2, n = (int)(RampGround.Reach / step) - 5;
        var places = new List<(int Far, Vector2 At)>();
        for (int y = -n; y <= n; y++)
            for (int x = -n; x <= n; x++)
            {
                var at = new Vector2(x * step, y * step);
                if (wait.Room(at) < 1.4f || wait.IsLane(at)) continue;
                places.Add(((int)MathF.Round(at.DistanceSquaredTo(from)), at));
            }
        places.Sort((a, b) => a.Far != b.Far ? a.Far.CompareTo(b.Far) : a.At.Y != b.At.Y ? a.At.Y.CompareTo(b.At.Y) : a.At.X.CompareTo(b.At.X));
        // the ways in and out with an aircraft and its people there
        var near = new RampGround(ground);
        near.Shut(room);
        // before the nose the tug comes and goes
        var front = RampBox.Between(-9, 9, room.At.Y + room.Half, room.At.Y + room.Half + 12);
        wait.Shut(front);
        var reach = near.From(places.Count > 0 ? new Vector2(0, room.At.Y - room.Half - 6) : Vector2.Zero, 1.6f);
        // the street: 26 m of open ground beside the room, along the aircraft, who goes out on the side of the aircraft
        var free = new RampGround(near);
        foreach (var o in others) free.Shut(o);
        foreach (var p in parked) free.Shut(p);
        RampPose outward = default, homeward = default;
        bool street = false;
        foreach (float along in new[] { 0f, MathF.PI / 2 })
        {
            foreach (var (_, at) in places)
            {
                var mid = new RampPose(at, along);
                int i = RampGround.IndexOf(at);
                if (i < 0 || reach[i] == int.MaxValue || !free.Clear(new RampBox(mid, 13, 13, 9), 0.3f)) continue;
                street = true;
                (outward, homeward) = (mid.Move(0, -2.4f).Flipped(), mid.Move(0, 2.4f));
                wait.Shut(new RampBox(mid, 13, 13, 9));
                break;
            }
            if (street) break;
        }
        var slots = new List<RampSlot>();
        var boxes = new List<RampBox>();
        foreach (var v in fleet)
        {
            var s = RampKit.Of(v);
            bool Drives(RampPose p, List<RampArc> arcs)
            {
                foreach (var a in arcs)
                {
                    int k = Math.Max(1, (int)MathF.Ceiling(a.Length));
                    for (int i = 1; i <= k; i++)
                    {
                        var b = new RampBox(p.Drive(a.Length * i / k, a.Bend), s.Rear, s.Front, s.WidthMost);
                        if (!free.Clear(b, 0.4f)) return false;
                        foreach (var o in boxes) if (o.Touches(b, 0.4f)) return false;
                    }
                    p = p.Drive(a.Length, a.Bend);
                }
                return true;
            }
            // a plain way out to the street and in from it, that nobody will wait on
            RampSlot? Joined()
            {
                if (!street) return null;
                float straight = s.Carts > 0 ? s.Tail : 1.5f;
                foreach (var (_, at) in places)
                    for (int turn = 0; turn < 4; turn++)
                    {
                        var pose = new RampPose(at, RampPose.Wrap(Turns[turn]));
                        var slot = RampSlot.BoxAt(v, pose);
                        if (!wait.Clear(slot, 0.5f)) continue;
                        bool stands = true;
                        foreach (var b in boxes) stands &= !b.Touches(slot, 0.5f);
                        if (!stands) continue;
                        if (RampRouter.Onto(pose.Move(1.5f), outward, s.Turn) is not { } go || RampRouter.Onto(homeward, pose.Move(-straight), s.Turn) is not { } come) continue;
                        go.Insert(0, new RampArc(1.5f, 0, 1));
                        come.Add(new RampArc(straight, 0, 1));
                        if (go.Sum(a => a.Length) + come.Sum(a => a.Length) > 220 || !Drives(pose, go) || !Drives(homeward, come)) continue;
                        return new RampSlot(v, pose, go, come, outward, homeward);
                    }
                return null;
            }
            // what lifts, pushes and gives power waits at the stand, when there is room; all else comes from the gate
            bool own = v is RampVehicle.Tug or RampVehicle.Gpu or RampVehicle.BeltLoader or RampVehicle.ContainerLoader;
            if ((own ? Joined() : null) is not { } found)
            {
                if (gate is { } g) slots.Add(RampSlot.Behind(v, g));
                continue;
            }
            slots.Add(found);
            boxes.Add(found.Box);
            foreach (var (pose, z) in Along(found)) wait.Shut(new RampBox(pose, z.Rear, z.Front, z.WidthMost), 0.4f);
        }
        return slots;
    }

    // ---- the airport's network -------------------------------------------------------------------------

    /// <summary>From the airport's plane to a stand's own frame and back.</summary>
    public readonly struct Frame
    {
        private readonly SitePoint _at, _ahead;
        private readonly double _heading;
        public Frame(SiteStand s) => (_at, _ahead, _heading) = (s.At, SitePoint.Dir(s.Heading), s.Heading);

        // to the millimetre: whatever the machine's sine gives in its last bit
        public Vector2 In(SitePoint p)
        {
            var d = p - _at;
            return new((float)Math.Round(d.X * _ahead.Y - d.Y * _ahead.X, 3), (float)Math.Round(d.X * _ahead.X + d.Y * _ahead.Y, 3));
        }

        public RampPose In(SitePoint p, double heading) => new(In(p), RampPose.Wrap((float)Math.Round((heading - _heading) * Math.PI / 180, 5)));
        public (SitePoint At, double Heading) Out(in RampPose p) =>
            (new SitePoint(_at.X + p.At.X * _ahead.Y + p.At.Y * _ahead.X, _at.Y - p.At.X * _ahead.X + p.At.Y * _ahead.Y), _heading + p.Heading * 180 / Math.PI);
    }

    /// <summary>
    /// The nearest wall one can drive to from the stand, with room before it: of a building rather than of a terminal; where none is near,
    /// a place out on the apron as far off as the ground reaches.
    /// </summary>
    private static RampGate? GateOf(AirportSite site, SiteStand stand, RampGround ground)
    {
        var frame = new Frame(stand);
        var room = Room(stand.Size);
        var type = Largest(stand.Size);
        // from the main wheels, as the layout is
        var shift = new Vector2(0, type.Wheelbase);
        var free = ground.Moved(shift);
        var layout = RampLayout.On(type, new RampStand(false, true), free);
        var near = new RampGround(free);
        near.Shut(new RampBox(room.At + shift, room.Along, room.Half - 4, 5));
        var far = near.From(new Vector2(room.Across * 0.5f + 4, room.At.Y + shift.Y - room.Half - 6), 1.7f);
        var likely = new List<(int Far, RampGate Gate)>();
        var big = RampKit.Of(RampVehicle.Catering);
        void Try(RampPose wall, int worse)
        {
            int at = RampGround.IndexOf(wall.Move(12).At);
            if (at < 0 || far[at] == int.MaxValue) return;
            var slot = RampSlot.Behind(big.Kind, new RampGate(wall));
            if (free.Clear(new RampBox(slot.Exit, big.Rear, big.Front + 3, big.Width), 0.36f)) likely.Add((far[at] + worse, new RampGate(wall)));
        }
        void Look(IEnumerable<SiteArea> outlines, int worse)
        {
            foreach (var outline in outlines)
            {
                var ring = outline.Outer;
                double turn = 0;
                for (int i = 0; i < ring.Count; i++) { var (a, b) = (ring[i], ring[(i + 1) % ring.Count]); turn += a.X * b.Y - b.X * a.Y; }
                for (int i = 0; i < ring.Count; i++)
                {
                    var (a, b) = (frame.In(ring[i]) + shift, frame.In(ring[(i + 1) % ring.Count]) + shift);
                    float long_ = a.DistanceTo(b);
                    if (long_ < 7 || MathF.Min(a.Length(), b.Length()) > RampGround.Reach + long_) continue;
                    var d = (b - a) / long_;
                    // out of the building: right of a wall that goes round it against the clock
                    var n = turn > 0 ? new Vector2(d.Y, -d.X) : new Vector2(-d.Y, d.X);
                    int places = Math.Max(1, (int)(long_ / 10));
                    for (int k = 0; k < places; k++) Try(new RampPose(a + d * (long_ * (k + 0.5f) / places), Terminal.PlanMath.Atan2(n.X, n.Y)), worse);
                }
            }
        }
        Look(site.Buildings.Select(b => b.Outline), 0);
        Look(site.Terminals.Select(t => t.Outline), 300);
        // where there is no wall: out on the apron, as far off as may be
        for (int i = 0; i < far.Length; i += 37)
            if (far[i] is > 500 and < 2500)
                for (int turn = 0; turn < 8; turn++)
                    Try(new RampPose(new Vector2(i % RampGround.Coarse + 0.5f - RampGround.Reach, i / RampGround.Coarse + 0.5f - RampGround.Reach), RampPose.Wrap(turn * MathF.PI / 4)), 20000 - 2 * far[i]);
        RampGate? best = null;
        int most = 0, tried = 0;
        var seen = new List<Vector2>();
        foreach (var (_, gate) in likely.OrderBy(l => l.Far).ThenBy(l => l.Gate.Wall.At.X).ThenBy(l => l.Gate.Wall.At.Y).ThenBy(l => l.Gate.Wall.Heading))
        {
            if (seen.Any(s => s.DistanceTo(gate.Wall.At) < 14)) continue;
            int serves = RampTurn.Serves(gate, layout, free, 1500);
            if (serves == 0) continue;
            seen.Add(gate.Wall.At);
            if (serves > most) (best, most) = (new RampGate(gate.Wall with { At = gate.Wall.At - shift }), serves);
            if (serves >= RampTurn.Best || ++tried >= 7) break;
        }
        return best;
    }

    private static RampGround GroundOf(AirportSite site, SiteStand stand, IReadOnlyList<(SitePoint At, double Heading, float Half, float Across)> solid)
    {
        var f = new Frame(stand);
        var g = new RampGround(open: false);
        List<Vector2> Ring(List<SitePoint> r) => [.. r.Select(p => f.In(p))];
        bool Near(SiteArea a) => a.Outer.Count > 2 && a.Outer.Min(p => p.X) < stand.At.X + RampGround.Reach * 1.5 && a.Outer.Max(p => p.X) > stand.At.X - RampGround.Reach * 1.5
            && a.Outer.Min(p => p.Y) < stand.At.Y + RampGround.Reach * 1.5 && a.Outer.Max(p => p.Y) > stand.At.Y - RampGround.Reach * 1.5;
        foreach (var a in site.Aprons)
        {
            if (!Near(a.Area)) continue;
            g.Area(Ring(a.Area.Outer), true);
            foreach (var h in a.Area.Holes) g.Area(Ring(h), false);
        }
        foreach (var e in site.Taxi.Edges)
        {
            if (e.Kind == TaxiEdgeKind.Runway) continue;
            var line = new List<SitePoint> { site.Taxi.Nodes[e.A].At };
            line.AddRange(e.Via);
            line.Add(site.Taxi.Nodes[e.B].At);
            for (int i = 0; i + 1 < line.Count; i++)
            {
                if (Math.Min(line[i].DistanceTo(stand.At), line[i + 1].DistanceTo(stand.At)) > RampGround.Reach * 1.5 + line[i].DistanceTo(line[i + 1])) continue;
                var (a, b) = (f.In(line[i]), f.In(line[i + 1]));
                if (a.DistanceTo(b) < 0.1f) continue;
                var box = new RampBox((a + b) / 2, (b - a).Normalized(), a.DistanceTo(b) / 2 + 1, MathF.Max(4, (float)e.Width / 2));
                g.Open(box);
                if (e.Kind != TaxiEdgeKind.LeadIn) g.Lane(new RampBox(box.At, box.Along, box.Half, 8));
            }
        }
        // where an aircraft stands it is paved, though an apron's outline often ends before: the tug needs the ground ahead of the nose too, up to the building
        var before = Room(stand.Size);
        g.Open(new RampBox(before.At, before.Along, before.Half + 3, before.Across + 4));
        g.Open(RampBox.Between(-16, 16, before.At.Y - before.Half, before.At.Y + before.Half + 12));
        foreach (var outline in site.Terminals.Select(t => t.Outline).Concat(site.Buildings.Select(b => b.Outline)))
        {
            if (!Near(outline)) continue;
            var ring = Ring(outline.Outer);
            g.Area(ring, false);
            for (int i = 0; i < ring.Count; i++)
            {
                var (a, b) = (ring[i], ring[(i + 1) % ring.Count]);
                if (a.DistanceTo(b) > 0.05f) g.Shut(new RampBox((a + b) / 2, (b - a).Normalized(), a.DistanceTo(b) / 2, 0.1f), 0.6f);
            }
        }
        foreach (var (at, heading, half, across) in solid)
            if (at.DistanceTo(stand.At) < RampGround.Reach * 1.5 + half) g.Shut(new RampBox(f.In(at, heading), half, half, across * 2), 0.4f);
        // whoever may stand beside, but where only one of the two can be used at a time
        foreach (var o in site.Stands)
        {
            if (o == stand || o.At.DistanceTo(stand.At) > RampGround.Reach + 60 || stand.Excludes?.Contains(o.Id) == true || o.Excludes?.Contains(stand.Id) == true) continue;
            var t = Largest(o.Size);
            var p = f.In(o.At, o.Heading).Move(-t.Wheelbase);
            foreach (var b in RampBody.Of(t).Boxes) g.Shut(new RampBox(p.Move(b.Box.At.Y, b.Box.At.X).At, p.Ahead, b.Box.Half, b.Box.Across), 0.5f);
        }
        return g;
    }
}
