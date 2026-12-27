// Plain C#, no Godot: linked into the unit tests (tests/UnitSportSwitzerland.Tests).

using System;

namespace UnitSport.Concert;

/// <summary>
/// One foot at a moment, stage frame: the ankle's place over the ground were the sole flat, the way the toes point (as
/// <see cref="StageState.Yaw"/>), how high the whole foot is off the ground, and its pitch (rad, positive toe up: a heel strike;
/// negative heel up: rolling off the ball).
/// </summary>
public readonly record struct FootState(float X, float Z, float Yaw, float Lift, float Pitch, bool Planted);

/// <summary>Both feet, the performer's own left and right.</summary>
public readonly record struct FeetState(FootState Left, FootState Right);

/// <summary>
/// Where the feet go under a path (#2597), so that a foot on the ground never moves: the right foot lands on every even step of the
/// music's step grid, the left on every odd one, each planted where the body will be at the middle of its stance, and swinging from
/// there to its next plant. Any travel direction, speed ramp or turn comes out of the same rule, and it is a pure function of the
/// beat: the feet at any moment are sampled from the path, past and ahead. Standing, the plants coincide and nothing moves.
/// </summary>
public static class StageFeet
{
    /// <summary>How long both feet are down after a landing, in steps.</summary>
    public const float DoubleSupport = 0.2f;
    /// <summary>Half the distance between the feet, standing.</summary>
    public const float HalfStance = 0.095f;
    /// <summary>The least room between the feet across the body, m: what keeps them from crossing on a sideways step.</summary>
    public const float FootRoom = 0.14f;
    private const float Clearance = 0.085f, HeelStrike = 0.30f, ToeOff = 0.70f;

    private readonly record struct Plant(float X, float Z, float Yaw, float Roll);

    /// <summary>The feet at <paramref name="beat"/> under <paramref name="path"/>, a step every <paramref name="stepBeats"/> beats.</summary>
    public static FeetState At(IStageBlocking path, double beat, double stepBeats)
    {
        double u = beat / stepBeats;
        return new FeetState(Foot(path, u, stepBeats, 1, -1f), Foot(path, u, stepBeats, 0, 1f));
    }

    private static FootState Foot(IStageBlocking path, double u, double stepBeats, int parity, float side)
    {
        long k = (long)Math.Floor(u);
        if ((int)(((k % 2) + 2) % 2) != parity) k--;
        float since = (float)(u - k);
        var a = PlantOf(path, k, stepBeats, side);
        if (since < 1f + DoubleSupport)
        {
            // planted: a heel strike rolling flat, then later up onto the ball
            float pitch = since < 0.2f ? HeelStrike * a.Roll * (1f - Smooth(since / 0.2f))
                : since > 0.75f ? -ToeOff * a.Roll * Smooth((since - 0.75f) / (0.25f + DoubleSupport)) : 0f;
            return new FootState(a.X, a.Z, a.Yaw, 0f, pitch, true);
        }
        var b = PlantOf(path, k + 2, stepBeats, side);
        float q = (since - 1f - DoubleSupport) / (1f - DoubleSupport);
        float e = Smooth(q);
        float far = MathF.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Z - a.Z) * (b.Z - a.Z)) + MathF.Abs(Wrap(b.Yaw - a.Yaw)) * 0.15f;
        float lift = Math.Clamp(far / 0.25f, 0f, 1f) * Clearance * MathF.Sin(MathF.PI * q);
        return new FootState(a.X + (b.X - a.X) * e, a.Z + (b.Z - a.Z) * e, a.Yaw + Wrap(b.Yaw - a.Yaw) * e, lift,
            -ToeOff * a.Roll * (1f - e) + HeelStrike * b.Roll * e, false);
    }

    private static Plant PlantOf(IStageBlocking path, long step, double stepBeats, float side)
    {
        var s = path.At((step + (1 + DoubleSupport) * 0.5) * stepBeats);
        float sin = MathF.Sin(s.Yaw), cos = MathF.Cos(s.Yaw);
        float rate = MathF.Max(0.5f, s.StepsPerSecond);
        // the step along the way the body faces, and across it (the performer's right positive)
        float forward = (s.Vx * sin + s.Vz * cos) / rate, across = (s.Vx * cos - s.Vz * sin) / rate;
        float half = MathF.Max(HalfStance, (MathF.Abs(across) + FootRoom) * 0.5f);
        return new Plant(s.X + cos * side * half, s.Z - sin * side * half, s.Yaw, Math.Clamp(forward / 0.4f, -1f, 1f));
    }

    private static float Smooth(float x)
    {
        x = Math.Clamp(x, 0f, 1f);
        return x * x * (3f - 2f * x);
    }

    internal static float Wrap(float a) => MathF.IEEERemainder(a, MathF.Tau);
}
