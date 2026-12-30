using System;
using System.Collections.Generic;

namespace UnitSport.World.Ropeways;

/// <summary>
/// A magic carpet (#3383): a belt on the snow one steps or slides onto and is carried up by, with no key, and off past its top. Where
/// somebody is on it, how fast it takes them, and how its belt lies over the ground. The same on every peer, nothing sent. Pure.
/// Sizes and speeds by the makers' sheets (docs/notes/world/ski-lifts.md).
/// </summary>
public static class LiftCarpet
{
    /// <summary>Half the belt's width, and how far beside it one is still carried, m.</summary>
    public const float HalfWidth = 0.5f, Beside = 0.2f;
    /// <summary>The belt's top above the snow, m.</summary>
    public const float High = 0.07f;
    /// <summary>The snow past the top somebody is still pushed over, slower and slower, so that nobody is left at the end in the way, m.</summary>
    public const float RunOut = 3f;
    /// <summary>What most run at, m/s, and what a real one may.</summary>
    public const float UsualSpeed = 0.7f, Slowest = 0.4f, Fastest = 1.2f;
    /// <summary>Between two ribs, m.</summary>
    public const float RibPitch = 0.6f;

    /// <summary>The belt's speed from the ride's minutes; where the map has none, or none that can be true, the usual one.</summary>
    public static float SpeedOf(float length, float minutes) =>
        minutes > 0 && length / (minutes * 60f) is >= Slowest * 0.9f and <= Fastest * 1.1f and var v ? Math.Clamp(v, Slowest, Fastest) : UsualSpeed;

    /// <summary>
    /// How far up a carpet an LV95 place is, m (before its foot below 0, past its top more than its length), how far to the right of its
    /// middle, and the way the belt goes there (unit east, north).
    /// </summary>
    public static (float Along, float Across, float DirE, float DirN) On(RopewayLine line, double e, double n)
    {
        (float, float, float, float) best = default;
        double near = double.MaxValue;
        for (int i = 1; i < line.Arc.Length; i++)
        {
            var ((e0, n0), (e1, n1)) = (line.Point(i - 1), line.Point(i));
            double de = e1 - e0, dn = n1 - n0, len = double.Hypot(de, dn);
            if (len < 1e-4) continue;
            (de, dn) = (de / len, dn / len);
            double t = (e - e0) * de + (n - n0) * dn, right = (e - e0) * dn - (n - n0) * de;
            // only the ends reach on beyond themselves
            double at = Math.Clamp(t, i == 1 ? double.MinValue : 0, i == line.Arc.Length - 1 ? double.MaxValue : len), off = double.Hypot(t - at, right);
            if (off >= near) continue;
            near = off;
            best = (line.Arc[i - 1] + (float)at, (float)right, (float)de, (float)dn);
        }
        return best;
    }

    /// <summary>From an LV95 place to the belt, flat, m.</summary>
    public static float Distance(RopewayLine line, double e, double n)
    {
        var (along, across, _, _) = On(line, e, n);
        float before = Math.Max(0, Math.Max(-along, along - line.Length)), beside = Math.Max(0, Math.Abs(across) - HalfWidth);
        return MathF.Sqrt(before * before + beside * beside);
    }

    /// <summary>How fast somebody standing there is taken up the line, m/s: 0 off the belt.</summary>
    public static float Push(RopewayLine line, float along, float across)
    {
        if (along < 0 || along > line.Length + RunOut || Math.Abs(across) > HalfWidth + Beside) return 0;
        return along <= line.Length ? line.Speed : line.Speed * Math.Max(0.15f, 1 - (along - line.Length) / RunOut);
    }

    /// <summary>The belt over the ground's heights, taken at even steps: nowhere under it, across a small hollow rather than into it, its ends on the ground.</summary>
    public static float[] Lay(IReadOnlyList<float> ground)
    {
        var h = new float[ground.Count];
        for (int i = 0; i < h.Length; i++) h[i] = ground[i];
        for (int pass = 0; pass < 6; pass++)
            for (int i = 1; i < h.Length - 1; i++) h[i] = Math.Max(h[i], (h[i - 1] + h[i + 1]) / 2);
        return h;
    }

    /// <summary>Which points a line through (x, y) needs, to be nowhere farther than <paramref name="off"/> from it in height.</summary>
    public static List<int> Corners(IReadOnlyList<float> x, IReadOnlyList<float> y, float off)
    {
        var keep = new List<int> { 0 };
        void Split(int a, int b)
        {
            int worst = -1;
            float far = off;
            for (int i = a + 1; i < b; i++)
            {
                float d = Math.Abs(y[i] - (y[a] + (y[b] - y[a]) * (x[i] - x[a]) / Math.Max(1e-4f, x[b] - x[a])));
                if (d > far) (far, worst) = (d, i);
            }
            if (worst < 0) { keep.Add(b); return; }
            Split(a, worst);
            Split(worst, b);
        }
        if (x.Count > 1) Split(0, x.Count - 1);
        return keep;
    }
}
