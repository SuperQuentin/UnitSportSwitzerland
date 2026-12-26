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
        /// <summary>The outing that is on or was last.</summary>
        public int Now;
        public double Drawn = double.NegativeInfinity;
        public float Length;
        public bool Stands;
        public readonly RampPace Pace = new();
        public double Clock;
        public bool Blocked;
    }

    /// <summary>Seen so far, m; every frame so near.</summary>
    public const float Far = 900;
    private const float Near = 60;
    private readonly List<Car> _cars = [];
    /// <summary>The ground's height in this node's plane; level when not given.</summary>
    public Func<Vector2, float>? Ground { get; set; }
    /// <summary>How many were moved by the last <see cref="Show"/>.</summary>
    public int Moved { get; private set; }

    private readonly Queue<List<ServiceRun>> _toMake = new();

    public static ServiceView Create(IEnumerable<ServiceRun> runs)
    {
        var v = Begin(runs);
        while (v.Make()) { }
        return v;
    }

    /// <summary>None of the vehicles made yet: <see cref="Make"/>, one by one.</summary>
    public static ServiceView Begin(IEnumerable<ServiceRun> runs)
    {
        var v = new ServiceView { Name = "Services" };
        v.SetProcess(false);
        foreach (var g in runs.Where(r => r.Legs.Count > 0).GroupBy(r => (r.Vehicle, r.Number)).OrderBy(g => g.Key)) v._toMake.Enqueue([.. g.OrderBy(r => r.Begins)]);
        return v;
    }

    /// <summary>One vehicle more; false: there are all.</summary>
    public bool Make()
    {
        if (!_toMake.TryDequeue(out var runs)) return false;
        var rig = RampRig.Create(runs[0].Vehicle);
        rig.Visible = false;
        AddChild(rig);
        _cars.Add(new Car { Rig = rig, Runs = runs, Length = RampKit.Of(runs[0].Vehicle).Length });
        return true;
    }

    /// <summary>All there will be.</summary>
    public int Planned => _cars.Count + _toMake.Count;

    public int Count => _cars.Count;
    /// <summary>A vehicle of these: its kind, where it is drawn and whether it drives.</summary>
    public (RampVehicle Kind, Transform3D At, bool Drives) this[int i] => (_cars[i].Rig.Vehicle, _cars[i].Rig.Transform, !_cars[i].Stands);

    /// <summary>Who stands in whose way now (<see cref="RampPace"/>).</summary>
    public void Look(IReadOnlyList<RampHurdle> hurdles)
    {
        foreach (var c in _cars)
        {
            var run = c.Runs[c.Now];
            c.Blocked = false;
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
        foreach (var c in _cars) c.Drawn = double.NegativeInfinity;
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
            var on = c.Runs[c.Now];
            bool drives = false;
            if (c.Clock >= on.Begins && c.Clock <= on.Ends) foreach (var l in on.Legs) drives |= c.Clock >= l.From && c.Clock < l.To;
            double t = c.Clock = c.Pace.Step(now, dt, drives, c.Blocked);
            while (c.Now + 1 < c.Runs.Count && c.Runs[c.Now + 1].Begins <= t) c.Now++;
            while (c.Now > 0 && c.Runs[c.Now].Begins > t) c.Now--;
            var run = c.Runs[c.Now];
            // before the first and after the last it stands where they begin and end
            var s = run.At(Math.Clamp(t, run.Begins, run.Ends))!.Value;
            bool idle = t < run.Begins || t > run.Ends;
            float off = new Vector2(s.Pose.At.X - eye.X, -s.Pose.At.Y - eye.Z).Length();
            bool seen = off < Far;
            if (c.Rig.Visible != seen) { c.Rig.Visible = seen; c.Drawn = double.NegativeInfinity; }
            if (!seen) continue;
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
            bool works = !idle && Works(s.Act) && !(s.Act == ServiceAct.Salute && !Pouring(run, t));
            c.Rig.Show(new RampShow(s.Rolled, s.Bend, 13, works ? 1 : 0, works, false, 0), t);
            Moved++;
        }
    }

    private static bool Works(ServiceAct a) => a is ServiceAct.Spray or ServiceAct.Salute or ServiceAct.Sweep;

    /// <summary>A salute's water is on only round the moment the aircraft passes.</summary>
    private static bool Pouring(ServiceRun run, double t) => t > run.Moment - FireService.Before && t < run.Moment + FireService.After;
}
