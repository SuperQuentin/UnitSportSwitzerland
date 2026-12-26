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
    }

    /// <summary>Seen so far, m; every frame so near.</summary>
    public const float Far = 900;
    private const float Near = 60;
    private readonly List<Car> _cars = [];
    /// <summary>The ground's height in this node's plane; level when not given.</summary>
    public Func<Vector2, float>? Ground { get; set; }
    /// <summary>How many were moved by the last <see cref="Show"/>.</summary>
    public int Moved { get; private set; }

    public static ServiceView Create(IEnumerable<ServiceRun> runs)
    {
        var v = new ServiceView { Name = "Services" };
        v.SetProcess(false);
        foreach (var g in runs.Where(r => r.Legs.Count > 0).GroupBy(r => (r.Vehicle, r.Number)).OrderBy(g => g.Key))
        {
            var rig = RampRig.Create(g.Key.Vehicle);
            rig.Visible = false;
            v.AddChild(rig);
            v._cars.Add(new Car { Rig = rig, Runs = [.. g.OrderBy(r => r.Begins)], Length = RampKit.Of(g.Key.Vehicle).Length });
        }
        return v;
    }

    /// <param name="t">Seconds on the clock the runs were planned on.</param>
    /// <param name="eye">The camera in this node's plane.</param>
    public void Show(double t, Vector3 eye)
    {
        Moved = 0;
        foreach (var c in _cars)
        {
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
