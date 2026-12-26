using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Player;
using static UnitSport.Avatar.HeavyMesh;

namespace UnitSport.Avatar;

/// <summary>What makes a high-bodied four-door (#2967) itself: its stations (metres behind the front), heights and widths, all its Cartoon builder's.</summary>
internal sealed record UteShape
{
    /// <summary>The skin's foremost and rearmost station, the bonnet's end, the cab's back.</summary>
    public required float Nose, Tail, Cowl, CabBack;
    /// <summary>The windscreen's foot and top in the middle, and how far its corners stand behind.</summary>
    public required float ScreenFoot, ScreenTop, ScreenRound;
    public required float Half, Bottom, Floor, DoorFoot, Belt, Roof;
    public required float NoseTop, NoseRound, NoseSquare, NoseTaper, Roll, Lean;
    /// <summary>The arches: clearance round the tyre, the moulding's width and how far it stands out.</summary>
    public required float ArchGap, Flare, FlareOut;
    public required (float At0, float At1, bool Rear)[] Doors;
    /// <summary>The bonnet's height over its edge at an authored x, and a share along it (0 the nose, 1 the screen).</summary>
    public required Func<float, float, float> Bonnet;
    public required float[] BonnetX;
    /// <summary>The skin's own relief on its flanks at a height.</summary>
    public required Func<float, float> Flank;
    public required float RearWindow;
    public bool Quarter, FlatRoof;
    public required RealWheelKind Wheels;
}

/// <summary>
/// The pickup and the G-Class in the realistic styles (#2967): one skin (<see cref="RealHull"/>) from nose to tail, a cab with
/// curved screens over it, four doors cut from both, and what each has of its own. Stations, doors, hinges, seats and wheels are
/// those of <see cref="PickupMeshBuilder"/> and <see cref="ArmyMeshBuilder.GClass"/>: nothing the game measures moves.
/// </summary>
internal sealed class RealUte
{
    private readonly HeavySpec _spec;
    private readonly SectionSpec _s;
    private readonly HeavyLook _look;
    private readonly UteShape _u;
    private readonly RealFineness _q;
    private readonly float _cg;
    private readonly bool _pickup;
    private readonly CarPlanLine _line;
    private readonly RealHull _hull;
    private readonly RealSkin _skin;
    private readonly Patch[] _doors;
    private readonly Patch _grille, _lamp, _tailLamp, _reverse, _gate, _gap;
    private readonly MeshScratch _m = new() { Smooth = true }, _head = new() { Smooth = true }, _tail = new() { Smooth = true }, _rev = new() { Smooth = true };
    private readonly MeshScratch[] _leaves;   // per door: left, right

    private static readonly Color Lining = new(0.2f, 0.2f, 0.21f), Matt = new(0.078f, 0.078f, 0.08f), Chrome = Steel;
    private static readonly Color LampGlass = new(0.86f, 0.9f, 0.93f, 0.16f);
    private static readonly Color ClearLens = new(0.95f, 0.95f, 0.92f);
    private const float Gap = 0.03f, Thick = 0.07f;

    private float Z(float at) => _cg - at;

    private RealUte(HeavySpec spec, int section, float load, UteShape shape, RealFineness q)
    {
        (_spec, _u, _q, _look) = (spec, shape, q, spec.Look);
        _s = spec.Sections[section];
        _cg = Cg(_s, load);
        _pickup = spec.Class == HeavyClass.Pickup;
        float front = _s.Axles[0].At;
        _line = new CarPlanLine(z => _u.Half - _u.NoseTaper * Sq(Mathf.Clamp((z - Z(front)) / (front - _u.Nose), 0f, 1f)),
            Z(_u.Nose), _u.NoseRound, _u.NoseSquare, Z(_u.Tail), 0.06f, 4f);
        var arches = _s.Axles.Select(a =>
        {
            float r = Tyre.Radius(a.Tyre), w = Tyre.Width(a.Tyre);
            return new RealArch(Z(a.At), r * 0.97f, r + _u.ArchGap, _s.Width * 0.5f - 0.05f - w - 0.06f);
        }).ToArray();
        _doors = _u.Doors.Select(d => new Patch(_line.AtZ(Z(d.At0)), _line.AtZ(Z(d.At1)), _u.DoorFoot, _u.Belt)).ToArray();
        if (_pickup)
        {
            _grille = new(0f, _line.NoseX(0.62f), 0.8f, 1.15f);
            _lamp = new(_line.NoseX(0.67f), _line.AtZ(Z(0.34f)), 0.97f, 1.15f);
            _tailLamp = new(_line.AtZ(Z(_u.Tail - 0.16f)), _line.TailX(0.86f), 0.97f, 1.24f);
            _reverse = _tailLamp with { V0 = 0.86f, V1 = 0.96f };
            _gate = new(_line.TailX(0.84f), _line.Length, 0.74f, _u.Belt);
        }
        else
        {
            _grille = new(0f, _line.NoseX(0.47f), 0.64f, 0.97f);
            _lamp = default;
            _tailLamp = new(_line.TailX(0.8f), _line.TailX(0.7f), 0.82f, 1.06f);
            _reverse = _tailLamp with { V0 = 0.7f, V1 = 0.79f };
            _gate = new(_line.TailX(0.67f), _line.Length, 0.5f, _u.Belt);
        }
        _gap = new(_line.AtZ(Z(_u.CabBack)), _line.AtZ(Z(_u.CabBack + Gap)), _u.Bottom, _u.Belt);
        var us = new List<float> { _line.AtZ(Z(_u.Cowl)) };
        var vs = new List<float> { _u.DoorFoot, _u.Belt - _u.Roll, _u.Belt - _u.Roll * 0.35f };
        if (_q.Full) vs.Add(_u.Belt - _u.Roll * 0.7f);
        foreach (var p in _doors.Append(_grille).Append(_lamp).Append(_tailLamp).Append(_reverse).Append(_gate))
        {
            if (p == default) continue;
            us.Add(p.U0); us.Add(p.U1); vs.Add(p.V0); vs.Add(p.V1);
        }
        if (_pickup) { us.Add(_gap.U0); us.Add(_gap.U1); }
        _hull = new RealHull(_line, arches, _u.Bottom, _pickup ? 0.965f : 0.86f, _u.Belt, TopAt, Inset, us, vs, q);
        _skin = _hull.Skin;
        _leaves = Enumerable.Range(0, _doors.Length * 2).Select(_ => q.Closed ? _m : new MeshScratch { Smooth = true }).ToArray();
    }

    private static float Sq(float x) => x * x;
    private static float Smooth(float from, float to, float x)
    {
        float t = Mathf.Clamp((x - from) / (to - from), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    private float TopAt(float z)
    {
        float at = _cg - z;
        // the G-Class's wings lie under its belt and end square at the cab; the pickup's bonnet falls toward the nose
        if (!_pickup) return Mathf.Lerp(_u.NoseTop, _u.Belt, Smooth(_u.Cowl - 0.05f, _u.Cowl + 0.03f, at)) - 0.012f * Sq(Mathf.Clamp((0.5f - at) / 0.4f, 0f, 1f));
        return at >= _u.Cowl ? _u.Belt : _u.Belt - (_u.Belt - _u.NoseTop) * Mathf.Pow((_u.Cowl - at) / (_u.Cowl - _u.Nose), 1.7f);
    }

    private float Inset(float u, float y)
    {
        var (at, way) = _line[u];
        float top = TopAt(at.Y), nose = Smooth(0.25f, 0.85f, way.Y), tail = Smooth(0.25f, 0.85f, -way.Y), side = 1f - nose - tail;
        float inset = side * (_u.Flank(y) + 0.045f * Sq(Mathf.Clamp((_u.DoorFoot + 0.12f - y) / 0.2f, 0f, 1f)));
        if (nose > 0f) inset += nose * (_pickup ? 0.05f * Mathf.Clamp((y - 0.8f) / 0.45f, 0f, 1f) : 0f);
        float q = Mathf.Clamp((y - (top - _u.Roll)) / _u.Roll, 0f, 1f);
        return inset + _u.Roll * (1f - Mathf.Sqrt(1f - q * q));
    }

    // ---- the two of them ------------------------------------------------------------------------------------------------

    public static HeavyParts Pickup(HeavySpec spec, int section, float load, RealFineness q)
    {
        var w = spec.Sections[section].Width;
        return new RealUte(spec, section, load, new UteShape
        {
            Nose = 0.07f, Tail = 5.83f, Cowl = 1.74f, CabBack = 4.12f, ScreenFoot = 1.7f, ScreenTop = 2.42f, ScreenRound = 0.13f,
            Half = (w - 0.15f) * 0.5f, Bottom = 0.44f, Floor = 0.62f, DoorFoot = 0.5f, Belt = 1.32f, Roof = 1.99f,
            NoseTop = 1.225f, NoseRound = 0.3f, NoseSquare = 3.4f, NoseTaper = 0.05f, Roll = 0.055f, Lean = 0.1f,
            ArchGap = 0.085f, Flare = 0.1f, FlareOut = 0.062f,
            Doors = new[] { (1.87f, 2.95f, false), (3.05f, 4.0f, true) },
            // the power dome, over a crowned bonnet
            Bonnet = (x, t) => 0.028f * (1f - Sq(Mathf.Clamp(x / 0.95f, 0f, 1f))) * Smooth(0f, 0.3f, t)
                + 0.045f * (1f - Smooth(0.4f, 0.52f, x)) * Smooth(0.1f, 0.4f, t),
            BonnetX = new[] { 0.4f, 0.46f, 0.52f },
            Flank = y => 0.03f * Smooth(1.13f, 1.19f, y) + 0.016f * Mathf.Sin(Mathf.Pi * Mathf.Clamp((y - 0.62f) / 0.51f, 0f, 1f)),
            RearWindow = 0.74f, Wheels = RealWheelKind.OffroadAlloy,
        }, q).Build();
    }

    public static HeavyParts GClass(HeavySpec spec, int section, float load, RealFineness q)
    {
        var w = spec.Sections[section].Width;
        return new RealUte(spec, section, load, new UteShape
        {
            Nose = 0.14f, Tail = 4.18f, Cowl = 1.27f, CabBack = 4.18f, ScreenFoot = 1.3f, ScreenTop = 1.55f, ScreenRound = 0.08f,
            Half = (w - 0.06f) * 0.5f, Bottom = 0.38f, Floor = 0.55f, DoorFoot = 0.43f, Belt = 1.16f, Roof = 1.97f,
            NoseTop = 1.05f, NoseRound = 0.07f, NoseSquare = 3.4f, NoseTaper = 0f, Roll = 0.022f, Lean = 0.055f,
            ArchGap = 0.06f, Flare = 0.06f, FlareOut = 0.024f,
            Doors = new[] { (1.4f, 2.29f, false), (2.39f, 3.14f, true) },
            // the bonnet stands between the wings
            Bonnet = (x, t) => 0.105f * (1f - Smooth(0.53f, 0.57f, x)) * Smooth(0f, 0.07f, t) + 0.012f * (1f - Sq(Mathf.Clamp(x / 0.53f, 0f, 1f))),
            BonnetX = new[] { 0.5f, 0.53f, 0.55f, 0.57f, 0.6f },
            Flank = y => 0.006f * Smooth(0.98f, 1f, y) + 0.004f * Mathf.Sin(Mathf.Pi * Mathf.Clamp((y - 0.5f) / 0.46f, 0f, 1f)),
            RearWindow = 0.6f, Quarter = true, FlatRoof = true, Wheels = RealWheelKind.OffroadSteel,
        }, q).Build();
    }

    // ---- the build ------------------------------------------------------------------------------------------------------

    private HeavyParts Build()
    {
        bool closed = _q.Closed;
        Body();
        Bonnet();
        Cab();
        _hull.DrawArches(_m, _look.Lower, _u.Flare, _u.FlareOut, Trim);
        _hull.Belly(_m, _u.Bottom + 0.02f, Trim);
        if (_pickup) { PickupFace(); PickupBed(); }
        else { GFace(); GRear(); }
        Lamps();
        var wheels = RealWheels.Of(_s, _cg, _u.Wheels, _q);
        if (closed)
        {
            foreach (float sx in new[] { -1f, 1f })
            {
                float y = _u.Belt + 0.2f, x = _s.Width * 0.5f + 0.1f;
                _m.Box(new Vector3(sx * x, y, Z(_u.Doors[0].At0 + 0.28f)), new Vector3(0.23f, 0.24f, 0.09f), Trim);
                _m.Box(new Vector3(sx * (x - 0.14f), y - 0.08f, Z(_u.Doors[0].At0 + 0.24f)), new Vector3(0.18f, 0.03f, 0.03f), Trim);
            }
            return new HeavyParts(_m.Build(), _head.Build(), _tail.Build(), _rev.Build(), wheels, System.Array.Empty<HeavyDoorLeaf>()) { Real = true };
        }

        // the cabin's floor and lining, then the cockpit and seats of the Cartoon model
        float inner = _u.Half - 0.07f;
        Along(_m, _cg, _u.Cowl + 0.02f, _u.CabBack - 0.03f, _u.Floor - 0.03f, _u.Floor + 0.01f, (_u.Half - 0.1f) * 2f, HeavyCabin.FloorColour);
        var (cockpit, seats) = _pickup ? PickupMeshBuilder.Cabin(_m, _spec, _s, _cg) : ArmyMeshBuilder.GCabin(_m, _spec, _s, _cg);
        Along(_m, _cg, _u.Cowl + 0.45f, _u.CabBack - 0.3f, _u.Floor + 0.01f, _u.Floor + 0.16f, 0.3f, HeavyCabin.Dash);
        _ = inner;
        var leaves = new List<HeavyDoorLeaf>();
        for (int i = 0; i < _doors.Length; i++)
            foreach (int k in new[] { 0, 1 })
            {
                bool left = k == 0;
                var (at0, at1, rear) = _u.Doors[i];
                float x = (left ? 1f : -1f) * _u.Half;
                var pivot = new Vector3(x, 0f, Z(at0));
                // node space, and the turn of the Cartoon model's leaf
                leaves.Add(new HeavyDoorLeaf((rear ? 2 : 0) + (left ? 1 : 0), _leaves[i * 2 + k].Build(pivot), new Vector3(-pivot.X, 0f, -pivot.Z), left ? -1.15f : 1.15f)
                {
                    Centre = new Vector3(-x, (_u.Floor + (_pickup ? 1.86f : 1.84f)) * 0.5f, -Z((at0 + at1) * 0.5f)),
                });
            }
        return new HeavyParts(_m.Build(), _head.Build(), _tail.Build(), _rev.Build(), wheels, leaves.ToArray())
        {
            Cockpit = cockpit, Seats = seats, CarDoors = true, Real = true,
        };
    }

    private int DoorAt(float u, float v) => Array.FindIndex(_doors, d => d.Has(u, v));

    private Color SkinColour(float u, float v) => v < _u.DoorFoot ? Trim : _look.Paint;

    private void Body()
    {
        bool Hole(float u, float v) => _grille.Has(u, v) || _lamp.Has(u, v) || _tailLamp.Has(u, v) || _reverse.Has(u, v) || _pickup && _gap.Has(u, v);
        _skin.Draw(_m, (u, v) => Hole(u, v) || !_q.Closed && DoorAt(u, v) >= 0 ? null : SkinColour(u, v));
        if (_pickup) _skin.Recess(_m, _gap, 0.06f, Trim, Trim);
        if (_q.Closed) return;
        // the lining where people sit
        float a = _line.AtZ(Z(_u.Cowl)), b = _line.AtZ(Z(_u.CabBack - 0.02f));
        _skin.Draw(_m, (u, v) => u > a && u < b && v > _u.DoorFoot && DoorAt(u, v) < 0 ? Lining : null, lift: -0.03f, back: true);
        for (int i = 0; i < _doors.Length; i++)
        {
            var d = _doors[i];
            _skin.Walls(_m, d, Thick, _look.Paint);
            _skin.SeamRound(_m, d, _look.Paint);
            foreach (int k in new[] { 0, 1 })
            {
                int side = k == 0 ? 1 : -1;
                var leaf = _leaves[i * 2 + k];
                _skin.Draw(leaf, (u, v) => d.Has(u, v) ? _look.Paint : null, side);
                _skin.Walls(leaf, d, Thick - 0.004f, Trim, side, leaf: true);
                _skin.Under(d, Thick - 0.004f).Draw(leaf, (r, _) => Lining, side, back: true);
                // the handle in its dish, the armrest inside
                float at1 = _u.Doors[i].At1;
                float y = _u.Belt - 0.13f, z = Z(at1 - 0.17f);
                var p = _hull.Point(_line.AtZ(z), y) with { Z = z };
                p.X *= side;
                leaf.RoundedBox(p + new Vector3(side * 0.002f, 0, 0), new Vector3(0.014f, 0.055f, 0.2f), Trim);
                leaf.RoundedBox(p + new Vector3(side * 0.028f, 0.004f, 0), new Vector3(0.022f, 0.03f, 0.18f), _pickup ? _look.Paint : Trim);
                float mid = Z((_u.Doors[i].At0 + at1) * 0.5f);
                leaf.RoundedBox(new Vector3(side * (_u.Half - Thick - 0.05f), _u.Belt - 0.3f, mid), new Vector3(0.07f, 0.05f, 0.42f), Trim);
                if (_pickup) continue;
                // the G's hinges stand on its skin
                foreach (float hy in new[] { 0.6f, 0.98f })
                {
                    var h = _hull.Point(d.U0, hy);
                    var at = new Vector3(side * (h.X + 0.008f), hy, h.Z);
                    _m.Tube(at - Vector3.Up * 0.04f, at + Vector3.Up * 0.04f, 0.013f, _look.Paint, 8);
                    _m.Box(at + new Vector3(0, 0, 0.035f), new Vector3(0.012f, 0.05f, 0.07f), _look.Paint);
                }
            }
        }
    }

    // ---- the bonnet -----------------------------------------------------------------------------------------------------

    private float Rise(float x, float z)
    {
        float edge = Mathf.Max(_hull.Edge(_line.AtZ(Mathf.Min(z, Z(_u.Nose) - _u.NoseRound * 0.9f))).X, 0.1f);
        float t = Mathf.Clamp((_cg - z - _u.Nose) / (_u.Cowl - _u.Nose), 0f, 1f);
        // nothing at the skin's own edge
        return _u.Bonnet(Mathf.Abs(x), t) * Smooth(0f, 0.1f, 1f - Mathf.Abs(x) / edge);
    }

    private float High(float x, float z) => TopAt(z) + Rise(x, z);

    private void Bonnet()
    {
        float end = _line.AtZ(Z(_u.Cowl));
        var s = _skin.U.Where(x => x <= end + 2e-4f).ToArray();
        float half = _u.Half - _u.Roll;
        var must = new List<float> { 0f, 1f };
        if (!_q.Closed) { must.Add(0.05f); must.Add(0.1f); }
        must.AddRange(_u.BonnetX.Where((_, i) => !_q.Closed || i % 2 == 0).Select(x => 1f - x / half));
        var f = RealSkin.Filled(must, _ => _q.Full ? 0.14f : 0.34f);
        float tip = _hull.Edge(0f).Z, foot = Z(_u.ScreenFoot + 0.02f), whole = s[^1];
        var lid = new CarSheet(s.Length, f.Length, (r, c) =>
        {
            var e = _hull.Edge(s[r]);
            float middle = Mathf.Lerp(tip, foot, Mathf.Pow(s[r] / whole, _u.NoseSquare > 3f ? 1.5f : 1.35f)), x = e.X * (1f - f[c]);
            float z = middle + (e.Z - middle) * Mathf.Pow(1f - f[c], 3f);
            return c == 0 ? e : new Vector3(x, High(x, z), z);
        }, new Vector3(0, -3f, 0));
        _m_Lid(lid, f);
        // the scuttle under the glass
        new CarSheet(2, f.Length, (r, c) => r == 0 ? lid[lid.Rows - 1, c] : lid[lid.Rows - 1, c] + new Vector3(0, -0.02f, -0.22f), new Vector3(0, -3f, 0)).Draw(_m, (_, _) => Trim);
        if (_q.Closed) return;
        foreach (var (x0, x1) in new[] { (0.62f, 0.02f), (-0.08f, -0.68f) })
        {
            Vector3 On(float x, float up) { float z = Z(_u.ScreenFoot - 0.02f + 0.1f * Mathf.Pow(Mathf.Abs(x) / _u.Half, 3f)); return new Vector3(x, High(x, z) + up, z); }
            _m.Tube(On(x0, 0.015f), On(x1, 0.03f), 0.007f, Trim, 5);
        }
    }

    private void _m_Lid(CarSheet lid, float[] f)
    {
        // the pickup's two vents beside its dome
        bool Vent(int r, int c)
        {
            if (!_pickup) return false;
            var p = (lid[r, c] + lid[r + 1, c + 1]) * 0.5f;
            float at = _cg - p.Z;
            return p.X is > 0.16f and < 0.36f && at is > 0.72f and < 1.12f;
        }
        lid.Draw(_m, (r, c) => Vent(r, c) ? Matt : _look.Paint);
        if (_q.Closed) return;
        int k = Array.FindIndex(f, x => x >= 0.05f - 1e-4f);
        var line = new List<(Vector3, Vector3, Color)>();
        for (int r = 1; r < lid.Rows; r++)
            if (lid[r, k].X > (_pickup ? 0.75f : 0.5f)) line.Add((lid[r, k], lid.Normal(r, k), _look.Paint));
        CarSheet.Seam(_m, line);
    }

    // ---- the cab over the belt ------------------------------------------------------------------------------------------

    private enum Band { Screen, Pillar, Door, Post, Quarter, RearPillar, RearGlass }

    private float RoofY(float z)
    {
        float at = _cg - z, fall = _u.FlatRoof ? 0.02f : 0.045f, back = _u.CabBack - 0.45f, ahead = _u.ScreenTop + 0.4f;
        float q = at < ahead ? (ahead - at) / 0.4f : at > back ? (at - back) / 0.45f * 0.6f : 0f;
        return _u.Roof - fall * q * q;
    }

    private float RoofCrown(float x)
    {
        float top = _u.Half - _u.Lean;
        return _u.FlatRoof ? 0.035f * Mathf.Pow(Mathf.Min(x / top, 1f), 8f) : 0.045f * Mathf.Pow(Mathf.Min(x / top, 1f), 6f);
    }

    private void Cab()
    {
        float EdgeX(float z) => _hull.Edge(_line.AtZ(Mathf.Min(z, Z(_u.Cowl + 0.05f)))).X + (_u.FlatRoof ? 0.012f : 0.004f);
        float roofHalf = _u.Half - _u.Lean;
        var foot = new CarPlanLine(EdgeX, Z(_u.ScreenFoot), _u.ScreenRound, 2.7f, Z(_u.CabBack - 0.012f), 0.05f, 4f);
        var roof = new CarPlanLine(_ => roofHalf, Z(_u.ScreenTop), 0.09f, 2.7f, Z(_u.CabBack - 0.035f), 0.05f, 4f);
        float roofSide = _u.ScreenTop + 0.1f;   // where the roof's side starts behind the screen's corner

        var knots = new List<(float Foot, float Roof, Band Then, int Door)>
        {
            (0f, 0f, Band.Screen, -1),
            (foot.NoseX(EdgeX(0f) - 0.075f), roof.NoseX(roofHalf - 0.07f), Band.Pillar, -1),
        };
        for (int i = 0; i < _u.Doors.Length; i++)
        {
            var (at0, at1, _) = _u.Doors[i];
            knots.Add((foot.AtZ(Z(at0)), roof.AtZ(Z(Mathf.Max(at0, roofSide))), Band.Door, i));
            knots.Add((foot.AtZ(Z(at1)), roof.AtZ(Z(at1)), i + 1 < _u.Doors.Length || _u.Quarter ? Band.Post : Band.RearPillar, -1));
        }
        if (_u.Quarter)
        {
            float a = _u.Doors[^1].At1 + 0.1f, b = _u.CabBack - 0.14f;
            knots.Add((foot.AtZ(Z(a)), roof.AtZ(Z(a)), Band.Quarter, -1));
            knots.Add((foot.AtZ(Z(b)), roof.AtZ(Z(b)), Band.RearPillar, -1));
        }
        knots.Add((foot.TailX(_u.RearWindow), roof.TailX(_u.RearWindow - 0.02f), Band.RearGlass, -1));
        knots.Add((foot.Length, roof.Length, Band.RearGlass, -1));

        // a column at every band's edge and at both ends of its frame; u is the knot and the share after it
        const float frame = 0.028f;
        float Wide(int k) => knots[k + 1].Foot - knots[k].Foot;
        bool Glazed(Band b) => b is Band.Screen or Band.Door or Band.Quarter or Band.RearGlass;
        var us = new List<float>();
        for (int k = 0; k + 1 < knots.Count; k++)
        {
            us.Add(k);
            if (!Glazed(knots[k].Then) || _q.Closed) continue;
            float f = frame / Wide(k);
            if (knots[k].Then != Band.Screen) us.Add(k + f);
            if (knots[k].Then != Band.RearGlass) us.Add(k + 1 - f);
        }
        us.Add(knots.Count - 1);
        float Upright(float run) => (_u.Roof - _u.Belt) / new Vector2(run, _u.Roof - _u.Belt).Length();
        float ahead = Mathf.Lerp(0.02f, 0.055f, Upright(_u.ScreenTop - _u.ScreenFoot));
        (float F, float R) Of(float u)
        {
            int k = Mathf.Clamp((int)u, 0, knots.Count - 2);
            return (Mathf.Lerp(knots[k].Foot, knots[k + 1].Foot, u - k), Mathf.Lerp(knots[k].Roof, knots[k + 1].Roof, u - k));
        }
        Vector3 At(float u, float v)
        {
            var (fs, rs) = Of(u);
            var (fa, fo) = foot[fs];
            var (ra, ro) = roof[rs];
            var a = new Vector3(fa.X, (fo.Y > 0.05f ? Mathf.Max(High(fa.X, fa.Y), TopAt(fa.Y)) : _u.Belt) - 0.004f, fa.Y);
            var b = new Vector3(ra.X, RoofY(ra.Y) - Mathf.Max(Mathf.Lerp(0.07f, ro.Y > 0f ? ahead : 0.055f, Mathf.Abs(ro.Y)), RoofCrown(ra.X) + 0.012f), ra.Y);
            float end = Mathf.Abs(fo.Y), bow = _u.FlatRoof ? 0.004f : Mathf.Lerp(0.016f, fo.Y > 0f ? 0.03f : 0.012f, end);
            return a.Lerp(b, v) + new Vector3(fo.X, 0.5f * end, fo.Y).Normalized() * (bow * 4f * v * (1f - v));
        }
        var centre = new Vector3(0, _u.Belt, (Z(_u.ScreenTop) + Z(_u.CabBack)) * 0.5f);
        var wall = new RealSkin(us, u =>
        {
            int k = Mathf.Clamp((int)u, 0, knots.Count - 2);
            float step = knots[k].Then is Band.Door or Band.Quarter or Band.Post ? _q.Side : _q.End * 2f;
            return Mathf.Min(step / Wide(k), 1f);
        }, new[] { 0f, 0.055f, 0.94f, 1f }, _ => _q.Full ? 0.2f : _q.Closed ? 1f : 0.5f, At, centre);

        Band BandAt(float u) => knots[Mathf.Clamp((int)u, 0, knots.Count - 2)].Then;
        int DoorOf(float u) => knots[Mathf.Clamp((int)u, 0, knots.Count - 2)].Door;
        bool Pane(float u, float v)
        {
            var b = BandAt(u);
            if (!Glazed(b) || v is < 0.055f or > 0.94f) return false;
            if (_q.Closed) return true;
            int k = (int)u;
            float f = frame / Wide(k), t = u - k;
            return (b == Band.Screen || t > f) && (b == Band.RearGlass || t < 1f - f);
        }
        Color Solid(float u, float v) => BandAt(u) switch
        {
            Band.Screen or Band.RearGlass or Band.Quarter => Trim,
            Band.Door => _pickup || v is > 0.06f and < 0.93f ? Trim : _look.Paint,
            Band.Post => _pickup ? Trim : _look.Paint,
            _ => _look.Paint,
        };
        wall.Draw(_m, (u, v) => (_q.Closed || DoorOf(u) < 0) && !Pane(u, v) ? Solid(u, v) : null);
        wall.Glass(_m, (u, v) => (_q.Closed || DoorOf(u) < 0) && Pane(u, v) ? PaneTint : null, !_q.Closed);
        if (!_q.Closed)
        {
            wall.Draw(_m, (u, v) => DoorOf(u) < 0 && !Pane(u, v) ? HeavyCabin.Lining : null, lift: -0.02f, back: true);
            for (int i = 0; i < _doors.Length; i++)
                foreach (int k in new[] { 0, 1 })
                {
                    int side = k == 0 ? 1 : -1, door = i;
                    var leaf = _leaves[i * 2 + k];
                    wall.Draw(leaf, (u, v) => DoorOf(u) == door && !Pane(u, v) ? Solid(u, v) : null, side);
                    wall.Draw(leaf, (u, v) => DoorOf(u) == door && !Pane(u, v) ? Trim : null, side, lift: -0.014f, back: true);
                    wall.Glass(leaf, (u, v) => DoorOf(u) == door && Pane(u, v) ? PaneTint : null, true, side);
                }
        }

        // the edge rolls over into the roof
        int last = wall.V.Length - 1, turns = _q.Full ? 4 : _q.Closed ? 1 : 2;
        var sheet = wall.Sheet;
        var lip = new CarSheet(turns + 1, wall.U.Length, (r, c) =>
        {
            float t = r / (float)turns;
            var a = sheet[last, c];
            var along = (a - sheet[last - 1, c]).Normalized();
            var o = roof[Of(wall.U[c]).R].Out;
            var b = a + along * 0.035f;
            var e = b - new Vector3(o.X, 0, o.Y) * 0.055f;
            e.X = Mathf.Max(e.X, 0f);
            e.Y = RoofY(e.Z) - RoofCrown(e.X);
            return a.Lerp(b, t).Lerp(b.Lerp(e, t), t);
        }, centre);
        for (int i = 0; i < lip.Normals.Length; i++) if (lip.Normals[i].Dot(lip.P[i] - centre) < 0f) lip.Normals[i] = -lip.Normals[i];
        lip.Draw(_m, (_, _) => _look.Paint);
        int across = _q.Full ? 6 : _q.Closed ? 2 : 3;
        float zf = lip[turns, 0].Z, zb = lip[turns, wall.U.Length - 1].Z;
        var cap = new CarSheet(wall.U.Length, across + 1, (r, c) =>
        {
            float f = Mathf.Pow(c / (float)across, 1.8f);
            var e = lip[turns, r];
            float middle = Mathf.Lerp(zf, zb, Of(wall.U[r]).R / roof.Length), z = middle + (e.Z - middle) * Mathf.Pow(1f - f, 2.6f), x = e.X * (1f - f);
            return c == 0 ? e : new Vector3(x, RoofY(z) - RoofCrown(x), z);
        }, new Vector3(0, -3f, 0));
        for (int i = 0; i < cap.P.Length; i++)
        {
            var (x, z) = (cap.P[i].X, cap.P[i].Z);
            const float d = 0.01f;
            float Y(float px, float pz) => RoofY(pz) - RoofCrown(Mathf.Abs(px));
            cap.Normals[i] = new Vector3(x < 1e-4f ? 0f : Y(x - d, z) - Y(x + d, z), 2f * d, Y(x, z - d) - Y(x, z + d)).Normalized();
        }
        cap.Draw(_m, (_, _) => _look.Paint);
        if (_q.Closed) return;
        cap.Draw(_m, (_, _) => HeavyCabin.Lining, lift: -0.04f, back: true);
        lip.Draw(_m, (_, _) => HeavyCabin.Lining, lift: -0.02f, back: true);
        if (_u.FlatRoof)
            // the G's rain gutter
            foreach (float side in new[] { 1f, -1f })
                for (int c = Array.FindIndex(wall.U, u => u >= 1f - 1e-4f); c + 1 < wall.U.Length && wall.U[c + 1] <= knots.Count - 2 + 1e-4f; c++)
                {
                    Vector3 P(int k) { var p = sheet[last, k] + sheet.Normal(last, k) * 0.006f; return new Vector3(p.X * side, p.Y, p.Z); }
                    _m.Tube(P(c), P(c + 1), 0.009f, _look.Paint, 5);
                }
    }

    // ---- the ends -------------------------------------------------------------------------------------------------------

    /// <summary>A bar across an opening of the nose, following it, its face <paramref name="deep"/> under the skin.</summary>
    private void Bar(float to, float y0, float y1, float deep, Color colour)
    {
        var u = _skin.U.Where(x => x <= to + 2e-4f).ToArray();
        new CarSheet(4, u.Length, (r, c) => _hull.Point(u[c], r < 2 ? y1 : y0, deep + (r is 0 or 3 ? 0.035f : 0f)), _hull.Point(0f, (y0 + y1) * 0.5f, 0.5f)).Draw(_m, (_, _) => colour);
    }

    private void PickupFace()
    {
        var paint = _look.Paint;
        float edge = _grille.U1;
        _skin.Recess(_m, _grille, 0.09f, Trim, Matt);
        // two heavy bars and the mesh behind them
        float Y(float v) => _hull.YOf(0f, v);
        Bar(edge, Y(0.93f), Y(1.03f), 0.012f, Matt);
        if (!_q.Closed)
        {
            foreach (float v in new[] { 0.83f, 0.865f, 0.9f, 1.055f, 1.085f, 1.115f }) Bar(edge, Y(v), Y(v) + 0.007f, 0.05f, Matt);
            for (int i = -9; i <= 9; i++)
            {
                float x = i * 0.062f, u = _line.NoseX(Mathf.Abs(x));
                var p = _hull.Point(u, 0.975f, 0.062f);
                _m.Box(new Vector3(x, Y(0.975f), p.Z), new Vector3(0.007f, Y(1.15f) - Y(0.8f), 0.01f), Matt);
            }
            _skin.SeamRound(_m, _grille, Trim);
        }
        foreach (float x in new[] { -0.16f, 0f, 0.16f })
        {
            var p = _hull.Point(_line.NoseX(Mathf.Abs(x)), Y(1.0f), 0.004f);
            _m.RoundedBox(p with { X = x }, new Vector3(0.085f, 0.02f, 0.02f), Amber, null, 4, 8);
        }
        // lamps: a bright housing, two lenses, the light's outline
        _skin.Recess(_m, _lamp, 0.07f, _q.Closed ? Chrome : Matt, _q.Closed ? Chrome : Matt);
        if (!_q.Closed) _skin.Under(_lamp, 0f).Draw(_m, (_, _) => LampGlass, glass: true);
        float mid = (_lamp.V0 + _lamp.V1) * 0.5f;
        foreach (float f in new[] { 0.2f, 0.46f })
        {
            float u = Mathf.Lerp(_lamp.U0, _lamp.U1, f), y = _hull.YOf(u, mid);
            var way = _hull.Way(u);
            RealParts.Dish(_m, _hull.Point(u, y, 0.045f), way, 0.062f, -0.02f, Chrome, _q.Lamp, _q.Full ? 2 : 1);
            RealParts.Dish(_head, _hull.Point(u, y, 0.05f), way, 0.045f, 0.022f, ClearLens, _q.Lamp, _q.Full ? 3 : 1);
        }
        foreach (float v in new[] { _lamp.V0 + 0.02f, _lamp.V1 - 0.02f })
        {
            var u = _skin.U.Where(x => x >= _lamp.U0 && x <= _lamp.U1 - 0.04f).ToArray();
            if (u.Length > 1)
                new CarSheet(2, u.Length, (r, c) => _hull.Point(u[c], _hull.YOf(u[c], v) + (r == 0 ? 0.009f : -0.009f), 0.025f), new Vector3(0, 1f, 0)).Draw(_head, (_, _) => RealParts.Unlit(ClearLens, _q));
        }
        float ua = Mathf.Lerp(_lamp.U0, _lamp.U1, 0.86f);
        var am = _hull.Point(ua, _hull.YOf(ua, mid), 0.03f);
        foreach (float side in new[] { 1f, -1f })
            _m.RoundedBox(new Vector3(am.X * side, am.Y, am.Z), new Vector3(0.03f, 0.1f, 0.07f), Amber, new Basis(Vector3.Up, side * Mathf.Atan2(_hull.Way(ua).X, _hull.Way(ua).Z) * 0.3f), 6, 8);

        // the steel bumper, its fog lamps, hooks and skid plate
        _hull.Bumper(_m, true, _line.AtZ(Z(0.41f)), 0.5f, 0.755f, 0.055f, _look.Lower, 0.035f);
        float fu = _line.NoseX(0.76f);
        RealParts.Dish(_m, _hull.Point(fu, 0.63f, -0.058f), _hull.Way(fu), 0.06f, -0.01f, Trim, _q.Lamp);
        RealParts.Dish(_q.Closed ? _m : _head, _hull.Point(fu, 0.63f, -0.058f) + _hull.Way(fu) * 0.004f, _hull.Way(fu), 0.045f, 0.012f, RealParts.Unlit(ClearLens, _q), _q.Lamp);
        Box(new Vector3(0, 0.6f, _hull.Point(0f, 0.6f).Z + 0.052f), new Vector3(0.86f, 0.13f, 0.012f), Trim);
        if (!_q.Closed)
        {
            foreach (float side in new[] { -1f, 1f })
                _m.Ring(new Vector3(side * 0.52f, 0.53f, Z(0.0f)), Vector3.Right, 0.022f, 0.045f, 0.022f, Steel, 14);
            _m.Box(new Vector3(0, 0.4f, Z(0.34f)), new Vector3(0.95f, 0.012f, 0.55f), Steel, new Basis(Vector3.Right, 0.32f));
        }
        Plate(0.67f, Z(0.0f) + 0.004f, true);

        // running boards on their brackets
        foreach (float side in new[] { -1f, 1f })
        {
            float x = side * (_u.Half - 0.01f);
            _m.RoundedBox(new Vector3(x, 0.375f, Z((_u.Cowl + _u.CabBack) * 0.5f)), new Vector3(0.17f, 0.055f, _u.CabBack - _u.Cowl - 0.2f), Trim, null, 6, 12);
            if (_q.Closed) continue;
            foreach (float at in new[] { 2.1f, 2.9f, 3.7f })
                _m.Box(new Vector3(side * (_u.Half - 0.12f), 0.41f, Z(at)), new Vector3(0.2f, 0.03f, 0.06f), Trim);
        }
        _ = paint;
    }

    private void Box(Vector3 at, Vector3 size, Color colour) => _m.Box(at, size, colour);

    private void PickupBed()
    {
        const float floor = 0.9f, rail = 1.3f, gate = 5.8f;
        float from = _u.CabBack + Gap, wall = 0.09f, inner = _u.Half - wall, top = _u.Belt;
        var paint = _look.Paint;
        // the cab's back under its window, the bed's floor and inner faces
        Along(_m, _cg, _u.CabBack - 0.05f, _u.CabBack - 0.005f, _u.Floor - 0.1f, _u.Belt + 0.003f, (_u.Half - 0.05f) * 2f, paint);
        Along(_m, _cg, from, gate, floor - 0.04f, floor, inner * 2f, _look.Cargo);
        Along(_m, _cg, from, from + 0.05f, floor, rail, inner * 2f, _look.Cargo);
        Along(_m, _cg, gate - 0.045f, gate, floor, rail, inner * 2f, _look.Cargo);
        if (!_q.Closed)
            for (int i = -6; i <= 6; i++) Along(_m, _cg, from + 0.06f, gate - 0.06f, floor, floor + 0.012f, 0.06f, _look.Cargo, i * 0.135f);
        var axle = _s.Axles[^1];
        float r = Tyre.Radius(axle.Tyre);
        foreach (float side in new[] { -1f, 1f })
        {
            Along(_m, _cg, from, gate, floor, rail, 0.02f, _look.Cargo, side * (inner - 0.01f));
            _m.RoundedBox(new Vector3(side * (inner - 0.12f), floor + 0.1f, Z(axle.At)), new Vector3(0.24f, 0.26f, 2f * r + 0.2f), _look.Cargo, null, 6, 12);
            // the rail's cap
            _m.RoundedBox(new Vector3(side * (_u.Half - 0.075f), top + 0.006f, Z((from + gate) * 0.5f)), new Vector3(0.11f, 0.035f, gate - from), Trim, null, 6, 12);
        }
        _m.RoundedBox(new Vector3(0, top + 0.006f, Z(gate - 0.02f)), new Vector3(inner * 2f, 0.03f, 0.08f), Trim, null, 6, 12);

        // the tailgate: its line, a pressed panel, the handle
        if (!_q.Closed)
        {
            _skin.SeamRound(_m, _gate, paint);
            var skin = _hull.Point(_line.Length, 1.05f);
            _m.RoundedBox(new Vector3(0, 0.98f, skin.Z + 0.004f), new Vector3(1.3f, 0.26f, 0.02f), paint, null, 6, 12);
        }
        float zt = _hull.Point(_line.Length, 1.2f).Z;
        _m.RoundedBox(new Vector3(0, 1.2f, zt - 0.004f), new Vector3(0.26f, 0.065f, 0.02f), Trim, null, 6, 12);

        // the bumper's two ends and its step with the plate, the receiver, the ball on its shank
        _hull.Bumper(_m, false, _line.AtZ(Z(5.5f)), 0.46f, 0.68f, 0.055f, _look.Lower, 0.035f);
        Along(_m, _cg, _s.Length - 0.02f, _s.Length + 0.002f, 0.655f, 0.672f, 0.9f, Trim);
        Plate(0.56f, Z(_s.Length) + 0.0f, false);
        Along(_m, _cg, _s.Length - 0.45f, _s.Length + 0.02f, 0.46f, 0.54f, 0.08f, Trim);
        Along(_m, _cg, _s.Length, _s.HitchAt + 0.05f, _s.HitchHeight - 0.05f, _s.HitchHeight, 0.07f, Steel);
        _m.Tube(new Vector3(0, _s.HitchHeight, Z(_s.HitchAt)), new Vector3(0, _s.HitchHeight + 0.04f, Z(_s.HitchAt)), 0.016f, Steel, 6);
        _m.RoundedBox(new Vector3(0, _s.HitchHeight + 0.055f, Z(_s.HitchAt)), new Vector3(0.052f, 0.05f, 0.052f), Steel, null, 8, 12);
        // the exhaust's end and the brake lamp over the back window
        _m.Ring(new Vector3(-0.72f, 0.5f, Z(5.72f)), Vector3.Back, 0.036f, 0.044f, 0.2f, Steel, 16);
        _m.Box(new Vector3(0, _u.Roof - 0.075f, Z(_u.CabBack - 0.005f)), new Vector3(0.36f, 0.035f, 0.03f), Trim);
        _tail.Box(new Vector3(0, _u.Roof - 0.075f, Z(_u.CabBack + 0.008f)), new Vector3(0.24f, 0.02f, 0.02f), TailLamp);
    }

    private void GFace()
    {
        var paint = _look.Paint;
        float z = Z(_u.Nose);
        _skin.Recess(_m, _grille, 0.05f, Trim, Matt);
        // three broad bars in a frame that stands on the face
        float w = 0.47f;
        for (int i = 0; i < 3; i++)
        {
            float y = _hull.YOf(0f, 0.7f + i * 0.105f);
            _m.RoundedBox(new Vector3(0, y, z - 0.005f), new Vector3(w * 2f - 0.02f, 0.05f, 0.03f), Matt, null, 6, 12);
        }
        float g0 = 0.625f, g1 = _hull.YOf(0f, 0.985f);
        foreach (float side in new[] { -1f, 1f }) Box(new Vector3(side * (w + 0.012f), (g0 + g1) * 0.5f, z + 0.006f), new Vector3(0.03f, g1 - g0, 0.024f), Matt);
        foreach (float y in new[] { g0, g1 }) Box(new Vector3(0, y, z + 0.006f), new Vector3(w * 2f + 0.054f, 0.026f, 0.024f), Matt);

        // round lamps in their rings, the indicators on the wings
        var lamp = new Vector3(0.665f, 0.845f, z);
        RealParts.Dish(_m, lamp + new Vector3(0, 0, 0.004f), Vector3.Back, 0.118f, 0.006f, Matt, _q.Lamp);
        RealParts.Dish(_m, lamp + new Vector3(0, 0, 0.012f), Vector3.Back, 0.102f, 0.004f, Chrome, _q.Lamp);
        RealParts.Dish(_head, lamp + new Vector3(0, 0, 0.019f), Vector3.Back, 0.09f, 0.02f, ClearLens, _q.Lamp, _q.Full ? 4 : 1);
        foreach (float side in new[] { -1f, 1f })
        {
            float x = side * (_u.Half - 0.12f), at = 0.3f;
            _m.RoundedBox(new Vector3(x, TopAt(Z(at)) + 0.024f, Z(at)), new Vector3(0.1f, 0.055f, 0.15f), Trim, null, 6, 12);
            _m.RoundedBox(new Vector3(x, TopAt(Z(at)) + 0.03f, Z(at) + 0.022f), new Vector3(0.088f, 0.046f, 0.13f), Amber, null, 6, 12);
        }
        _hull.Bumper(_m, true, _line.AtZ(Z(0.33f)), 0.4f, 0.6f, 0.125f, _look.Lower, 0.022f);
        if (!_q.Closed)
        {
            foreach (float side in new[] { -1f, 1f })
                _m.Ring(new Vector3(side * 0.45f, 0.43f, Z(0.0f)), Vector3.Right, 0.02f, 0.042f, 0.022f, Trim, 12);
            Along(_m, _cg, 0.3f, _u.Cowl - 0.05f, 0.42f, 0.8f, 0.9f, Trim);   // the engine between the wings
        }
        ArmyPlate(0.5f, Z(0f) + 0.006f, 1f);
        // the strip along its flank, door by door
        var strips = new List<(float, float, int)> { (_u.Cowl + 0.03f, _u.Doors[0].At0 - 0.015f, -1), (_u.Doors[^1].At1 + 0.012f, 3.67f - 0.53f, -1) };
        for (int i = 0; i < _u.Doors.Length; i++) strips.Add((_u.Doors[i].At0 + 0.015f, _u.Doors[i].At1 - 0.015f, i));
        foreach (var (a, b, door) in strips)
        {
            if (b - a < 0.05f) continue;
            for (int k = 0; k < 2; k++)
            {
                var m = door < 0 ? _m : _leaves[door * 2 + k];
                float x = _hull.Point(_line.AtZ(Z((a + b) * 0.5f)), 0.74f).X;
                m.RoundedBox(new Vector3((k == 0 ? 1f : -1f) * (x + 0.004f), 0.74f, Z((a + b) * 0.5f)), new Vector3(0.026f, 0.055f, b - a), Trim, null, 6, 12);
            }
        }
        _ = paint;
    }

    private void GRear()
    {
        if (!_q.Closed) _skin.SeamRound(_m, _gate, _look.Paint);
        // the spare wheel on the door, half hidden by its cover
        var tyre = _s.Axles[0].Tyre;
        float w = Tyre.Width(tyre), r = Tyre.Radius(tyre) * 0.97f, z = Z(_s.Length) + w * 0.5f + 0.03f;
        RealWheels.Draw(_m, new Transform3D(new Basis(Vector3.Up, Mathf.Pi * 0.5f), new Vector3(0, 1f, z)), tyre, false, RealWheelKind.OffroadSteel, _q.Closed ? _q : new RealFineness(CarDetail.Medium));
        RealParts.Dish(_m, new Vector3(0, 1f, z - w * 0.5f - 0.008f), Vector3.Forward, r * 0.8f, 0.018f, _look.Paint, _q.Tyre, _q.Full ? 3 : 1, 1);
        Box(new Vector3(0, 1f, Z(_u.CabBack) - 0.02f), new Vector3(0.24f, 0.3f, 0.06f), Trim);
        // hinges, the handle, the step
        if (!_q.Closed)
            foreach (float y in new[] { 0.62f, 1.05f })
            {
                float x = -0.7f;
                _m.Tube(new Vector3(x, y - 0.05f, Z(_u.CabBack) - 0.012f), new Vector3(x, y + 0.05f, Z(_u.CabBack) - 0.012f), 0.015f, _look.Paint, 8);
            }
        _m.RoundedBox(new Vector3(0.56f, 0.95f, Z(_u.CabBack) - 0.014f), new Vector3(0.13f, 0.04f, 0.03f), Trim, null, 6, 12);
        _m.RoundedBox(new Vector3(0, 0.475f, Z(_u.CabBack + 0.06f)), new Vector3(_u.Half * 2f - 0.3f, 0.17f, 0.16f), _look.Lower, null, 6, 14);
        ArmyPlate(0.5f, Z(_u.CabBack + 0.14f) - 0.004f, -1f);
    }

    private void Lamps()
    {
        foreach (var (p, into, colour) in new[] { (_tailLamp, _tail, TailLamp), (_reverse, _rev, White) })
        {
            _skin.Recess(_m, p, 0.018f, Trim, Trim);
            // the indicator is a band across the tail lamp
            var cover = _skin.Under(p, 0.004f);
            cover.Draw(into, (_, _) => colour);
        }
        foreach (float side in new[] { 1f, -1f })
        {
            float u = (_tailLamp.U0 + _tailLamp.U1) * 0.5f;
            var at = _hull.Point(u, _hull.YOf(u, _tailLamp.V1) - 0.05f, -0.002f);
            var way = _hull.Way(u);
            _m.RoundedBox(new Vector3(at.X * side, at.Y, at.Z), new Vector3(0.09f, 0.055f, 0.014f), Amber, new Basis(Vector3.Up, side * Mathf.Atan2(way.X, way.Z)), 6, 12);
        }
    }

    private void Plate(float y, float z, bool front)
    {
        float way = front ? 1f : -1f;
        var size = front ? new Vector3(0.3f, 0.08f, 0.008f) : new Vector3(0.5f, 0.11f, 0.008f);
        Box(new Vector3(0, y, z), size + new Vector3(0.016f, 0.016f, 0f), Trim);
        Box(new Vector3(0, y, z + way * 0.005f), size, CarMeshBuilder.SwissPlateWhite);
        if (!_q.Closed) CarMeshBuilder.SwissNumber(_m, _spec.Label, new Vector3(0, y, z + way * 0.0105f), way, size.X, size.Y, front);
        else Box(new Vector3(0, y, z + way * 0.009f), new Vector3(size.X * 0.75f, size.Y * 0.6f, 0.008f), new Color(0.6f, 0.6f, 0.58f));
    }

    private void ArmyPlate(float y, float z, float way)
    {
        if (!_q.Closed) { ArmyMeshBuilder.Plate(_m, 0f, y, z, way, ArmyMeshBuilder.PlateNumber(_spec.Kind)); return; }
        Box(new Vector3(0, y, z + way * 0.01f), new Vector3(0.3f, 0.12f, 0.02f), Trim);
        Box(new Vector3(0, y, z + way * 0.02f), new Vector3(0.24f, 0.06f, 0.012f), new Color(0.35f, 0.35f, 0.35f));
    }
}
