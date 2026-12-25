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

    /// <summary>What it takes up at a time, its carts where they follow.</summary>
    public void Boxes(double t, List<RampBox> to)
    {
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
    public double Begins { get; private set; }
    public double Ends { get; private set; }

    /// <summary>The apron as the vehicles find it with the aircraft there.</summary>
    private RampGround _ground = null!, _under = null!;
    private readonly List<RampBox> _slots = [];

    private sealed class Visit
    {
        public required RampJob Job;
        public required RampStop Stop;
        public required RampCar Car;
        public double From, To;
        public int Waited;
        public bool There;
    }

    public static RampTurn Of(RampYard yard, RampLayout layout, RampStay stay)
    {
        var turn = new RampTurn { Layout = layout, Stay = stay };
        turn.Make(yard);
        return turn;
    }

    private void Make(RampYard yard)
    {
        // the yard is measured from the nose wheel, the aircraft from its main wheels
        var shift = new Vector2(0, Layout.Type.Wheelbase);
        _ground = yard.Ground.Moved(shift);
        // carts and belts pass where a wing is high enough
        _under = new RampGround(_ground);
        foreach (var b in Layout.Body.Boxes) { _ground.Shut(b.Box, 0.15f); if (b.Low < Under) _under.Shut(b.Box, 0.15f); }
        foreach (var b in Layout.People) { _ground.Shut(b); _under.Shut(b); }
        foreach (var s in yard.Slots)
        {
            Cars.Add(new RampCar { Vehicle = s.Vehicle, Slot = s.Pose with { At = s.Pose.At + shift } });
            _slots.Add(RampSlot.BoxAt(s.Vehicle, Cars[^1].Slot));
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
            var next = comes ? null : visits.Where(o => o.Car == v.Car && o.From >= v.Job.To && !gone.Contains(o)).MinBy(o => o.From);
            bool Stands(Visit o) => o != v && !gone.Contains(o) && o.Car != v.Car && (comes ? o.From < at + 5 && o.To > at - 40 : o.From < at + 40 && o.To > at - 5);
            var standing = visits.Where(Stands).SelectMany(o => o.Stop.Boxes()).ToList();
            var parked = _slots.Where((_, i) => Cars[i] != v.Car).ToList();
            standing.AddRange(parked);
            if (comes)
            {
                // already there from the door before?
                if (v.There) { Plan(false, v); continue; }
                var arrive = To(v.Stop, v.Car.Slot, standing);
                double from = double.NaN;
                if (arrive != null)
                {
                    from = v.From - arrive.Seconds;
                    if (v.Car.Legs.Count > 0) from = Math.Max(from, v.Car.Legs[^1].To + 5);
                    from = Quiet(v.Car, arrive, from, 25);
                }
                if (double.IsNaN(from))
                {
                    // room later?
                    v.From += 45;
                    if (v.Waited++ < 8) { Plan(true, v); continue; }
                    Skip(v, $"no way there ({RampRouter.Why})");
                    continue;
                }
                double late = from + arrive!.Seconds - v.Job.From;
                if (late > 5 && v.Job.To < latest - 200) v.To = Math.Min(latest, v.Job.To + late);
                v.From = from + arrive.Seconds;
                if (v.From > v.To - 60) { Skip(v, "too late"); continue; }
                if (v.Job.Task != RampTask.Push && From(v.Stop, v.Car.Slot, parked) == null) { Skip(v, $"no way back ({RampRouter.Why})"); continue; }
                v.There = true;
                v.Car.Legs.Add(new RampLeg(from, arrive, v.Job with { From = v.From, To = v.To, Work = Math.Max(v.Job.Work, v.From + 10), Done = Math.Min(v.Job.Done + v.To - v.Job.To, v.To) }, v.Stop));
                if (v.Job.Task != RampTask.Push && double.IsFinite(v.To)) Plan(false, v);   // the tug goes with the aircraft
            }
            else
            {
                RampWay? way = null;
                bool on = next != null && next.Stop.Task != v.Stop.Task && next.From - v.To < 300 && next.Stop.Gear > 0 && (way = Across(v.Stop, next.Stop, standing)) != null;
                double from = way == null ? double.NaN : Quiet(v.Car, way, v.To, 40);
                if (double.IsNaN(from)) (on, way) = (false, From(v.Stop, v.Car.Slot, standing));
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
        var all = Cars.SelectMany(c => c.Legs).ToList();
        (Begins, Ends) = all.Count == 0 ? (0, 0) : (all.Min(l => l.From), all.Max(l => l.To));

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

    private const float Straight = 1.5f, Under = 2.6f;
    private RampGround On(RampSize s) => s.Height < 2 ? _under : _ground;

    private Func<RampBox, bool> Beside(RampStop s) => b =>
        Layout.Body.Hit(b, s.Size.Height, 0.05f, 0.2f, s.Vehicle is not (RampVehicle.BeltLoader or RampVehicle.ContainerLoader)) == null;

    private static float Lead(RampStop s) => s.Gear == 0 ? s.Size.Tail : s.Gear > 0 ? 3 : 1;

    private RampWay? From(RampStop s, RampPose slot, IReadOnlyList<RampBox> standing)
    {
        var arcs = RampRouter.Find(On(s.Size), s.Size, s.Pose, slot, s.Gear == 0 ? 0 : -s.Gear, s.Gear == 0 ? 0 : Lead(s), s.Size.Carts > 0 ? s.Size.Tail : Straight, false, standing, Beside(s));
        return arcs == null ? null : new RampWay(s.Pose, arcs, s.Size.Speed);
    }

    private RampWay? To(RampStop s, RampPose slot, IReadOnlyList<RampBox> standing)
    {
        // searched from the place backwards, then turned round
        var arcs = RampRouter.Find(On(s.Size), s.Size, s.Pose.Flipped(), slot.Flipped(), s.Gear == 0 ? 0 : s.Gear, Lead(s), Straight, true, standing, Beside(s));
        if (arcs == null) return null;
        var (start, back) = RampWay.Reversed(s.Pose.Flipped(), arcs);
        return new RampWay(start, back, s.Size.Speed);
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

    /// <summary>The tug's way back to its slot from where it let the aircraft go.</summary>
    public RampWay? Home(RampCar car, RampPose from)
    {
        var size = RampKit.Of(car.Vehicle);
        var slots = _slots.Where((_, i) => Cars[i] != car).ToList();
        var arcs = RampRouter.Find(On(size), size, from, car.Slot, -1, 2, Straight, false, slots);
        return arcs == null ? null : new RampWay(from, arcs, size.Speed);
    }

    /// <summary>The first moment from which a drive meets nobody else on the move, trying some; NaN: there is none.</summary>
    private double Quiet(RampCar car, RampWay way, double from, int tries)
    {
        var mine = new List<RampBox>();
        var theirs = new List<RampBox>();
        var probe = new RampCar { Vehicle = car.Vehicle, Slot = car.Slot };
        for (int late = 0; late <= tries; late++)
        {
            double at = from + late * 3;
            probe.Legs.Clear();
            probe.Legs.Add(new RampLeg(at, way, null, null));
            if (!Meets(at)) return at;
        }
        return double.NaN;

        bool Meets(double at)
        {
            for (double t = at; t <= at + way.Seconds; t += 0.5)
            {
                mine.Clear();
                probe.Boxes(t, mine);
                foreach (var o in Cars)
                {
                    if (o == car || o.LegAt(t) is not { } leg) continue;
                    theirs.Clear();
                    o.Boxes(t, theirs);
                    foreach (var a in mine) foreach (var b in theirs) if (a.Touches(b, 0.15f)) return true;
                }
            }
            return false;
        }
    }
}
