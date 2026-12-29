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
    private FleetNose? _nose;
    internal FleetNose Nose => _nose ??= FleetNose.Of(T.Code);

    /// <summary>The photo's nose times this is this type's; of its length the hull is constant.</summary>
    public float NoseScale => T.Width / Nose.Width;
    public float NoseLength => Nose.Length * NoseScale;

    /// <summary>The smooth section at a station: half width, the height where it is widest, and how far it goes above and below that.</summary>
    public (float A, float Cy, float Up, float Down) RealSection(float z)
    {
        var (a, cy, b) = Level(Mathf.Clamp(z, HullEnd, NoseZ));
        float d = Mathf.Max(0f, NoseZ - z) / NoseScale;
        if (d < Nose.Length)
        {
            float top = Nose.At(Nose.Top, d), low = Nose.At(Nose.Low, d);
            float at = NoseZ - z, door = NoseZ - Door(0).Z;
            // the widest line runs level from the door on: floor and sill stay where the bridges and stairs have them, only the crown slopes
            float middle = (top + low) / 2 * (1f - Mathf.SmoothStep(0.3f * door, 0.85f * door, at));
            float wide = HalfW * Nose.At(Nose.Wide, d), up = HalfH * (top - middle), mid = CentreY + HalfH * middle + Lift(z);
            // a cabin one walks in goes on to where the crown already slopes: there the crown is raised over it, and eases down ahead of it
            if (T.Walkable && at > NoseZ - Cabin.Front - Ease)
            {
                var (more, crown) = _raised ??= Raised(Cabin.Front);
                // behind the cabin's front it runs level until the hull is as high: less is needed there, and a crown never dips
                if (z <= Cabin.Front) up = Mathf.Max(up + Raised(z, wide, mid, up), more > 0f ? crown + Lift(z) - mid : 0f);
                else up += more * Mathf.SmoothStep(NoseZ - Cabin.Front - Ease, NoseZ - Cabin.Front, at);
            }
            return (wide, mid, up, HalfH * (middle - low));
        }
        return (a, cy + Lift(z), b, b);
    }

    private const float Ease = 1.8f;
    private (float More, float Crown)? _raised;

    /// <summary>How much the crown is raised at a station of the nose, and its height then, without the tail's lift.</summary>
    private (float More, float Crown) Raised(float z)
    {
        float d = (NoseZ - z) / NoseScale, door = NoseZ - Door(0).Z;
        if (d >= Nose.Length) return (0f, 0f);
        float top = Nose.At(Nose.Top, d), middle = (top + Nose.At(Nose.Low, d)) / 2 * (1f - Mathf.SmoothStep(0.3f * door, 0.85f * door, NoseZ - z));
        float mid = CentreY + HalfH * middle + Lift(z), up = HalfH * (top - middle), more = Raised(z, HalfW * Nose.At(Nose.Wide, d), mid, up);
        return (more, mid - Lift(z) + up + more);
    }

    /// <summary>How much higher the crown must be for the cabin's inside, to its ceiling, to stay 3 cm in the skin.</summary>
    private float Raised(float z, float wide, float mid, float up)
    {
        float need = up;
        for (int i = 1; i <= 10; i++)
        {
            float y = Mathf.Lerp(mid, Cabin.Ceiling, i / 10f), x = Mathf.Min((InnerX(z, y) + 0.035f) / wide, 0.98f);
            if (y > mid) need = Mathf.Max(need, (y - mid) / Mathf.Sqrt(1f - x * x));
        }
        return need - up;
    }

    /// <summary>A point of the smooth skin: <paramref name="turn"/> from the crown (0) down the left side to the keel (π), the right side negative.</summary>
    public Vector3 RealOut(float z, float turn, float off = 0f)
    {
        var (a, cy, up, down) = RealSection(z);
        float c = Mathf.Cos(turn);
        return new Vector3((a + off) * Mathf.Sin(turn), cy + ((c > 0f ? up : down) + off) * c, z);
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
