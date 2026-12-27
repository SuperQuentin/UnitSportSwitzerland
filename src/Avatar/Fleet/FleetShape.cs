using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Airports.Fleet;

namespace UnitSport.Avatar.Fleet;

// Linked into the unit tests: nothing of the engine but its maths.

/// <summary>
/// An <see cref="AircraftType"/>'s surfaces worked out from its row (#2637): the fuselage's section at every station, the wing's and
/// the tail's. AUTHORED frame like every avatar mesh: +Z forward, +X the LEFT side, origin on the ground between the main wheels, metres.
/// The proportions the row does not give are the A320's (<see cref="A320Layout"/>), scaled.
/// </summary>
public sealed partial class FleetShape
{
    public readonly AircraftType T;
    public readonly float NoseZ, TailZ, HullEnd, BarrelFront, BarrelRear;
    public readonly float HalfW, HalfH, CentreY, TopY, BellyY, Floor;
    public const float Skin = 0.09f;
    private readonly float _slope, _level;

    /// <summary>How much higher the fuselage is at a station than at the first door, whose heights the others here are.</summary>
    public float Lift(float z) => _slope * (_level - z);

    // the wing
    public readonly float RootX, KinkX, TipX, RootLe, RootTe, KinkTe, TipLe, TipTe, RootY;
    private readonly float _sweep, _rise, _rootThick, _tipThick;

    // the tail
    public readonly float FinFoot, FinTop, FinHeight, StabY, StabRootX, StabTipX;
    private readonly float _finRootFront, _finRootRear, _finTopFront, _finTopRear, _stabRootFront, _stabRootRear, _stabTipFront, _stabTipRear;

    public FleetShape(AircraftType t)
    {
        T = t;
        NoseZ = t.Nose;
        TailZ = -t.Tail;
        HullEnd = TailZ + t.TailOverhang;
        (HalfW, HalfH) = (t.Width / 2, t.Depth / 2);
        Floor = t.Sill;
        CentreY = Floor + t.FloorDrop * t.Depth;
        (TopY, BellyY) = (CentreY + HalfH, CentreY - HalfH);
        TypeDoor first = t.Doors[0], last = first;
        foreach (var d in t.Doors) if (d.FromNose > last.FromNose) last = d;
        if (t.SillAft > 0f && last.FromNose - first.FromNose > 1f) _slope = (t.SillAft - t.Sill) / (last.FromNose - first.FromNose);
        _level = NoseZ - first.FromNose;
        BarrelFront = NoseZ - 1.52f * t.Width;
        BarrelRear = HullEnd + Mathf.Min(2.78f * t.Width, 0.34f * t.Length);

        bool high = t.Mount == EngineMount.PropHighWing;
        RootX = HalfW * 0.96f;
        float lean = t.Tip == WingTip.Winglet ? 0.12f * t.TipHeight + 0.05f : 0f;
        TipX = t.Span / 2 - lean;
        KinkX = t.Propellers ? Mathf.Max(RootX + 0.29f * (TipX - RootX), t.Engines[^1].Out + t.Engines[^1].Diameter * 0.5f + 0.15f) : RootX + 0.29f * (TipX - RootX);
        _sweep = Mathf.Tan(Mathf.DegToRad(t.Sweep));
        RootLe = NoseZ - t.WingAt;
        RootTe = RootLe - t.RootChord;
        TipLe = RootLe - (TipX - RootX) * _sweep;
        TipTe = TipLe - t.TipChord;
        KinkTe = t.Propellers ? Mathf.Lerp(RootTe, TipTe, (KinkX - RootX) / (TipX - RootX)) : RootTe + 0.04f * t.RootChord;
        _rootThick = t.RootChord * 0.104f;
        _tipThick = t.TipChord * 0.13f;
        RootY = Lift(0f) + (high ? TopY + _rootThick * 0.1f : BellyY + 0.17f * HalfH) + t.WingUp;
        _rise = Mathf.Tan(Mathf.DegToRad(t.Dihedral));

        float tail = Lift(HullEnd);
        FinFoot = tail + CentreY + 0.88f * HalfH;
        FinTop = t.TTail ? t.Height - 0.19f : t.Height;   // (a T-tail's fin ends inside the tailplane)
        FinHeight = FinTop - FinFoot;
        float h = FinHeight;
        if (t.TTail)
        {
            _finTopRear = TailZ + 0.3f;
            _finTopFront = _finTopRear + 0.75f * h;
            _finRootRear = HullEnd + 0.12f * h;
            _finRootFront = _finRootRear + 1.25f * h;
        }
        else
        {
            _finTopRear = TailZ + 0.063f * h;
            _finTopFront = _finTopRear + 0.39f * h;
            _finRootRear = HullEnd + 0.165f * h;
            _finRootFront = _finRootRear + 1.09f * h;
        }

        float s = t.TailSpan;
        StabTipX = s / 2;
        StabRootX = t.TTail ? 0f : Mathf.Min(0.6f, HalfW * 0.3f);
        StabY = t.TTail ? t.Height - 0.14f : tail + CentreY + 0.57f * HalfH;
        float end = t.TTail ? TailZ : HullEnd, back = t.Propellers ? 0.05f : 0.23f;
        _stabTipRear = end + (t.TTail ? 0f : 0.022f * s);
        _stabRootRear = _stabTipRear + (t.Propellers ? 0.01f : 0.08f) * s;
        _stabRootFront = _stabRootRear + 0.281f * s;
        _stabTipFront = _stabRootFront - back * s;
        if (_stabTipFront - _stabTipRear < 0.1f * s) _stabTipFront = _stabTipRear + 0.1f * s;
        Levels = MakeLevels();
        H = new float[Levels.Length];
        for (int i = 0; i < H.Length; i++) H[i] = Mathf.Clamp((Levels[i] - CentreY) / HalfH, -1f, 1f);
        (H[0], H[^1]) = (-1f, 1f);
        Stations = MakeStations();
        Cabin = MakeCabin();
    }

    /// <summary>A place behind the nose's tip as a station.</summary>
    public float Z(float fromNose) => NoseZ - fromNose;

    // ---- the fuselage ---------------------------------------------------------------------------------

    /// <summary>Heights of the skin's rows, belly to crown, with one where each window band, the floor and the doors' tops are.</summary>
    public readonly float[] Levels;
    /// <summary>The same as shares of the half height, −1..1.</summary>
    public readonly float[] H;
    /// <summary>The rows (between two levels) of the windows, of the line under them; the upper deck's windows or −1.</summary>
    public int WindowRow { get; private set; }
    public int LineRow { get; private set; }
    public int UpperRow { get; private set; } = -1;
    /// <summary>The rows from the floor to the doors' tops.</summary>
    public int DoorFrom { get; private set; }
    public int DoorTo { get; private set; }

    private float[] MakeLevels()
    {
        float low = Floor + 0.82f, high = low + T.Window.Height, door = Mathf.Min(Floor + T.DoorHeight, CentreY + 0.9f * HalfH);
        var must = new List<float> { BellyY, Floor, low - 0.40f, low - 0.22f, low, high, door, TopY };
        if (T.UpperDeck > 0f) must.AddRange([Floor + T.UpperDeck + 0.82f, Floor + T.UpperDeck + 0.82f + T.Window.Height]);
        float Angle(float y) => Mathf.RadToDeg(Mathf.Asin(Mathf.Clamp((y - CentreY) / HalfH, -1f, 1f)));
        // rows between them where the skin would show its corners
        foreach (float a in new[] { 68f, 50f, -56f, -38f, -73f, 34f, -20f, 20f })
        {
            bool room = true;
            foreach (float y in must) room &= Mathf.Abs(Angle(y) - a) > 12f;
            if (room) must.Add(CentreY + HalfH * Mathf.Sin(Mathf.DegToRad(a)));
        }
        must.Sort();
        int At(float y) => must.FindIndex(v => Mathf.Abs(v - y) < 0.001f);
        (LineRow, WindowRow, DoorFrom, DoorTo) = (At(low - 0.40f), At(low), At(Floor), At(door) - 1);
        if (T.UpperDeck > 0f) UpperRow = At(Floor + T.UpperDeck + 0.82f);
        return [.. must];
    }

    /// <summary>The oval at station <paramref name="z"/>: half width, centre height, half height.</summary>
    public (float A, float Cy, float B) Section(float z)
    {
        var (a, cy, b) = Level(z);
        // straight between two stations, as the skin is drawn: a cut for a window or a door then lies in it
        int i = Stations == null || z <= Stations[0] || z >= Stations[^1] ? -1 : Array.BinarySearch(Stations, z);
        if (i < -1 && Stations != null && ~i is var next && next > 0 && next < Stations.Length)
        {
            var (from, to) = (Level(Stations[next - 1]), Level(Stations[next]));
            float t = (z - Stations[next - 1]) / (Stations[next] - Stations[next - 1]);
            (a, cy, b) = (Mathf.Lerp(from.A, to.A, t), Mathf.Lerp(from.Cy, to.Cy, t), Mathf.Lerp(from.B, to.B, t));
        }
        return (a, cy + Lift(z), b);
    }

    private (float A, float Cy, float B) Level(float z)
    {
        if (z > BarrelFront)
        {
            float t = Mathf.Clamp((z - BarrelFront) / (NoseZ - BarrelFront), 0f, 1f);
            float top = TopY - 0.773f * HalfH * t * t * t * t, bottom = BellyY + 0.58f * HalfH * t * t;
            return (Mathf.Max(0.05f * HalfW, HalfW * Mathf.Sqrt(1f - t * t)), (top + bottom) / 2f, (top - bottom) / 2f * Mathf.Max(0.1f, Mathf.Sqrt(1f - Mathf.Pow(t, 10f))));   // rounded off at the tip
        }
        if (z < BarrelRear)
        {
            float u = Mathf.Clamp((BarrelRear - z) / (BarrelRear - HullEnd), 0f, 1f);
            float s = 1f - 0.88f * Mathf.Pow(u, 1.5f);
            return (HalfW * s, CentreY + 0.918f * HalfH * u * u * (T.TTail ? 0.55f : 1f), HalfH * s);
        }
        return (HalfW, CentreY, HalfH);
    }

    /// <summary>A point of the skin: outside, or its inner face.</summary>
    public Vector3 Out(float z, float h, int sg) => On(z, h, sg, 0f);
    public Vector3 In(float z, float h, int sg) => On(z, h, sg, Skin);

    private Vector3 On(float z, float h, int sg, float under)
    {
        var (a, cy, b) = Section(z);
        (a, b) = (Mathf.Max(a - under, 0.02f), Mathf.Max(b - under, 0.02f));
        return new Vector3(sg * a * Mathf.Sqrt(Mathf.Max(0f, 1f - h * h)), cy + b * h, z);
    }

    /// <summary>Half width of the cabin's inner face at (z, y); 0 outside it.</summary>
    public float InnerX(float z, float y)
    {
        var (a, cy, b) = Section(z);
        float ai = Mathf.Max(a - Skin, 0.02f), h = (y - cy) / Mathf.Max(b - Skin, 0.02f);
        return Mathf.Abs(h) >= 1f ? 0f : ai * Mathf.Sqrt(1f - h * h);
    }

    public readonly float[]? Stations;

    private float[] MakeStations()
    {
        var l = new List<float> { BarrelRear, BarrelFront };
        foreach (float u in new[] { .1f, .2f, .3f, .4f, .5f, .6f, .7f, .8f, .9f, .96f, 1f }) l.Add(BarrelRear - (BarrelRear - HullEnd) * u);
        foreach (float t in new[] { .1f, .2f, .3f, .4f, .5f, .6f, .7f, .8f, .88f, .94f, .985f, 1f }) l.Add(BarrelFront + (NoseZ - BarrelFront) * t);
        l.Sort();
        return [.. l];
    }

    /// <summary>The stations to draw between two, both included.</summary>
    public List<float> Between(float a, float b)
    {
        var r = new List<float> { a };
        foreach (float z in Stations!) if (z > a + 0.01f && z < b - 0.01f) r.Add(z);
        r.Add(b);
        return r;
    }

    // ---- the wing -------------------------------------------------------------------------------------

    public float Le(float x) => x <= RootX ? RootLe : RootLe - (x - RootX) * _sweep;

    public float Te(float x) => x <= RootX ? RootTe
        : x <= KinkX ? Mathf.Lerp(RootTe, KinkTe, (x - RootX) / (KinkX - RootX))
        : Mathf.Lerp(KinkTe, TipTe, (x - KinkX) / (TipX - KinkX));

    public float WingY(float x) => RootY + Mathf.Max(0f, x - RootX) * _rise;

    private float Thick(float x) => Mathf.Lerp(_rootThick, _tipThick, Mathf.Clamp((x - RootX) / (TipX - RootX), 0f, 1f));

    /// <summary>Thickness along the chord, a share of the section's.</summary>
    private static float Prof(float f)
    {
        f = Mathf.Clamp(f, 0f, 1f);
        if (f < 0.12f) return Mathf.Lerp(0.25f, 0.78f, f / 0.12f);
        if (f < 0.3f) return Mathf.Lerp(0.78f, 1f, (f - 0.12f) / 0.18f);
        if (f < 0.72f) return Mathf.Lerp(1f, 0.55f, (f - 0.3f) / 0.42f);
        return Mathf.Lerp(0.55f, 0.06f, (f - 0.72f) / 0.28f);
    }

    public float WingSurface(float x, float f, int v) => WingY(x) + (v > 0 ? 0.55f : v < 0 ? -0.45f : 0f) * Thick(x) * Prof(f);

    /// <summary>A wing point: span |x| on side <paramref name="sg"/>, chord share, +1 upper / −1 lower / 0 the middle.</summary>
    public Vector3 Wing(int sg, float x, float f, int v) => new(sg * x, WingSurface(x, f, v), Le(x) + (Te(x) - Le(x)) * f);

    public float WingTopAt(float x, float z) => WingSurface(x, (z - Le(x)) / (Te(x) - Le(x)), 1);
    public float WingUnderAt(float x, float z) => WingSurface(x, (z - Le(x)) / (Te(x) - Le(x)), -1);

    // ---- the tail -------------------------------------------------------------------------------------

    public float FinFront(float y) => Mathf.Lerp(_finRootFront, _finTopFront, (y - FinFoot) / FinHeight);
    public float FinRear(float y) => Mathf.Lerp(_finRootRear, _finTopRear, (y - FinFoot) / FinHeight);

    public Vector3 Fin(float y, float f, int v)
    {
        float t = Mathf.Lerp(0.058f, T.TTail ? 0.045f : 0.024f, Mathf.Clamp((y - FinFoot) / FinHeight, 0f, 1f)) * FinHeight;
        return new Vector3(v * t * 0.5f * Prof(f), y, FinFront(y) + f * (FinRear(y) - FinFront(y)));
    }

    public Vector3 Stab(int sg, float x, float f, int v)
    {
        float k = (x - StabRootX) / (StabTipX - StabRootX);
        float zl = Mathf.Lerp(_stabRootFront, _stabTipFront, k), zt = Mathf.Lerp(_stabRootRear, _stabTipRear, k);
        float t = Mathf.Lerp(0.018f, 0.008f, Mathf.Clamp(x / StabTipX, 0f, 1f)) * T.TailSpan;
        float y = StabY + x * (T.TTail ? 0f : 0.035f) + (v > 0 ? 0.55f : v < 0 ? -0.45f : 0f) * t * Prof(f);
        return new Vector3(sg * x, y, zl + (zt - zl) * f);
    }

    // ---- the doors ------------------------------------------------------------------------------------

    /// <summary>Door <paramref name="i"/>: the middle of its station and its side (+1 left, authored).</summary>
    public (float Z, int Side) Door(int i) => (Z(T.Doors[i].FromNose), T.Doors[i].Side);

    /// <summary>Half width of the skin at (z, y); 0 outside it.</summary>
    public float SkinX(float z, float y)
    {
        var (a, cy, b) = Section(z);
        float h = (y - cy) / b;
        return Mathf.Abs(h) >= 1f ? 0f : a * Mathf.Sqrt(1f - h * h);
    }

    /// <summary>How far door <paramref name="i"/>'s arm turns to open it, rad (<see cref="DoorTurn"/>).</summary>
    public float DoorOpen(int i) => DoorTurn(T.DoorWidth, Door(i).Z, Levels[DoorFrom], Levels[DoorTo + 1], InnerX, SkinX);

    /// <summary>The most a door's arm turns, the least, and how far an open leaf's inner face stays off the skin and what stands out of it.</summary>
    public const float MostTurn = 2.85f, LeastTurn = 2.2f, DoorClear = 0.04f;

    /// <summary>
    /// The turn of the arm, half a door long, that takes a leaf out and forward along the skin (<c>AirlinerRig.SlideDoor</c>): as far
    /// forward as leaves the leaf clear of the body. The body narrows towards the tail, so ahead of a rear door it is wider than at it,
    /// and one turn for all put rear leaves into the skin or level with the doorway's edge (#424).
    /// </summary>
    /// <param name="inner">Half width of the leaf's inner face at (z, y), shut; <paramref name="skin"/> the body's outside.</param>
    public static float DoorTurn(float width, float z, float foot, float head, Func<float, float, float> inner, Func<float, float, float> skin)
    {
        float turn = MostTurn;
        while (turn > LeastTurn && DoorGap(turn, width, z, foot, head, inner, skin) < DoorClear) turn -= 0.05f;
        return turn;
    }

    /// <summary>The least room between an open leaf's inner face and the skin beside it, at a turn of its arm; under 0 it is in the body.</summary>
    public static float DoorGap(float turn, float width, float z, float foot, float head, Func<float, float, float> inner, Func<float, float, float> skin)
    {
        float outward = width / 2 * Mathf.Sin(turn), forward = width / 2 * (1 - Mathf.Cos(turn)), least = float.MaxValue;
        for (int i = 0; i <= 4; i++)
            for (int j = 0; j <= 8; j++)
            {
                float at = z + width * (i / 4f - 0.5f), y = Mathf.Lerp(foot, head, j / 8f);
                least = Mathf.Min(least, inner(at, y) + outward - skin(at + forward, y));
            }
        return least;
    }

    /// <summary>The middle of a door's sill on the skin, node space (−Z forward, +X right): where stairs and a bridge dock.</summary>
    public Vector3 Sill(int i)
    {
        var (z, side) = Door(i);
        var (a, cy, b) = Section(z);
        float floor = Floor + Lift(z), h = (floor - cy) / b;
        return new Vector3(-side * a * Mathf.Sqrt(Mathf.Max(0f, 1f - h * h)), floor, -z);
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, FleetShape> Made = new();
    /// <summary>Main thread only.</summary>
    public static FleetShape Of(AircraftType t) => Made.TryGetValue(t.Code, out var s) ? s : Made[t.Code] = new FleetShape(t);
    /// <summary>One of its own, for any thread.</summary>
    internal static FleetShape Of(AircraftType t, bool keep) => keep ? Of(t) : new FleetShape(t);
}
