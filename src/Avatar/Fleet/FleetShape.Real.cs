using System;
using Godot;

namespace UnitSport.Avatar.Fleet;

// Linked into the unit tests: nothing of the engine but its maths.

/// <summary>
/// The skin of the realistic styles (#3351): the same sections as the other styles' without their corners, and a nose nearer to an airliner's
/// ahead of the first door. Only a look: doors, sills and what one bumps into stay <see cref="Section"/>'s.
/// </summary>
public sealed partial class FleetShape
{
    /// <summary>The nose by the square root of the distance behind its tip (metres of an A320's), as shares of the half width and height. The two
    /// heights were laid over a photo of an A321 square from the side; the width is by eye.</summary>
    private static readonly float[] NoseD = [0f, 0.1f, 0.3f, 0.6f, 1f, 1.5f, 2f, 2.6f, 3.4f, 4.5f, 6f];
    private static readonly float[] NoseTop_ = [-0.22f, -0.075f, 0.02f, 0.11f, 0.20f, 0.325f, 0.595f, 0.795f, 0.915f, 0.98f, 1f];
    private static readonly float[] NoseLow = [-0.22f, -0.385f, -0.525f, -0.625f, -0.70f, -0.775f, -0.83f, -0.88f, -0.93f, -0.975f, -1f];
    private static readonly float[] NoseWide = [0f, 0.19f, 0.34f, 0.48f, 0.61f, 0.72f, 0.81f, 0.885f, 0.95f, 0.987f, 1f];

    /// <summary>An A320's nose times this is this type's.</summary>
    public float NoseScale => T.Width / 3.95f;

    /// <summary>The smooth section at a station: half width, centre height, half height.</summary>
    public (float A, float Cy, float B) RealSection(float z)
    {
        var (a, cy, b) = Level(Mathf.Clamp(z, HullEnd, NoseZ));
        float d = Mathf.Max(0f, NoseZ - z) / NoseScale;
        float own = 1f - Mathf.SmoothStep(5f, 6f, d);
        if (own > 0f)
        {
            float q = Mathf.Sqrt(d);
            float top = Curve(NoseTop_, q), low = Curve(NoseLow, q), wide = Curve(NoseWide, q);
            a = Mathf.Lerp(a, HalfW * wide, own);
            cy = Mathf.Lerp(cy, CentreY + HalfH * (top + low) / 2, own);
            b = Mathf.Lerp(b, HalfH * (top - low) / 2, own);
        }
        return (a, cy + Lift(z), b);
    }

    /// <summary>A point of the smooth skin: <paramref name="turn"/> from the crown (0) down the left side to the keel (π), the right side negative.</summary>
    public Vector3 RealOut(float z, float turn, float off = 0f)
    {
        var (a, cy, b) = RealSection(z);
        return new Vector3((a + off) * Mathf.Sin(turn), cy + (b + off) * Mathf.Cos(turn), z);
    }

    /// <summary>The turn at which the constant part of the fuselage has a height.</summary>
    public float TurnAt(float y) => Mathf.Acos(Mathf.Clamp((y - CentreY) / HalfH, -1f, 1f));

    /// <summary>Metres along the constant part's skin from the crown to a turn.</summary>
    public float ArcTo(float turn)
    {
        const int n = 48;
        float s = 0f, by = Mathf.Abs(turn) / n;
        for (int i = 0; i < n; i++)
        {
            float t = (i + 0.5f) * by;
            s += by * Mathf.Sqrt(HalfW * HalfW * Mathf.Cos(t) * Mathf.Cos(t) + HalfH * HalfH * Mathf.Sin(t) * Mathf.Sin(t));
        }
        return s;
    }

    /// <summary>A monotone curve through a row of the nose's table.</summary>
    private static float Curve(float[] v, float q)
    {
        int n = v.Length;
        float X(int i) => Mathf.Sqrt(NoseD[i]);
        float Slope(int i) => (v[i + 1] - v[i]) / (X(i + 1) - X(i));
        float Tangent(int i)
        {
            if (i == 0) return Slope(0);
            if (i == n - 1) return 0f;
            float a = Slope(i - 1), b = Slope(i);
            return a * b <= 0f ? 0f : 2f * a * b / (a + b);
        }
        if (q >= X(n - 1)) return v[n - 1];
        int k = 0;
        while (k < n - 2 && q > X(k + 1)) k++;
        float h = X(k + 1) - X(k), t = (q - X(k)) / h, t2 = t * t, t3 = t2 * t;
        return v[k] * (2 * t3 - 3 * t2 + 1) + h * Tangent(k) * (t3 - 2 * t2 + t) + v[k + 1] * (3 * t2 - 2 * t3) + h * Tangent(k + 1) * (t3 - t2);
    }

    // ---- wings and tail: the same places, an aerofoil's section ------------------------------------------

    /// <summary>An aerofoil's thickness along the chord, a share of the most it has.</summary>
    public static float Foil(float f)
    {
        f = Mathf.Clamp(f, 0f, 1f);
        return (0.2969f * Mathf.Sqrt(f) - 0.126f * f - 0.3516f * f * f + 0.2843f * f * f * f - 0.1015f * f * f * f * f) / 0.1f;
    }

    /// <param name="v">1 the upper side, −1 the lower, 0 between them.</param>
    public Vector3 RealWing(int sg, float x, float f, float v) =>
        new(sg * x, WingY(x) + (v > 0f ? 0.55f : 0.45f) * v * Thick(x) * Foil(f), Le(x) + (Te(x) - Le(x)) * f);

    public Vector3 RealFin(float y, float f, float v)
    {
        float t = Mathf.Lerp(0.058f, T.TTail ? 0.045f : 0.024f, Mathf.Clamp((y - FinFoot) / FinHeight, 0f, 1f)) * FinHeight;
        return new Vector3(v * t * 0.5f * Foil(f), y, FinFront(y) + f * (FinRear(y) - FinFront(y)));
    }

    public Vector3 RealStab(int sg, float x, float f, float v)
    {
        var mid = Stab(sg, x, f, 0);
        float t = Mathf.Lerp(0.018f, 0.008f, Mathf.Clamp(x / StabTipX, 0f, 1f)) * T.TailSpan;
        return mid with { Y = mid.Y + (v > 0f ? 0.55f : 0.45f) * v * t * Foil(f) };
    }
}
