using System;
using Godot;

namespace UnitSport.PaintArena;

/// <summary>
/// The marker's shot, as pure maths (#2408): an arc that flies almost straight for about 12 m and then drops steeply, a spread cone from
/// an integer generator, the damage by distance and a segment against a standing capsule (a dummy, the player). Nothing here allocates.
/// </summary>
public static class PaintBallistics
{
    /// <summary>One step of a shot of age <paramref name="age"/> seconds: semi-implicit Euler, gravity weak while it floats and strong after.</summary>
    public static void Step(ref Vector3 pos, ref Vector3 vel, float age, float dt, float floatTime = PaintTuning.ShotFloatTime)
    {
        float g = age < floatTime ? PaintTuning.ShotFloatGravity : PaintTuning.ShotDropGravity;
        vel.Y -= g * dt;
        pos += vel * dt;
    }

    /// <summary>Damage of a hit from <paramref name="distance"/> metres: the near value up close, the far one past the far distance, linear between.</summary>
    public static float DamageAt(float distance)
    {
        float t = Math.Clamp((distance - PaintTuning.DamageNearDist) / (PaintTuning.DamageFarDist - PaintTuning.DamageNearDist), 0f, 1f);
        return PaintTuning.DamageNear + (PaintTuning.DamageFar - PaintTuning.DamageNear) * t;
    }

    /// <summary>The next value of a xorshift32 generator (never 0 for a non-zero state).</summary>
    public static uint Next(ref uint state)
    {
        uint x = state == 0 ? 2463534242u : state;
        x ^= x << 13; x ^= x >> 17; x ^= x << 5;
        return state = x;
    }

    /// <summary><paramref name="dir"/> turned by up to <paramref name="angle"/> radians in a random direction (a cone, denser in the middle is fine).</summary>
    public static Vector3 Spread(Vector3 dir, float angle, ref uint rng)
    {
        float a = (Next(ref rng) % 10000) / 10000f * MathF.Tau;
        float r = (Next(ref rng) % 10000) / 10000f * angle;
        var side = MathF.Abs(dir.Y) > 0.95f ? Vector3.Right : Vector3.Up;
        var u = dir.Cross(side).Normalized();
        var v = dir.Cross(u);
        return (dir + (u * MathF.Cos(a) + v * MathF.Sin(a)) * MathF.Tan(r)).Normalized();
    }

    /// <summary>
    /// Whether the segment <paramref name="a"/> to <paramref name="b"/> comes within <paramref name="radius"/> of the vertical capsule axis from
    /// <paramref name="feet"/> up <paramref name="height"/>; <paramref name="t"/> is where along the segment it is closest.
    /// </summary>
    public static bool SegmentHitsCapsule(Vector3 a, Vector3 b, Vector3 feet, float height, float radius, out float t)
    {
        // closest points of two segments: P = a + s (b - a), Q = feet + k (0, height - 2r.., 0) clamped to the axis between the cap centres
        var axisLo = feet + new Vector3(0, MathF.Min(radius, height * 0.5f), 0);
        var axisHi = feet + new Vector3(0, MathF.Max(height - radius, height * 0.5f), 0);
        var d1 = b - a; var d2 = axisHi - axisLo; var r = a - axisLo;
        float aa = d1.Dot(d1), ee = d2.Dot(d2), f = d2.Dot(r);
        float s, k;
        if (aa <= 1e-9f && ee <= 1e-9f) { s = 0; k = 0; }
        else if (aa <= 1e-9f) { s = 0; k = Math.Clamp(f / ee, 0f, 1f); }
        else
        {
            float c = d1.Dot(r);
            if (ee <= 1e-9f) { k = 0; s = Math.Clamp(-c / aa, 0f, 1f); }
            else
            {
                float bb = d1.Dot(d2), denom = aa * ee - bb * bb;
                s = denom > 1e-9f ? Math.Clamp((bb * f - c * ee) / denom, 0f, 1f) : 0f;
                k = (bb * s + f) / ee;
                if (k < 0f) { k = 0f; s = Math.Clamp(-c / aa, 0f, 1f); }
                else if (k > 1f) { k = 1f; s = Math.Clamp((bb - c) / aa, 0f, 1f); }
            }
        }
        t = s;
        var p = a + d1 * s; var q = axisLo + d2 * k;
        return (p - q).LengthSquared() <= radius * radius;
    }
}
