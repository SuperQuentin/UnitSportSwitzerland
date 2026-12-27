using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Airports.Fleet;

namespace UnitSport.Avatar.Fleet;

// Linked into the unit tests: nothing of the engine but its maths.

/// <summary>
/// The cabin's room, and what of the outside passes near it (#3097): the fin, the tailplane, the wing's box and the belly's bulge as the
/// lofts the mesh is drawn from, so that a unit test can tell whether any of it is in the cabin.
/// </summary>
public sealed partial class FleetShape
{
    /// <summary>The cabin one walks through: its ceiling, its front and rear wall (stations). Zeros where one cannot go in.</summary>
    public (float Ceiling, float Front, float Rear) Cabin { get; private set; }

    private (float, float, float) MakeCabin()
    {
        if (!T.Walkable) return default;
        float half = T.DoorWidth / 2, first = float.MaxValue, last = 0f;
        foreach (var d in T.Doors)
            if (d.FromNose > T.Length / 2) last = Mathf.Max(last, d.FromNose + half);
            else first = Mathf.Min(first, d.FromNose - half);
        return (Floor + Mathf.Min(2.15f, CentreY + 0.85f * HalfH - Floor), Z(first - 0.2f), Z(last + 1.1f));
    }

    // ---- the tail ---------------------------------------------------------------------------------------

    public const float RudderF = 0.73f, ElevatorF = 0.68f;
    public float RudderFrom => FinFoot + 0.12f * FinHeight;
    public float RudderTo => FinFoot + (T.TTail ? 0.9f : 0.955f) * FinHeight;
    public float ElevatorFrom => StabRootX + 0.3f;
    public float ElevatorTo => StabTipX * 0.965f;
    /// <summary>Where the fin begins, well inside the tail's skin.</summary>
    public float FinRoot => FinFoot - 0.24f * HalfH;

    /// <summary>
    /// The fin without its rudder, in heights: up to which share of its chord each piece goes, and the station it begins behind. The root goes
    /// down into the fuselage, and there only behind the cabin's rear wall: over the cabin the fin ends between the ceiling and the skin.
    /// </summary>
    public IEnumerable<(float From, float To, float Chord, float Behind)> FinParts()
    {
        float root = FinRoot, over = Cabin.Ceiling + 0.06f, wall = Cabin.Rear - 0.06f;
        if (T.Walkable && root < over && FinFront(root) > wall)
        {
            if (FinRear(root) < wall - 0.05f) yield return (root, over, 1f, wall);
            root = over;
        }
        yield return (root, RudderFrom, 1f, float.MaxValue);
        yield return (RudderFrom, RudderTo, RudderF, float.MaxValue);
        yield return (RudderTo, FinTop, 1f, float.MaxValue);
    }

    /// <summary>The fin's section at a height, back to a share of its chord, no further forward than <paramref name="behind"/>.</summary>
    public Vector3[] FinRing(float y, float chord, float behind = float.MaxValue)
    {
        float front = FinFront(y), from = front <= behind ? 0f : (front - behind) / (front - FinRear(y)), thick = Mathf.Max(0.3f, Mathf.Lerp(from, chord, 0.3f));
        return [Fin(y, from, 0), Fin(y, thick, 1), Fin(y, chord, 1), Fin(y, chord, -1), Fin(y, thick, -1)];
    }

    /// <summary>One side's tailplane without its elevator.</summary>
    public IEnumerable<Vector3[][]> StabParts(int sg)
    {
        Vector3[] Across(float x, float to) => [Stab(sg, x, 0f, 0), Stab(sg, x, 0.3f, 1), Stab(sg, x, to, 1), Stab(sg, x, to, -1), Stab(sg, x, 0.3f, -1)];
        yield return [Across(0f, 1f), Across(ElevatorFrom, 1f)];
        yield return [Across(ElevatorFrom, ElevatorF), Across(ElevatorTo, ElevatorF)];
        yield return [Across(ElevatorTo, 1f), Across(StabTipX, 1f)];
    }

    // ---- under and over the cabin -----------------------------------------------------------------------

    /// <summary>The wing's section on a side at a span, back to a share of its chord.</summary>
    public Vector3[] WingRing(int sg, float x, float chord) =>
    [
        Wing(sg, x, 0f, 0), Wing(sg, x, 0.12f, 1), Wing(sg, x, 0.35f, 1), Wing(sg, x, 0.85f * chord, 1), Wing(sg, x, chord, 1),
        Wing(sg, x, chord, -1), Wing(sg, x, 0.85f * chord, -1), Wing(sg, x, 0.35f, -1), Wing(sg, x, 0.12f, -1),
    ];

    /// <summary>One side of the wing's box, from the middle through the fuselage.</summary>
    public Vector3[][] WingBox(int sg) => [WingRing(sg, 0f, 1f), WingRing(sg, RootX + 0.1f, 1f)];

    /// <summary>The bulge where the wing goes through the belly; null under a high wing.</summary>
    public Vector3[][]? Bulge()
    {
        if (T.Mount == EngineMount.PropHighWing) return null;
        float w = HalfW, h = HalfH, belly = BellyY + Lift(0f), y0 = belly - 0.035f * h, mid = belly + 0.3f * h, c = T.RootChord;
        (float X, float Y)[] ring = [(-0.90f, 0.34f), (-0.74f, 0.12f), (-0.42f, 0f), (0.42f, 0f), (0.74f, 0.12f), (0.90f, 0.34f), (0.76f, 0.5f), (-0.76f, 0.5f)];
        Vector3[] Section(float z, float k)
        {
            var r = new Vector3[ring.Length];
            for (int i = 0; i < r.Length; i++) r[i] = new Vector3(ring[i].X * w * k, mid + (y0 + ring[i].Y * h - mid) * k, z);
            return r;
        }
        return [Section(RootTe - 0.26f * c, 0.35f), Section(RootTe + 0.07f * c, 1f), Section(RootLe + 0.06f * c, 1f), Section(RootLe + 0.3f * c, 0.35f)];
    }

    /// <summary>All of it by name, as lofts.</summary>
    public IEnumerable<(string Name, Vector3[][] Loft)> Outside()
    {
        foreach (var (from, to, chord, behind) in FinParts()) yield return ("fin", [FinRing(from, chord, behind), FinRing(to, chord, behind)]);
        foreach (int sg in new[] { 1, -1 })
        {
            foreach (var loft in StabParts(sg)) yield return ("tailplane", loft);
            yield return ("wing", WingBox(sg));
        }
        if (Bulge() is { } bulge) yield return ("belly", bulge);
    }

    /// <summary>Whether a point is in the cabin's air, by more than <paramref name="by"/>.</summary>
    public bool InCabin(Vector3 p, float by = 0.005f) => T.Walkable && p.Z > Cabin.Rear + by && p.Z < Cabin.Front - by
        && p.Y > Floor + by && p.Y < Cabin.Ceiling - by && Mathf.Abs(p.X) < InnerX(p.Z, p.Y) - by;
}
