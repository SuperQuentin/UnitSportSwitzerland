using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using UnitSport.Player;

namespace UnitSport.Avatar;

/// <summary>
/// One traffic look's meshes (#2746), shared by every car that wears it: the body and the lamps at each level, and what only the
/// nearest level has apart (a turning wheel, the driver's seat). Built on a worker (<see cref="CarLevels.For"/>); drawn once <see cref="Ready"/>.
/// </summary>
public sealed class CarLevelSet
{
    public required ushort Look { get; init; }
    public required bool Smooth { get; init; }
    public volatile bool Ready;
    /// <summary>The body by level, <see cref="CarLevels.Near"/> first; its materials are on its surfaces.</summary>
    public readonly ArrayMesh[] Body = new ArrayMesh[CarLevels.Count];
    public readonly ArrayMesh[] Lamps = new ArrayMesh[CarLevels.Count];
    /// <summary>The near level's wheels, which turn: each mesh about its hub, and where that is.</summary>
    public (ArrayMesh Mesh, Vector3 Hub)[] Wheels = Array.Empty<(ArrayMesh, Vector3)>();
    /// <summary>The driver's seat, and where the car's own origin lies in this set's frame.</summary>
    public DriverSeat? Seat;
    public Vector3 SeatOffset;

    /// <summary>Triangles drawn at a level, lamps and wheels included.</summary>
    public int Triangles(int level) => CarLevels.TrianglesOf(Body[level]) + CarLevels.TrianglesOf(Lamps[level])
        + (level == CarLevels.Near ? Wheels.Sum(w => CarLevels.TrianglesOf(w.Mesh)) : 0);
}

/// <summary>
/// The AI traffic's levels of detail (#2746), generated from the real model of each car, never drawn by hand and never a stand-in:
/// <list type="bullet">
/// <item><b>Near</b>: the model's own parts, merged into one mesh (its shell, doors, cabin and glass), its wheels apart.</item>
/// <item><b>Mid</b>: the same triangles less those no eye outside can see (rastered from round the car) and the specks; the glass
/// opaque, in the colour it shows over a dark cabin.</item>
/// <item><b>Far</b> and <b>Speck</b>: a hull through the model's own outline, measured from its side, its top and its ends, each
/// face in the mean colour the model shows there, with its wheels and its lamps where they are.</item>
/// </list>
/// The geometry is made once per model and coloured per paint (each vertex knows its share of paint). In the frame of every
/// vehicle node: −Z forward, the origin on the ground under the middle of the wheelbase. Docs: <c>docs/notes/avatar/traffic-cars.md</c>.
/// </summary>
public static class CarLevels
{
    public const int Near = 0, Mid = 1, Far = 2, Speck = 3, Count = 4;

    /// <summary>
    /// Where each level ends (m at the walking view, <see cref="Styles.LodScale"/> carries it to any zoom): the next one is then
    /// under two pixels off it at 1080 lines (Mid keeps to 2 cm, Far to 6 cm, Speck to 15 cm).
    /// </summary>
    public static readonly float[] Until = { 35f, 75f, 190f, 600f };

    private static readonly Dictionary<(ushort, bool), CarLevelSet> Sets = new();
    private static Task _queue = Task.CompletedTask;

    /// <summary>A look's meshes: at once, <see cref="CarLevelSet.Ready"/> when a worker has built them. Main thread.</summary>
    public static CarLevelSet For(ushort look)
    {
        look = TrafficCars.Look(TrafficCars.ModelOf(look), TrafficCars.PaintOf(look));
        bool smooth = HumanMeshBuilder.SmoothFigures;
        if (Sets.TryGetValue((look, smooth), out var set)) return set;
        Sets[(look, smooth)] = set = new CarLevelSet { Look = look, Smooth = smooth };
        // the shared materials are made here, on the main thread
        _ = (BodyMaterial, GlassMaterial);
        // one at a time: a filling road asks for a dozen looks at once
        _queue = _queue.ContinueWith(_ =>
        {
            try { Build(set); }
            catch (Exception x) { GD.PushError($"[traffic] no levels for {TrafficCars.Models[TrafficCars.ModelOf(set.Look)].Name}: {x}"); }
        }, TaskScheduler.Default);
        return set;
    }

    /// <summary>As <see cref="For"/>, built before it returns: the model viewer, a check.</summary>
    public static CarLevelSet Now(ushort look)
    {
        var set = For(look);
        if (!set.Ready) { set = new CarLevelSet { Look = set.Look, Smooth = set.Smooth }; Build(set); }
        return set;
    }

    private static StandardMaterial3D? _body, _glass;
    private static StandardMaterial3D BodyMaterial => _body ??= HumanMeshBuilder.Material();
    private static StandardMaterial3D GlassMaterial => _glass ??= CarRig.GlassMaterial();

    public static int TrianglesOf(ArrayMesh? mesh)
    {
        int n = 0;
        for (int s = 0; mesh != null && s < mesh.GetSurfaceCount(); s++) n += mesh.SurfaceGetArrayIndexLen(s) / 3;
        return n;
    }

    // ---- triangles ------------------------------------------------------------------------------------------------------

    /// <summary>A corner: where, its normal, its colour (linear) as <c>Rest + Paint × the car's paint</c>.</summary>
    private readonly record struct Corner(Vector3 At, Vector3 Normal, Color Rest, float Paint, float Lamp = 0f);

    /// <summary>What a mesh without normals is lit by (Godot's default for a missing normal), so every level is lit as the model is.</summary>
    private static readonly Vector3 NoNormal = new(0f, 0f, 1f);

    /// <summary>A model's own triangles, three corners each.</summary>
    private sealed class Source
    {
        public readonly List<Corner> Solid = new(), Glass = new(), Head = new(), Tail = new();
        public readonly List<(List<Corner> Tris, Vector3 Hub)> Wheels = new();
        public DriverSeat? Seat;
        public Vector3 SeatOffset;
        /// <summary>The model carries normals of its own (a rounded body in a lit style).</summary>
        public bool Lit;
        public List<Corner> Mid = new(), Far = new(), Speck = new(), LampsReal = new(), LampsFar = new();
    }

    private static readonly Dictionary<(int, bool), Source> Sources = new();

    /// <summary>The paint a model is built in, found again in its vertices: a colour nothing on a car has.</summary>
    private static readonly Color Marker = new(1f, 0f, 0.8f);
    private static readonly Color MarkerLinear = Marker.SrgbToLinear();

    private static Corner Split(Vector3 at, Vector3 n, Color c)
    {
        // the marker, or a shade of it
        if (c.R > 0.06f && c.G < c.R * 0.06f + 0.006f && Mathf.Abs(c.B / c.R - MarkerLinear.B) < 0.06f)
            return new Corner(at, n, new Color(0f, 0f, 0f), c.R);
        return new Corner(at, n, c, 0f);
    }

    private static void Take(Source to, List<Corner> solid, List<Corner> glass, ArrayMesh? mesh, Vector3 offset)
    {
        for (int s = 0; mesh != null && s < mesh.GetSurfaceCount(); s++)
        {
            using var arrays = mesh.SurfaceGetArrays(s);
            var at = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var normals = arrays[(int)Mesh.ArrayType.Normal].VariantType == Variant.Type.Nil ? null : arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
            var colours = arrays[(int)Mesh.ArrayType.Color].VariantType == Variant.Type.Nil ? null : arrays[(int)Mesh.ArrayType.Color].AsColorArray();
            var index = arrays[(int)Mesh.ArrayType.Index].VariantType == Variant.Type.Nil ? Enumerable.Range(0, at.Length).ToArray()
                : arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
            var into = mesh.SurfaceGetName(s) == MeshScratch.GlassSurface ? glass : solid;
            if (normals is { Length: > 0 }) to.Lit = true;
            foreach (int i in index)
                into.Add(Split(at[i] + offset, normals is { Length: > 0 } ? normals[i] : NoNormal, colours is { Length: > 0 } ? colours[i] : Colors.White));
        }
    }

    private static Source SourceOf(int model, bool smooth)
    {
        if (Sources.TryGetValue((model, smooth), out var done)) return done;
        var m = TrafficCars.Models[model];
        var src = new Source();
        if (m.Car is { } car)
        {
            // the everyday car of the model: one colour, no rally wing or scoop, driven on the right
            var look = car.Body with
            {
                Paint = Marker, Lower = null, Bonnet = null, LeftHandDrive = true, Hydraulics = false, Scoop = false,
                Wing = car.Body.Shape == BodyShape.Sedan ? WingSize.None : car.Body.Wing,
            };
            var p = CarMeshBuilder.Build(look, car.FrontAxle + car.RearAxle, null, smooth);
            var down = Vector3.Up * -p.Drop;
            void Part(ArrayMesh? mesh, Vector3 at) => Take(src, src.Solid, src.Glass, mesh, at + down);
            Part(p.Body, Vector3.Zero);
            foreach (var door in p.Doors) Part(door.Mesh, door.Hinge);
            if (p.Top is { } top) Part(top.Mesh, top.Pivot);
            if (p.Windows is { } windows) Part(windows.Mesh, windows.Pivot);
            if (p.Flaps is { } flaps) { Part(flaps.Mesh, flaps.Pivot); Take(src, src.Head, src.Head, flaps.Lamp, flaps.Pivot + down); }
            Part(p.Cabin.Interior, Vector3.Zero);
            Part(p.Cabin.Instruments, Vector3.Zero);
            Part(p.Cabin.SteeringWheel.Mesh, p.Cabin.SteeringWheel.Pivot);
            foreach (var pedal in p.Cabin.Pedals) Part(pedal.Mesh, pedal.Pivot);
            Take(src, src.Head, src.Head, p.Head, down);
            Take(src, src.Tail, src.Tail, p.Tail, down);
            for (int i = 0; i < 4; i++)
            {
                bool front = i < 2;
                var tris = new List<Corner>();
                Take(src, tris, tris, front ? p.FrontWheel ?? p.Wheel : p.Wheel, Vector3.Zero);
                src.Wheels.Add((tris, new Vector3(i % 2 == 0 ? -p.HalfTrack : p.HalfTrack, front ? p.FrontWheelRadius ?? p.WheelRadius : p.WheelRadius,
                    front ? -p.FrontAxleZ : -p.RearAxleZ)));
            }
            (src.Seat, src.SeatOffset) = (p.Cabin.Seat, down);
        }
        else
        {
            var spec = m.Heavy! with { Look = m.Heavy!.Look with { Paint = Marker } };
            var p = m.Heavy.Class == HeavyClass.Pickup ? PickupMeshBuilder.Build(spec, 0, 0f) : ArmyMeshBuilder.GClass(spec, 0, 0f);
            // from its centre of mass to the middle of its wheelbase
            var section = m.Heavy.Sections[0];
            var to = new Vector3(0f, 0f, section.CgAt - (section.Axles[0].At + m.HalfBase));
            Take(src, src.Solid, src.Glass, p.Body, to);
            foreach (var door in p.Doors) Take(src, src.Solid, src.Glass, door.Mesh, door.Hinge + to);
            foreach (var cargo in p.Cargo) Take(src, src.Solid, src.Glass, cargo.Mesh, cargo.At + to);
            if (p.Cockpit is { } cockpit)
            {
                Take(src, src.Solid, src.Glass, cockpit.Instruments, to);
                Take(src, src.Solid, src.Glass, cockpit.SteeringWheel.Mesh, cockpit.SteeringWheel.Pivot + to);
                (src.Seat, src.SeatOffset) = (cockpit.Seat, to);
            }
            Take(src, src.Head, src.Head, p.Head, to);
            Take(src, src.Tail, src.Tail, p.Tail, to);
            foreach (var w in p.Wheels)
            {
                var tris = new List<Corner>();
                Take(src, tris, tris, w.Mesh, Vector3.Zero);
                src.Wheels.Add((tris, w.Hub + to));
            }
        }
        Simplify(src);
        return Sources[(model, smooth)] = src;
    }

    // ---- the levels -----------------------------------------------------------------------------------------------------

    private static void Simplify(Source src)
    {
        // Mid: everything outside, the wheels in place, the glass as it looks over a dark cabin
        var body = new List<Corner>(src.Solid);
        foreach (var c in src.Glass)
        {
            float a = Mathf.Clamp(c.Rest.A, 0f, 1f);
            var seen = new Color(c.Rest.R * a + 0.012f * (1f - a), c.Rest.G * a + 0.012f * (1f - a), c.Rest.B * a + 0.013f * (1f - a));
            body.Add(c with { Rest = seen });
        }
        int wheelsFrom = body.Count;
        foreach (var (tris, hub) in src.Wheels) body.AddRange(tris.Select(c => c with { At = c.At + hub }));
        var seenFrom = CarRaster.Seen(body.Select(c => c.At).ToArray());
        var keep = DropSpecks(body, seenFrom, 0.05f);
        for (int t = 0; t < keep.Length; t++)
            if (keep[t]) for (int k = 0; k < 3; k++) src.Mid.Add(body[t * 3 + k] with { Rest = body[t * 3 + k].Rest with { A = 1f } });

        // the lamps: the model's own, and as plates in the ends' planes further off; indicators at their outer edges
        foreach (var c in src.Head) src.LampsReal.Add(c with { Lamp = 0f, Paint = 0f });
        foreach (var c in src.Tail) src.LampsReal.Add(c with { Lamp = 1f, Paint = 0f });
        var solid = body.Take(wheelsFrom).ToList();
        float front = solid.Min(c => c.At.Z), rear = solid.Max(c => c.At.Z);
        Lamps(src, src.Head, front, -1f, 0f);
        Lamps(src, src.Tail, rear, 1f, 1f);

        var outline = new CarOutline(solid.Select(c => c.At).ToArray(), solid.Select(c => (c.Rest, c.Paint)).ToArray());
        Hull(src.Far, outline, 0.03f, ring: 4, src.Lit);
        Hull(src.Speck, outline, 0.09f, ring: 3, src.Lit);
        foreach (var (tris, hub) in src.Wheels)
        {
            FarWheel(src.Far, tris, hub, outline, 8, rim: true);
            FarWheel(src.Speck, tris, hub, outline, 6, rim: false);
        }
    }

    /// <summary>Leaves out what is not <paramref name="seen"/> and the loose bits smaller than <paramref name="least"/> (m) every way.</summary>
    private static bool[] DropSpecks(List<Corner> tris, bool[] seen, float least)
    {
        // the parts: triangles joined at a corner (welded to the millimetre)
        var ids = new Dictionary<Vector3I, int>();
        var up = new List<int>();
        int Root(int i) { while (up[i] != i) i = up[i] = up[up[i]]; return i; }
        var at = new int[tris.Count];
        for (int i = 0; i < tris.Count; i++)
        {
            var key = (Vector3I)(tris[i].At * 1000f).Round();
            if (!ids.TryGetValue(key, out int id)) { ids[key] = id = up.Count; up.Add(id); }
            at[i] = id;
        }
        for (int i = 0; i < tris.Count; i += 3) { up[Root(at[i])] = Root(at[i + 1]); up[Root(at[i + 1])] = Root(at[i + 2]); }
        var box = new Dictionary<int, Aabb>();
        for (int i = 0; i < tris.Count; i++)
        {
            int r = Root(at[i]);
            box[r] = box.TryGetValue(r, out var b) ? b.Expand(tris[i].At) : new Aabb(tris[i].At, Vector3.Zero);
        }
        var keep = new bool[tris.Count / 3];
        for (int t = 0; t < keep.Length; t++) keep[t] = seen[t] && box[Root(at[t * 3])].GetLongestAxisSize() >= least;
        return keep;
    }

    private static readonly Color Amber = new Color(1f, 0.55f, 0.06f).SrgbToLinear();

    /// <summary>One end's lamps: a plate over each side's lamp for the far levels, and an indicator at its outer edge for every level.</summary>
    private static void Lamps(Source src, List<Corner> lamps, float end, float outward, float role)
    {
        if (lamps.Count == 0) return;
        foreach (float side in new[] { -1f, 1f })
        {
            // the model's lamps on this side, as one box (a third brake lamp in the middle is on neither); weighed by triangle
            Aabb? box = null;
            var mean = new Color(0f, 0f, 0f);
            int n = 0;
            for (int i = 0; i < lamps.Count; i += 3)
            {
                var mid = (lamps[i].At + lamps[i + 1].At + lamps[i + 2].At) / 3f;
                if (mid.X * side < 0.2f) continue;
                for (int k = 0; k < 3; k++)
                {
                    var p = lamps[i + k].At;
                    box = box is { } b ? b.Expand(p) : new Aabb(p, Vector3.Zero);
                }
                mean += lamps[i].Rest;
                n++;
            }
            if (box is not { } on || n == 0) continue;
            mean /= n;
            float inner = side < 0 ? on.End.X : on.Position.X, outer = side < 0 ? on.Position.X : on.End.X;
            float y0 = on.Position.Y, y1 = Mathf.Min(on.End.Y, y0 + 0.3f);
            if (y1 - y0 < 0.06f) (y0, y1) = ((y0 + y1) * 0.5f - 0.03f, (y0 + y1) * 0.5f + 0.03f);
            if (Mathf.Abs(outer - inner) > 0.5f) inner = outer - side * 0.5f;
            Plate(src.LampsFar, inner, outer, y0, y1, end + outward * 0.02f, outward, mean, role);
            // the indicator: the outer third, at least 7 cm, just proud of the lamp
            float blink = outer - side * Mathf.Max(0.07f, Mathf.Abs(outer - inner) * 0.33f);
            float face = outward < 0 ? on.Position.Z : on.End.Z, lamp = side < 0 ? 2f : 3f;
            Plate(src.LampsReal, blink, outer, y0, y1, face + outward * 0.012f, outward, Amber, lamp);
            Plate(src.LampsFar, blink, outer, y0, y1, end + outward * 0.03f, outward, Amber, lamp);
        }
    }

    private static void Plate(List<Corner> to, float x0, float x1, float y0, float y1, float z, float outward, Color colour, float lamp)
    {
        if (x0 > x1) (x0, x1) = (x1, x0);
        Quad(to, new(x0, y0, z), new(x1, y0, z), new(x1, y1, z), new(x0, y1, z), new Vector3(0f, 0f, outward), (colour, 0f), lit: false, lamp);
    }

    /// <summary>Two triangles facing <paramref name="outward"/>, whichever way round the corners were given.</summary>
    private static void Quad(List<Corner> to, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward, (Color Rgb, float Paint) colour,
        bool lit, float lamp = 0f)
    {
        void Tri(Vector3 p, Vector3 q, Vector3 r)
        {
            // clockwise seen from outside is the front: its normal is (r - p) x (q - p)
            var n = (r - p).Cross(q - p);
            if (n.LengthSquared() < 1e-9f) return;
            if (n.Dot(outward) < 0f) { (q, r) = (r, q); n = -n; }
            var normal = lit ? n.Normalized() : NoNormal;
            to.Add(new Corner(p, normal, colour.Rgb, colour.Paint, lamp));
            to.Add(new Corner(q, normal, colour.Rgb, colour.Paint, lamp));
            to.Add(new Corner(r, normal, colour.Rgb, colour.Paint, lamp));
        }
        Tri(a, b, c);
        Tri(a, c, d);
    }

    /// <summary>
    /// A closed hull through the outline's stations (kept to <paramref name="tolerance"/> m of the side line), each a ring of
    /// <paramref name="ring"/> points a side: the sill, the flank, the belt, the roof's edge.
    /// </summary>
    private static void Hull(List<Corner> to, CarOutline o, float tolerance, int ring, bool lit)
    {
        var stations = o.Stations(tolerance);
        var rings = stations.Select(z => o.Ring(z, ring)).ToArray();
        for (int i = 0; i + 1 < rings.Length; i++)
        {
            Vector2[] a = rings[i], b = rings[i + 1];
            float za = stations[i], zb = stations[i + 1];
            for (int k = 0; k + 1 < ring; k++)
            {
                var colour = o.SideColour(za, zb, a[k].Y, a[k + 1].Y, b[k].Y, b[k + 1].Y);
                foreach (float s in new[] { -1f, 1f })
                    Quad(to, new(s * a[k].X, a[k].Y, za), new(s * a[k + 1].X, a[k + 1].Y, za), new(s * b[k + 1].X, b[k + 1].Y, zb), new(s * b[k].X, b[k].Y, zb),
                        new Vector3(s, 0.05f, 0f), colour, lit);
            }
            int top = ring - 1;
            Quad(to, new(-a[top].X, a[top].Y, za), new(a[top].X, a[top].Y, za), new(b[top].X, b[top].Y, zb), new(-b[top].X, b[top].Y, zb),
                Vector3.Up, o.TopColour(za, zb), lit);
        }
        foreach (bool front in new[] { true, false })
        {
            int at = front ? 0 : rings.Length - 1;
            var r = rings[at];
            float z = stations[at];
            for (int k = 0; k + 1 < ring; k++)
                Quad(to, new(-r[k].X, r[k].Y, z), new(r[k].X, r[k].Y, z), new(r[k + 1].X, r[k + 1].Y, z), new(-r[k + 1].X, r[k + 1].Y, z),
                    new Vector3(0f, 0f, front ? -1f : 1f), o.EndColour(front, r[k].Y, r[k + 1].Y), lit);
        }
    }

    /// <summary>A wheel in the distance: its outer face as a disc of <paramref name="sides"/>, the rim's mean colour within the tyre's, and the tread under the sill.</summary>
    private static void FarWheel(List<Corner> to, List<Corner> tris, Vector3 hub, CarOutline o, int sides, bool rim)
    {
        float radius = tris.Max(c => new Vector2(c.At.Y, c.At.Z).Length());
        float side = Mathf.Sign(hub.X), width = tris.Max(c => Mathf.Abs(c.At.X)) * 2f;
        // the mean colour of what faces out, within the rim and past it
        (Color C, float W) inner = (new(0f, 0f, 0f), 0f), outer = inner;
        for (int i = 0; i < tris.Count; i += 3)
        {
            var n = (tris[i + 2].At - tris[i].At).Cross(tris[i + 1].At - tris[i].At);
            float area = Mathf.Max(0f, n.X * side);
            if (area <= 0f) continue;
            var mid = (tris[i].At + tris[i + 1].At + tris[i + 2].At) / 3f;
            ref var into = ref inner;
            if (new Vector2(mid.Y, mid.Z).Length() > radius * 0.68f) into = ref outer;
            into = (into.C + tris[i].Rest * area, into.W + area);
        }
        var tyre = outer.W > 0f ? outer.C / outer.W : new Color(0.006f, 0.006f, 0.007f);
        var metal = inner.W > 0f ? inner.C / inner.W : tyre;
        if (!rim) metal = tyre = tyre.Lerp(metal, 0.4f);
        float x = hub.X + side * width * 0.5f;
        // proud of the hull, whose flank runs straight across the arch
        x = side * Mathf.Max(Mathf.Abs(x), o.HalfWidth(hub.Z, hub.Y) + 0.012f);
        void Disc(float r, float at, Color colour)
        {
            Vector3 P(int k) => new(at, hub.Y + r * Mathf.Cos(k * Mathf.Tau / sides), hub.Z + r * Mathf.Sin(k * Mathf.Tau / sides));
            for (int k = 1; k + 2 <= sides; k += 2)
                Quad(to, P(0), P(k), P(k + 1), P(Math.Min(k + 2, sides)), new Vector3(side, 0f, 0f), (colour with { A = 1f }, 0f), lit: false);
        }
        Disc(radius, x, tyre);
        if (rim) Disc(radius * 0.66f, x + side * 0.012f, metal);
        // below the sill, from ahead and behind
        float low = hub.Y - radius, half = radius * 0.6f, deep = side * width;
        foreach (float s in new[] { -1f, 1f })
            Quad(to, new(x, low + 0.02f, hub.Z + s * half * 0.6f), new(x - deep, low + 0.02f, hub.Z + s * half * 0.6f),
                new(x - deep, hub.Y, hub.Z + s * radius * 0.95f), new(x, hub.Y, hub.Z + s * radius * 0.95f), new Vector3(0f, 0f, s), (tyre with { A = 1f }, 0f), lit: false);
    }

    // ---- meshes ---------------------------------------------------------------------------------------------------------

    private static void Build(CarLevelSet set)
    {
        var src = SourceOf(TrafficCars.ModelOf(set.Look), set.Smooth);
        var paint = TrafficCars.Colours[TrafficCars.PaintOf(set.Look)].SrgbToLinear();
        var near = new ArrayMesh();
        Surface(near, src.Solid, paint, src.Lit, BodyMaterial);
        Surface(near, src.Glass, paint, false, GlassMaterial);
        set.Body[Near] = near;
        set.Body[Mid] = Surface(new ArrayMesh(), src.Mid, paint, src.Lit, BodyMaterial);
        set.Body[Far] = Surface(new ArrayMesh(), src.Far, paint, src.Lit, BodyMaterial);
        set.Body[Speck] = Surface(new ArrayMesh(), src.Speck, paint, src.Lit, BodyMaterial);
        set.Lamps[Near] = set.Lamps[Mid] = Surface(new ArrayMesh(), src.LampsReal, paint, false, null);
        set.Lamps[Far] = set.Lamps[Speck] = Surface(new ArrayMesh(), src.LampsFar, paint, false, null);
        set.Wheels = src.Wheels.Select(w => (Surface(new ArrayMesh(), w.Tris, paint, src.Lit, BodyMaterial), w.Hub)).ToArray();
        (set.Seat, set.SeatOffset) = (src.Seat, src.SeatOffset);
        set.Ready = true;
    }

    private static ArrayMesh Surface(ArrayMesh mesh, List<Corner> tris, Color paint, bool lit, Material? material)
    {
        if (tris.Count == 0) return mesh;
        var ids = new Dictionary<Corner, int>(tris.Count);
        var index = new int[tris.Count];
        var at = new List<Vector3>();
        var normals = new List<Vector3>();
        var colours = new List<Color>();
        var uvs = new List<Vector2>();
        for (int i = 0; i < tris.Count; i++)
        {
            var c = tris[i];
            if (!ids.TryGetValue(c, out int id))
            {
                ids[c] = id = at.Count;
                at.Add(c.At);
                normals.Add(c.Normal);
                colours.Add(new Color(c.Rest.R + c.Paint * paint.R, c.Rest.G + c.Paint * paint.G, c.Rest.B + c.Paint * paint.B, c.Rest.A));
                uvs.Add(new Vector2(c.Lamp, 0f));
            }
            index[i] = id;
        }
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = at.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = colours.ToArray();
        if (lit) arrays[(int)Mesh.ArrayType.Normal] = normals.ToArray();
        if (material == null) arrays[(int)Mesh.ArrayType.TexUV] = uvs.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = index;
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        if (material != null) mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, material);
        return mesh;
    }
}
