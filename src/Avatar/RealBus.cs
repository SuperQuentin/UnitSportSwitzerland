using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Player;
using static UnitSport.Avatar.HeavyMesh;

namespace UnitSport.Avatar;

/// <summary>What a bus's skin is cut from: one section of it, in stations (metres behind its front), all from its Cartoon builder.</summary>
internal sealed record BusShape
{
    public required float Length, Width, Height, Cg;
    /// <summary>Where the skin starts: behind an articulated half's bellows.</summary>
    public float From;
    public bool First = true, Last = true, Coach;
    public required Color Paint, Accent, Lower;
    public required (int Index, float At, float Width)[] Doors;
    public required AxleSpec[] Axles;
    public string Plate = "";
    /// <summary>The roof's box: from, how long (0 none), how high.</summary>
    public float PodFrom, PodLength = 2.6f, PodHeight = 0.14f;
    /// <summary>A shut one's panes: dark, for the vehicle paint, whose reflections light them.</summary>
    public Color Pane = new(0.05f, 0.06f, 0.07f);
}

/// <summary>
/// The buses' outsides in the realistic styles (#2967): one skin (<see cref="RealHull"/>) round each section, rounded at its corners
/// and into its roof, with everything let into it: the windscreen, the side panes in one dark band, doors that are nearly all glass,
/// lamps, the engine's grille. What is inside, and all the game measures, is <see cref="BusMeshBuilder"/>'s.
/// </summary>
internal sealed class RealBus
{
    private readonly BusShape _b;
    private readonly RealFineness _q;
    private readonly CarPlanLine _line;
    private readonly RealHull _hull;
    private readonly RealSkin _skin;
    private readonly float _hw, _floor, _belt, _winLow, _winHigh, _roof, _wsLow, _wsHigh, _doorTop, _glassTo, _sideGlass;
    private readonly Patch _screen, _mask, _lamp, _tailLamp, _reverse, _grille, _rearWindow, _passAhead, _passBehind;
    private readonly List<(Patch P, int Side)> _panes = new();
    private readonly (int Index, float At, float Width, Patch P)[] _doors;
    private readonly List<float> _panels = new();

    private const float Bottom = 0.25f, Roll = 0.17f, Frame = 0.045f, Amberband = 0.13f, Thick = 0.035f;
    /// <summary>The black the glass is printed with at its edges, glossy as the glass.</summary>
    private static readonly Color Print = new(0.03f, 0.032f, 0.036f), Matt = new(0.078f, 0.078f, 0.08f);
    private static readonly Color Lining = new(0.62f, 0.63f, 0.63f), Bellow = new(0.13f, 0.13f, 0.14f), Pole = new(0.95f, 0.78f, 0.15f);
    private static readonly Color LampGlass = new(0.86f, 0.9f, 0.93f, 0.16f), ClearLens = new(0.95f, 0.95f, 0.92f);

    private float Z(float at) => _b.Cg - at;
    private float U(float at) => _line.AtZ(Z(at));

    public RealBus(BusShape b, RealFineness q)
    {
        (_b, _q) = (b, q);
        _hw = b.Width * 0.5f;
        bool coach = b.Coach;
        _floor = coach ? 0.38f : 0.3f;
        _belt = coach ? 1.5f : 0.95f;
        _winLow = coach ? 1.6f : 1.05f;
        _winHigh = coach ? 3.3f : 2.6f;
        _roof = b.Height - 0.04f;
        _wsLow = coach ? 0.95f : 0.85f;
        _wsHigh = b.Height - 0.42f;
        _doorTop = coach ? 2.35f : q.Closed ? _winHigh : _winHigh + 0.05f;
        _glassTo = b.Last ? b.Length - (coach ? 0.35f : 1.2f) : b.Length - 0.2f;
        _sideGlass = b.First ? 0.42f : b.From + 0.2f;
        bool ends = q.Closed;
        _line = new CarPlanLine(_ => _hw, Z(b.From + (b.First ? 0.01f : 0f)), b.First ? 0.27f : 0.03f, 4.4f, Z(b.Length - (b.Last ? 0.02f : 0f)), b.Last ? 0.2f : 0.03f, 4.2f);
        var arches = b.Axles.Select(a =>
        {
            float r = Tyre.Radius(a.Tyre), w = Tyre.Width(a.Tyre);
            return new RealArch(Z(a.At), r * 0.97f, r + 0.075f, _hw - 0.1f - w * (a.Twin ? 2f : 1f) - 0.06f);
        }).ToArray();
        _doors = b.Doors.Select(d => (d.Index, d.At, d.Width, new Patch(U(d.At - d.Width * 0.5f), U(d.At + d.Width * 0.5f), _floor, _doorTop))).ToArray();
        var us = new List<float> { U(_sideGlass), U(_glassTo) };
        var vs = new List<float> { _floor, _belt, _winLow, _winHigh, _doorTop, _b.Height - Roll, _b.Height - Roll * 0.4f };
        if (!ends) vs.AddRange(new[] { 0.62f, _b.Height - Roll * 0.7f, _b.Height - Roll * 0.15f });
        // a far model's patches share their rows with the bands wherever they nearly do: every row goes round the whole bus
        var bands = new[] { _floor, 0.52f, 0.78f, _belt, _winLow, _winHigh, _b.Height - Roll };
        float Row(float v) => ends && bands.MinBy(b => Mathf.Abs(b - v)) is var near && Mathf.Abs(near - v) < 0.12f ? near : v;
        Patch At(float u0, float u1, float v0, float v1) => new(u0, u1, Row(v0), Row(v1));
        void Must(Patch p) { us.Add(p.U0); us.Add(p.U1); vs.Add(p.V0); vs.Add(p.V1); }
        if (b.First)
        {
            Must(_mask = At(0f, _line.NoseX(_hw - 0.05f), _wsLow, b.Height - Roll));
            Must(_screen = At(0f, _line.NoseX(_hw - 0.13f), _wsLow + 0.06f, _wsHigh));
            Must(_lamp = At(_line.NoseX(_hw - 0.56f), U(0.2f), 0.5f, 0.76f));
        }
        else Must(_passAhead = At(0f, _line.NoseX(0.65f), _floor, _floor + 2.1f));
        if (b.Last)
        {
            Must(_tailLamp = At(_line.TailX(_hw - 0.06f), _line.TailX(_hw - 0.24f), coach ? 1.0f : 0.95f, coach ? 1.7f : 1.65f));
            Must(_reverse = At(_tailLamp.U0, _tailLamp.U1, _tailLamp.V0 - 0.17f, _tailLamp.V0 - 0.02f));
            Must(_grille = At(_line.TailX(0.85f), _line.Length, 0.55f, coach ? 0.95f : 1.2f));
            Must(_rearWindow = At(_line.TailX(coach ? _hw - 0.14f : 0.92f), _line.Length, coach ? 2.0f : 1.6f, coach ? 3.1f : 2.45f));
            vs.Add(_tailLamp.V1 - Amberband);
        }
        else Must(_passBehind = At(_line.TailX(0.65f), _line.Length, _floor, _floor + 2.1f));
        foreach (var d in _doors)
        {
            Must(d.P);
            int n = Leafs;
            for (int i = 0; i < n; i++)
            {
                var leaf = Leaf(d.P, i, n);
                us.AddRange(new[] { leaf.U0, leaf.U1, leaf.U0 + Frame, leaf.U1 - Frame });
            }
            vs.AddRange(new[] { DoorGlass0, DoorGlass1 });
        }
        foreach (int side in new[] { 1, -1 }) Panes(side);
        foreach (var (p, _) in _panes) { us.Add(p.U0); us.Add(p.U1); }
        if (!ends)
        {
            vs.AddRange(new[] { _winLow + 0.03f, _winHigh - 0.03f });
            // the skirt's panels
            for (float at = _sideGlass + 1.2f; at < b.Length - 0.6f; at += 1.45f)
                if (!arches.Any(a => Mathf.Abs(a.Z - Z(at)) < a.R + 0.1f)) { _panels.Add(U(at)); us.Add(U(at)); }
        }
        _hull = new RealHull(_line, arches, Bottom, Bottom + 0.01f, _roof, null, Inset, us, vs, q);
        _skin = _hull.Skin;
    }

    private int Leafs => _b.Coach || _q.Closed ? 1 : 2;
    private float DoorGlass0 => _q.Closed ? _floor : _floor + (_b.Coach ? 0.55f : 0.09f);
    private float DoorGlass1 => _q.Closed ? _winHigh : _doorTop - 0.08f;

    private static Patch Leaf(Patch door, int i, int of) => door with { U0 = Mathf.Lerp(door.U0, door.U1, i / (float)of), U1 = Mathf.Lerp(door.U0, door.U1, (i + 1) / (float)of) };

    /// <summary>The panes of a side: between its doors, as long as the Cartoon ones, a thin black bar between two.</summary>
    private void Panes(int side)
    {
        var runs = new List<(float, float)>();
        float at = _sideGlass;
        if (side < 0)
            foreach (var d in _doors.OrderBy(d => d.At))
            {
                float c0 = d.At - d.Width * 0.5f - 0.05f, c1 = d.At + d.Width * 0.5f + 0.05f;
                if (c0 - at > 0.3f) runs.Add((at, Mathf.Min(c0, _glassTo)));
                at = Mathf.Max(at, c1);
            }
        if (_glassTo - at > 0.3f) runs.Add((at, _glassTo));
        const float bar = 0.05f;
        foreach (var (a, c) in runs)
        {
            int n = _q.Closed ? 1 : Mathf.Max(1, Mathf.RoundToInt((c - a) / 1.45f));
            float one = (c - a + bar) / n;
            for (int i = 0; i < n; i++) _panes.Add((new Patch(U(a + i * one), U(a + (i + 1) * one - bar), _winLow + (_q.Closed ? 0f : 0.03f), _winHigh - (_q.Closed ? 0f : 0.03f)), side));
        }
    }

    private float Inset(float u, float y)
    {
        float nose = _b.First ? Mathf.Clamp(_line[u].Out.Y, 0f, 1f) : 0f, tail = _b.Last ? Mathf.Clamp(-_line[u].Out.Y, 0f, 1f) : 0f;
        // the screen leans back a little, the skirt is drawn in under the bumper
        float inset = nose * 0.09f * Mathf.Pow(Mathf.Clamp((y - _wsLow) / (_b.Height - _wsLow), 0f, 1f), 1.6f) + tail * 0.03f * Mathf.Clamp((y - 1.2f) / 2f, 0f, 1f);
        float f = Mathf.Clamp((y - (_b.Height - Roll)) / Roll, 0f, 1f);
        inset += Roll * (1f - Mathf.Sqrt(1f - f * f));
        return inset + 0.02f * Mathf.Clamp((0.42f - y) / 0.17f, 0f, 1f);
    }

    private bool PaneAt(float u, float v, int side) => _panes.Exists(p => p.Side == side && p.P.Has(u, v));
    private bool DoorAt(float u, float v, int side) => side < 0 && Array.Exists(_doors, d => d.P.Has(u, v));
    /// <summary>The glass in a door's leaf.</summary>
    private bool DoorGlass(float u, float v)
    {
        if (v < DoorGlass0 || v > DoorGlass1) return false;
        int n = Leafs;
        foreach (var d in _doors)
            for (int i = 0; i < n; i++)
            {
                var leaf = Leaf(d.P, i, n);
                if (u > leaf.U0 + Frame && u < leaf.U1 - Frame) return true;
            }
        return false;
    }

    private bool Hole(float u, float v) => _screen.Has(u, v) || _lamp.Has(u, v) || _tailLamp.Has(u, v) || _reverse.Has(u, v) || _grille.Has(u, v) || _rearWindow.Has(u, v)
        || _passAhead.Has(u, v) || _passBehind.Has(u, v);

    private Color Skin(float u, float v)
    {
        if (!_b.First && u < _line.SideFrom || !_b.Last && u > _line.SideTo) return Bellow;
        if (v > _b.Height - Roll) return _b.Paint;
        if (_b.First && u < _mask.U1) return v > _wsLow ? Print : _b.Lower;
        bool glazed = u < U(_glassTo);
        if (v > _winHigh) return _b.First && u < U(_sideGlass) ? Print : _b.Accent;
        if (v > _winLow) return glazed ? Print : _b.Paint;
        if (_b.First && u < U(0.3f) && v < _wsLow) return _b.Lower;
        if (v > _belt) return _b.Paint;
        return _b.Coach && v > 1.12f ? _b.Paint : _b.Lower;
    }

    private Color DoorColour(float v) => _b.Coach && v < DoorGlass0 ? _b.Lower : Print;

    /// <summary>All of the section but its doors, its wheels and what is inside.</summary>
    public void Shell(MeshScratch m, MeshScratch head, MeshScratch tail, MeshScratch rev)
    {
        bool closed = _q.Closed;
        // a far model's panes are the body's own material: dark and glossy
        var pane = closed ? _b.Pane : PaneTint;
        foreach (int side in new[] { 1, -1 })
        {
            _skin.Draw(m, (u, v) =>
            {
                if (Hole(u, v)) return null;
                if (closed && DoorAt(u, v, side)) return DoorGlass(u, v) ? pane : DoorColour(v);
                if (DoorAt(u, v, side)) return null;
                return PaneAt(u, v, side) ? closed ? pane : null : Skin(u, v);
            }, side);
            if (closed)
            {
                _skin.Draw(m, (u, v) => _screen.Has(u, v) || _rearWindow.Has(u, v) ? pane : null, side);
                continue;
            }
            _skin.Glass(m, (u, v) => PaneAt(u, v, side) || _screen.Has(u, v) || _rearWindow.Has(u, v) ? pane : null, true, side);
            _skin.Draw(m, (u, v) => v < _b.Height - Roll && v > _floor && !Hole(u, v) && !DoorAt(u, v, side) && !PaneAt(u, v, side) ? Lining : null, side, lift: -0.05f, back: true);
        }
        Roof(m);
        _hull.DrawArches(m, Trim, closed ? 0f : 0.03f, 0.008f, Trim);
        _hull.Belly(m, Bottom + 0.004f, Trim);   // clear of the saloon floor's underside
        if (!closed)
        {
            foreach (var d in _doors) _skin.Walls(m, d.P, 0.08f, Trim, -1);
            foreach (float u in _panels)
                foreach (int side in new[] { 1, -1 })
                    if (!Array.Exists(_doors, d => side < 0 && u > d.P.U0 - 0.12f && u < d.P.U1 + 0.12f)) _skin.Seam(m, true, u, Bottom, _b.Coach ? _belt : _belt, _b.Lower, side);
            foreach (int side in new[] { 1, -1 })
                for (float at = _b.From + 1.9f; at < _b.Length - 0.4f; at += 2.9f)
                {
                    if (_hull.Arches.Any(a => Mathf.Abs(a.Z - Z(at)) < a.R + 0.1f) || side < 0 && Array.Exists(_doors, d => Mathf.Abs(d.At - at) < d.Width * 0.5f + 0.1f)) continue;
                    m.Box(new Vector3(side * (_hw + 0.003f), 0.72f, Z(at)), new Vector3(0.014f, 0.035f, 0.1f), Amber);
                }
        }
        if (_b.First) Face(m, head);
        else if (!closed) _skin.Walls(m, _passAhead, 0.06f, Trim);
        if (_b.Last) Back(m, tail, rev);
        else if (!closed) _skin.Walls(m, _passBehind, 0.06f, Trim);
        if (_b.From > 0f) Bellows(m);
    }

    private void Roof(MeshScratch m)
    {
        _hull.Cap(m, 0.04f, _q.Full ? 5 : 2, _b.Paint);
        if (_b.PodLength > 0f)
        {
            // the air conditioning, its sides sloped, its lid in panels
            float a = _b.PodFrom, l = _b.PodLength, h = _b.PodHeight, y = _b.Height - 0.02f;
            var foot = new[] { new Vector3(0.95f, y, Z(a)), new Vector3(0.95f, y, Z(a + l)), new Vector3(0, y, Z(a + l)), new Vector3(0, y, Z(a)) };
            Vector3 Top(Vector3 p, float back) => new(p.X > 0f ? p.X - back : 0f, y + h + 0.02f, p.Z + (p.Z > Z(a + l * 0.5f) ? -back : back) * 1.6f);
            var inside = new Vector3(0, y - 3f, Z(a + l * 0.5f));
            var ring = new[] { foot[3], foot[0], foot[1], foot[2] };
            for (int i = 0; i < 3; i++)
            {
                var (p, n) = (ring[i], ring[i + 1]);
                new CarSheet(2, 2, (r, c) => { var x = c == 0 ? p : n; return r == 0 ? x : Top(x, 0.07f); }, inside).Draw(m, (_, _) => _b.Paint);
            }
            new CarSheet(2, 2, (r, c) => Top(foot[r == 0 ? c == 0 ? 3 : 0 : c == 0 ? 2 : 1], 0.07f), inside).Draw(m, (_, _) => _b.Paint);
            if (!_q.Closed)
                foreach (float at in new[] { a + l * 0.3f, a + l * 0.7f })
                    foreach (float side in new[] { 1f, -1f })
                        RealParts.Dish(m, new Vector3(side * 0.42f, y + h + 0.036f, Z(at)), Vector3.Up, 0.26f, 0.006f, Matt, _q.Lamp, 1, 1);
        }
        if (_q.Closed) return;
        // a hatch
        if (_b.Length > 6f) m.Box(new Vector3(0, _b.Height + 0.012f, Z(_b.Length * 0.72f)), new Vector3(0.72f, 0.05f, 0.62f), Matt);
    }

    private void Face(MeshScratch m, MeshScratch head)
    {
        // the black line under the screen's glass, wipers over it
        _skin.Recess(m, _lamp, 0.07f, Matt, Matt);
        if (!_q.Closed) _skin.Under(_lamp, 0f).Draw(m, (_, _) => LampGlass, glass: true);
        float mid = (_lamp.V0 + _lamp.V1) * 0.5f;
        foreach (float f in new[] { 0.2f, 0.5f })
        {
            float u = Mathf.Lerp(_lamp.U0, _lamp.U1, f);
            var way = _hull.Way(u);
            RealParts.Dish(m, _hull.Point(u, mid, 0.05f), way, 0.09f, -0.025f, Steel, _q.Lamp, _q.Full ? 2 : 1);
            RealParts.Dish(head, _hull.Point(u, mid, 0.055f), way, 0.066f, 0.024f, ClearLens, _q.Lamp, _q.Full ? 3 : 1);
        }
        float ua = Mathf.Lerp(_lamp.U0, _lamp.U1, 0.78f);
        foreach (float side in new[] { 1f, -1f })
        {
            var p = _hull.Point(ua, mid, 0.05f);
            RealParts.Dish(m, p with { X = p.X * side }, _hull.Way(ua) * new Vector3(side, 1, 1), 0.06f, 0.012f, Amber, _q.Lamp, 1, 1);
        }
        if (_q.Closed) return;
        _skin.SeamRound(m, _lamp, _b.Lower);
        // the lower intake, the plate, the bumper's line
        float z0 = _hull.Point(0f, 0.4f).Z;
        m.Box(new Vector3(0, 0.4f, z0), new Vector3(1.5f, 0.1f, 0.016f), Matt);
        _skin.Seam(m, false, 0.62f, 0f, _lamp.U0, _b.Lower);
        var plate = _hull.Point(0f, 0.55f);
        m.Box(plate + new Vector3(0, 0, 0.004f), new Vector3(0.316f, 0.096f, 0.012f), Trim);
        m.Box(plate + new Vector3(0, 0, 0.009f), new Vector3(0.3f, 0.08f, 0.01f), CarMeshBuilder.SwissPlateWhite);
        CarMeshBuilder.SwissNumber(m, _b.Plate, plate + new Vector3(0, 0, 0.0155f), 1f, 0.3f, 0.08f, true);
        foreach (float side in new[] { 1f, -1f })
        {
            Vector3 On(float x, float y, float off) { var p = _hull.Point(_line.NoseX(Mathf.Abs(x)), y, -off); return p with { X = x }; }
            // in short pieces, or a straight one would cut through the bowed glass
            void Blade(float x0, float y0, float x1, float y1, float off, float r)
            {
                for (int k = 0; k < 5; k++)
                    m.Tube(On(side * Mathf.Lerp(x0, x1, k / 5f), _wsLow + Mathf.Lerp(y0, y1, k / 5f), off), On(side * Mathf.Lerp(x0, x1, (k + 1) / 5f), _wsLow + Mathf.Lerp(y0, y1, (k + 1) / 5f), off), r, Matt, 6);
            }
            Blade(0.55f, 0.02f, 0.18f, 0.5f, 0.038f, 0.011f);
            Blade(0.3f, 0.1f, 0.1f, 0.92f, 0.024f, 0.009f);
        }
        // the visor's edge inside, over the driver's eyes
        _skin.Seam(m, false, _wsHigh, 0f, _screen.U1, Print);
    }

    private void Back(MeshScratch m, MeshScratch tail, MeshScratch rev)
    {
        _skin.Recess(m, _tailLamp, 0.02f, Trim, Trim);
        _skin.Under(_tailLamp with { V1 = _tailLamp.V1 - Amberband }, 0.004f).Draw(tail, (_, _) => TailLamp);
        _skin.Under(_tailLamp with { V0 = _tailLamp.V1 - Amberband }, 0.004f).Draw(m, (_, _) => Amber);
        _skin.Recess(m, _reverse, 0.02f, Trim, Trim);
        _skin.Under(_reverse, 0.004f).Draw(rev, (_, _) => White);
        _skin.Recess(m, _grille, 0.05f, Matt, Matt);
        float z = _hull.Point(_line.Length, 0.8f).Z;
        if (!_q.Closed)
        {
            for (float y = _grille.V0 + 0.04f; y < _grille.V1 - 0.02f; y += 0.065f)
                m.Box(new Vector3(0, y, z + 0.022f), new Vector3(1.69f, 0.034f, 0.012f), _b.Lower, new Basis(Vector3.Right, 0.5f));
            // the engine's door, the rear window's printed edge
            _skin.SeamRound(m, _rearWindow, Print);
            _skin.Seam(m, false, _tailLamp.V1, _line.TailX(_hw - 0.24f), _line.Length, _b.Paint);
        }
        _hull.Bumper(m, false, U(_b.Length - 0.28f), 0.3f, 0.52f, 0.02f, _b.Lower, 0.018f);
        var plate = new Vector3(0, 0.41f, _hull.Point(_line.Length, 0.41f).Z - 0.022f);
        m.Box(plate, new Vector3(0.52f, 0.126f, 0.012f), Trim);
        m.Box(plate - new Vector3(0, 0, 0.004f), new Vector3(0.5f, 0.11f, 0.01f), CarMeshBuilder.SwissPlateWhite);
        if (!_q.Closed) CarMeshBuilder.SwissNumber(m, _b.Plate, plate - new Vector3(0, 0, 0.0105f), -1f, 0.5f, 0.11f, false);
    }

    /// <summary>The folds you walk through between two halves.</summary>
    private void Bellows(MeshScratch m)
    {
        int folds = _q.Closed ? 5 : 11;
        float w = _hw - 0.05f, h = _b.Height - 0.08f, round = 0.2f;
        var profile = new List<(Vector2 At, Vector2 Out)> { (new(w, _floor), new(1, 0)), (new(w, h - round), new(1, 0)) };
        int turn = _q.Full ? 4 : 2;
        for (int i = 1; i <= turn; i++)
        {
            float t = Mathf.Pi * 0.5f * i / turn;
            profile.Add((new(w - round + round * Mathf.Cos(t), h - round + round * Mathf.Sin(t)), new(Mathf.Cos(t), Mathf.Sin(t))));
        }
        profile.Add((new(0, h), new(0, 1)));
        for (int i = 0; i < folds * 2; i++)
        {
            float a0 = _b.From * i / (folds * 2f), a1 = _b.From * (i + 1) / (folds * 2f);
            float d0 = i % 2 == 0 ? 0.08f : 0f, d1 = 0.08f - d0;
            var fold = new CarSheet(2, profile.Count, (r, c) =>
            {
                var p = profile[c].At - profile[c].Out * (r == 0 ? d0 : d1);
                return new Vector3(Mathf.Max(p.X, 0f), p.Y, Z(r == 0 ? a0 : a1));
            }, new Vector3(0, 1.4f, Z(_b.From * 0.5f)));
            fold.Draw(m, (_, _) => Bellow);
            if (!_q.Closed) fold.Draw(m, (_, _) => Bellow, lift: -0.004f, back: true);
        }
        Along(m, _b.Cg, 0f, _b.From, _floor - 0.02f, _floor + 0.03f, w * 2f, Bellow);
    }

    /// <summary>The doors' leaves, hinged and opening as the Cartoon bus's.</summary>
    public List<HeavyDoorLeaf> Leaves()
    {
        var leaves = new List<HeavyDoorLeaf>();
        int n = Leafs;
        foreach (var (index, at, width, door) in _doors)
            for (int i = 0; i < n; i++)
            {
                var p = Leaf(door, i, n);
                var m = new MeshScratch { Smooth = true };
                _skin.Draw(m, (u, v) => p.Has(u, v) && !DoorGlass(u, v) ? DoorColour(v) : null, -1);
                _skin.Draw(m, (u, v) => p.Has(u, v) && !DoorGlass(u, v) ? Matt : null, -1, lift: -Thick, back: true);
                _skin.Glass(m, (u, v) => p.Has(u, v) && DoorGlass(u, v) ? PaneTint : null, true, -1, lift: -0.004f);
                _skin.Walls(m, p, Thick, Matt, -1, leaf: true);
                // the rubber where two leaves meet stands a little proud; a bar to hold inside
                float hingeAt = i == 0 ? at - width * 0.5f : at + width * 0.5f, meet = i == 0 ? hingeAt + width / n : hingeAt - width / n;
                float x = -(_hw - Thick - 0.05f), z = Z(meet + (i == 0 ? -0.1f : 0.1f));
                m.Tube(new Vector3(x, _floor + 0.75f, z), new Vector3(x, _floor + 1.6f, z), 0.014f, Pole, 6);
                foreach (float y in new[] { _floor + 0.75f, _floor + 1.6f }) m.Tube(new Vector3(x, y, z), new Vector3(-(_hw - Thick), y, z), 0.011f, Pole, 5);
                var pivot = new Vector3(-(_hw + 0.03f), 0f, Z(hingeAt));
                leaves.Add(new HeavyDoorLeaf(index, m.Build(pivot), new Vector3(-pivot.X, 0f, -pivot.Z), i == 0 ? 1.35f : -1.35f));
            }
        return leaves;
    }

    /// <summary>Where the destination's letters stand: just before the printed glass over the screen, node space.</summary>
    public Vector3 Display(float y) => new(0f, y, -_hull.Point(0f, y).Z - 0.012f);

    /// <summary>The whole section shut, its wheels in it, for the traffic: body and lamps.</summary>
    public static (MeshScratch Body, MeshScratch Lamps) Closed(BusShape b, RealFineness q)
    {
        MeshScratch m = new() { Smooth = true }, lamps = new() { Smooth = true };
        Closed(b, q, m, lamps);
        return (m, lamps);
    }

    private static void Closed(BusShape b, RealFineness q, MeshScratch m, MeshScratch lamps)
    {
        new RealBus(b, q).Shell(m, lamps, lamps, m);
        foreach (var a in b.Axles)
            foreach (float side in new[] { 1f, -1f })
            {
                float w = Tyre.Width(a.Tyre) * (a.Twin ? 2f : 1f) + (a.Twin ? 0.03f : 0f);
                RealWheels.Draw(m, new Transform3D(Basis.Identity, new Vector3(side * (b.Width * 0.5f - 0.08f - w * 0.5f), Tyre.Radius(a.Tyre) * 0.97f, b.Cg - a.At)), a.Tyre, a.Twin, RealWheelKind.Lorry, q);
            }
    }

    /// <summary>The same in one surface, for a far model the vehicle paint draws alone.</summary>
    public static ArrayMesh ClosedMesh(BusShape b, RealFineness q)
    {
        MeshScratch m = new() { Smooth = true };
        Closed(b, q, m, m);
        return m.Build();
    }
}
