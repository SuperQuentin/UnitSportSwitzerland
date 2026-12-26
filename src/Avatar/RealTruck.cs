using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Player;
using static UnitSport.Avatar.HeavyMesh;

namespace UnitSport.Avatar;

/// <summary>
/// The lorries' cabs in the realistic styles (#2967): one skin (<see cref="RealHull"/>) from the bumper to the roof, cut round the front
/// wheel, the windscreen, grille, lamps, steps and door windows let into it. Stations, floor, screens, seats, mirrors and wheels are
/// <see cref="TruckMeshBuilder"/>'s. The parts lorries and trailers share are in <see cref="RealCargo"/>.
/// </summary>
internal sealed class RealTruck
{
    private readonly HeavyLook _look;
    private readonly RealFineness _q;
    private readonly bool _tractor, _army;
    private readonly float _cg, _cabLen, _half, _top, _roll;
    private readonly CarPlanLine _line;
    private readonly RealHull _hull;
    private readonly RealSkin _skin;
    private readonly Patch _screen, _mask, _window, _door, _grille, _lamp, _intake, _step;
    private readonly string _label;

    private const float WsLow = 2.2f, WsHigh = 3.1f, Ledge = 1.08f, Bottom = 0.42f, Frame = 0.035f;
    private static readonly Color Print = new(0.03f, 0.032f, 0.036f), Matt = new(0.078f, 0.078f, 0.08f), Lining = new(0.42f, 0.43f, 0.44f);
    private static readonly Color LampGlass = new(0.86f, 0.9f, 0.93f, 0.16f), ClearLens = new(0.95f, 0.95f, 0.92f);

    private float Z(float at) => _cg - at;
    private float U(float at) => _line.AtZ(Z(at));

    public RealTruck(HeavySpec spec, SectionSpec s, float cg, float cabLen, float cabTop, RealFineness q)
    {
        (_look, _q, _cg, _cabLen, _label) = (spec.Look, q, cg, cabLen, spec.Label);
        _tractor = spec.Class == HeavyClass.Tractor;
        _army = spec.Body == TruckBody.Canvas;
        _half = (s.Width - 0.05f) * 0.5f;
        // the long-haul cab is one tall piece up to where the Cartoon one's deflector ends
        _top = _tractor ? 3.93f : cabTop;
        _roll = _tractor ? 0.24f : 0.13f;
        _line = new CarPlanLine(_ => _half, Z(0.01f), 0.32f, 3.2f, Z(cabLen), 0.07f, 4f);   // wide corners: the roof's edge rolls in by less than they turn
        var arches = s.Axles.Where(a => a.At < cabLen).Select(a =>
        {
            float r = Tyre.Radius(a.Tyre);
            return new RealArch(Z(a.At), r * 0.97f, r + 0.09f, _half - 0.08f - Tyre.Width(a.Tyre) - 0.08f);
        }).ToArray();
        _mask = new(0f, _line.NoseX(_half - 0.07f), WsLow - 0.06f, WsHigh + 0.12f);
        _screen = new(0f, _line.NoseX(_half - 0.14f), WsLow, WsHigh);
        _window = new(U(0.34f), U(1.25f), 2.15f, 3.02f);
        _door = new(U(0.24f), U(1.36f), 1.24f, 3.1f);
        _grille = new(0f, _line.NoseX(_army ? 0.72f : 0.84f), 1.26f, 1.94f);
        _lamp = new(_line.NoseX(_half - 0.48f), U(0.17f), 0.7f, 0.95f);
        _intake = new(0f, _line.NoseX(0.6f), 0.52f, 0.66f);
        float ahead = arches.Length > 0 ? _cg - (arches.Max(a => a.Z) + arches[0].R) : 0.9f;
        _step = new(U(0.27f), U(Mathf.Max(ahead - 0.1f, 0.4f)), 0.5f, 1.02f);
        var us = new List<float>();
        var vs = new List<float> { Ledge, Ledge + 0.05f, 1.5f, 1.66f, _top - _roll, _top - _roll * 0.35f };
        if (q.Full) vs.AddRange(new[] { _top - _roll * 0.7f, _top - _roll * 0.12f });
        foreach (var p in new[] { _mask, _screen, _window, _door, _grille, _lamp, _intake, _step })
        {
            us.Add(p.U0); us.Add(p.U1); vs.Add(p.V0); vs.Add(p.V1);
        }
        us.AddRange(new[] { _window.U0 - Frame, _window.U1 + Frame });
        vs.AddRange(new[] { _window.V0 - Frame, _window.V1 + Frame });
        _hull = new RealHull(_line, arches, Bottom, Bottom + 0.01f, _top, null, Inset, us, vs, q);
        _skin = _hull.Skin;
    }

    private float Inset(float u, float y)
    {
        var way = _line[u].Out;
        float nose = Mathf.Clamp(way.Y, 0f, 1f), side = Mathf.Abs(way.X), up = Mathf.Clamp((y - 1.7f) / (_top - 1.7f), 0f, 1f);
        // the bumper stands out under the face; the screen leans back, a tall roof more
        float inset = nose * (0.045f * Mathf.Clamp((y - Ledge) / 0.05f, 0f, 1f) + (_tractor ? 0.3f : 0.15f) * Mathf.Pow(up, 2.2f)) + side * 0.05f * Mathf.Pow(up, 1.6f);
        inset += nose * 0.05f * Mathf.Clamp((0.62f - y) / 0.2f, 0f, 1f);
        float f = Mathf.Clamp((y - (_top - _roll)) / _roll, 0f, 1f);
        // the back wall goes straight up
        float edge = 1f - Mathf.Clamp(-way.Y * 4f, 0f, 1f);
        return inset + _roll * edge * (1f - Mathf.Sqrt(1f - f * f));
    }

    private bool Hole(float u, float v) => _screen.Has(u, v) || _window.Has(u, v) || _grille.Has(u, v) || _lamp.Has(u, v) || _intake.Has(u, v) || _step.Has(u, v);

    private Color Skin(float u, float v)
    {
        if (v < Ledge + 0.05f) return _look.Lower;
        if (_mask.Has(u, v)) return Print;
        if (u > _window.U0 - Frame && u < _window.U1 + Frame && v > _window.V0 - Frame && v < _window.V1 + Frame) return Print;
        return !_army && v is > 1.5f and < 1.66f && u > _line.SideFrom ? _look.Accent : _look.Paint;
    }

    public void Cab(MeshScratch m, MeshScratch head)
    {
        _skin.Draw(m, (u, v) => Hole(u, v) ? null : Skin(u, v));
        _skin.Glass(m, (u, v) => _screen.Has(u, v) || _window.Has(u, v) ? PaneTint : null, true);
        _skin.Draw(m, (u, v) => v > 1.24f && v < _top - _roll && !Hole(u, v) ? Lining : null, lift: -0.05f, back: true);
        _skin.Walls(m, _window, 0.05f, Trim);
        _hull.Cap(m, 0.035f, _q.Full ? 5 : 2, _look.Paint);
        _hull.DrawArches(m, _look.Lower, 0.075f, 0.03f, Trim);
        _hull.Belly(m, 1.02f, Trim);

        // the grille: slats in a frame, brighter toward the top as the light takes them
        _skin.Recess(m, _grille, 0.07f, Matt, Matt);
        var g = _skin.U.Where(x => x <= _grille.U1 + 2e-4f).ToArray();
        int slats = _army ? 6 : 5;
        for (int i = 0; i < slats; i++)
        {
            float y = Mathf.Lerp(_grille.V0, _grille.V1, (i + 0.5f) / slats), tall = _army ? 0.03f : 0.05f;
            var colour = !_army && i == slats - 1 ? new Color(0.72f, 0.72f, 0.74f) : Matt;
            new CarSheet(4, g.Length, (r, c) => _hull.Point(g[c], r < 2 ? y + tall * 0.5f : y - tall * 0.5f, r switch { 0 => 0.06f, 1 => 0.028f, 2 => 0.012f, _ => 0.05f }), _hull.Point(0f, y, 0.6f)).Draw(m, (_, _) => colour);
        }
        _skin.SeamRound(m, _grille, _look.Paint);
        _skin.Recess(m, _intake, 0.08f, Matt, Matt);

        // the lamps in the bumper's corners
        _skin.Recess(m, _lamp, 0.075f, Matt, Matt);
        _skin.Under(_lamp, 0f).Draw(m, (_, _) => LampGlass, glass: true);
        float mid = (_lamp.V0 + _lamp.V1) * 0.5f;
        foreach (float f in new[] { 0.2f, 0.5f })
        {
            float u = Mathf.Lerp(_lamp.U0, _lamp.U1, f);
            var way = _hull.Way(u);
            RealParts.Dish(m, _hull.Point(u, mid, 0.05f), way, 0.085f, -0.025f, Steel, _q.Lamp, _q.Full ? 2 : 1);
            RealParts.Dish(head, _hull.Point(u, mid, 0.055f), way, 0.062f, 0.024f, ClearLens, _q.Lamp, _q.Full ? 3 : 1);
        }
        float ua = Mathf.Lerp(_lamp.U0, _lamp.U1, 0.8f);
        foreach (float side in new[] { 1f, -1f })
        {
            var p = _hull.Point(ua, mid, 0.045f);
            RealParts.Dish(m, p with { X = p.X * side }, _hull.Way(ua) * new Vector3(side, 1, 1), 0.055f, 0.012f, Amber, _q.Lamp, 1, 1);
        }
        _skin.SeamRound(m, _lamp, _look.Lower);

        // the steps up, a tread at each height
        _skin.Recess(m, _step, 0.2f, Trim, Trim);
        float z0 = _hull.ZOf(_step.U0) - 0.02f, z1 = _hull.ZOf(_step.U1) + 0.02f;
        foreach (float side in new[] { 1f, -1f })
            foreach (float y in new[] { 0.53f, 0.78f })
                m.Box(new Vector3(side * (_half - 0.1f), y, (z0 + z1) * 0.5f), new Vector3(0.18f, 0.03f, z0 - z1), Matt);

        // the doors: their line, a handle, the grab rail behind
        _skin.SeamRound(m, _door, _look.Paint);
        foreach (float side in new[] { 1f, -1f })
        {
            float z = Z(1.18f), x = _hull.Point(U(1.18f), 1.42f).X;
            RealParts.Round(m, new Vector3(side * (x + 0.002f), 1.4f, z), new Vector3(0.016f, 0.07f, 0.22f), Trim, _q);
            RealParts.Round(m, new Vector3(side * (x + 0.02f), 1.405f, z), new Vector3(0.02f, 0.03f, 0.19f), Matt, _q);
            float gz = Z(1.43f), gx = _hull.Point(U(1.43f), 1.8f).X + 0.045f;
            m.Tube(new Vector3(side * gx, 1.35f, gz), new Vector3(side * gx, 2.1f, gz), 0.014f, Matt, 6);
            foreach (float y in new[] { 1.35f, 2.1f }) m.Tube(new Vector3(side * gx, y, gz), new Vector3(side * (gx - 0.07f), y, gz), 0.012f, Matt, 5);
        }

        // the visor over the screen, the wipers
        var top = _skin.U.Where(x => x <= _screen.U1 + 2e-4f).ToArray();
        var visor = new CarSheet(2, top.Length, (r, c) => _hull.Point(top[c], r == 0 ? WsHigh + 0.16f : WsHigh - 0.02f, r == 0 ? -0.01f : -0.13f), new Vector3(0, 2f, Z(1f)));
        visor.Draw(m, (_, _) => Print);
        visor.Draw(m, (_, _) => Matt, lift: -0.012f, back: true);
        foreach (float x in new[] { 0.95f, 0.3f, -0.35f })
        {
            Vector3 On(float px, float y, float off) => _hull.Point(_line.NoseX(Mathf.Abs(px)), y, -off) with { X = px };
            m.Tube(On(x, WsLow - 0.03f, 0.025f), On(x - 0.34f, WsLow + 0.1f, 0.02f), 0.009f, Matt, 5);
            m.Tube(On(x - 0.08f, WsLow + 0.05f, 0.018f), On(x - 0.62f, WsLow + 0.13f, 0.018f), 0.009f, Matt, 5);
        }
        if (!_army)
        {
            var plate = _hull.Point(0f, 0.86f);
            m.Box(plate + new Vector3(0, 0, 0.003f), new Vector3(0.316f, 0.096f, 0.012f), Trim);
            m.Box(plate + new Vector3(0, 0, 0.0085f), new Vector3(0.3f, 0.08f, 0.01f), CarMeshBuilder.SwissPlateWhite);
            CarMeshBuilder.SwissNumber(m, _label, plate + new Vector3(0, 0, 0.0155f), 1f, 0.3f, 0.08f, true);
        }
        if (!_army && !_tractor) Spoiler(m);
        if (_tractor)
            // the long-haul cab's marker lamps, and the fins that close the gap to the trailer
            foreach (float side in new[] { 1f, -1f })
            {
                float y = _top - _roll - 0.12f;
                foreach (float x in new[] { 0.35f, 0.85f })
                {
                    var p = _hull.Point(_line.NoseX(x), y, -0.004f);
                    RealParts.Round(m, p with { X = x * side }, new Vector3(0.11f, 0.03f, 0.03f), Amber, _q);
                }
                m.Box(new Vector3(side * (_half - 0.06f), 2.5f, Z(_cabLen + 0.16f)), new Vector3(0.03f, 2.4f, 0.36f), _look.Paint);
            }
    }

    /// <summary>The low deflector on a distribution cab's roof, as long and high as the Cartoon one.</summary>
    private void Spoiler(MeshScratch m)
    {
        const float from = 0.85f, high = 0.3f;
        int n = _q.Full ? 10 : 5;
        float w = _half - 0.14f;
        // across: the foot, up the side, over the rounded edge, the middle
        (float X, float Y)[] profile = { (1f, 0f), (0.975f, 0.72f), (0.94f, 0.93f), (0.86f, 1f), (0f, 1f) };
        new CarSheet(n + 1, profile.Length, (r, c) =>
        {
            float t = r / (float)n, rise = 1f - Mathf.Pow(1f - t, 2.2f);
            var (x, y) = profile[c];
            return new Vector3(w * x * Mathf.Lerp(0.9f, 1f, t), _top - 0.05f + 0.06f * rise * y + (high - 0.01f) * rise * y, Z(Mathf.Lerp(from, _cabLen, t)));
        }, new Vector3(0, 0f, Z(1.6f))).Draw(m, (_, _) => _look.Paint);
        m.Box(new Vector3(0, _top + high * 0.5f - 0.03f, Z(_cabLen - 0.03f)), new Vector3(w * 1.9f, high, 0.03f), Trim);
    }
}

/// <summary>What the realistic lorries and trailers carry and stand on (#2967): mudguards, tanks, lamps, box bodies, barrels.</summary>
internal static class RealCargo
{
    private static readonly Color Alloy = new(0.72f, 0.72f, 0.74f), Matt = new(0.078f, 0.078f, 0.08f), Tape = new(0.92f, 0.9f, 0.84f);

    /// <summary>A round guard over every wheel on both sides, as wide as the tyres.</summary>
    public static void Guards(MeshScratch m, SectionSpec s, float cg, IEnumerable<AxleSpec> axles, RealFineness q)
    {
        int n = q.Full ? 14 : 7;
        foreach (var a in axles)
        {
            float r = Tyre.Radius(a.Tyre), w = Tyre.Width(a.Tyre) * (a.Twin ? 2f : 1f) + (a.Twin ? 0.03f : 0f) + 0.05f, x1 = s.Width * 0.5f - 0.02f;
            var hub = new Vector3(x1 - w * 0.5f, r * 0.97f, cg - a.At);
            Vector3 P(int i, float x, float up)
            {
                float t = Mathf.Lerp(0.12f, Mathf.Pi - 0.12f, i / (float)n);
                return new Vector3(x, hub.Y + Mathf.Sin(t) * (r + 0.075f + up), hub.Z + Mathf.Cos(t) * (r + 0.075f + up));
            }
            var guard = new CarSheet(n + 1, 4, (i, c) => c switch { 0 => P(i, x1, -0.05f), 1 => P(i, x1, 0f), 2 => P(i, x1 - w, 0f), _ => P(i, x1 - w, -0.03f) }, hub);
            guard.Draw(m, (_, _) => Matt);
            guard.Draw(m, (_, _) => Matt, lift: -0.008f, back: true);
            // the flap behind
            foreach (float side in new[] { 1f, -1f })
                m.Box(new Vector3(side * hub.X, hub.Y - 0.06f, hub.Z - r - 0.08f), new Vector3(w - 0.04f, 0.36f, 0.012f), Matt);
        }
    }

    /// <summary>A long piece of one rounded section along the vehicle, shut at both ends: a tank, a box with soft edges.</summary>
    public static void Bar(MeshScratch m, float x, float y, float wide, float tall, float round, float z0, float z1, Color colour, int turn = 3)
    {
        var ring = new List<Vector2>();
        foreach (var (sx, sy, from) in new[] { (1f, 1f, 0f), (-1f, 1f, 1f), (-1f, -1f, 2f), (1f, -1f, 3f) })
            for (int i = 0; i <= turn; i++)
            {
                float t = (from + i / (float)turn) * Mathf.Pi * 0.5f;
                ring.Add(new Vector2(x + sx * (wide * 0.5f - round) + round * Mathf.Cos(t), y + sy * (tall * 0.5f - round) + round * Mathf.Sin(t)));
            }
        ring.Add(ring[0]);
        var middle = new Vector3(x, y, (z0 + z1) * 0.5f);
        new CarSheet(2, ring.Count, (r, c) => new Vector3(ring[c].X, ring[c].Y, r == 0 ? z0 : z1), middle, whole: true).Draw(m, (_, _) => colour, 1);
        foreach (float z in new[] { z0, z1 })
            new CarSheet(2, ring.Count, (r, c) => r == 0 ? new Vector3(ring[c].X, ring[c].Y, z) : new Vector3(x, y, z), middle, whole: true).Draw(m, (_, _) => colour, 1);
    }

    /// <summary>A fuel tank: its straps, its cap.</summary>
    public static void FuelTank(MeshScratch m, float x, float y, float wide, float tall, float z0, float z1, Color metal)
    {
        Bar(m, x, y, wide, tall, 0.12f, z0, z1, metal, 4);
        float l = Mathf.Abs(z0 - z1);
        foreach (float f in new[] { 0.2f, 0.8f })
        {
            float z = Mathf.Lerp(z0, z1, f);
            Bar(m, x, y, wide + 0.02f, tall + 0.02f, 0.125f, z + 0.03f, z - 0.03f, Matt, 4);
        }
        if (l > 0.5f) RealParts.Lathe(m, new Transform3D(new Basis(Vector3.Back, Mathf.Pi * 0.5f), new Vector3(x + Mathf.Sign(x) * wide * 0.16f, y + tall * 0.5f, Mathf.Lerp(z0, z1, 0.35f))), 14, Matt, true, (0f, 0.055f), (0.035f, 0.055f), (0.035f, 0f));
    }

    /// <summary>A cylinder along the vehicle with rounded ends: an air tank, a tanker's barrel.</summary>
    public static void Barrel(MeshScratch m, Vector3 middle, float radius, float length, float dome, Color colour, int n)
    {
        float h = length * 0.5f;
        RealParts.Lathe(m, new Transform3D(new Basis(Vector3.Up, Mathf.Pi * 0.5f), middle), n, colour, true, (0f, radius), (h - dome, radius), (h - dome * 0.45f, radius * 0.9f), (h - dome * 0.12f, radius * 0.6f), (h, 0f));
    }

    /// <summary>The bar and lamps across the back: brake, indicator and reversing lamp in a housing each side, the plate between.</summary>
    public static void RearLamps(MeshScratch m, MeshScratch tail, MeshScratch rev, float hw, float rear, float y, string plate, RealFineness q)
    {
        foreach (float side in new[] { 1f, -1f })
        {
            m.Box(new Vector3(side * (hw - 0.34f), y, rear - 0.005f), new Vector3(0.56f, 0.19f, 0.06f), Matt);
            float X(float k) => side * (hw - k);
            var back = Vector3.Forward;
            float z = rear - 0.036f;
            RealParts.Dish(m, new Vector3(X(0.14f), y, z), back, 0.065f, 0.012f, Amber, q.Lamp, 1, 1);
            foreach (float k in new[] { 0.28f, 0.42f }) RealParts.Dish(tail, new Vector3(X(k), y, z), back, 0.065f, 0.012f, TailLamp, q.Lamp, 1, 1);
            RealParts.Dish(rev, new Vector3(X(0.55f), y, z), back, 0.05f, 0.01f, White, q.Lamp, 1, 1);
        }
        if (plate.Length == 0) return;
        m.Box(new Vector3(0, y, rear - 0.005f), new Vector3(0.53f, 0.14f, 0.03f), Matt);
        m.Box(new Vector3(0, y, rear - 0.025f), new Vector3(0.5f, 0.11f, 0.012f), CarMeshBuilder.SwissPlateWhite);
        CarMeshBuilder.SwissNumber(m, plate, new Vector3(0, y, rear - 0.0335f), -1f, 0.5f, 0.11f, false);
    }

    /// <summary>Two rails and their posts down each side between the axles.</summary>
    public static void SideGuards(MeshScratch m, float cg, float a0, float a1, float y0, float y1, float width)
    {
        if (a1 - a0 < 0.3f) return;
        foreach (float side in new[] { 1f, -1f })
        {
            float x = side * width * 0.5f;
            foreach (float y in new[] { y0, y1 }) Bar(m, x, y, 0.03f, 0.11f, 0.012f, cg - a0, cg - a1, Alloy, 2);
            int n = Mathf.Max(1, Mathf.RoundToInt((a1 - a0) / 1.6f));
            for (int i = 0; i <= n; i++)
            {
                float at = Mathf.Lerp(a0 + 0.12f, a1 - 0.12f, i / (float)n);
                m.Box(new Vector3(x - side * 0.035f, (y0 + y1) * 0.5f + 0.1f, cg - at), new Vector3(0.03f, y1 - y0 + 0.35f, 0.06f), Matt);
            }
        }
    }

    /// <summary>
    /// A box body, or (<paramref name="curtain"/>) a curtainsider: walls between aluminium posts and rails, the bands of its operator, the
    /// reflecting tape, two doors at the back on hinges with their locking rods.
    /// </summary>
    public static void BoxBody(MeshScratch m, float cg, float from, float to, float floor, float top, float width, Color paint, Color accent, Color rail, bool curtain, RealFineness q)
    {
        float hw = width * 0.5f, z0 = cg - from, z1 = cg - to, band = curtain ? 0.14f : 0.32f;
        const float wall = 0.012f;   // how far the frame stands out of the walls
        var middle = new Vector3(0, (floor + top) * 0.5f, (z0 + z1) * 0.5f);
        Along(m, cg, from + 0.01f, to - 0.01f, floor + 0.01f, top - 0.01f, width - 0.06f, paint);
        // the sides: a curtain hangs in shallow folds between its straps
        int n = Mathf.Max(2, Mathf.RoundToInt((to - from) / (curtain ? q.Full ? 0.11f : 0.33f : 1.25f)));
        new CarSheet(2, n + 1, (r, c) =>
        {
            float z = Mathf.Lerp(z0 - 0.06f, z1 + 0.06f, c / (float)n);
            float fold = curtain ? 0.007f * Mathf.Sin((z0 - z) * 9.5f) + 0.004f * Mathf.Sin((z0 - z) * 23f) : 0f;
            return new Vector3(hw - wall + fold, r == 0 ? floor + band : top - 0.12f, z);
        }, middle).Draw(m, (_, _) => paint);
        foreach (float side in new[] { 1f, -1f })
        {
            float x = side * (hw - 0.02f);
            // top and bottom rails, corner posts
            Bar(m, x, top - 0.06f, 0.05f, 0.12f, 0.02f, z0, z1, curtain ? accent : Alloy, 2);
            m.Box(new Vector3(x, floor + band * 0.5f, (z0 + z1) * 0.5f), new Vector3(0.05f, band, z0 - z1 - 0.1f), curtain ? rail : accent);
            foreach (float z in new[] { z0 - 0.035f, z1 + 0.035f }) Bar(m, x, middle.Y, 0.052f, top - floor, 0.018f, z + 0.035f, z - 0.035f, Alloy, 2);
            for (float at = from + 0.35f; at + 0.5f < to; at += 0.75f) m.Box(new Vector3(side * (hw + 0.012f), floor + 0.05f, cg - at - 0.25f), new Vector3(0.006f, 0.05f, 0.5f), Tape);
            if (curtain)
                for (float at = from + 0.6f; at < to - 0.3f; at += 0.65f)
                {
                    m.Box(new Vector3(side * (hw + 0.004f), middle.Y, cg - at), new Vector3(0.012f, top - floor - 0.2f, 0.045f), paint.Darkened(0.25f));
                    m.Box(new Vector3(side * (hw + 0.012f), floor + 0.2f, cg - at), new Vector3(0.02f, 0.11f, 0.06f), Alloy);
                }
            else
            {
                m.Box(new Vector3(side * (hw - 0.004f), top - 0.17f, (z0 + z1) * 0.5f), new Vector3(0.012f, 0.1f, z0 - z1 - 0.12f), accent);
                for (float at = from + 1.25f; at < to - 0.4f; at += 1.25f) m.Box(new Vector3(side * (hw - 0.0085f), middle.Y, cg - at), new Vector3(0.01f, top - floor - 0.5f, 0.03f), paint.Darkened(0.08f));
            }
        }
        // the front wall's posts and the roof's edge
        foreach (float z in new[] { z0 - 0.02f, z1 + 0.02f }) m.Box(new Vector3(0, top - 0.05f, z), new Vector3(width - 0.1f, 0.1f, 0.045f), Alloy);
        // the doors
        float back = z1 + 0.012f;
        m.Box(new Vector3(0, middle.Y - 0.03f, back), new Vector3(width - 0.12f, top - floor - 0.14f, 0.02f), paint);
        m.Box(new Vector3(0, middle.Y - 0.03f, back - 0.015f), new Vector3(0.022f, top - floor - 0.16f, 0.012f), Matt);
        foreach (float side in new[] { 1f, -1f })
        {
            foreach (float x in new[] { 0.3f, 0.75f })
            {
                m.Tube(new Vector3(side * x, floor + 0.06f, back - 0.035f), new Vector3(side * x, top - 0.12f, back - 0.035f), 0.014f, Alloy, 8);
                foreach (float f in new[] { 0.04f, 0.5f, 0.95f }) m.Box(new Vector3(side * x, Mathf.Lerp(floor, top, f), back - 0.022f), new Vector3(0.07f, 0.06f, 0.024f), Alloy);
                m.Box(new Vector3(side * (x - 0.13f), floor + 0.62f, back - 0.045f), new Vector3(0.3f, 0.035f, 0.016f), Alloy);
            }
            foreach (float f in new[] { 0.1f, 0.37f, 0.64f, 0.9f }) m.Box(new Vector3(side * (hw - 0.09f), Mathf.Lerp(floor, top, f), back - 0.014f), new Vector3(0.16f, 0.06f, 0.016f), Alloy);
        }
    }

    /// <summary>The fifth wheel: the plate with its slot open to the back, its ramps, the stand under it.</summary>
    public static void FifthWheel(MeshScratch m, float cg, float at, float height, RealFineness q)
    {
        int n = q.Full ? 24 : 12;
        float z = cg - at;
        const float r = 0.47f;
        // a disc cut by a slot that opens at the back, over a skirt
        var rim = new List<Vector2> { new(0.05f, 0.02f) };
        for (int i = 0; i <= n; i++)
        {
            float t = Mathf.Lerp(Mathf.Pi * 0.5f, -Mathf.Pi * 0.5f + 0.22f, i / (float)n);
            rim.Add(new Vector2(Mathf.Cos(t) * r, Mathf.Sin(t) * r));
        }
        float y = height - 0.02f;
        foreach (float side in new[] { 1f, -1f })
        {
            new CarSheet(2, rim.Count, (k, c) => new Vector3(side * (k == 0 ? rim[c].X : 0.055f), y - (k == 0 && rim[c].Y < -0.3f ? 0.05f : 0f), z + (k == 0 ? rim[c].Y : Mathf.Min(rim[c].Y, 0.07f))), new Vector3(0, y - 9f, z), whole: true).Draw(m, (_, _) => Steel, 1);
            new CarSheet(2, rim.Count, (k, c) => new Vector3(side * rim[c].X, y - (k == 0 ? 0f : 0.09f) - (k == 0 && rim[c].Y < -0.3f ? 0.05f : 0f), z + rim[c].Y), new Vector3(0, y, z), whole: true).Draw(m, (_, _) => Steel, 1);
            m.Box(new Vector3(side * 0.42f, y - 0.11f, z), new Vector3(0.12f, 0.12f, 0.34f), Matt);
            Bar(m, side * 0.45f, y - 0.06f - 0.08f, 0.2f, 0.1f, 0.02f, z + 0.42f, z - 0.42f, Matt, 2);
        }
        m.Box(new Vector3(0, y - 0.08f, z + 0.05f), new Vector3(0.24f, 0.05f, 0.2f), Matt);
    }

    /// <summary>A mixer's drum about its axis (Z), its welded spiral as two raised ribbons that show it turning.</summary>
    public static void Drum(MeshScratch m, (float Z, float R)[] profile, Color steel, Color stripe, RealFineness q)
    {
        float At(float z)
        {
            for (int i = 0; i + 1 < profile.Length; i++)
                if (z <= profile[i].Z && z >= profile[i + 1].Z)
                {
                    float t = (profile[i].Z - z) / (profile[i].Z - profile[i + 1].Z);
                    return Mathf.Lerp(profile[i].R, profile[i + 1].R, t);
                }
            return profile[^1].R;
        }
        // the corners between its cones rounded a little
        float R(float z) => (At(z - 0.16f) + At(z) * 2f + At(z + 0.16f)) * 0.25f;
        int n = q.Full ? 56 : 28, rows = q.Full ? 28 : 14;
        float z0 = profile[0].Z - 0.16f, z1 = profile[^1].Z;
        var inside = new Vector3(0, 0, (z0 + z1) * 0.5f);
        Vector3 On(float z, float a, float up) => new(Mathf.Cos(a) * (R(z) + up), Mathf.Sin(a) * (R(z) + up), z);
        new CarSheet(rows + 1, n + 1, (r, c) => On(Mathf.Lerp(z0, z1, r / (float)rows), Mathf.Tau * c / n, 0f), inside, whole: true).Draw(m, (_, _) => steel, 1);
        // the front's cap, the dark mouth
        new CarSheet(2, n + 1, (r, c) => r == 0 ? On(z0, Mathf.Tau * c / n, 0f) : new Vector3(0, 0, z0 + 0.1f), inside, whole: true).Draw(m, (_, _) => steel, 1);
        new CarSheet(2, n + 1, (r, c) => r == 0 ? On(z1, Mathf.Tau * c / n, 0f) : new Vector3(0, 0, z1 + 0.3f), new Vector3(0, 0, 9f), whole: true).Draw(m, (_, _) => Matt, 1);
        int steps = q.Full ? 72 : 36;
        foreach (float start in new[] { 0f, Mathf.Pi })
        {
            Vector3 Edge(int c, float across, float up)
            {
                float t = c / (float)steps, z = Mathf.Lerp(z0 - 0.15f, z1 + 0.3f, t);
                return On(z + across, start + t * Mathf.Tau * 1.6f, up);
            }
            (float Across, float Up)[] ribbon = { (0.075f, -0.004f), (0.06f, 0.016f), (-0.06f, 0.016f), (-0.075f, -0.004f) };
            for (int c = 0; c < steps; c += 12)
            {
                // in pieces: each knows which way is out
                int from = c;
                var middle = new Vector3(0, 0, Mathf.Lerp(z0, z1, (from + 6f) / steps));
                new CarSheet(4, 13, (r, k) => Edge(from + k, ribbon[r].Across, ribbon[r].Up), middle, whole: true).Draw(m, (_, _) => stripe, 1);
            }
        }
    }
}
