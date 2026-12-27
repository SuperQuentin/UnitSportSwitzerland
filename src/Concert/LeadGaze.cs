// Plain C#, no Godot: linked into the unit tests (tests/UnitSportSwitzerland.Tests, SingAlongTests).

using System;

namespace UnitSport.Concert;

/// <summary>
/// How the lead singer turns to a guest on the stage (#2501): the eyes go first, the head follows, the body last, each at
/// its own pace and each rate-limited, as a person looks round at someone. The head never turns further than
/// <see cref="HeadMax"/> from the body (the body takes the rest, so no neck is wrung) and the body never further than
/// <see cref="BodyMax"/> from the crowd. Every few seconds the lead looks back to the crowd for a moment instead of staring.
/// Angles are radians about the up axis, positive to the lead's left, the bearing measured from the way the lead faces at rest.
/// Pure and driven by the shared clock: every peer turns the same.
/// </summary>
public sealed class LeadGaze
{
    /// <summary>The head's turn from the body at most, rad (55°).</summary>
    public const float HeadMax = 0.96f;
    /// <summary>The body's turn from its rest at most, rad (70°): a singer never turns their back on the crowd.</summary>
    public const float BodyMax = 1.22f;
    /// <summary>How far the head goes alone before the body starts to help, rad (35°).</summary>
    public const float HeadEasy = 0.61f;
    /// <summary>The eyes turn this far in the head at most, rad (gaze 1, as <c>FaceAnimator</c>).</summary>
    public const float EyeReach = 0.7f;
    /// <summary>How fast the body and the head turn at most, rad/s.</summary>
    public const float BodyRate = 0.7f, HeadRate = 2.4f;
    /// <summary>The time constants of the eyes, the head and the body following their targets, s.</summary>
    public const float EyeTau = 0.08f, HeadTau = 0.35f, BodyTau = 0.7f;
    /// <summary>A stare and a glance back to the crowd make a cycle this long, s.</summary>
    public const float Cycle = 7f;

    /// <summary>The eyes' gaze, -1..1 (positive left), relative to the head.</summary>
    public float Eyes { get; private set; }
    /// <summary>The head's turn from the body, rad.</summary>
    public float Head { get; private set; }
    /// <summary>The body's turn from its rest, rad.</summary>
    public float Body { get; private set; }

    /// <summary>Back to facing the crowd.</summary>
    public void Reset() => Eyes = Head = Body = 0f;

    /// <summary>Whether the lead is on the guest (not glancing back to the crowd) at <paramref name="t"/>: about three cycles in four.</summary>
    public static bool Staring(double t, uint seed)
    {
        double c = t / Cycle;
        long k = (long)Math.Floor(c);
        uint h = (uint)(k * 2654435761L) ^ seed * 0x9E3779B1u;
        h ^= h >> 15; h *= 0x2C1B3C6Du; h ^= h >> 12;
        float stare = 0.6f + 0.25f * ((h & 0xFFFF) / 65535f);
        return c - k < stare;
    }

    private static float Stage(float x, float a, float b)
    {
        float t = Math.Clamp((x - a) / (b - a), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    /// <summary>
    /// One frame. <paramref name="bearing"/> from the lead's rest facing to the guest; <paramref name="attention"/> 0..1
    /// (<see cref="StageGuest.Attention"/>); <paramref name="t"/> the shared clock; <paramref name="seed"/> the lead's own number;
    /// <paramref name="glances"/> off to hold the look without glancing back to the crowd.
    /// </summary>
    public void Step(float dt, float bearing, float attention, double t, uint seed, bool glances = true)
    {
        dt = float.IsFinite(dt) ? Math.Clamp(dt, 0f, 0.25f) : 0f;
        if (!float.IsFinite(bearing)) bearing = 0f;
        float a = Math.Clamp(attention, 0f, 1f);
        // each part of the turn arrives at its own level of attention: the eyes first, the body last
        float eyeAmt = Stage(a, 0.04f, 0.3f), headAmt = Stage(a, 0.2f, 0.65f), bodyAmt = Stage(a, 0.45f, 0.95f);
        float want = !glances || Staring(t, seed) ? Math.Clamp(bearing, -3.1f, 3.1f) : 0f;
        float sign = want < 0f ? -1f : 1f;
        float excess = Math.Max(0f, MathF.Abs(want) - HeadEasy) * sign;
        float bodyT = Math.Clamp(bodyAmt * (0.5f * want + 0.5f * excess), -BodyMax, BodyMax);
        float headT = Math.Clamp(want * headAmt - bodyT, -HeadMax, HeadMax);
        Body = Follow(Body, bodyT, BodyTau, BodyRate, dt);
        Head = Follow(Head, headT, HeadTau, HeadRate, dt);
        // the eyes make up what the head and body have not yet: they dart first, then settle back in the head as it arrives
        float residual = want * eyeAmt - (Body + Head);
        Eyes = Math.Clamp(Eyes + (Math.Clamp(residual / EyeReach, -1f, 1f) - Eyes) * (1f - MathF.Exp(-dt / EyeTau)), -1f, 1f);
    }

    /// <summary>
    /// One frame of a duet (#2888): turned to the other dancer at <paramref name="bearing"/> by <paramref name="face"/> (the body) and
    /// <paramref name="look"/> (head and eyes), both planned on the beat (<see cref="StageDuet"/>), so followed quickly and alike by both.
    /// <paramref name="twist"/> is how far the move itself has the head turned (the figure's pose), which the neck takes back.
    /// </summary>
    public void Duet(float dt, float bearing, float face, float look, float twist = 0f)
    {
        dt = float.IsFinite(dt) ? Math.Clamp(dt, 0f, 0.25f) : 0f;
        if (!float.IsFinite(bearing)) bearing = 0f;
        var (body, head) = StageDuet.Turn(bearing, face, look);
        head = Math.Clamp(head - (float.IsFinite(twist) ? twist * look : 0f), -HeadMax, HeadMax);
        Body = Follow(Body, body, DuetTau, DuetRate, dt);
        Head = Follow(Head, head, DuetTau, HeadRate * 2f, dt);
        float residual = bearing * Math.Max(face, look) - (Body + Head);
        Eyes = Math.Clamp(Eyes + (Math.Clamp(residual / EyeReach, -1f, 1f) - Eyes) * (1f - MathF.Exp(-dt / EyeTau)), -1f, 1f);
    }

    /// <summary>How a duet's body and head follow: the time constant, s, and the body's fastest turn, rad/s.</summary>
    private const float DuetTau = 0.12f, DuetRate = 3.5f;

    private static float Follow(float x, float target, float tau, float rate, float dt)
    {
        float step = (target - x) * (1f - MathF.Exp(-dt / tau));
        float max = rate * dt;
        return x + Math.Clamp(step, -max, max);
    }
}
