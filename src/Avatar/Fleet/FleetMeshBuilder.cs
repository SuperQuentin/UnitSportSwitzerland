using System.Collections.Concurrent;
using Godot;
using UnitSport.Airports.Fleet;

namespace UnitSport.Avatar.Fleet;

/// <summary>
/// Every airliner of the airports (#2637) from one builder: an <see cref="AircraftType"/>'s numbers and an <see cref="AirlineScheme"/>'s
/// colours. Made from the A320's model (<see cref="A320MeshBuilder"/>), with the same nodes, so that <see cref="AirlinerRig"/> moves its
/// flaps, gear, fans, doors and lamps. The meshes of a type in one airline's colours are built once and shared; there is one material
/// for all of them, the figures', and one for the glass.
/// </summary>
public sealed partial class FleetMeshBuilder
{
    private static readonly Color WingTop = new(0.80f, 0.82f, 0.85f);
    private static readonly Color WingUnder = new(0.62f, 0.64f, 0.68f);
    private static readonly Color Surface = new(0.74f, 0.76f, 0.80f);
    private static readonly Color Edge = new(0.50f, 0.52f, 0.56f);
    private static readonly Color Dark = new(0.10f, 0.11f, 0.13f);
    private static readonly Color Grey = new(0.46f, 0.48f, 0.52f);
    private static readonly Color Hull = new(0.66f, 0.68f, 0.72f);
    private static readonly Color Metal = new(0.78f, 0.80f, 0.83f);
    private static readonly Color Glass = new(0.13f, 0.16f, 0.21f);
    private static readonly Color Outline = new(0.52f, 0.54f, 0.58f);
    private static readonly Color[] WingEdges = [WingTop, WingTop, WingTop, WingTop, Edge, WingUnder, WingUnder, WingUnder, WingUnder];
    private static readonly Color[] StabEdges = [WingTop, WingTop, Edge, WingUnder, WingUnder];

    private readonly FleetShape _k;
    private readonly AircraftType _t;
    private readonly AirlineScheme _s;
    private readonly Color _body, _belly, _tip, _engine;
    private readonly Color[] _fin;

    private FleetMeshBuilder(AircraftType t, AirlineScheme s)
    {
        (_k, _t, _s) = (FleetShape.Of(t), t, s);
        (_body, _belly, _tip, _engine) = (Rgb(s.Body), Rgb(s.Belly), Rgb(s.Tip), Rgb(s.Engine));
        _fin = Array.ConvertAll(s.Fin, Rgb);
    }

    private static Color Rgb(uint c) => new((c >> 16 & 255) / 255f, (c >> 8 & 255) / 255f, (c & 255) / 255f);
    private static Vector3 Flip(Vector3 v) => AircraftMeshBuilder.Flip(v);

    private static Color[] Rep(Color c, int n)
    {
        var a = new Color[n];
        Array.Fill(a, c);
        return a;
    }

    // ---- built once, shared ----------------------------------------------------------------------------

    /// <summary>One node of the model: where it hangs, its mesh, its lamp's colour when it is one.</summary>
    private readonly record struct Piece(string Name, Transform3D At, ArrayMesh Mesh, bool Glazed);

    private static readonly ConcurrentDictionary<(string, string), Piece[]> Models = new();
    private static StandardMaterial3D? _glass;

    /// <summary>What every model shares, before several threads want the first (<see cref="FleetModels"/>).</summary>
    public static void Prepare()
    {
        if (_glass != null) return;
        HumanMeshBuilder.FigureMaterial();
        TitleFont();
        LampPaint();
        _glass = CarRig.GlassMaterial();
    }

    /// <summary>Lets go of a type's meshes in an airline's colours: made again if it comes back.</summary>
    public static void Forget(AircraftType type, AirlineScheme scheme)
    {
        Models.TryRemove((type.Code, scheme.Code), out _);
        FarModels.TryRemove((type.Code, scheme.Code), out _);
    }

    /// <summary>What these models' meshes take in the renderer, bytes.</summary>
    public static long Bytes(IEnumerable<(string Type, string Scheme)> models)
    {
        long bytes = 0;
        foreach (var (type, scheme) in models)
            if (Models.TryGetValue((type, scheme), out var pieces))
                foreach (var p in pieces)
                    for (int i = 0; i < p.Mesh.GetSurfaceCount(); i++)
                    {
                        int points = p.Mesh.SurfaceGetArrayLen(i);
                        var format = (RenderingServer.ArrayFormat)(long)p.Mesh.SurfaceGetFormat(i);
                        bytes += points * (long)(RenderingServer.MeshSurfaceGetFormatVertexStride(format, points) + RenderingServer.MeshSurfaceGetFormatNormalTangentStride(format, points)
                            + RenderingServer.MeshSurfaceGetFormatAttributeStride(format, points)) + p.Mesh.SurfaceGetArrayIndexLen(i) * (points > 65535 ? 4L : 2L);
                    }
        return bytes;
    }

    /// <summary>The whole aircraft, node space (−Z forward, +X right, the ground between its main wheels), ready to add to a scene.</summary>
    public static Node3D Build(AircraftType type, AirlineScheme scheme)
    {
        var pieces = Models.GetOrAdd((type.Code, scheme.Code), static (_, of) => [.. new FleetMeshBuilder(of.type, of.scheme).Pieces()], (type, scheme));
        var root = new Node3D { Name = type.Code };
        foreach (var p in pieces)
        {
            var mesh = new MeshInstance3D { Name = p.Name + "Mesh", Mesh = p.Mesh };
            MeshScratch.Paint(mesh, HumanMeshBuilder.VehicleMaterial(), _glass ??= CarRig.GlassMaterial());
            var node = new Node3D { Name = p.Name, Transform = p.At };
            node.AddChild(mesh);
            root.AddChild(node);
        }
        AddLights(root, FleetShape.Of(type));
        return root;
    }

    private IEnumerable<Piece> Pieces()
    {
        var b = new MeshScratch();
        Fuselage(b);
        if (_t.Walkable) Cabin(b);
        Wings(b);
        Engines(b);
        Tail(b);
        Underside(b);
        yield return new("Body", Transform3D.Identity, b.Build(), true);
        if (Titles() is { } titles) yield return new("Titles", Transform3D.Identity, titles, false);

        float rootX = _k.RootX, kink = _k.KinkX, tip = _k.TipX;
        foreach (int sg in new[] { 1, -1 })
        {
            string s = sg > 0 ? "L" : "R";
            yield return Flap($"FlapIn{s}", sg, rootX + 0.1f, kink - 0.1f);
            yield return Flap($"FlapOut{s}", sg, kink + 0.1f, FlapEnd);
            yield return Flap($"Aileron{s}", sg, AileronFrom, AileronTo);
            yield return Spoilers($"Spoiler{s}", sg);
            yield return Elevator($"Elevator{s}", sg);
            yield return MainGear($"GearMain{s}", sg);
        }
        for (int i = 0; i < _t.Engines.Length; i++)
            foreach (int sg in new[] { 1, -1 }) yield return Fan($"Fan{i * 2 + (sg > 0 ? 0 : 1)}", _t.Engines[i], sg);
        yield return Rudder();
        yield return NoseGear();
        if (_t.BellyWheels > 0) yield return BellyGear();
        if (_t.Walkable)
            for (int i = 0; i < _t.Doors.Length; i++) yield return DoorLeaf(i);
        else if (_t.OwnStairs) yield return DoorStairs();
    }

    private static Piece Of(string name, AircraftPart part, Vector3 pivot, Basis basis) => new(name, new Transform3D(basis, Flip(pivot)), part.S.Build(), true);

    // ---- the fuselage -----------------------------------------------------------------------------------

    private enum Fill : byte { Open, Dark, Door }
    private readonly record struct Hole(float From, float To, Fill Fill);

    /// <summary>What of a row the fin's colour takes: behind this station (the fin's leading edge drawn on down over the fuselage).</summary>
    private float RearFrom(int row) => _s.Rear ? _k.FinFront((_k.Levels[row] + _k.Levels[row + 1]) / 2) : float.NegativeInfinity;

    private Color RowColour(int row) => _k.H[row] + _k.H[row + 1] < -1.2f ? _belly : row == _k.LineRow && _s.Line is { } line ? Rgb(line) : _body;

    private void Fuselage(MeshScratch m)
    {
        foreach (int sg in new[] { 1, -1 })
            for (int row = 0; row < _k.Levels.Length - 1; row++)
            {
                var colour = RowColour(row);
                float z = _k.HullEnd;
                foreach (var h in Holes(sg, row))
                {
                    Slab(m, sg, row, z, h.From, colour);
                    if (h.Fill == Fill.Dark) Slab(m, sg, row, h.From, h.To, Glass, plain: true);
                    else if (h.Fill == Fill.Open) Pane(m, sg, row, h.From, h.To);
                    z = h.To;
                }
                Slab(m, sg, row, z, _k.NoseZ, colour);
            }
        for (int i = 0; i < _t.Doors.Length; i++) DoorFrame(m, i);
        // the exhaust of the small engine in the tail cone
        var (a, cy, _) = _k.Section(_k.HullEnd);
        m.Tube(new Vector3(0, cy, _k.HullEnd + 0.2f), new Vector3(0, cy, _k.HullEnd - 0.12f), a * 0.7f, a * 0.6f, Dark, 8);
    }

    private List<Hole> Holes(int sg, int row)
    {
        var holes = new List<Hole>();
        float half = _t.DoorWidth / 2;
        if (row >= _k.DoorFrom && row <= _k.DoorTo)
            for (int i = 0; i < (_t.Walkable ? _t.Doors.Length : _t.OwnStairs ? 1 : 0); i++)
                if (_k.Door(i) is var (z, side) && side == sg) holes.Add(new(z - half, z + half, Fill.Door));
        if (row == _k.WindowRow || row == _k.UpperRow)
        {
            var (w, _) = _t.Window;
            float from = _t.Windows.From, to = _t.Windows.To;
            if (row == _k.UpperRow) (from, to) = (from + 1.5f, to - 3f);
            for (float d = from; d <= to; d += _t.WindowPitch)
            {
                float z = _k.Z(d);
                bool free = true;
                if (row == _k.WindowRow)
                    foreach (var door in _t.Doors) free &= Mathf.Abs(d - door.FromNose) > half + w / 2 + 0.12f;
                if (free) holes.Add(new(z - w / 2, z + w / 2, _t.Walkable ? Fill.Open : Fill.Dark));
            }
        }
        // the flight deck's glass, at the A320's shares of the nose: two side windows and the windscreen, between dark pillars of skin
        float nose = _k.NoseZ - _k.BarrelFront;
        foreach (var (f, t) in Glazing)
            if (InSight(row, _k.BarrelFront + nose * (f + t) / 2)) holes.Add(new(_k.BarrelFront + nose * f, _k.BarrelFront + nose * t, Fill.Dark));
        holes.Sort((x, y) => x.From.CompareTo(y.From));
        return holes;
    }

    private static readonly (float From, float To)[] Glazing = [(0.60f, 0.735f), (0.76f, 0.85f), (0.87f, 0.965f)];

    private bool InSight(int row, float z)
    {
        float low = _k.CentreY + _k.Lift(z) + 0.13f * _k.HalfH, high = low + 0.32f * _k.HalfH;
        return _k.Out(z, _k.H[row + 1], 1).Y > low && _k.Out(z, _k.H[row], 1).Y < high;
    }

    private void Slab(MeshScratch m, int sg, int row, float z0, float z1, Color c, bool plain = false)
    {
        if (z1 - z0 < 0.02f) return;
        float rear = plain ? float.NegativeInfinity : RearFrom(row);
        // cut along the fin's own line, where nothing else cuts the row
        float low = _s.Rear && !plain ? _k.FinFront(_k.Levels[row]) : rear, high = _s.Rear && !plain ? _k.FinFront(_k.Levels[row + 1]) : rear;
        if (high > z0 + 0.02f && low < z1 - 0.02f)
        {
            var inside = _t.Walkable ? InnerColour(row, low) : Dark;
            if (_t.Walkable && z1 > CabinFront + 0.02f && high < CabinFront)
            {
                Slab(m, sg, row, CabinFront, z1, c, true);
                z1 = CabinFront;
            }
            var behind = _k.Between(z0, high).ConvertAll(z => Ring(z, z));
            behind.Add(Ring(low, high));
            m.Loft(behind, [_fin[0], _fin[0], inside, _fin[0]], _fin[0]);
            var ahead = _k.Between(low, z1).ConvertAll(z => Ring(z, z));
            ahead[0] = Ring(low, high);
            m.Loft(ahead, [c, c, inside, c], c);
            return;
        }
        Vector3[] Ring(float a, float b) => [_k.Out(a, _k.H[row], sg), _k.Out(b, _k.H[row + 1], sg), _k.In(b, _k.H[row + 1], sg), _k.In(a, _k.H[row], sg)];
        if (rear > z0 + 0.02f && rear < z1 - 0.02f)
        {
            Slab(m, sg, row, z0, rear, _fin[0], true);
            Slab(m, sg, row, rear, z1, c, true);
            return;
        }
        if (rear >= z1 - 0.02f) c = _fin[0];
        if (_t.Walkable && z0 < CabinFront - 0.02f && z1 > CabinFront + 0.02f)
        {
            Slab(m, sg, row, z0, CabinFront, c, true);
            Slab(m, sg, row, CabinFront, z1, c, true);
            return;
        }
        var zs = _k.Between(z0, z1);
        var rings = new Vector3[zs.Count][];
        for (int i = 0; i < zs.Count; i++) rings[i] = Ring(zs[i], zs[i]);
        // glass shows the skin's colour where it is cut: at the nose the cut lies nearly flush
        var side = c == Glass ? RowColour(row) : c;
        m.Loft(rings, [c, side, _t.Walkable ? InnerColour(row, (z0 + z1) / 2) : Dark, side], side);
    }

    private void Pane(MeshScratch m, int sg, int row, float z0, float z1)
    {
        Vector3 Mid(float z, float h) => (_k.Out(z, h, sg) + _k.In(z, h, sg)) * 0.5f;
        m.Pane([Mid(z0, _k.H[row]), Mid(z0, _k.H[row + 1]), Mid(z1, _k.H[row + 1]), Mid(z1, _k.H[row])], WindowGlass);
    }

    private static readonly Color WindowGlass = new(0.35f, 0.42f, 0.5f, 0.35f);

    /// <summary>The door's joint in the skin: a thin line round it, and its little window when it is shut for good.</summary>
    private void DoorFrame(MeshScratch m, int i)
    {
        var (z, sg) = _k.Door(i);
        float half = _t.DoorWidth / 2;
        const float wide = 0.045f, proud = 0.014f;
        // a flat strip a finger's breadth out of the skin
        Vector3[] Across(Vector3 a, Vector3 b)
        {
            var middle = (a + b) * 0.5f;
            var o = new Vector3(middle.X, middle.Y - _k.Section(middle.Z).Item2, 0f).Normalized();
            return [a + o * proud, b + o * proud, b - o * 0.03f, a - o * 0.03f];
        }
        foreach (float at in new[] { z - half, z + half - wide })
        {
            var up = new List<Vector3[]>();
            for (int level = _k.DoorFrom; level <= _k.DoorTo + 1; level++) up.Add(Across(_k.Out(at, _k.H[level], sg), _k.Out(at + wide, _k.H[level], sg)));
            m.Loft(up, Rep(Outline, 4), Outline);
        }
        foreach (var (level, next) in new[] { (_k.DoorFrom, _k.DoorFrom + 1), (_k.DoorTo + 1, _k.DoorTo) })
            m.Loft(_k.Between(z - half, z + half).ConvertAll(at =>
            {
                Vector3 a = _k.Out(at, _k.H[level], sg), b = _k.Out(at, _k.H[next], sg);
                return Across(a, a + (b - a).Normalized() * wide);
            }), Rep(Outline, 4), Outline);
        if (!_t.Walkable && !(_t.OwnStairs && i == 0)) DoorWindow(p => p, m, z, sg);
    }

    /// <summary>How far the door with the stairs in it folds down, rad: its foot by the ground, no steeper than one climbs.</summary>
    public static float StairsAngle(AircraftType t) => Mathf.Pi / 2 + Mathf.Min(Mathf.Asin(Mathf.Min((t.Sill - 0.12f) / t.DoorHeight, 1f)), 0.9f);

    /// <summary>The first door of a low aircraft: hinged at the sill, steps and rails on its inside, which are in the cabin while it is shut.</summary>
    private Piece DoorStairs()
    {
        var (z, sg) = _k.Door(0);
        float half = _t.DoorWidth / 2, z0 = z - half, z1 = z + half, turn = StairsAngle(_t);
        int from = _k.DoorFrom, n = _k.DoorTo - from + 2;
        var pivot = _k.Out(z, _k.H[from], sg);
        var part = new AircraftPart(pivot, Basis.Identity);
        Vector3[] Ring(float at)
        {
            var r = new Vector3[n * 2];
            for (int j = 0; j < n; j++) (r[j], r[n * 2 - 1 - j]) = (_k.Out(at, _k.H[from + j], sg), _k.In(at, _k.H[from + j], sg));
            // clear of the sill it turns on
            r[0].Y += 0.012f;
            r[^1].Y += 0.012f;
            return r;
        }
        var edges = new Color[n * 2];
        for (int j = 0; j < edges.Length; j++) edges[j] = j < n ? RowColour(Mathf.Min(from + j, _k.DoorTo)) : Grey;
        part.Loft([Ring(z0), Ring(z1)], edges, _body, band: true);
        DoorWindow(part.P, part.S, z, sg);
        // along the leaf, and into the cabin from it, as it stands shut
        Vector3 top = _k.In(z, _k.H[from + n - 1], sg), foot = _k.In(z, _k.H[from], sg), up = (top - foot).Normalized(), into = new(-sg * up.Y, sg * up.X, 0f);
        float length = (top - foot).Length();
        // a tread is level once the door is down
        var level = new Basis(Vector3.Back, sg * turn);
        for (float s = 0.3f; s < length - 0.1f; s += 0.29f) part.Box(foot + up * s + into * 0.1f, new Vector3(0.24f, 0.035f, _t.DoorWidth - 0.16f), Metal, level);
        foreach (float side in new[] { z0 + 0.06f, z1 - 0.06f })
        {
            Vector3 At(float s, float o) => (foot + up * s + into * o) with { Z = side };
            part.Tube(At(0.25f, 0.75f), At(length - 0.15f, 0.75f), 0.018f, 0.018f, Metal, 5);
            foreach (float s in new[] { 0.3f, length - 0.2f }) part.Tube(At(s, 0f), At(s, 0.75f), 0.015f, 0.015f, Metal, 5);
        }
        return Of("Door0", part, pivot, Basis.Identity);
    }

    /// <summary>A small dark slab in the window row, standing 15 mm out of the skin.</summary>
    private void DoorWindow(Func<Vector3, Vector3> at, MeshScratch m, float z, int sg)
    {
        int row = _k.WindowRow;
        float w = 0.11f;
        Vector3 P(float zz, float t, float o)
        {
            var p = _k.Out(zz, _k.H[row], sg).Lerp(_k.Out(zz, _k.H[row + 1], sg), t);
            p.X += sg * o;
            return at(p);
        }
        Vector3[] Ring(float zz) => [P(zz, 0.15f, 0.015f), P(zz, 0.9f, 0.015f), P(zz, 0.9f, -0.03f), P(zz, 0.15f, -0.03f)];
        m.Loft([Ring(z - w), Ring(z + w)], Rep(Glass, 4), Glass);
    }

    // ---- wings --------------------------------------------------------------------------------------------

    private float FlapEnd => _k.TipX * 0.745f;
    private float AileronFrom => _k.TipX * 0.757f;
    private float AileronTo => _k.TipX * 0.956f;

    private Vector3[] WingRing(int sg, float x, float fte) =>
    [
        _k.Wing(sg, x, 0f, 0), _k.Wing(sg, x, 0.12f, 1), _k.Wing(sg, x, 0.35f, 1), _k.Wing(sg, x, 0.85f * fte, 1), _k.Wing(sg, x, fte, 1),
        _k.Wing(sg, x, fte, -1), _k.Wing(sg, x, 0.85f * fte, -1), _k.Wing(sg, x, 0.35f, -1), _k.Wing(sg, x, 0.12f, -1),
    ];

    private void Wings(MeshScratch m)
    {
        float rootX = _k.RootX, kink = _k.KinkX, tip = _k.TipX;
        (float From, float To, float Fte)[] segments =
        [
            (0f, rootX + 0.1f, 1f), (rootX + 0.1f, kink - 0.1f, 0.72f), (kink - 0.1f, kink, 1f), (kink, kink + 0.1f, 1f),
            (kink + 0.1f, FlapEnd, 0.72f), (FlapEnd, AileronFrom, 1f), (AileronFrom, AileronTo, 0.72f), (AileronTo, tip, 1f),
        ];
        foreach (int sg in new[] { 1, -1 })
        {
            foreach (var s in segments) m.Loft([WingRing(sg, s.From, s.Fte), WingRing(sg, s.To, s.Fte)], WingEdges, Edge);
            if (_t.Tip == WingTip.Winglet) Winglet(m, sg, 4);
            // what the flaps run on
            float track = 0.12f * _t.RootChord / 7.2f;
            foreach (float u in new[] { 0.2f, 0.33f, 0.47f, 0.61f, 0.72f })
            {
                float x = tip * u;
                if (x < rootX + 0.3f) continue;
                var a = _k.Wing(sg, x, 0.6f, -1) + new Vector3(0, -track * 0.5f, 0);
                m.Tube(a, new Vector3(sg * x, a.Y - track * 0.8f, _k.Te(x) - track * 3.5f), track, track * 0.3f, WingUnder, 6);
            }
        }
    }

    private void Winglet(MeshScratch m, int sg, int steps)
    {
        float up = _t.TipHeight, chord = _t.TipChord;
        var rings = new Vector3[steps][];
        for (int j = 0; j < steps; j++)
        {
            float h = up * j / (steps - 1), xc = _k.TipX + 0.12f * h, y = _k.WingY(_k.TipX) + h;
            float zle = _k.TipLe - 0.55f * h, zte = Mathf.Min(_k.TipTe + 0.03f - 0.15f * h, zle - 0.28f * chord);
            float t = Mathf.Lerp(0.13f, 0.05f, h / up) * chord, zq = zle + 0.35f * (zte - zle);
            rings[j] =
            [
                new(sg * xc, y, zle), new(sg * (xc + t / 2), y, zq), new(sg * (xc + t / 2), y, zte), new(sg * (xc - t / 2), y, zte), new(sg * (xc - t / 2), y, zq),
            ];
        }
        m.Loft(rings, Rep(_tip, 5), _tip);
    }

    /// <summary>The bulge where the wing goes through the belly, and the nose wheel's bay.</summary>
    private void Underside(MeshScratch m)
    {
        if (_t.Mount != EngineMount.PropHighWing)
        {
            float w = _k.HalfW, h = _k.HalfH, belly = _k.BellyY + _k.Lift(0f), y0 = belly - 0.035f * h, mid = belly + 0.3f * h;
            (float X, float Y)[] ring = [(-0.90f, 0.34f), (-0.74f, 0.12f), (-0.42f, 0f), (0.42f, 0f), (0.74f, 0.12f), (0.90f, 0.34f), (0.76f, 0.5f), (-0.76f, 0.5f)];
            Vector3[] Section(float z, float k)
            {
                var r = new Vector3[ring.Length];
                for (int i = 0; i < r.Length; i++) r[i] = new Vector3(ring[i].X * w * k, mid + (y0 + ring[i].Y * h - mid) * k, z);
                return r;
            }
            float c = _t.RootChord;
            m.Loft([Section(_k.RootTe - 0.26f * c, 0.35f), Section(_k.RootTe + 0.07f * c, 1f), Section(_k.RootLe + 0.06f * c, 1f), Section(_k.RootLe + 0.3f * c, 0.35f)], Rep(_belly, 8), _belly);
        }
        float nz = _t.Wheelbase + 0.35f, deep = 0.33f * _t.Width, low = float.MaxValue;
        foreach (float z in new[] { nz - deep / 2, nz + deep / 2 })
            if (_k.Section(z) is var (_, cy, b)) low = Mathf.Min(low, cy - b);
        m.Box(new Vector3(0, low + 0.03f, nz), new Vector3(0.2f * _t.Width, 0.09f, deep), Dark);
    }

    // ---- engines ------------------------------------------------------------------------------------------

    private void Engines(MeshScratch m)
    {
        foreach (var e in _t.Engines)
            foreach (int sg in new[] { 1, -1 })
            {
                if (_t.Propellers) Turboprop(m, e, sg);
                else Turbofan(m, e, sg);
            }
    }

    private (Vector3 Axis, float R) EngineAt(TypeEngine e, int sg) =>
        (new Vector3(sg * e.Out, e.Clearance + (_t.Propellers ? 0f : e.Diameter / 2), _k.Z(e.Inlet)), e.Diameter / 2);

    private void Turbofan(MeshScratch m, TypeEngine e, int sg)
    {
        var (at, r) = EngineAt(e, sg);
        Vector3 V(float u) => new(at.X, at.Y, at.Z - u * e.Length);
        m.Skirt(V(0f), V(0.05f), 0.955f * r, 0.985f * r, Metal, 16);
        m.Skirt(V(0.05f), V(0.2f), 0.985f * r, r, _engine, 16);
        m.Skirt(V(0.2f), V(0.69f), r, 0.92f * r, _engine, 16);
        m.Skirt(V(0.69f), V(0.8f), 0.92f * r, 0.62f * r, _engine, 16);
        m.Tube(V(0.79f), V(0.955f), 0.6f * r, 0.46f * r, Hull, 12);
        m.Tube(V(0.91f), V(1.03f), 0.29f * r, 0.03f * r, Dark, 8);
        m.Skirt(V(0.002f), V(0.13f), 0.93f * r, 0.915f * r, Dark, 16);
        m.Ring(V(0.13f), Vector3.Forward, 0.8f * r, 0.93f * r, 0.03f, Dark, 16);
        float half = 0.1f * r + 0.02f;
        if (_t.Mount == EngineMount.Tail)
        {
            // a stub wing out from the fuselage
            Vector3[] Ring(float x, float z0, float z1) => [new(sg * x, at.Y - half, z0), new(sg * x, at.Y + half, z0), new(sg * x, at.Y + half, z1), new(sg * x, at.Y - half, z1)];
            m.Loft([Ring(_k.HalfW * 0.6f, V(0.3f).Z, V(0.85f).Z), Ring(e.Out - 0.9f * r, V(0.33f).Z, V(0.75f).Z)], Rep(_body, 4), _body);
            return;
        }
        // the pylon, up into the wing
        float top = at.Y + r, front = V(0.3f).Z, rear = Mathf.Min(V(0.85f).Z, _k.Le(e.Out) - 0.12f * _t.RootChord);
        float wing = Mathf.Max(_k.WingSurface(e.Out, 0.12f, 0), top + 0.06f), over = _k.WingSurface(e.Out, 0.12f, 1);
        if (wing > over - 0.04f) wing = over + 0.05f;   // under a low wing it comes out on top, never flush with it
        m.Loft(
        [
            [new(at.X - half, at.Y + 0.6f * r, front), new(at.X + half, at.Y + 0.6f * r, front), new(at.X + half, top + 0.06f, front), new(at.X - half, top + 0.06f, front)],
            [new(at.X - half, at.Y + 0.5f * r, rear), new(at.X + half, at.Y + 0.5f * r, rear), new(at.X + half, wing, rear), new(at.X - half, wing, rear)],
        ], Rep(Hull, 4), Hull);
    }

    private void Turboprop(MeshScratch m, TypeEngine e, int sg)
    {
        var (at, r) = EngineAt(e, sg);
        Vector3 V(float u, float up = 0f) => new(at.X, at.Y + up * r, at.Z - u * e.Length);
        m.Tube(V(0.02f), V(0.12f), 0.5f * r, 0.85f * r, _engine, 12);
        m.Tube(V(0.12f), V(0.7f), 0.85f * r, r, _engine, 12);
        m.Tube(V(0.7f), V(1f, 0.3f), r, 0.2f * r, _engine, 12);
        // the intake under the spinner, the exhaust
        m.Box(V(0.09f, -0.75f), new Vector3(0.8f * r, 0.4f * r, 0.16f * e.Length), Dark);
        m.Tube(V(0.62f, -0.7f), V(0.72f, -0.95f), 0.22f * r, 0.2f * r, Dark, 8);
    }

    private Piece Fan(string name, TypeEngine e, int sg)
    {
        var (at, r) = EngineAt(e, sg);
        var f = new MeshScratch();
        if (_t.Propellers)
        {
            f.Tube(new Vector3(0, 0, -0.1f), new Vector3(0, 0, 0.75f * r), 0.45f * r, 0.05f * r, _engine, 10);
            for (int i = 0; i < _t.Blades; i++)
            {
                float a = Mathf.Tau * i / _t.Blades, mid = _t.Propeller * 0.27f;
                f.Box(new Vector3(Mathf.Cos(a) * mid, Mathf.Sin(a) * mid, 0.05f), new Vector3(_t.Propeller * 0.46f, _t.Propeller * 0.055f, 0.04f), Dark,
                    new Basis(Vector3.Back, a) * new Basis(Vector3.Right, 0.6f));
            }
        }
        else
        {
            float fan = 0.82f * r;
            f.Tube(new Vector3(0, 0, -0.04f), new Vector3(0, 0, 0.02f), fan, fan, new Color(0.14f, 0.15f, 0.17f), 14);
            f.Tube(Vector3.Zero, new Vector3(0, 0, 0.47f * r), 0.16f * r, 0.02f, Hull, 10);
            for (int i = 0; i < 12; i++)
            {
                float a = Mathf.Tau * i / 12f;
                f.Box(new Vector3(Mathf.Cos(a) * 0.58f * fan, Mathf.Sin(a) * 0.58f * fan, 0.03f), new Vector3(0.74f * fan, 0.2f * fan, 0.03f), new Color(0.62f, 0.64f, 0.68f),
                    new Basis(Vector3.Back, a) * new Basis(Vector3.Right, 0.35f));
            }
        }
        var hub = at with { Z = at.Z - (_t.Propellers ? 0f : 0.09f * e.Length) };
        return new(name, new Transform3D(Basis.Identity, Flip(hub)), f.Build(), false);
    }

    // ---- the tail -----------------------------------------------------------------------------------------

    private const float RudderF = 0.73f, ElevatorF = 0.68f;
    private float RudderFrom => _k.FinFoot + 0.12f * _k.FinHeight;
    private float RudderTo => _k.FinFoot + (_t.TTail ? 0.9f : 0.955f) * _k.FinHeight;
    private float ElevatorFrom => _k.StabRootX + 0.3f;
    private float ElevatorTo => _k.StabTipX * 0.965f;

    /// <summary>The fin's height cut where its colour changes: each piece with its colour.</summary>
    private IEnumerable<(float From, float To, Color C)> Bands(float from, float to)
    {
        for (int i = 0; i < _fin.Length; i++)
        {
            float a = i == 0 ? float.MinValue : _k.FinFoot + _k.FinHeight * i / _fin.Length;
            float b = i == _fin.Length - 1 ? float.MaxValue : _k.FinFoot + _k.FinHeight * (i + 1) / _fin.Length;
            (a, b) = (Mathf.Max(a, from), Mathf.Min(b, to));
            if (b - a > 0.005f) yield return (a, b, _fin[i]);
        }
    }

    private void Tail(MeshScratch m)
    {
        Vector3[] Ring(float y, float fte) => [_k.Fin(y, 0f, 0), _k.Fin(y, 0.3f, 1), _k.Fin(y, fte, 1), _k.Fin(y, fte, -1), _k.Fin(y, 0.3f, -1)];
        foreach (var (from, to, fte) in new[] { (_k.FinFoot - 0.24f * _k.HalfH, RudderFrom, 1f), (RudderFrom, RudderTo, RudderF), (RudderTo, _k.FinTop, 1f) })
            foreach (var (a, b, c) in Bands(from, to)) m.Loft([Ring(a, fte), Ring(b, fte)], Rep(c, 5), c);
        foreach (int sg in new[] { 1, -1 })
        {
            Vector3[] Across(float x, float fte) => [_k.Stab(sg, x, 0f, 0), _k.Stab(sg, x, 0.3f, 1), _k.Stab(sg, x, fte, 1), _k.Stab(sg, x, fte, -1), _k.Stab(sg, x, 0.3f, -1)];
            m.Loft([Across(0f, 1f), Across(ElevatorFrom, 1f)], StabEdges, Edge);
            m.Loft([Across(ElevatorFrom, ElevatorF), Across(ElevatorTo, ElevatorF)], StabEdges, Edge);
            m.Loft([Across(ElevatorTo, 1f), Across(_k.StabTipX, 1f)], StabEdges, Edge);
        }
    }

    private Piece Rudder()
    {
        Vector3 p0 = _k.Fin(RudderFrom, RudderF, 0), p1 = _k.Fin(RudderTo, RudderF, 0);
        var up = (Flip(p1) - Flip(p0)).Normalized();
        var basis = new Basis(Vector3.Right, up, Vector3.Right.Cross(up));
        var part = new AircraftPart((p0 + p1) * 0.5f, basis);
        Vector3[] Ring(float y) => [_k.Fin(y, RudderF, 1), _k.Fin(y, 1f, 1), _k.Fin(y, 1f, -1), _k.Fin(y, RudderF, -1)];
        foreach (var (a, b, c) in Bands(RudderFrom, RudderTo)) part.Loft([Ring(a), Ring(b)], Rep(c, 4), c);
        return Of("Rudder", part, (p0 + p1) * 0.5f, basis);
    }

    private Piece Elevator(string name, int sg)
    {
        Vector3 a = _k.Stab(sg, ElevatorFrom, ElevatorF, 0), b = _k.Stab(sg, ElevatorTo, ElevatorF, 0);
        Vector3[] Ring(float x) => [_k.Stab(sg, x, ElevatorF, 1), _k.Stab(sg, x, 1f, 1), _k.Stab(sg, x, 1f, -1), _k.Stab(sg, x, ElevatorF, -1)];
        return Hinged(name, sg, a, b, [Ring(ElevatorFrom + 0.02f), Ring(ElevatorTo - 0.02f)], [Surface, Edge, WingUnder, Edge]);
    }

    // ---- what moves on the wing ---------------------------------------------------------------------------

    /// <summary>A part on a hinge line from inboard to outboard, its local +X pointing to the aircraft's right.</summary>
    private static Piece Hinged(string name, int sg, Vector3 inboard, Vector3 outboard, Vector3[][] rings, Color[] edges)
    {
        Vector3 a = Flip(inboard), b = Flip(outboard), x = (sg > 0 ? a - b : b - a).Normalized();
        var y = (Vector3.Up - x * x.Dot(Vector3.Up)).Normalized();
        var basis = new Basis(x, y, x.Cross(y));
        var pivot = (inboard + outboard) * 0.5f;
        var part = new AircraftPart(pivot, basis);
        part.Loft(rings, edges, Edge);
        return Of(name, part, pivot, basis);
    }

    private Piece Flap(string name, int sg, float x0, float x1)
    {
        Vector3[] Ring(float x) => [_k.Wing(sg, x, 0.72f, 1), _k.Wing(sg, x, 1f, 1), _k.Wing(sg, x, 1f, -1), _k.Wing(sg, x, 0.72f, -1)];
        return Hinged(name, sg, _k.Wing(sg, x0, 0.72f, 0), _k.Wing(sg, x1, 0.72f, 0), [Ring(x0 + 0.02f), Ring(x1 - 0.02f)], [Surface, Edge, WingUnder, Edge]);
    }

    /// <summary>Plates lying on the wing ahead of the outer flap.</summary>
    private Piece Spoilers(string name, int sg)
    {
        float x0 = _k.KinkX + 0.15f, x1 = FlapEnd - 0.1f, up = 0.035f;
        float zh0 = Mathf.Lerp(_k.Le(x0), _k.Te(x0), 0.48f), zh1 = Mathf.Lerp(_k.Le(x1), _k.Te(x1), 0.48f);
        Vector3 At(float x, float f)
        {
            float z = Mathf.Lerp(zh0, zh1, (x - x0) / (x1 - x0)) - f * 0.17f * (_k.Le(x) - _k.Te(x));
            return new Vector3(sg * x, _k.WingTopAt(x, z), z);
        }
        Vector3 lift = new(0, up, 0);
        Vector3 a = At(x0, 0f) + lift, b = At(x1, 0f) + lift, xAxis = (sg > 0 ? Flip(a) - Flip(b) : Flip(b) - Flip(a)).Normalized();
        var y = (Vector3.Up - xAxis * xAxis.Dot(Vector3.Up)).Normalized();
        var basis = new Basis(xAxis, y, xAxis.Cross(y));
        var pivot = (a + b) * 0.5f;
        var part = new AircraftPart(pivot, basis);
        const int plates = 4;
        for (int i = 0; i < plates; i++)
        {
            float from = Mathf.Lerp(x0, x1, i / (float)plates) + 0.04f, to = Mathf.Lerp(x0, x1, (i + 1) / (float)plates) - 0.04f;
            Vector3[] Ring(float x) => [At(x, 0f) + lift, At(x, 1f) + lift, At(x, 1f), At(x, 0f)];
            part.Loft([Ring(from), Ring(to)], [Surface, Edge, Edge, Edge], Edge);
        }
        return Of(name, part, pivot, basis);
    }

    // ---- the gear -----------------------------------------------------------------------------------------

    /// <summary>A leg with its wheels, one pair an axle.</summary>
    private void Leg(AircraftPart part, Vector3 top, Vector3 foot, float r, int wheels, bool plain = false)
    {
        float k = r / 0.57f, spread = 0.46f * k, width = 0.4f * k;
        var knee = foot + Vector3.Up * Mathf.Max(1.5f * r, 0.25f * (top.Y - foot.Y));
        part.Tube(top, knee, 0.15f * k, 0.12f * k, Grey, plain ? 5 : 8);
        part.Tube(knee, foot, 0.085f * k, 0.085f * k, Metal, plain ? 5 : 8);
        int axles = Mathf.Max(1, wheels / 2);
        float step = 2.35f * r;
        if (axles > 1) part.Box(foot, new Vector3(0.18f * k, 0.2f * k, step * (axles - 1)), Grey);
        for (int a = 0; a < axles; a++)
        {
            var at = foot + new Vector3(0, 0, (a - (axles - 1) * 0.5f) * step);
            if (!plain) part.Tube(at - Vector3.Right * spread, at + Vector3.Right * spread, 0.07f * k, 0.07f * k, Grey, 6);
            foreach (int s in new[] { -1, 1 })
            {
                var w = at + Vector3.Right * (s * spread);
                part.Tube(w - Vector3.Right * (width / 2), w + Vector3.Right * (width / 2), r, r, Dark, plain ? 8 : 14);
                if (!plain) part.Tube(w - Vector3.Right * (width / 2 + 0.01f), w + Vector3.Right * (width / 2 + 0.01f), 0.52f * r, 0.52f * r, Grey, 8);
            }
        }
    }

    private Vector3 MainTop(int sg)
    {
        float x = _t.Track / 2;
        if (_t.Propellers) return new Vector3(sg * _t.Engines[0].Out, _t.Engines[0].Clearance - 0.2f * _t.Engines[0].Diameter, 0f);
        return new Vector3(sg * (x - 0.1f), _k.WingSurface(Mathf.Max(x, _k.RootX), 0.6f, 0), 0.1f);
    }

    private Piece MainGear(string name, int sg)
    {
        var top = MainTop(sg);
        var part = new AircraftPart(top, Basis.Identity);
        Leg(part, top, new Vector3(sg * _t.Track / 2, _t.WheelRadius, 0f), _t.WheelRadius, _t.Wheels);
        return Of(name, part, top, Basis.Identity);
    }

    private float NoseRadius => _t.WheelRadius * 0.7f;
    private Vector3 NoseTop
    {
        get
        {
            var (_, cy, b) = _k.Section(_t.Wheelbase);
            return new Vector3(0, cy - b + 0.12f * _k.HalfH, _t.Wheelbase + 0.25f);
        }
    }

    private Piece NoseGear()
    {
        var part = new AircraftPart(NoseTop, Basis.Identity);
        Leg(part, NoseTop, new Vector3(0, NoseRadius, _t.Wheelbase), NoseRadius, 2);
        return Of("GearNose", part, NoseTop, Basis.Identity);
    }

    private Piece BellyGear()
    {
        var top = new Vector3(0, _k.BellyY + _k.Lift(0f) + 0.1f * _k.HalfH, -2f * _t.WheelRadius);
        var part = new AircraftPart(top, Basis.Identity);
        // one leg in the middle, or one each side for a very heavy one
        foreach (float x in _t.BellyWheels > 2 ? new[] { -0.2f * _t.Track, 0.2f * _t.Track } : new[] { 0f })
            Leg(part, top + Vector3.Right * x, new Vector3(x, _t.WheelRadius, top.Z), _t.WheelRadius, _t.BellyWheels);
        return Of("GearBelly", part, top, Basis.Identity);
    }

    /// <summary>How far propeller aircraft's main legs rise into the nacelles, and any belly legs into the belly, m.</summary>
    public static float GearLift(AircraftType t) => t.Propellers ? t.Engines[0].Clearance - 0.35f : 0f;
    public static float BellyLift(AircraftType t) => 2.4f * t.WheelRadius + 0.6f;

    // ---- lamps --------------------------------------------------------------------------------------------

    private static StandardMaterial3D[]? _lamps;
    private static readonly ConcurrentDictionary<Vector3, BoxMesh> LampBoxes = new();

    private static StandardMaterial3D[] LampPaint()
    {
        return _lamps ??= [Lamp(new Color(1f, 0.1f, 0.08f)), Lamp(new Color(0.1f, 1f, 0.2f)), Lamp(new Color(1f, 1f, 0.95f))];
        static StandardMaterial3D Lamp(Color c) => new() { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = c };
    }

    private static void AddLights(Node3D root, FleetShape k)
    {
        var paint = LampPaint();
        void Add(string name, Vector3 at, Vector3 size, int colour)
        {
            var box = LampBoxes.GetOrAdd(size, static s => new BoxMesh { Size = s });
            root.AddChild(new MeshInstance3D { Name = name, Mesh = box, MaterialOverride = paint[colour], Position = Flip(at) });
        }
        var t = k.T;
        float x = k.TipX, y = k.WingY(x), rear = k.TipTe - 0.05f;
        Add("NavL", new(x - 0.12f, y, k.TipLe + 0.05f), new(0.16f, 0.16f, 0.16f), 0);
        Add("NavR", new(-x + 0.12f, y, k.TipLe + 0.05f), new(0.16f, 0.16f, 0.16f), 1);
        Add("NavTail", new(0, k.FinTop - 0.35f, k.FinRear(k.FinTop - 0.35f) - 0.05f), new(0.14f, 0.2f, 0.12f), 2);
        Add("BeaconTop", new(0, k.TopY + k.Lift(0.1f * t.Length) + 0.05f, 0.1f * t.Length), new(0.22f, 0.12f, 0.22f), 0);
        Add("BeaconBottom", new(0, k.BellyY + k.Lift(0f) - 0.035f * k.HalfH - 0.05f, -0.04f * t.Length), new(0.22f, 0.12f, 0.22f), 0);
        Add("StrobeL", new(x - 0.12f, y, rear), new(0.12f, 0.1f, 0.12f), 2);
        Add("StrobeR", new(-x + 0.12f, y, rear), new(0.12f, 0.1f, 0.12f), 2);
        float lx = k.RootX + 0.5f, ly = k.WingY(lx), lz = k.Le(lx) + 0.02f;
        Add("LandingL", new(lx, ly, lz), new(0.24f, 0.12f, 0.08f), 2);
        Add("LandingR", new(-lx, ly, lz), new(0.24f, 0.12f, 0.08f), 2);
    }
}
