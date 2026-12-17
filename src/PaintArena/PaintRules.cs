using System;
using Godot;

namespace UnitSport.PaintArena;

/// <summary>What <see cref="PaintDiveRules.Step"/> says happened this tick.</summary>
public enum PaintDiveEvent { None, Entered, Left, Refused }

/// <summary>The dive's memory between ticks: under the paint or not, seconds of grace left, and how far the swimming state has eased in (0 bare, 1 swimming).</summary>
public struct PaintDiveState
{
    public bool Submerged;
    public float Grace, Blend;
}

/// <summary>
/// When a body may go under, as pure rules (#2408 tuning): a share of a small disc of cells under the feet must be own paint, a higher one to
/// go under than to stay (hysteresis), with a short grace under the stay share, and the swimming speed eases between its two states. A pure
/// function of the grid and a position, so the server runs the same one in phase 2. Numbers: <see cref="PaintTuning"/>.
/// </summary>
public static class PaintDiveRules
{
    /// <summary>The cell step of the sample disc, m: the grid's own, so each sample is one cell.</summary>
    private const float CellStep = 0.25f;

    /// <summary>
    /// The share (0..1) of the 13 cells of a disc 0.5 m across under <paramref name="local"/> (feet, arena-local) that are <paramref name="team"/>'s paint
    /// on the floor there. Cells off a panel count as no paint.
    /// </summary>
    public static float OwnFraction(PaintGrid grid, Vector3 local, PaintTeam team)
    {
        int cells = 0, own = 0;
        for (int i = -2; i <= 2; i++)
            for (int j = -2; j <= 2; j++)
            {
                if (i * i + j * j > 4) continue;
                cells++;
                if (grid.Near(local + new Vector3(i * CellStep, 0.08f, j * CellStep), Vector3.Up, 0.3f, out _) == team) own++;
            }
        return own / (float)cells;
    }

    /// <summary>
    /// One tick. <paramref name="fraction"/>: <see cref="OwnFraction"/> (1 on a wall); <paramref name="want"/>: the dive key. Going under needs
    /// <see cref="PaintTuning.DiveEnterFraction"/>; staying needs <see cref="PaintTuning.DiveStayFraction"/>, with <see cref="PaintTuning.DiveGraceSeconds"/>
    /// of grace under it. <see cref="PaintDiveEvent.Refused"/> is said on every tick the key is held without enough paint (a caller rate-limits its cue).
    /// </summary>
    public static PaintDiveEvent Step(ref PaintDiveState s, float fraction, bool want, float dt)
    {
        var ev = PaintDiveEvent.None;
        if (!want)
        {
            if (s.Submerged) ev = PaintDiveEvent.Left;
            s.Submerged = false;
            s.Grace = 0f;
        }
        else if (!s.Submerged)
        {
            if (fraction >= PaintTuning.DiveEnterFraction) { s.Submerged = true; s.Grace = PaintTuning.DiveGraceSeconds; ev = PaintDiveEvent.Entered; }
            else ev = PaintDiveEvent.Refused;
        }
        else if (fraction >= PaintTuning.DiveStayFraction) s.Grace = PaintTuning.DiveGraceSeconds;
        else
        {
            s.Grace -= dt;
            if (s.Grace <= 0f) { s.Submerged = false; s.Grace = 0f; ev = PaintDiveEvent.Left; }
        }
        float goal = s.Submerged ? 1f : 0f;
        float stepBlend = dt / PaintTuning.DiveBlendSeconds;
        s.Blend = s.Blend < goal ? MathF.Min(goal, s.Blend + stepBlend) : MathF.Max(goal, s.Blend - stepBlend);
        return ev;
    }

    /// <summary>The ground speed a dive aims for at <paramref name="blend"/>: bare marmot at 0, swimmer at 1.</summary>
    public static float SpeedCap(float blend) => PaintTuning.MarmotBareSpeed + (PaintTuning.SwimSpeed - PaintTuning.MarmotBareSpeed) * Math.Clamp(blend, 0f, 1f);
}

/// <summary>What <see cref="PaintCharge.Step"/> says happened this tick.</summary>
public enum PaintChargeEvent { None, Charging, Fire, Fizzle }

/// <summary>
/// The charged shot as pure rules (#2408 tuning): hold to fill (<see cref="PaintTuning.ChargeSeconds"/>), release to fire; under
/// <see cref="PaintTuning.ChargeMin"/> the release fizzles for nothing. Damage, cost and the shot's size all follow the charge.
/// </summary>
public static class PaintCharge
{
    /// <summary>One tick: <paramref name="charge"/> (0..1) fills while <paramref name="hold"/>; the release fires or fizzles and empties it.</summary>
    public static PaintChargeEvent Step(ref float charge, bool hold, float dt)
    {
        if (hold)
        {
            charge = MathF.Min(1f, charge + dt / PaintTuning.ChargeSeconds);
            return PaintChargeEvent.Charging;
        }
        if (charge <= 0f) return PaintChargeEvent.None;
        var ev = charge >= PaintTuning.ChargeMin ? PaintChargeEvent.Fire : PaintChargeEvent.Fizzle;
        return ev;
    }

    /// <summary>0 at the minimum useful charge, 1 at a full one.</summary>
    public static float Power(float charge) => Math.Clamp((charge - PaintTuning.ChargeMin) / (1f - PaintTuning.ChargeMin), 0f, 1f);

    public static float Damage(float charge) => Lerp(PaintTuning.ChargeDamageMin, PaintTuning.ChargeDamageMax, Power(charge));
    public static float Speed(float charge) => Lerp(PaintTuning.ChargeSpeedMin, PaintTuning.ChargeSpeedMax, Power(charge));
    public static float FloatTime(float charge) => Lerp(PaintTuning.ChargeFloatMin, PaintTuning.ChargeFloatMax, Power(charge));
    public static float BlobSize(float charge) => Lerp(PaintTuning.ChargeBlobMin, PaintTuning.ChargeBlobMax, Power(charge));
    public static float SplashRadius(float charge) => Lerp(PaintTuning.ChargeSplashMin, PaintTuning.ChargeSplashMax, Power(charge));
    public static float DripRadius(float charge) => Lerp(PaintTuning.ChargeDripMin, PaintTuning.ChargeDripMax, Power(charge));

    /// <summary>The tank a shot of <paramref name="charge"/> costs.</summary>
    public static float TankCost(float charge) => PaintTuning.TankMax * PaintTuning.ChargeTankShare * charge;

    /// <summary>The most a tank of <paramref name="tank"/> lets a charge reach (it can be held fuller than the tank pays for).</summary>
    public static float Affordable(float tank) => tank / (PaintTuning.TankMax * PaintTuning.ChargeTankShare);

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;
}

/// <summary>The VR controllers as the marker's intent (#2408 step 16): right trigger fires, left trigger dives, A jumps, B held charges and let go fires. Pure, so a unit test holds the table.</summary>
public static class PaintVrKeys
{
    public const float Pull = 0.5f;

    public static PaintIntent Read(Godot.Vector2 move, float yaw, float pitch, bool jump, float leftPull, float rightPull, bool b) =>
        new(move, yaw, pitch, jump, leftPull > Pull, rightPull > Pull, b);
}
