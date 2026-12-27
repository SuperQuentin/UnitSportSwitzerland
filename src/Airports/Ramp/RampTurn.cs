using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Ramp;

// Plain C# (linked into the unit tests).

/// <summary>A drive of a vehicle, and what it does where it gets to (null: it waits in its slot).</summary>
public sealed record RampLeg(double From, RampWay Way, RampJob? Job, RampStop? Stop)
{
    public double To => From + Way.Seconds;
}

/// <summary>A vehicle of the stand with all it does for one aircraft.</summary>
public sealed class RampCar
{
    public required RampVehicle Vehicle { get; init; }
    public required RampPose Slot { get; init; }
    /// <summary>The door it is behind while it has nothing to do; null: it waits beside the stand.</summary>
    public RampGate? Gate { get; init; }

    /// <summary>Behind its door, not to be seen.</summary>
    public bool Away(double t) => Gate != null && (LegAt(t) is not { } leg || leg.Job == null && t > leg.To);
    public readonly List<RampLeg> Legs = [];

    /// <summary>What it is doing: its last drive begun, or null before the first.</summary>
    public RampLeg? LegAt(double t)
    {
        for (int i = Legs.Count - 1; i >= 0; i--) if (Legs[i].From <= t) return Legs[i];
        return null;
    }

    public (RampPose Pose, float V, float S, RampLeg? Leg) At(double t)
    {
        if (LegAt(t) is not { } leg) return (Slot, 0, 0, null);
        var (s, v) = leg.Way.After((float)(t - leg.From));
        return (leg.Way.At(s), v, s, leg);
    }

    /// <summary>What it stands at its place for, from when it is there until it leaves.</summary>
    public (RampJob Job, RampStop Stop)? Standing(double t) =>
        LegAt(t) is { Job: { } j, Stop: { } s } leg && t >= leg.To ? (j, s) : null;

    /// <summary>Seconds its lift takes up, and down.</summary>
    public const float Raise = 25;

    /// <summary>How far its belt, deck or box is up, 0 to 1: up at once when it stands, down before it leaves.</summary>
    public float Raised(double t)
    {
        if (LegAt(t) is not { Job: { } j } leg || t < leg.To) return 0;
        double most = Math.Min(Raise, Math.Max(1, (j.To - leg.To) / 3));
        return (float)Math.Clamp(Math.Min(t - leg.To, j.To - t) / most, 0, 1);
    }

    /// <summary>What it takes up at a time, its carts where they follow.</summary>
    public void Boxes(double t, List<RampBox> to)
    {
        if (Away(t)) return;
        var size = RampKit.Of(Vehicle);
        var (pose, _, s, leg) = At(t);
        to.Add(new RampBox(pose, size.Rear, size.Front, size.Width));
        for (int i = 0; i < size.Carts; i++) to.Add(new RampBox(Cart(size, leg, pose, s, i), size.CartLength / 2, size.CartLength / 2, size.CartWidth));
    }

    /// <summary>A cart rolls where the tractor's rear axle went.</summary>
    public static RampPose Cart(RampSize size, RampLeg? leg, in RampPose tractor, float s, int i) =>
        leg == null ? tractor.Move(-size.CartAt(i)) : leg.Way.At(s - size.CartAt(i));
}

/// <summary>
/// One aircraft's turnaround (#2818): every vehicle of the stand with its drives, seconds after on blocks (a lone departure: before off
/// blocks), in the frame of the aircraft. A pure function of the stand, the type and the flight's times: each peer makes its own from the clock.
/// </summary>
public sealed class RampTurn
{
    public required RampLayout Layout { get; init; }
    public required RampStay Stay { get; init; }
    public readonly List<RampCar> Cars = [];
    /// <summary>What was to be done and is not, with the reason: no vehicle, no way.</summary>
    public readonly List<string> Left = [];
    /// <summary>From the first vehicle's or person's coming to the last vehicle's going, off blocks at the earliest.</summary>
    public double Begins { get; private set; }
    public double Ends { get; private set; }
    /// <summary>Off blocks as this turn counts; null: the aircraft stays.</summary>
    public double? OffAt => Stay.Off is { } o ? Stay.In ? o : 0 : null;

    /// <summary>The apron as the vehicles find it with the aircraft there.</summary>
    private RampGround _ground = null!, _under = null!;
    private readonly List<RampBox> _slots = [];
    private List<RampSlot> _yardSlots = [];
    private Vector2 _shift;
    private int _most = 9000;
    private RampYard _yard = null!;

    private sealed class Visit
    {
        public required RampJob Job;
        public required RampStop Stop;
        public required RampCar Car;
        public double From, To;
        public int Waited;
        public bool There;
    }

    /// <param name="slots">What serves it, and whence (<see cref="RampPool.SlotsFor"/>); null: all through the stand's gate.</param>
    public static RampTurn Of(RampYard yard, RampLayout layout, RampStay stay, IReadOnlyList<RampSlot>? slots = null)
    {
        var turn = new RampTurn { Layout = layout, Stay = stay };
        turn.Make(yard, slots ?? yard.Slots);
        return turn;
    }

    /// <summary>Places at the walls near by, from the main wheels.</summary>
    public IReadOnlyList<Vector2> Walls { get; private set; } = [];

    private void Make(RampYard yard, IReadOnlyList<RampSlot> slots)
    {
        // the yard is measured from the nose wheel, the aircraft from its main wheels
        var shift = new Vector2(0, Layout.Type.Wheelbase);
        _shift = shift;
        (_ground, _under) = Grounds(yard.Ground.Moved(shift), Layout);
        _yardSlots = [.. slots];
        Walls = [.. yard.Walls.Select(w => w + shift)];
        // the de-icers of a winter's day are the airport's: they come through the door
        if (Stay.Ice > 0 && yard.Gate is { } door) foreach (var _ in Layout.Ice) _yardSlots.Add(RampSlot.Behind(RampVehicle.Deicer, door));
        foreach (var s in _yardSlots)
        {
            Cars.Add(new RampCar { Vehicle = s.Vehicle, Slot = s.Pose with { At = s.Pose.At + shift }, Gate = s.Gate is { } g ? new RampGate(g.Wall with { At = g.Wall.At + shift }) : null });
            // whoever is behind a door is in nobody's way
            _slots.Add(s.Gate == null ? RampSlot.BoxAt(s.Vehicle, Cars[^1].Slot) : new RampBox(new Vector2(1000, 1000), Vector2.Down, 0.1f, 0.1f));
        }

        var visits = new List<Visit>();
        var busy = new Dictionary<RampCar, RampTask>();
        foreach (var job in RampTimes.Of(Stay, Layout))
        {
            var stop = Layout.For(job.Task)!;
            // the same one for the same work, else one that has nothing to do yet, else the lorry of the other door
            var car = Cars.FirstOrDefault(c => busy.TryGetValue(c, out var t) && t == job.Task)
                ?? Cars.FirstOrDefault(c => c.Vehicle == stop.Vehicle && !busy.ContainsKey(c))
                ?? Cars.FirstOrDefault(c => c.Vehicle == stop.Vehicle && visits.Where(v => v.Car == c).All(v => v.To < job.From));
            if (car == null) { Left.Add($"{job.Task}: no {stop.Vehicle}"); continue; }
            busy.TryAdd(car, job.Task);
            visits.Add(new Visit { Job = job, Stop = stop, Car = car, From = job.From, To = job.To });
        }

        // in the order things happen: those who leave make room for those who come, and who finds no room waits for it
        var events = new PriorityQueue<(bool Comes, Visit V), (double, bool, int)>();
        void Plan(bool comes, Visit v) => events.Enqueue((comes, v), (comes ? v.From : v.To, comes, (int)v.Job.Task));
        foreach (var v in visits) Plan(true, v);
        var gone = new HashSet<Visit>();
        double latest = Stay.Off is { } o0 ? (Stay.In ? o0 : 0) - 150 : double.PositiveInfinity;
        while (events.TryDequeue(out var e, out _))
        {
            var (comes, v) = e;
            if (gone.Contains(v)) continue;
            // the carts come to a belt that is there, and are gone before it leaves
            if (RampLayout.Pair(v.Job.Task) is not 0 and var pair && visits.FirstOrDefault(o => o != v && !gone.Contains(o) && RampLayout.Pair(o.Job.Task) == pair && o.From < v.To && o.To > v.From) is { } with)
            {
                bool belt = v.Job.Task is RampTask.HoldForward or RampTask.HoldAft;
                if (comes && !belt && !with.There && with.From + 20 > v.From) { v.From = with.From + 20; Plan(true, v); continue; }
                if (!comes && belt && with.There && with.To + 20 > v.To) { v.To = with.To + 20; Plan(false, v); continue; }
            }
            double at = comes ? v.From : v.To;
            // who found none waits for room, and then looks less long
            _most = v.Waited == 0 ? 9000 : 2000;
            var next = comes ? null : visits.Where(o => o.Car == v.Car && o.From >= v.Job.To && !gone.Contains(o)).MinBy(o => o.From);
            // a belt does not wait for the carts that wait for it
            bool Waits(Visit o) => comes && !o.There && v.Job.Task is RampTask.HoldForward or RampTask.HoldAft && RampLayout.Pair(o.Job.Task) == RampLayout.Pair(v.Job.Task);
            bool Stands(Visit o) => o != v && !Waits(o) && !gone.Contains(o) && o.Car != v.Car && (o.There || (comes ? o.From < at + 5 && o.To > at - 40 : o.From < at + 40 && o.To > at - 5));
            var standing = visits.Where(Stands).SelectMany(o => o.Stop.Boxes()).ToList();
            var parked = _slots.Where((_, i) => Cars[i] != v.Car).ToList();
            standing.AddRange(parked);
            if (comes)
            {
                // already there from the door before?
                if (v.There) { Plan(false, v); continue; }
                var arrive = To(v.Stop, v.Car, standing);
                if (arrive != null && ShutsIn(v, standing)) arrive = null;
                double from = double.NaN;
                if (arrive != null)
                {
                    from = v.From - arrive.Seconds;
                    if (v.Car.Legs.Count > 0) from = Math.Max(from, v.Car.Legs[^1].To + 5);
                    from = Quiet(v.Car, arrive, from, 25, v.Job);
                }
                if (double.IsNaN(from))
                {
                    // room later?
                    v.From += 45;
                    if (v.Waited++ < 14) { Plan(true, v); continue; }
                    Skip(v, $"no way there ({RampRouter.Why})");
                    continue;
                }
                double late = from + arrive!.Seconds - v.Job.From;
                if (late > 5 && v.Job.To < latest - 200) v.To = Math.Min(latest, v.Job.To + late);
                v.From = from + arrive.Seconds;
                if (v.From > v.To - 60) { Skip(v, "too late"); continue; }
                v.There = true;
                v.Car.Legs.Add(new RampLeg(from, arrive, v.Job with { From = v.From, To = v.To, Work = Math.Max(v.Job.Work, v.From + 10), Done = Math.Min(v.Job.Done + v.To - v.Job.To, v.To) }, v.Stop));
                if (v.Job.Task != RampTask.Push && double.IsFinite(v.To)) Plan(false, v);   // the tug goes with the aircraft
            }
            else
            {
                RampWay? way = null;
                bool on = next != null && next.Stop.Task != v.Stop.Task && next.From - v.To < 300 && next.Stop.Gear > 0 && (way = Across(v.Stop, next.Stop, standing)) != null;
                double from = way == null ? double.NaN : Quiet(v.Car, way, v.To, 40, next!.Job);
                if (double.IsNaN(from)) (on, way) = (false, From(v.Stop, v.Car, standing));
                if (!on && way != null) from = Quiet(v.Car, way, v.To, 40);
                if (double.IsNaN(from))
                {
                    v.To += 45;
                    if (v.Waited++ < 20) { Plan(false, v); continue; }
                    Left.Add($"{v.Job.Task}: shut in ({RampRouter.Why})");
                    continue;
                }
                v.To = from;
                v.There = false;
                if (on)
                {
                    next!.There = true;
                    double late = Math.Max(0, from + way!.Seconds - next!.From);
                    next.From = from + way.Seconds;
                    if (next.Job.To + late < latest) next.To = next.Job.To + late;
                }
                v.Car.Legs.Add(on ? new RampLeg(from, way!, next!.Job with { From = next.From, To = next.To }, next.Stop) : new RampLeg(from, way!, null, null));
            }
        }
        foreach (var c in Cars) c.Legs.Sort((a, b) => a.From.CompareTo(b.From));
        // (a megabyte a turn that nobody needs until the push is over)
        (_yard, _ground, _under) = (yard, null!, null!);
        var all = Cars.SelectMany(c => c.Legs).ToList();
        // its people come before the aircraft, and stay with it until it goes, when the last vehicle but the tug has long gone
        double first = Stay.In ? -RampCrew.Before : -RampCrew.Early, last = OffAt ?? 0;
        (Begins, Ends) = (all.Select(l => l.From).Append(first).Min(), all.Select(l => l.To).Append(last).Max());

        // whoever comes must get away again, and leave the others their way: else they would wait for one another
        bool ShutsIn(Visit v, List<RampBox> standing)
        {
            if (v.Job.Task != RampTask.Push && From(v.Stop, v.Car, standing) == null) return true;
            foreach (var o in visits)
            {
                if (!o.There || o == v || o.Car == v.Car || o.Job.Task == RampTask.Push || o.Stop.Pose.At.DistanceTo(v.Stop.Pose.At) > 32) continue;
                if (RampLayout.Pair(o.Job.Task) is not 0 and var pair && pair == RampLayout.Pair(v.Job.Task)) continue;
                var there = visits.Where(x => x != o && (x == v || x.There) && (RampLayout.Pair(x.Job.Task) == 0 || RampLayout.Pair(x.Job.Task) != RampLayout.Pair(o.Job.Task))).SelectMany(x => x.Stop.Boxes()).ToList();
                there.AddRange(_slots.Where((_, i) => Cars[i] != o.Car));
                if (From(o.Stop, o.Car, there) != null) continue;
                RampRouter.Why = $"it would shut in {o.Job.Task}";
                return true;
            }
            return false;
        }

        // without its loader a train has nothing to do
        void Skip(Visit v, string why)
        {
            gone.Add(v);
            Left.Add($"{v.Job.Task}: {why}");
            if (v.Job.Task is RampTask.HoldForward or RampTask.HoldAft)
                foreach (var o in visits) if (o != v && RampLayout.Pair(o.Job.Task) == RampLayout.Pair(v.Job.Task) && o.From >= v.From) gone.Add(o);
        }
    }

    // ---- ways -----------------------------------------------------------------------------------------

    private const float Under = 2.6f;
    private RampGround On(RampSize s) => s.Height < 2 ? _under : _ground;

    /// <summary>The ground with the aircraft on it, for what is high and for what is low: carts and belts pass where a wing is high enough.</summary>
    private static (RampGround High, RampGround Low) Grounds(RampGround free, RampLayout layout)
    {
        var low = new RampGround(free);
        foreach (var b in layout.Body.Boxes) { free.Shut(b.Box, 0.15f); if (b.Low < Under) low.Shut(b.Box, 0.15f); }
        foreach (var b in layout.People) { free.Shut(b); low.Shut(b); }
        return (free, low);
    }

    private static readonly RampTask[] Tried = [RampTask.CaterFront, RampTask.TrainForward, RampTask.TrainAft, RampTask.Waste, RampTask.Water, RampTask.Push];
    public static readonly int Best = Tried.Length * 2;

    /// <summary>How well a door serves a stand: how many ways the lorries, the trains and the tug have, there and back; 0 where whoever comes out has no room beside those at work.</summary>
    public static int Serves(RampGate gate, RampLayout layout, RampGround free, int most) => Serves(v => RampSlot.Behind(v, gate), layout, free, most);
    /// <summary>The same of a door out on the apron, from the main wheels.</summary>
    public static int Serves(RampDoor door, RampLayout layout, RampGround free, int most) => Serves(v => new RampSlot(v, door.Exit, [], [], door.Exit, door.Entry), layout, free, most);

    private static int Serves(Func<RampVehicle, RampSlot> from, RampLayout layout, RampGround free, int most)
    {
        var turn = new RampTurn { Layout = layout, Stay = default };
        (turn._ground, turn._under) = Grounds(new RampGround(free), layout);
        turn._most = most;
        foreach (var stop in layout.Stops)
        {
            var slot = from(stop.Vehicle);
            var z = stop.Size;
            foreach (var pose in new[] { slot.Exit, slot.Entry })
            {
                // more than the search asks for: another type's ground falls otherwise on the cells
                var box = new RampBox(pose, z.Rear, z.Front, z.WidthMost);
                if (!turn._ground.Clear(box, 0.9f)) return 0;
                foreach (var o in layout.Stops) foreach (var b in o.Boxes()) if (b.Touches(box, 0.4f)) return 0;
            }
        }
        int n = 0;
        foreach (var task in Tried)
        {
            if (layout.For(task) is not { } stop) { n += 2; continue; }
            var slot = from(stop.Vehicle);
            if (turn.To(stop, slot, []) == null) continue;
            n++;
            if (turn.Return(stop.Size, stop.Pose, slot, stop.Gear == 0 ? 0 : -stop.Gear, stop.Gear == 0 ? 0 : Lead(stop), [], turn.Beside(stop)) != null) n++;
        }
        return n;
    }

    /// <summary>A vehicle's slot, from the main wheels.</summary>
    private RampSlot SlotOf(RampCar car)
    {
        var s = _yardSlots[Cars.IndexOf(car)];
        return s with { Pose = car.Slot, Exit = s.Exit with { At = s.Exit.At + _shift }, Entry = s.Entry with { At = s.Entry.At + _shift } };
    }

    private Func<RampBox, bool> Beside(RampStop s) => b =>
        Layout.Body.Hit(b, s.Size.Height, 0.05f, 0.2f, s.Vehicle is not (RampVehicle.BeltLoader or RampVehicle.ContainerLoader)) == null;

    private static float Lead(RampStop s) => s.Task == RampTask.Push ? 0.5f : s.Gear == 0 ? s.Size.Tail : s.Gear > 0 ? 3 : 1;

    /// <summary>Back to its slot: to where its way in begins, and in.</summary>
    private RampWay? Return(RampSize size, RampPose from, RampSlot slot, int gear, float lead, IReadOnlyList<RampBox> standing, Func<RampBox, bool>? beside)
    {
        var arcs = RampRouter.Find(On(size), size, from, slot.Entry, gear, lead, 0, false, standing, beside, _most);
        return arcs == null ? null : new RampWay(from, [.. arcs, .. slot.In], size.Speed);
    }

    private RampWay? From(RampStop s, RampCar car, IReadOnlyList<RampBox> standing) =>
        Return(s.Size, s.Pose, SlotOf(car), s.Gear == 0 ? 0 : -s.Gear, s.Gear == 0 ? 0 : Lead(s), standing, Beside(s));

    private RampWay? To(RampStop s, RampCar car, IReadOnlyList<RampBox> standing) => To(s, SlotOf(car), standing);

    private RampWay? To(RampStop s, RampSlot slot, IReadOnlyList<RampBox> standing)
    {
        // searched from the place backwards, then turned round
        var arcs = RampRouter.Find(On(s.Size), s.Size, s.Pose.Flipped(), slot.Exit.Flipped(), s.Gear == 0 ? 0 : s.Gear, Lead(s), 0, true, standing, Beside(s), _most);
        if (arcs == null) return null;
        return new RampWay(slot.Pose, [.. slot.Out, .. RampWay.Reversed(s.Pose.Flipped(), arcs).Arcs], s.Size.Speed);
    }

    /// <summary>From one door to the next without going home.</summary>
    private RampWay? Across(RampStop a, RampStop b, IReadOnlyList<RampBox> standing)
    {
        float lead = Lead(b);
        var size = b.Size;
        while (lead < 20 && !_ground.Clear(new RampBox(b.Pose.Move(-lead), size.Rear, size.Front, size.Width), 0.4f)) lead += 0.5f;
        var arcs = RampRouter.Find(On(size), size, a.Pose, b.Pose.Move(-lead), -a.Gear, Lead(a), 0, false, standing, Beside(a));
        if (arcs == null) return null;
        arcs.Add(new RampArc(lead, 0, 1));
        return new RampWay(a.Pose, arcs, size.Speed);
    }

    /// <summary>The tug's way back to its slot from where it let the aircraft go, round it. Any thread, once the turn is made; one at a time.</summary>
    /// <param name="aircraft">Its main wheels, where it was pushed to.</param>
    public RampWay? Home(RampCar car, RampPose from, RampPose aircraft)
    {
        _ground = _yard.Ground.Moved(_shift);
        foreach (var b in Layout.Body.Boxes) _ground.Shut(new RampBox(aircraft.Move(b.Box.At.Y, b.Box.At.X).At, aircraft.Ahead, b.Box.Half, b.Box.Across), 0.15f);
        _under = _ground;
        _most = 9000;
        var way = Return(RampKit.Of(car.Vehicle), from, SlotOf(car), -1, 2, _slots.Where((_, i) => Cars[i] != car).ToList(), null);
        (_ground, _under) = (null!, null!);
        return way;
    }

    /// <summary>The first moment from which a drive meets nobody else on the move, trying some; NaN: there is none.</summary>
    private double Quiet(RampCar car, RampWay way, double from, int tries, RampJob? job = null)
    {
        var mine = new List<RampBox>();
        var theirs = new List<RampBox>();
        var probe = new RampCar { Vehicle = car.Vehicle, Slot = car.Slot, Gate = car.Gate };
        double latest = Cars.SelectMany(c => c.Legs).Select(l => l.To).DefaultIfEmpty(from).Max();
        for (int late = 0; late <= tries; late++)
        {
            double at = from + late * 3;
            probe.Legs.Clear();
            probe.Legs.Add(new RampLeg(at, way, job, null));
            if (!Meets(at)) return at;
        }
        return double.NaN;

        bool Meets(double at)
        {
            // on its way, and where it then stands as long as others are known to drive by
            for (double t = at; t <= Math.Max(at + way.Seconds, latest); t += 0.5)
            {
                bool stands = t > at + way.Seconds + 1;
                mine.Clear();
                probe.Boxes(t, mine);
                foreach (var o in Cars)
                {
                    if (o == car || o.LegAt(t) is not { } leg || stands && t > leg.To + 1) continue;
                    theirs.Clear();
                    o.Boxes(t, theirs);
                    foreach (var a in mine) foreach (var b in theirs) if (a.Touches(b, stands || t > leg.To ? 0.15f : 0.9f)) return true;
                }
            }
            return false;
        }
    }
}
