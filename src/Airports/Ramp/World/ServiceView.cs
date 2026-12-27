using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace UnitSport.Airports.Ramp;

/// <summary>
/// The airport's own vehicles as planned (#2818, part 2): each stands in its place until its next outing and drives by the clock. Shared meshes on
/// nodes, renewed by distance as the turnaround's are; out of sight there is nothing. In the airport's plane, X east, −Z north.
/// </summary>
public partial class ServiceView : Node3D
{
    private sealed class Car
    {
        public required RampRig Rig;
        public required List<ServiceRun> Runs;
        public int Number;
        /// <summary>Where it stands before any outing; those planned with it stand where the first begins.</summary>
        public RampPose Slot;
        /// <summary>Driven by somebody else for now (<see cref="Lead"/>).</summary>
        public Func<double, ServiceState?>? Led;
        public bool Out;
        /// <summary>The outing that is on or was last.</summary>
        public int Now;
        public double Drawn = double.NegativeInfinity;
        public float Length;
        public bool Stands;
        public RampPace Pace = new();
        public double Clock;
        public bool Blocked;
        /// <summary>In its place with nothing to do: not looked at again before.</summary>
        public double Rest = double.NegativeInfinity;
        public bool Seen, Whole = true;
        public int Moves;
    }

    /// <summary>Seen so far, m; every frame so near.</summary>
    public const float Far = 900;
    private const float Near = 60;
    private readonly List<Car> _cars = [];
    /// <summary>The ground's height in this node's plane; level when not given.</summary>
    public Func<Vector2, float>? Ground { get; set; }
    /// <summary>How many were moved by the last <see cref="Show"/>.</summary>
    public int Moved { get; private set; }

    private readonly Queue<(RampVehicle Kind, int Number, RampPose Slot, List<ServiceRun> Runs)> _toMake = new();

    /// <summary>A server's: nothing is drawn, only where they are.</summary>
    public bool Bare { get; private init; }

    /// <summary>A vehicle as it is now: what it is out for or was last, the time it keeps itself, and how it is drawn.</summary>
    internal (RampRig Rig, ServiceRun Run, double Clock, bool Seen, bool Whole) Of(int i) => _cars[i] is var c ? (c.Rig, c.Runs[c.Now], c.Clock, c.Seen, c.Whole) : default;

    public static ServiceView Create(IEnumerable<ServiceRun> runs)
    {
        var v = Begin(runs);
        while (v.Make()) { }
        return v;
    }

    /// <summary>None of the vehicles made yet: <see cref="Make"/>, one by one.</summary>
    public static ServiceView Begin(IEnumerable<ServiceRun> runs, bool bare = false)
    {
        var v = new ServiceView { Name = "Services", Bare = bare };
        v.SetProcess(false);
        foreach (var g in runs.Where(r => r.Legs.Count > 0).GroupBy(r => (r.Vehicle, r.Number)).OrderBy(g => g.Key)) v._toMake.Enqueue((g.Key.Vehicle, g.Key.Number, default, [.. g.OrderBy(r => r.Begins)]));
        return v;
    }

    /// <summary>Vehicles in their places, whose outings are not known yet (<see cref="Give"/>).</summary>
    public static ServiceView Begin(IEnumerable<(RampVehicle Kind, int Number, RampPose Slot)> parked)
    {
        var v = new ServiceView { Name = "Services" };
        v.SetProcess(false);
        foreach (var (kind, number, slot) in parked) v._toMake.Enqueue((kind, number, slot, []));
        return v;
    }

    private Car? Find(RampVehicle kind, int number)
    {
        foreach (var c in _cars) if (c.Rig.Vehicle == kind && c.Number == number) return c;
        return null;
    }

    /// <summary>All the outings a vehicle has from now on; those that are on go on as they are given.</summary>
    public void Give(RampVehicle kind, int number, IEnumerable<ServiceRun> runs)
    {
        if (Find(kind, number) is not { } c) return;
        // where it stood last it stands until the next
        if (c.Led == null && c.Runs.Count > 0 && c.Clock > c.Runs[c.Now].Ends) c.Slot = c.Runs[c.Now].Legs[^1].Way.End;
        c.Runs = [.. runs.OrderBy(r => r.Begins)];
        c.Now = 0;
        c.Rest = double.NegativeInfinity;
    }

    /// <summary>Somebody else says where it is, until they say null.</summary>
    public void Lead(RampVehicle kind, int number, Func<double, ServiceState?> where)
    {
        if (Find(kind, number) is not { } c) return;
        (c.Led, c.Rest) = (where, double.NegativeInfinity);
    }

    /// <summary>It drives by itself again, from where it was led to: <see cref="Give"/> comes next.</summary>
    public void Let(RampVehicle kind, int number, RampPose at)
    {
        if (Find(kind, number) is not { } c) return;
        (c.Led, c.Slot, c.Pace, c.Runs) = (null, at, new RampPace(), []);
    }

    /// <summary>Its node, for what sounds or speaks there.</summary>
    public Node3D? NodeOf(RampVehicle kind, int number) => Find(kind, number)?.Rig;
    /// <summary>Whether it is out, and somebody is in its way.</summary>
    public (bool Out, bool Blocked) Doing(RampVehicle kind, int number) => Find(kind, number) is { } c ? (c.Out, c.Blocked) : default;

    /// <summary>One vehicle more; false: there are all.</summary>
    public bool Make()
    {
        if (!_toMake.TryDequeue(out var next)) return false;
        var rig = Bare ? RampRig.Bare(next.Kind) : RampRig.Create(next.Kind);
        rig.Visible = false;
        AddChild(rig);
        _cars.Add(new Car { Rig = rig, Runs = next.Runs, Number = next.Number, Slot = next.Runs.Count > 0 ? next.Runs[0].Legs[0].Way.Start : next.Slot, Length = RampKit.Of(next.Kind).Length });
        return true;
    }

    /// <summary>All there will be.</summary>
    public int Planned => _cars.Count + _toMake.Count;

    public int Count => _cars.Count;
    /// <summary>A vehicle of these: its kind, where it is drawn and whether it drives; one out of sight is not kept up to date and does not.</summary>
    public (RampVehicle Kind, Transform3D At, bool Drives) this[int i] => (_cars[i].Rig.Vehicle, _cars[i].Rig.Transform, _cars[i].Seen && !_cars[i].Stands);

    /// <summary>Whole within the first, beyond the second a plain one stands for it (<see cref="RampFleet"/>), m; 0: always whole.</summary>
    public (float In, float Out) WholeM { get; set; }
    /// <summary>The same for one that is out, whose lamps are seen from afar; 0: no other.</summary>
    public (float In, float Out) OutWholeM { get; set; }
    /// <summary>Whether somebody else has to draw it as a plain one, and how often it was put down so far.</summary>
    public (bool Plain, int Moves) Drawn(int i) => (_cars[i].Seen && !_cars[i].Whole, _cars[i].Moves);

    /// <summary>For the checks: which it is, whether it is out, whether its place is kept up to date, how far behind its plan it is, s, and when it was put there; 0: it stands.</summary>
    public (RampVehicle Kind, int Number, bool Out, bool Seen, double Lag, Vector2 At, double Drawn) Report(int i) => _cars[i] is var c ? (c.Rig.Vehicle, c.Number, c.Out, c.Seen, c.Pace.Lag, new Vector2(c.Rig.Position.X, -c.Rig.Position.Z), c.Stands ? 0 : c.Drawn) : default;

    /// <summary>Who stands in whose way now (<see cref="RampPace"/>).</summary>
    public void Look(IReadOnlyList<RampHurdle> hurdles)
    {
        foreach (var c in _cars)
        {
            c.Blocked = false;
            if (c.Led != null)
            {
                // before its bumper, wherever it is led
                var at = new RampPose(new Vector2(c.Rig.Position.X, -c.Rig.Position.Z), -c.Rig.Rotation.Y);
                foreach (var h in hurdles) c.Blocked |= !h.Wide && RampPace.Away(at.Move(4), RampKit.Of(c.Rig.Vehicle), h.At) < h.Radius + 1 && (h.At - at.At).Dot(at.Ahead) > 2;
                continue;
            }
            if (c.Runs.Count == 0) continue;
            var run = c.Runs[c.Now];
            if (c.Clock < run.Begins || c.Clock > run.Ends) continue;
            foreach (var l in run.Legs)
                if (c.Clock >= l.From && c.Clock < l.To && l.Pace == null)
                {
                    var (s, v) = l.Way.After((float)(c.Clock - l.From));
                    c.Blocked = RampPace.Blocked(l.Way, s, v * (float)c.Pace.Rate, RampKit.Of(run.Vehicle), hurdles);
                }
        }
    }

    /// <summary>The ground is another: all are put down anew.</summary>
    public void Settle()
    {
        // those that stand too
        foreach (var c in _cars) (c.Drawn, c.Rest, c.Stands) = (double.NegativeInfinity, double.NegativeInfinity, false);
    }

    private double _last = double.NaN;

    /// <param name="now">Seconds on the clock the runs were planned on.</param>
    /// <param name="eye">The camera in this node's plane.</param>
    public void Show(double now, Vector3 eye)
    {
        Moved = 0;
        double dt = double.IsNaN(_last) ? 0 : now - _last;
        _last = now;
        foreach (var c in _cars)
        {
            if (now < c.Rest && now > c.Rest - 0.5) continue;
            ServiceRun? run = null;
            ServiceState s;
            double t = c.Clock = now;
            bool idle = false;
            if (c.Led?.Invoke(now) is { } led) s = led;
            else if (c.Runs.Count == 0) (s, idle, c.Led) = (new ServiceState(c.Slot, 0, 0, 0, ServiceAct.Wait, 0), true, null);
            else
            {
                c.Led = null;
                var on = c.Runs[c.Now];
                bool drives = false;
                t = now - c.Pace.Lag;
                if (t >= on.Begins && t <= on.Ends) foreach (var l in on.Legs) drives |= t >= l.From && t < l.To;
                t = c.Clock = c.Pace.Step(now, dt, drives, c.Blocked);
                while (c.Now + 1 < c.Runs.Count && c.Runs[c.Now + 1].Begins <= t) c.Now++;
                while (c.Now > 0 && c.Runs[c.Now].Begins > t) c.Now--;
                run = c.Runs[c.Now];
                // before the first and after the last it stands where they begin and end
                s = run.At(Math.Clamp(t, run.Begins, run.Ends))!.Value;
                idle = t < run.Begins || t > run.Ends;
                if (t < run.Begins && c.Slot != default) s = s with { Pose = c.Slot };
            }
            c.Out = !idle;
            float off = Bare ? 0 : new Vector2(s.Pose.At.X - eye.X, -s.Pose.At.Y - eye.Z).Length();
            bool seen = off < Far;
            var near = !idle && OutWholeM.Out > 0 ? OutWholeM : WholeM;
            bool whole = near.Out <= 0 || off < (c.Whole ? near.Out : near.In);
            if (c.Seen != seen || c.Whole != whole)
            {
                (c.Seen, c.Whole, c.Drawn, c.Stands) = (seen, whole, double.NegativeInfinity, false);
                c.Rig.Visible = seen && whole;
            }
            if (idle) c.Rest = now + 0.25;
            if (!seen) continue;
            if (whole && !Bare) c.Rig.Flash(!idle && s.Act is (ServiceAct.Alarm or ServiceAct.Spray or ServiceAct.Lead or ServiceAct.Watch or ServiceAct.Sweep or ServiceAct.Scare), now);
            bool still = idle || s.V == 0 && !Works(s.Act);
            if (still && c.Stands && t >= c.Drawn) continue;
            // further off a step may be as long as its angle is small
            double every = off < Near ? 0 : Math.Min(0.25, off / 2400);
            if (!still && t >= c.Drawn && t - c.Drawn < every) continue;
            (c.Drawn, c.Stands) = (t, still);
            var at = s.Pose.At;
            float y = 0, pitch = 0;
            if (Ground != null)
            {
                // on both its axles
                var ahead = s.Pose.Ahead * (c.Length * 0.5f);
                y = Ground(at);
                pitch = MathF.Atan2(Ground(at + ahead) - y, c.Length * 0.5f);
            }
            c.Rig.Transform = new Transform3D(new Basis(Vector3.Up, -s.Pose.Heading) * new Basis(Vector3.Right, pitch), new Vector3(at.X, y, -at.Y));
            c.Moves++;
            Moved++;
            if (!whole || Bare) continue;
            bool works = !idle && Works(s.Act) && !(s.Act == ServiceAct.Salute && !Pouring(run!, t));
            c.Rig.Throw = run is { Throw: > 0 } ? run.Throw : RampRig.Furthest;
            c.Rig.Show(new RampShow(s.Rolled, s.Bend, c.Rig.Throw < 30 ? 3 : 13, works ? 1 : 0, works, false, 0), t);
        }
    }

    private static bool Works(ServiceAct a) => a is ServiceAct.Spray or ServiceAct.Salute or ServiceAct.Sweep;

    /// <summary>A salute's water is on only round the moment the aircraft passes.</summary>
    private static bool Pouring(ServiceRun run, double t) => t > run.Moment - FireService.Before && t < run.Moment + FireService.After;
}
