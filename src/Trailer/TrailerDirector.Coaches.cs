using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using UnitSport.Avatar.Transit;
using UnitSport.Cinema;
using UnitSport.Terrain;
using Key = UnitSport.Cinema.Key;

namespace UnitSport.Trailer;

/// <summary>
/// A shot's scripted city buses (#2294, <see cref="Coach"/>): the London trailer's "London Transit" shot had none in frame,
/// because the traffic spawns its buses 300 m out of sight. Each is the bus lines' own model moved by the director on the
/// ground along a straight line, from the go on, so the pre-roll brings it into the frame the same every render.
/// </summary>
public partial class TrailerDirector
{
    /// <summary>The braking a scripted bus stops with, m/s² (a gentle service stop).</summary>
    private const float CoachBraking = 1.2f;

    private sealed class CoachRun
    {
        public required Coach Spec;
        public required TransitVehicle Model;
        public Vector3 From, Along;
        public float Length;
        public bool Standing, DoorsOpen;
    }

    private readonly List<CoachRun> _coaches = new();
    /// <summary>Seconds since the go (pre-roll included), the scripted buses' clock.</summary>
    private double _sinceGo;

    /// <summary>The shot's buses at their start, at the go. One whose ends find no ground is left out (a failure).</summary>
    private void StartCoaches(Shot shot)
    {
        _coaches.Clear();
        _sinceGo = 0;
        for (int i = 0; i < shot.Coaches.Count; i++)
        {
            var c = shot.Coaches[i];
            if (PlaceSpot(c.From) is not { } a || PlaceSpot(c.To) is not { } b)
            {
                GD.PrintErr($"[trailer] shot {shot.Number}: bus {i} ({c.Line}) left out: no ground at its ends");
                _failures++;
                continue;
            }
            var up = _origin.UpAt(a);
            var along = (b - a) - up * (b - a).Dot(up);
            float length = along.Length();
            if (length < 1f) { GD.PrintErr($"[trailer] shot {shot.Number}: bus {i} has no line to drive"); _failures++; continue; }
            var model = TransitVehicleModels.Create(TransitVehicleKind.Bus12, c.Livery);
            model.Name = $"Coach{i}";
            AddChild(model);
            model.SetDestination(c.Line, c.Colour, c.TextColour, c.Headsign);
            _props.Add(model);
            var run = new CoachRun { Spec = c, Model = model, From = a, Along = along / length, Length = length };
            _coaches.Add(run);
            PoseCoach(run, 0f);
            GD.Print(string.Create(CultureInfo.InvariantCulture,
                $"[trailer] shot {shot.Number}: bus {i} line {c.Line} \"{c.Headsign}\", {length:F0} m at {c.Speed:F1} m/s{(float.IsNaN(c.StopAt) ? "" : $", standing at {c.StopAt:F0} m")}"));
        }
    }

    /// <summary>The lights' own clock, kept for the shots that do not pin them.</summary>
    private static readonly Func<double> FreeLights = SignalLamps.Clock;

    /// <summary>
    /// A shot with <see cref="Shot.LightsAt"/> runs every signal on the film's time from the go, so that its head turns red
    /// <see cref="Shot.RedAt"/> s into the clip on every render; any other shot gives them back their own clock (#2294).
    /// </summary>
    private void PinLights(Shot shot)
    {
        var lamps = GetTree().Root.FindChildren("SignalLamps*", "", true, false).OfType<SignalLamps>().ToList();
        if (shot.LightsAt is not { } mark || shot.Keys[0].Eye.World is not { } eye)
        {
            if (SignalLamps.Clock != FreeLights)
            {
                SignalLamps.Clock = FreeLights;
                foreach (var l in lamps) l.Resync();
            }
            return;
        }
        var near = _origin.ToWorld(mark.E, mark.N, 0);
        var viewer = _origin.ToWorld(eye.E, eye.N, 0);
        double planT = 0;
        float off = float.MaxValue;
        bool found = false;
        foreach (var l in lamps)
            if (l.RedTurnNear(near, viewer, 30f, out double t, out float d) && d < off)
            {
                planT = t;
                off = d;
                found = true;
            }
        if (!found)
        {
            GD.PrintErr($"[trailer] shot {shot.Number}: no signal head facing the camera within 30 m of the lights' mark, the lights run free");
            _failures++;
            return;
        }
        double from = planT - (shot.Preroll + shot.RedAt);
        SignalLamps.Clock = () => from + _sinceGo;
        foreach (var l in lamps)
        {
            l.PlanSpeed = 1;
            l.PlanShift = 0;
            l.Resync();
        }
        GD.Print($"[trailer] shot {shot.Number}: lights pinned, the head {off:F1} m from the mark turns red {shot.RedAt:F1} s into the clip");
    }

    /// <summary>The buses at <paramref name="sinceGo"/> s after the go.</summary>
    private void MoveCoaches(double sinceGo)
    {
        _sinceGo = sinceGo;
        foreach (var run in _coaches)
        {
            if (!IsInstanceValid(run.Model)) continue;
            var (s, standing) = CoachAlong(run.Spec, (float)sinceGo);
            PoseCoach(run, Mathf.Min(s, run.Length));
            if (standing && !run.Standing)
            {
                run.Standing = true;
                run.Model.SetKneel(true);
            }
            if (run.Standing && !run.DoorsOpen && sinceGo >= CoachStandsAt(run.Spec) + 0.8)
            {
                run.DoorsOpen = true;
                run.Model.SetDoors(true);
            }
        }
    }

    /// <summary>Metres along its line at <paramref name="t"/> s after the go, and whether it stands.</summary>
    internal static (float S, bool Standing) CoachAlong(Coach c, float t)
    {
        float v = c.Speed;
        if (float.IsNaN(c.StopAt)) return (v * t, false);
        float brake = v * v / (2f * CoachBraking);
        float cruise = Mathf.Max(0f, c.StopAt - brake) / Mathf.Max(v, 0.01f);
        if (t <= cruise) return (v * t, false);
        float tau = t - cruise, stop = v / CoachBraking;
        if (tau >= stop) return (c.StopAt, true);
        return (v * cruise + v * tau - 0.5f * CoachBraking * tau * tau, false);
    }

    private static double CoachStandsAt(Coach c) =>
        float.IsNaN(c.StopAt) ? double.PositiveInfinity
            : Mathf.Max(0f, c.StopAt - c.Speed * c.Speed / (2f * CoachBraking)) / Mathf.Max(c.Speed, 0.01f) + c.Speed / CoachBraking;

    /// <summary>A bus <paramref name="s"/> m along its line: on the ground there (kept where none is read), facing along it.</summary>
    private void PoseCoach(CoachRun run, float s)
    {
        var at = run.From + run.Along * s;
        if (Ground.TryGetSurface(at, out float g)) at.Y = g;
        else at.Y = run.Model.GlobalPosition.Y;
        var up = _origin.UpAt(at);
        var forward = (run.Along - up * run.Along.Dot(up)).Normalized();
        // the model's front is its -Z, as the traffic's units
        run.Model.GlobalTransform = new Transform3D(Basis.LookingAt(forward, up), at);
    }
}
