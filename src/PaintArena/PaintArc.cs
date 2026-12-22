using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.PaintArena;

// Plain C#, no Godot nodes: linked into the unit tests (docs/plans/paint-arena-phase2.md section 4).

/// <summary>Where a shot's flight ended on an arena face: the point, the face's normal and its panel (-1 where the face has none).</summary>
public readonly record struct PaintImpact(Vector3 Point, Vector3 Normal, int Panel);

/// <summary>
/// One shot's flight, shared by the shooter's client, the server and nothing else: <see cref="Advance"/> runs it in fixed
/// <see cref="StepSeconds"/> steps whatever the frame is (a remainder waits for the next call), so the same launch gives the same path
/// and the same splats on every peer. It drips a small splat on the floor under its path and ends on the first arena face or when its
/// life runs out; targets are the caller's business (between <see cref="Prev"/> and <see cref="Pos"/> after a step).
/// </summary>
public struct PaintArc
{
    public const float StepSeconds = 1f / 60f;
    /// <summary>The most steps one <see cref="Advance"/> runs (a stall is not made up for).</summary>
    public const int MaxStepsPerAdvance = 12;

    public Vector3 Pos, Prev, Vel;
    public PaintTeam Team;
    public float Charge;
    /// <summary>Steps taken so far.</summary>
    public int Steps;
    public bool Ended;
    private float _floatTime, _dripLeft, _carry;

    /// <summary>A shot of the marker (<paramref name="charge"/> 0) or a charged one, as the server and the shooter's client launch it: <paramref name="dir"/> is after spread.</summary>
    public static PaintArc Launch(Vector3 muzzle, Vector3 dir, PaintTeam team, float charge) => charge > 0f
        ? Launch(muzzle, dir, team, charge, PaintCharge.Speed(charge), PaintCharge.FloatTime(charge))
        : Launch(muzzle, dir, team, 0f, PaintTuning.ShotSpeed, PaintTuning.ShotFloatTime);

    /// <summary>The flight a <see cref="FireMsg"/> describes, from the muzzle and direction as the wire quantised them (the shooter predicts from these, not from its floats).</summary>
    public static PaintArc Launch(in FireMsg m, PaintTeam team, float charge) => Launch(m.Muzzle.ToVector(), m.Dir, team, charge);

    /// <summary>A flight at any speed (a dummy's slow shot).</summary>
    public static PaintArc Launch(Vector3 muzzle, Vector3 dir, PaintTeam team, float charge, float speed, float floatTime) => new()
    {
        Pos = muzzle, Prev = muzzle, Vel = dir.Normalized() * speed, Team = team, Charge = charge, _floatTime = floatTime,
        _dripLeft = (charge > 0f ? PaintTuning.ChargeDripSpacing : PaintTuning.DripSpacing) * 0.5f,
    };

    public readonly float FloatTime => _floatTime;

    /// <summary>Seconds of flight so far.</summary>
    public readonly float Age => Steps * StepSeconds;

    /// <summary>
    /// Runs the steps <paramref name="dt"/> seconds make (and the remainder of earlier calls). Drips are added to <paramref name="drips"/>.
    /// Returns true on the step the flight ends on an arena face (<paramref name="impact"/> is it); false while it flies or after it
    /// ran out (<see cref="Ended"/> tells).
    /// </summary>
    public bool Advance(ArenaLayout layout, float dt, List<PackedSplat>? drips, out PaintImpact impact)
    {
        impact = default;
        _carry += dt;
        for (int n = 0; n < MaxStepsPerAdvance && _carry >= StepSeconds && !Ended; n++)
        {
            _carry -= StepSeconds;
            if (Step(layout, drips, out impact)) return true;
        }
        if (_carry > StepSeconds) _carry = 0f;
        return false;
    }

    /// <summary>One fixed step. True when it ended on an arena face.</summary>
    public bool Step(ArenaLayout layout, List<PackedSplat>? drips, out PaintImpact impact)
    {
        impact = default;
        if (Ended) return false;
        Prev = Pos;
        PaintBallistics.Step(ref Pos, ref Vel, Age, StepSeconds, _floatTime);
        Steps++;
        float len = (Pos - Prev).Length();
        if (layout.Raycast(Prev, Pos, out var hit, out var normal, out int panel))
        {
            Ended = true;
            impact = new(hit, normal, panel);
            return true;
        }
        _dripLeft -= len;
        while (_dripLeft <= 0f)
        {
            _dripLeft += Charge > 0f ? PaintTuning.ChargeDripSpacing : PaintTuning.DripSpacing;
            if (drips != null && layout.Raycast(Pos, Pos + Vector3.Down * PaintTuning.DripReach, out var floor, out var fn, out _) && fn.Y > 0.5f)
                drips.Add(PackedSplat.At(floor + fn * 0.02f, Charge > 0f ? PaintKind.ChargeDrip : PaintKind.Drip, Team));
        }
        if (Age > PaintTuning.ShotLifetime || Pos.Y < -10f) Ended = true;
        return false;
    }

    /// <summary>The splat a flight that ended on a face leaves: an impact, or the charge's splash, a hair out of the face.</summary>
    public readonly PackedSplat ImpactSplat(in PaintImpact impact) =>
        PackedSplat.At(impact.Point + impact.Normal * 0.02f, Charge > 0f ? PaintWire.ChargeKind(Charge) : PaintKind.Impact, Team);

    /// <summary>
    /// Where a shot launched like this is after <paramref name="steps"/> steps, for a server that checks a claimed hit; false when the flight
    /// had already ended on a face or run out before the last of those steps.
    /// </summary>
    public static bool PointAfter(ArenaLayout layout, Vector3 muzzle, Vector3 dir, PaintTeam team, float charge, int steps, out Vector3 prev, out Vector3 pos)
    {
        var arc = Launch(muzzle, dir, team, charge);
        bool flying = true;
        for (int i = 0; i < steps && flying; i++)
        {
            arc.Step(layout, null, out _);
            flying = !arc.Ended || i == steps - 1;   // ending on the very step claimed is still a flight that got there
        }
        prev = arc.Prev; pos = arc.Pos;
        return flying;
    }
}
