using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Airports.Fleet;
using UnitSport.Airports.Flights;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Ramp;

// Plain C# (linked into the unit tests).

/// <summary>Where a vehicle of a stand waits between two aircraft.</summary>
public readonly record struct RampSlot(RampVehicle Vehicle, RampPose Pose)
{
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

    /// <summary>The vehicles a stand of a letter has: enough for every type that may come.</summary>
    public static List<RampVehicle> Fleet(AircraftCode size, RampStand stand)
    {
        var l = new List<RampVehicle>();
        bool under = size >= AircraftCode.C, wide = size > AircraftCode.C;
        l.Add(RampVehicle.Tug);
        if (!stand.Bridge) l.Add(RampVehicle.Gpu);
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
    public static List<RampYard> Of(AirportSite site, Func<SiteStand, RampStand> gives)
    {
        var yards = new List<RampYard>();
        var taken = new List<(SitePoint At, double Heading, RampVehicle V)>();
        foreach (var stand in site.Stands.Where(s => s.Use is ApronUse.Passenger or ApronUse.Cargo).OrderBy(s => s.Id, StringComparer.Ordinal))
        {
            var ground = GroundOf(site, stand);
            var frame = new Frame(stand);
            // one set for places that lie over each other
            var parked = taken.Where(t => t.At.DistanceTo(stand.At) < RampGround.Reach).Select(t => (Box: RampSlot.BoxAt(t.V, frame.In(t.At, t.Heading)), t.V)).ToList();
            var slots = Slot(ground, stand.Size, Fleet(stand.Size, gives(stand)), Others(site, stand, frame), parked.Select(p => p.Box));
            foreach (var s in slots) { var (at, heading) = frame.Out(s.Pose); taken.Add((at, heading, s.Vehicle)); }
            yards.Add(new RampYard { Stand = stand, Ground = ground, Slots = slots });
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
        return new RampYard { Stand = new SiteStand { Size = size }, Ground = ground, Slots = Slot(ground, size, Fleet(size, gives), [], []) };
    }

    /// <summary>Looking at the aircraft first.</summary>
    private static readonly float[] Turns = [MathF.PI, MathF.PI / 2, -MathF.PI / 2, 0];

    /// <summary>Kept free round one that waits: ahead of it to leave, behind a train to come in.</summary>
    private static RampBox Run(RampVehicle v, in RampPose p)
    {
        var s = RampKit.Of(v);
        return new RampBox(p, s.Tail + (s.Carts > 0 ? 6 : 1), s.Front + s.Turn, s.WidthMost + 0.6f);
    }

    private static List<RampSlot> Slot(RampGround ground, AircraftCode size, List<RampVehicle> fleet, List<RampBox> others, IEnumerable<RampBox> parked)
    {
        var wait = new RampGround(ground);
        var room = Room(size);
        wait.Shut(room);
        foreach (var o in others) wait.Shut(o);
        foreach (var p in parked) wait.Shut(p, 0.6f);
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
        var slots = new List<RampSlot>();
        var boxes = new List<RampBox>();
        foreach (var v in fleet)
        {
            var s = RampKit.Of(v);
            RampSlot? Found()
            {
                foreach (var (_, at) in places)
                    for (int turn = 0; turn < 4; turn++)
                    {
                        var pose = new RampPose(at, RampPose.Wrap(Turns[turn]));
                        var slot = new RampSlot(v, pose);
                        // room to come in from behind and to leave ahead
                        var run = Run(v, pose);
                        if (!wait.Clear(slot.Box, 0.5f) || !near.Clear(run, 0.4f)) continue;
                        int ahead = RampGround.IndexOf(pose.Move(s.Front + 4).At);
                        if (ahead < 0 || reach[ahead] == int.MaxValue) continue;
                        bool free = true;
                        foreach (var b in boxes) free &= !b.Touches(run, 0.4f);
                        foreach (var o in slots) free &= !Run(o.Vehicle, o.Pose).Touches(slot.Box, 0.4f);
                        if (free) return slot;
                    }
                return null;
            }
            if (Found() is not { } found) continue;
            slots.Add(found);
            boxes.Add(found.Box);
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

    private static RampGround GroundOf(AirportSite site, SiteStand stand)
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
