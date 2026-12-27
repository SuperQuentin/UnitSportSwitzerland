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

/// <summary>Where a vehicle that serves a stand waits between two aircraft: in a row of the airport's (<see cref="RampPool"/>), or behind a <see cref="Gate"/>.</summary>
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

/// <summary>Where the airport's ways and a stand's meet, on open ground (#2818): who comes stands at the first, who goes at the second.</summary>
public readonly record struct RampDoor(RampPose Exit, RampPose Entry);

/// <summary>
/// A stand's own ground (#2818): what its vehicles may drive on and where they come from. A pure function of the airport's network, the same
/// on every peer; in the frame of an aircraft whose nose wheel is on the stand's stop, so that it changes with the wheelbase
/// (<see cref="Shift"/>).
/// </summary>
public sealed class RampYard
{
    public required SiteStand Stand { get; init; }
    /// <summary>The apron with the buildings and the aircraft on the stands beside, from the nose wheel's stop.</summary>
    public required RampGround Ground { get; init; }
    private readonly object _lock = new();
    private Func<RampGate?>? _findGate;
    private RampGate? _gate;
    /// <summary>
    /// Where what is not of the airport's rows comes from; null: no building is near, and nothing serves on the apron's far end. Looked for when it is
    /// first asked for: hundredths of a second to a second.
    /// </summary>
    public RampGate? Gate
    {
        get { lock (_lock) { if (_findGate is { } find) (_gate, _findGate) = (find(), null); return _gate; } }
        init => _gate = value;
    }
    private bool _looked;
    private RampDoor? _door;
    /// <summary>Where vehicles from the rows come to and leave from. Found once, for the first who asks: what is asked must be the same for all.</summary>
    /// <param name="joined">Whether the airport's vehicles get to a door's exit and away from its entry, in this frame.</param>
    public RampDoor? DoorBy(Func<RampPose, RampPose, bool> joined)
    {
        lock (_lock) { if (!_looked) (_door, _looked) = (DoorOf(Stand.Size, Ground, joined), true); return _door; }
    }

    /// <summary>Of the buildings near by, places before their walls: where people come out and go in who have no vehicle near.</summary>
    public IReadOnlyList<Vector2> Walls { get; init; } = [];

    private List<RampSlot>? _slots;
    /// <summary>All that a stand of its size needs, behind its <see cref="Gate"/>: for tests and the model viewer, where there are no rows.</summary>
    public List<RampSlot> Slots => _slots ??= Gate is { } g ? [.. Fleet(Stand.Size, _gives).Select(v => RampSlot.Behind(v, g))] : [];
    private RampStand _gives;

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

    /// <summary>The same in the airport's plane.</summary>
    public static RampBox RoomOf(SiteStand s)
    {
        var r = Room(s.Size);
        var p = ServiceRoads.Pose(s.At, s.Heading);
        return new RampBox(p.Move(r.At.Y, r.At.X).At, p.Ahead, r.Half, r.Across);
    }

    /// <summary>Every stand's yard that passengers' or cargo aircraft use.</summary>
    /// <param name="solid">What else stands on the apron: the jet bridges (<see cref="Bridges.SiteBridges.Standing"/>); the floodlight masts it knows.</param>
    /// <param name="rows">What is parked on the aprons, in the airport's plane.</param>
    public static List<RampYard> Of(AirportSite site, Func<SiteStand, RampStand> gives, IReadOnlyList<(SitePoint At, double Heading, float Half, float Across)>? solid = null, IReadOnlyList<RampBox>? rows = null)
    {
        var stands = site.Stands.Where(s => s.Use is ApronUse.Passenger or ApronUse.Cargo).OrderBy(s => s.Id, StringComparer.Ordinal).ToList();
        var yards = new RampYard[stands.Count];
        const float foot = ServiceRoads.Mast;
        solid = [.. solid ?? [], .. Airfield.AirfieldLights.MastsOf(site).Select(m => (m.At, m.Heading, foot, foot))];
        System.Threading.Tasks.Parallel.For(0, stands.Count, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(System.Environment.ProcessorCount / 4, 1, 4) }, i =>
        {
            var (stand, stop) = (stands[i], ServiceRoads.Pose(stands[i].At, stands[i].Heading));
            var ground = GroundOf(site, stand, solid);
            foreach (var b in rows ?? [])
                if (b.At.DistanceTo(stop.At) < RampGround.Reach * 1.5f)
                {
                    var p = RampPool.Into(stop, new RampPose(b.At, Terminal.PlanMath.Atan2(b.Along.X, b.Along.Y)));
                    ground.Shut(new RampBox(p.At, p.Ahead, b.Half, b.Across), 0.2f);
                }
            yards[i] = new RampYard { Stand = stand, Ground = ground, Walls = WallsOf(site, stand), _gives = gives(stand), _findGate = () => GateOf(site, stand, ground) };
        });
        return [.. yards];
    }

    private static List<Vector2> WallsOf(AirportSite site, SiteStand stand)
    {
        var walls = new List<Vector2>();
        var frame = new Frame(stand);
        foreach (var ring in site.Terminals.Select(t => t.Outline.Outer).Concat(site.Buildings.Select(b => b.Outline.Outer)))
            for (int i = 0; i < ring.Count; i++)
            {
                var (a, b) = (frame.In(ring[i]), frame.In(ring[(i + 1) % ring.Count]));
                float length = a.DistanceTo(b);
                for (float d = 2; d < length - 1; d += 6) if (a.Lerp(b, d / length) is var p && p.Length() < 90) walls.Add(p);
            }
        return walls;
    }

    /// <summary>A yard on an open apron: for tests, and where nothing is known of the ground.</summary>
    public static RampYard Empty(AircraftCode size, RampStand gives)
    {
        var ground = new RampGround(open: true);
        // a wall across the apron, right of the nose
        var gate = new RampGate(new RampPose(new Vector2(95, 20), -MathF.PI / 2));
        return new RampYard { Stand = new SiteStand { Size = size }, Ground = ground, _gives = gives, Gate = gate };
    }

    /// <summary>
    /// The door of a stand: 26 m of open ground two can pass each other on, from which most of what serves an aircraft finds its place and the way back.
    /// </summary>
    private static RampDoor? DoorOf(AircraftCode size, RampGround ground, Func<RampPose, RampPose, bool> joined)
    {
        var room = Room(size);
        var type = Largest(size);
        var shift = new Vector2(0, type.Wheelbase);
        var free = ground.Moved(shift);
        var layout = RampLayout.On(type, new RampStand(false, true), free);
        var near = new RampGround(free);
        near.Shut(new RampBox(room.At + shift, room.Along, room.Half - 4, 5));
        var far = near.From(new Vector2(room.Across * 0.5f + 4, room.At.Y + shift.Y - room.Half - 6), 1.7f);
        var likely = new List<(int Far, RampPose Mid)>();
        const int step = 5, n = (int)(RampGround.Reach / step) - 3;
        for (int y = -n; y <= n; y++)
            for (int x = -n; x <= n; x++)
            {
                var at = new Vector2(x * step, y * step);
                if (RampGround.IndexOf(at) is var i && (i < 0 || far[i] == int.MaxValue) || free.Room(at) < 4.5f) continue;
                for (int turn = 0; turn < 4; turn++) likely.Add((far[i] + (free.IsLane(at) ? 300 : 0) + (turn % 2 == 0 ? 0 : 20), new RampPose(at, RampPose.Wrap(turn * MathF.PI / 2))));
            }
        RampDoor? best = null;
        int most = 0, tried = 0;
        var seen = new List<Vector2>();
        foreach (var (_, mid) in likely.OrderBy(l => l.Far).ThenBy(l => l.Mid.At.X).ThenBy(l => l.Mid.At.Y).ThenBy(l => l.Mid.Heading))
        {
            if (seen.Any(s => s.DistanceTo(mid.At) < 12) || !free.Clear(new RampBox(mid, 13, 13, 9), 0.3f)) continue;
            // who comes keeps right of who goes
            var door = new RampDoor(mid.Move(0, 2.4f), mid.Move(0, -2.4f).Flipped());
            RampDoor there = new(door.Exit with { At = door.Exit.At - shift }, door.Entry with { At = door.Entry.At - shift });
            int serves = RampTurn.Serves(door, layout, free, 1500);
            if (serves == 0 || !joined(there.Exit, there.Entry)) continue;
            seen.Add(mid.At);
            if (serves > most) (best, most) = (there, serves);
            if (serves >= RampTurn.Best || ++tried >= 7) break;
        }
        return best;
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
