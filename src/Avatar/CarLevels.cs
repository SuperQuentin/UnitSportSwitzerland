using System;
using System.Collections.Generic;
using System.Linq;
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
    /// <summary>What it is built for: a restyle is another set (the realistic styles have bodies of their own, #310).</summary>
    public required (Styles.VisualStyle Style, bool Smooth) For { get; init; }
    public volatile bool Ready;
    /// <summary>The style changed while it was built: given up, to be built again if that style comes back.</summary>
    public volatile bool Dropped;
    /// <summary>The body by level, <see cref="CarLevels.Near"/> first; its materials are on its surfaces.</summary>
    public readonly ArrayMesh[] Body = new ArrayMesh[CarLevels.Count];
    public readonly ArrayMesh[] Lamps = new ArrayMesh[CarLevels.Count];
    /// <summary>The near level's wheels, which turn: each mesh about its hub, and the hubs that wear it (all four, mostly).</summary>
    public (ArrayMesh Mesh, Vector3[] Hubs)[] Wheels = Array.Empty<(ArrayMesh, Vector3[])>();
    /// <summary>The driver's seat, and where the car's own origin lies in this set's frame.</summary>
    public DriverSeat? Seat;
    public Vector3 SeatOffset;

    /// <summary>Triangles drawn at a level, lamps and wheels included.</summary>
    public int Triangles(int level) => CarLevels.TrianglesOf(Body[level]) + CarLevels.TrianglesOf(Lamps[level])
        + (level == CarLevels.Near ? Wheels.Sum(w => CarLevels.TrianglesOf(w.Mesh) * w.Hubs.Length) : 0);
}

/// <summary>
/// The AI traffic's levels of detail (#2746), generated from the real model of each car, never drawn by hand and never a stand-in:
/// <list type="bullet">
/// <item><b>Near</b>: the model's own parts, merged into one mesh (its shell, doors, cabin and glass), its wheels apart.</item>
/// <item><b>Mid</b>: the same triangles (a realistic body's builder makes it coarser and shut for this, #2952) less those no eye outside can see (rastered from round the car) and the specks; the glass
/// opaque, in the colour it shows over a dark cabin.</item>
/// <item><b>Far</b> and <b>Speck</b>: a hull through the model's own outline, measured from its side, its top and its ends, each
/// face in the colour of the larger part the model shows there (paint or not), with its wheels and its lamps where they are.</item>
/// </list>
/// The geometry is made once per model and coloured per paint (each vertex knows its share of paint). In the frame of every
/// vehicle node: −Z forward, the origin on the ground under the middle of the wheelbase. Docs: <c>docs/notes/avatar/traffic-cars.md</c>.
/// </summary>
public static class CarLevels
{
    public const int Near = 0, Mid = 1, Far = 2, Speck = 3, Count = 4;

    /// <summary>
    /// Where each level ends (m at the walking view, <see cref="Styles.LodScale"/> carries it to any zoom): the next one then
    /// covers the same pixels at 1080 lines, in nearly the same colours (measured in the note).
    /// </summary>
    public static readonly float[] Until = { 25f, 90f, 190f, 600f };

    private static readonly Dictionary<(ushort, (Styles.VisualStyle, bool)), CarLevelSet> Sets = new();

    /// <summary>What a set is built for now.</summary>
    public static (Styles.VisualStyle Style, bool Smooth) Current => (Styles.StyleKit.Applied, HumanMeshBuilder.SmoothFigures);


    /// <summary>A look's meshes: at once, <see cref="CarLevelSet.Ready"/> when a worker has built them. Main thread.</summary>
    public static CarLevelSet For(ushort look)
    {
        look = TrafficCars.Body(look);   // (#3546) the driver bits are not part of the meshes
        var now = Current;
        if (Sets.TryGetValue((look, now), out var set) && !set.Dropped) return set;
        Sets[(look, now)] = set = new CarLevelSet { Look = look, For = now };
        // a headless run draws nothing, and its mesh store is not for two threads (RenderGate): never ready there
        if (Core.RenderGate.Active) return set;
        // the shared materials are made here, on the main thread
        _ = (BodyMaterial, GlassMaterial);
        TrafficWorker.Run(TrafficCars.Models[TrafficCars.ModelOf(look)].Name, () => Build(set));
        return set;
    }

    /// <summary>As <see cref="For"/>, built before it returns: the model viewer, a check.</summary>
    public static CarLevelSet Now(ushort look)
    {
        var set = For(look);
        // the worker has it: two builds of one model at a time would share its triangles
        while (!set.Ready && !set.Dropped && !TrafficWorker.Idle)
        {
            RenderingServer.ForceSync();
            System.Threading.Thread.Sleep(1);
        }
        if (!set.Ready) { set = new CarLevelSet { Look = set.Look, For = set.For }; Build(set); }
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

    private static readonly Dictionary<(int, (Styles.VisualStyle, bool)), CarTriangles> Sources = new();

    /// <summary>The paint a model is built in, found again in its vertices: a colour nothing on a car has.</summary>
    private static readonly Color Marker = new(1f, 0f, 0.8f);
    private static readonly Color MarkerLinear = Marker.SrgbToLinear();

    private static CarCorner Split(Vector3 at, Vector3 n, Color c)
    {
        // the marker, or a shade of it
        if (c.R > 0.06f && c.G < c.R * 0.06f + 0.006f && Mathf.Abs(c.B / c.R - MarkerLinear.B) < 0.06f)
            return new CarCorner(at, n, new Color(0f, 0f, 0f), c.R);
        return new CarCorner(at, n, c, 0f);
    }

    /// <param name="turn">Turned about its own origin first (rad about X): pop-up lamps that tip up.</param>
    private static void Take(CarTriangles to, List<CarCorner> solid, List<CarCorner> glass, ArrayMesh? mesh, Vector3 offset, float turn = 0f)
    {
        var basis = new Basis(Vector3.Right, turn);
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
                into.Add(Split(basis * at[i] + offset, normals is { Length: > 0 } ? basis * normals[i] : CarTriangles.NoNormal, colours is { Length: > 0 } ? colours[i] : Colors.White));
        }
    }

    private static CarTriangles? SourceOf(int model, (Styles.VisualStyle, bool) style)
    {
        if (Sources.TryGetValue((model, style), out var done)) return done;
        CarTriangles src;
        using (TrafficWorker.Hold()) src = Read(model);
        // the builder reads the style itself, here on a worker: a restyle meanwhile mixes two
        if (Current != style) return null;
        src.Simplify();
        return Sources[(model, style)] = src;
    }

    private static CarTriangles Read(int model)
    {
        var m = TrafficCars.Models[model];
        var src = new CarTriangles();
        var wheels = new Dictionary<ArrayMesh, List<CarCorner>>();
        if (m.Car is { } car)
        {
            // the everyday car of the model: one colour, no rally wing or scoop, driven on the right
            var look = car.Body with
            {
                Paint = Marker, Lower = null, Bonnet = null, LeftHandDrive = true, Hydraulics = false, Scoop = false,
                Wing = car.Body.Shape == BodyShape.Sedan ? WingSize.None : car.Body.Wing,
            };
            var p = CarMeshBuilder.Build(look, car.FrontAxle + car.RearAxle, null);
            var down = Vector3.Up * -p.Drop;
            void Part(ArrayMesh? mesh, Vector3 at) => Take(src, src.Solid, src.Glass, mesh, at + down);
            Part(p.Body, Vector3.Zero);
            foreach (var door in p.Doors) Part(door.Mesh, door.Hinge);
            if (p.Top is { } top) Part(top.Mesh, top.Pivot);
            if (p.Windows is { } windows) Part(windows.Mesh, windows.Pivot);
            if (p.Flaps is { } flaps) Pods(src, flaps, p.FlapTurn);
            Part(p.Cabin.Interior, Vector3.Zero);
            Part(p.Cabin.Instruments, Vector3.Zero);
            Part(p.Cabin.SteeringWheel.Mesh, p.Cabin.SteeringWheel.Pivot);
            foreach (var pedal in p.Cabin.Pedals) Part(pedal.Mesh, pedal.Pivot);
            Take(src, src.Head, src.Head, p.Head, down);
            Take(src, src.Tail, src.Tail, p.Tail, down);
            for (int i = 0; i < 4; i++)
            {
                bool front = i < 2;
                var tris = Wheel(front ? p.FrontWheel ?? p.Wheel : p.Wheel);
                src.Wheels.Add((tris, new Vector3(i % 2 == 0 ? -p.HalfTrack : p.HalfTrack, front ? p.FrontWheelRadius ?? p.WheelRadius : p.WheelRadius,
                    front ? -p.FrontAxleZ : -p.RearAxleZ)));
            }
            if (p.Real)
            {
                var far = CarMeshBuilder.Distant(look, car.FrontAxle + car.RearAxle);
                var coarse = src.Coarse = new CarTriangles();
                Take(coarse, coarse.Solid, coarse.Glass, far.Body, down);
                Take(coarse, coarse.Head, coarse.Head, far.Head, down);
                Take(coarse, coarse.Tail, coarse.Tail, far.Tail, down);
                if (far.Flaps is { } pods) Pods(coarse, pods, far.FlapTurn);
                var wheel = Wheel(far.Wheel);
                foreach (var (_, hub) in src.Wheels) coarse.Wheels.Add((wheel, hub));
            }
            void Pods(CarTriangles to, HingedPart part, float turn)
            {
                Take(to, to.Solid, to.Glass, part.Mesh, part.Pivot + down, turn);
                Take(to, to.Head, to.Head, part.Lamp, part.Pivot + down, turn);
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
                src.Wheels.Add((Wheel(w.Mesh), w.Hub + to));
            }
            if (p.Real)
            {
                var far = m.Heavy.Class == HeavyClass.Pickup ? RealUte.Pickup(spec, 0, 0f, RealFineness.Far) : RealUte.GClass(spec, 0, 0f, RealFineness.Far);
                var coarse = src.Coarse = new CarTriangles();
                Take(coarse, coarse.Solid, coarse.Glass, far.Body, to);
                Take(coarse, coarse.Head, coarse.Head, far.Head, to);
                Take(coarse, coarse.Tail, coarse.Tail, far.Tail, to);
                foreach (var w in far.Wheels) coarse.Wheels.Add((Wheel(w.Mesh), w.Hub + to));
            }
        }
        return src;

        // wheels of one mesh share its triangles
        List<CarCorner> Wheel(ArrayMesh mesh)
        {
            if (wheels.TryGetValue(mesh, out var tris)) return tris;
            wheels[mesh] = tris = new List<CarCorner>();
            Take(src, tris, tris, mesh, Vector3.Zero);
            return tris;
        }
    }

    // ---- meshes ---------------------------------------------------------------------------------------------------------

    private static void Build(CarLevelSet set)
    {
        var src = Current == set.For ? SourceOf(TrafficCars.ModelOf(set.Look), set.For) : null;
        if (src == null) { set.Dropped = true; return; }
        var paint = TrafficCars.Colours[TrafficCars.PaintOf(set.Look)].SrgbToLinear();
        using var hold = TrafficWorker.Hold();
        var near = new ArrayMesh();
        Surface(src, near, src.Solid, paint, src.Lit, BodyMaterial);
        Surface(src, near, src.Glass, paint, false, GlassMaterial);
        set.Body[Near] = near;
        set.Body[Mid] = Surface(src, new ArrayMesh(), src.Mid, paint, src.Lit, BodyMaterial);
        set.Body[Far] = Surface(src, new ArrayMesh(), src.Far, paint, src.Lit, BodyMaterial);
        set.Body[Speck] = Surface(src, new ArrayMesh(), src.Speck, paint, src.Lit, BodyMaterial);
        set.Lamps[Near] = Surface(src, new ArrayMesh(), src.LampsReal, paint, false, null);
        set.Lamps[Mid] = src.Coarse == null ? set.Lamps[Near] : Surface(src, new ArrayMesh(), src.LampsMid, paint, false, null);
        set.Lamps[Far] = set.Lamps[Speck] = Surface(src, new ArrayMesh(), src.LampsFar, paint, false, null);
        set.Wheels = src.Wheels.GroupBy(w => w.Tris)
            .Select(g => (Surface(src, new ArrayMesh(), g.Key, paint, src.Lit, BodyMaterial), g.Select(w => w.Hub).ToArray())).ToArray();
        (set.Seat, set.SeatOffset) = (src.Seat, src.SeatOffset);
        set.Ready = true;
    }

    /// <summary>
    /// A surface in <paramref name="paint"/>. Its corners are joined and indexed once a model (<see cref="CarTriangles.Indexed"/>): a
    /// second paint only recolours them.
    /// </summary>
    private static ArrayMesh Surface(CarTriangles src, ArrayMesh mesh, List<CarCorner> tris, Color paint, bool lit, Material? material)
    {
        if (tris.Count == 0) return mesh;
        if (!src.Indexed.TryGetValue(tris, out var done)) src.Indexed[tris] = done = new CarSurface(tris);
        var colours = new Color[done.Corners.Length];
        for (int i = 0; i < colours.Length; i++)
        {
            var c = done.Corners[i];
            colours[i] = new Color(c.Rest.R + c.Paint * paint.R, c.Rest.G + c.Paint * paint.G, c.Rest.B + c.Paint * paint.B, c.Rest.A);
        }
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = done.At;
        arrays[(int)Mesh.ArrayType.Color] = colours;
        if (lit) arrays[(int)Mesh.ArrayType.Normal] = done.Normals;
        if (material == null) arrays[(int)Mesh.ArrayType.TexUV] = done.Lamps;
        arrays[(int)Mesh.ArrayType.Index] = done.Index;
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        if (material != null) mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, material);
        return mesh;
    }
}

/// <summary>One surface's corners joined where they are the same, whatever the paint.</summary>
public sealed class CarSurface
{
    public readonly CarCorner[] Corners;
    public readonly Vector3[] At, Normals;
    public readonly Vector2[] Lamps;
    public readonly int[] Index;

    public CarSurface(List<CarCorner> tris)
    {
        var ids = new Dictionary<CarCorner, int>(tris.Count);
        Index = new int[tris.Count];
        for (int i = 0; i < tris.Count; i++)
        {
            if (!ids.TryGetValue(tris[i], out int id)) ids[tris[i]] = id = ids.Count;
            Index[i] = id;
        }
        Corners = new CarCorner[ids.Count];
        foreach (var (corner, id) in ids) Corners[id] = corner;
        At = Array.ConvertAll(Corners, c => c.At);
        Normals = Array.ConvertAll(Corners, c => c.Normal);
        Lamps = Array.ConvertAll(Corners, c => new Vector2(c.Lamp, 0f));
    }
}

public sealed partial class CarTriangles
{
    /// <summary>The driver's seat, in the car's own frame, and where that lies in this one.</summary>
    public DriverSeat? Seat;
    public Vector3 SeatOffset;
    /// <summary>Its surfaces, joined and indexed for every paint.</summary>
    internal readonly Dictionary<List<CarCorner>, CarSurface> Indexed = new();
}
