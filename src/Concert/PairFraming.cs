// Plain C#, no Godot: linked into the unit tests (tests/UnitSportSwitzerland.Tests, PairFramingTests).

using System;
using System.Numerics;

namespace UnitSport.Concert;

/// <summary>Somebody who might share a shot of the lead (#2597): their chest, who they are (never 0), and whether they work a camera.</summary>
public readonly record struct PairOther(Vector3 Chest, int Id, bool Operator = false);

/// <summary>A shot of the lead as it would be without anybody else: the lens's place, where it aims, the lead's chest and the tangent of half its vertical field.</summary>
public readonly record struct PairView(Vector3 Cam, Vector3 Aim, Vector3 Lead, float TanV);

/// <summary>Who a camera has taken in, and how long it still waits before it takes anybody in again.</summary>
public struct PairState
{
    public int Held;
    public float RestLeft;
}

/// <summary>
/// Whether a shot of the lead widens for somebody else, and for whom (#2597): only for somebody at about the lead's depth along the
/// lens's own axis. Somebody clearly in front or behind, or working a camera, is left to stand where they are in the picture.
/// </summary>
public static class PairFraming
{
    /// <summary>How near the lead (flat, m) another must stand.</summary>
    public const float Range = 5f;
    /// <summary>How much deeper or nearer than the lead somebody may be to be taken in, m and as a share of the lead's depth; and to be kept.</summary>
    public const float Depth = 1.5f, Share = 0.25f, KeepDepth = 2f, KeepShare = 0.33f;
    /// <summary>After letting somebody go, how long before anybody is taken in again, s: a roaming artist does not make the zoom pump.</summary>
    public const float Rest = 1f;

    /// <summary>Whether two depths along the lens's axis are level; <paramref name="held"/> the looser limits of what is already framed.</summary>
    public static bool Level(float lead, float other, bool held)
    {
        float off = MathF.Abs(other - lead);
        return off <= (held ? KeepDepth : Depth) && off <= (held ? KeepShare : Share) * lead;
    }

    /// <summary>How far <paramref name="p"/> is along the axis from the lens at <paramref name="cam"/> to <paramref name="aim"/>.</summary>
    public static float DepthOf(Vector3 cam, Vector3 aim, Vector3 p) =>
        Vector3.DistanceSquared(cam, aim) < 1e-4f ? 0f : Vector3.Dot(p - cam, Vector3.Normalize(aim - cam));

    /// <summary>How far apart two points are across the picture: perpendicular to the lens's axis.</summary>
    public static float Across(Vector3 cam, Vector3 aim, Vector3 a, Vector3 b)
    {
        var d = b - a;
        if (Vector3.DistanceSquared(cam, aim) < 1e-4f) return d.Length();
        var axis = Vector3.Normalize(aim - cam);
        return (d - axis * Vector3.Dot(d, axis)).Length();
    }

    /// <summary>
    /// One frame: the index in <paramref name="others"/> of whom the shot takes in, or -1. Of all who are near the lead, level with them
    /// and inside the lens's picture, the one nearest across it (the one already taken in by a metre's favour).
    /// <paramref name="snap"/>: the shot starts afresh, nothing to wait for.
    /// </summary>
    public static int Choose(in PairView view, ReadOnlySpan<PairOther> others, ref PairState state, float dt, bool snap)
    {
        if (snap) state.RestLeft = 0f;
        else if (state.Held == 0 && state.RestLeft > 0f)
        {
            state.RestLeft -= dt;
            return -1;
        }
        int best = -1;
        if (Vector3.DistanceSquared(view.Cam, view.Aim) >= 1e-4f)
        {
            var dir = Vector3.Normalize(view.Aim - view.Cam);
            var right = Vector3.Normalize(Vector3.Cross(dir, MathF.Abs(dir.Y) > 0.99f ? -Vector3.UnitZ : Vector3.UnitY));
            var up = Vector3.Cross(right, dir);
            float lead = Vector3.Dot(view.Lead - view.Cam, dir), nearest = float.MaxValue;
            for (int i = 0; i < others.Length; i++)
            {
                var o = others[i];
                if (o.Operator) continue;
                float flat = new Vector2(o.Chest.X - view.Lead.X, o.Chest.Z - view.Lead.Z).Length();
                if (flat >= Range) continue;
                bool held = o.Id == state.Held;
                var v = o.Chest - view.Cam;
                float z = Vector3.Dot(v, dir);
                if (z <= 0.1f || !Level(lead, z, held)) continue;
                // inside the shot's own picture: widening never pulls in somebody the shot would not have shown
                float nx = Vector3.Dot(v, right) / z / (view.TanV * 16f / 9f), ny = Vector3.Dot(v, up) / z / view.TanV;
                if (MathF.Abs(nx) > (held ? 1.1f : 1f) || MathF.Abs(ny) > (held ? 1.25f : 1.15f)) continue;
                float across = Across(view.Cam, view.Aim, view.Lead, o.Chest) - (held ? 1f : 0f);
                if (across < nearest) (nearest, best) = (across, i);
            }
        }
        if (best >= 0) state.Held = others[best].Id;
        else if (state.Held != 0) (state.Held, state.RestLeft) = (0, Rest);
        return best;
    }
}
