using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Player;
using UnitSport.Styles;

namespace UnitSport.Avatar;

/// <summary>
/// A cyclist of the traffic (#2746): one of the player's bicycles (<see cref="BicycleCatalog"/>) with one of the street's people on it.
/// Near the view the bike's own meshes, cranks that turn and a skinned rider posed by its bones; further off a few baked pedalling
/// frames of that same rider and bike, thinned by welding (a flipbook, as the walkers past 40 m). Its node's origin is on the ground
/// between the wheels, −Z forward. In the realistic styles (#309) the rider is the light figure, and further off its own coarsest mesh in the
/// figures' material beside the thinned bike: welded, its hair cards would be a lump and its skin and cloth flat colours. Nothing is built per frame: at most one frame is baked a tick, once per look.
/// </summary>
public partial class TrafficRider : Node3D
{
    /// <summary>How many riders there are, each its own person on a bike of the catalogue in turn.</summary>
    public const int Looks = 12;
    /// <summary>Where the skinned rider ends, where the finer frames do (m at the walking view).</summary>
    private const float SkinnedTo = 40f, MidTo = 110f;
    /// <summary>Within this it is posed every tick, past it at <see cref="PoseHz"/>.</summary>
    private const float SmoothTo = 15f, PoseHz = 12f;
    private const int Frames = 6, CrankSteps = 32;
    /// <summary>Metres a turn of the cranks takes a rider in the traffic.</summary>
    private const float Development = 5f;

    /// <summary>A bicycle's meshes, shared by every look that rides it.</summary>
    private sealed class BikeMeshes
    {
        public ArrayMesh? Bike;
        public readonly ArrayMesh?[] Cranks = new ArrayMesh?[CrankSteps];
        /// <summary>For the far frames in the realistic styles (#2952): the bike without its wheels, to be welded, and those as they are, mid and far.</summary>
        public ArrayMesh? Bare, MidWheels, FarWheels;
        public (VisualStyle, bool) For;
    }

    private static readonly BikeMeshes?[] Bikes = new BikeMeshes?[BicycleCatalog.All.Length];

    private sealed class Look
    {
        public required FigureLook Person;
        public required BikeFrame Frame;
        public required BikePalette Bike;
        public required BikeMeshes Meshes;
        /// <summary>The rider's bones at each step of the cranks, kept once solved.</summary>
        public readonly Transform3D[]?[] Poses = new Transform3D[]?[CrankSteps];
        public readonly ArrayMesh?[] Mid = new ArrayMesh?[Frames], Far = new ArrayMesh?[Frames];
        public int Baked;
        public volatile bool Ready;
        /// <summary>The style it was made in: the realistic ones have people of their own (#309).</summary>
        public (VisualStyle, bool) For;
    }

    private static readonly Look?[] Made = new Look?[Looks];
    private static ulong _bakedAt = ulong.MaxValue, _cranksAt = ulong.MaxValue;

    private Look _look = null!;
    private int _index;
    private MeshInstance3D _far = null!;
    // only near: a hidden node still moves with its body every tick
    private MeshInstance3D? _bike, _cranks;
    private SkinnedFigure? _rider;
    private bool _posed;
    private float _crank, _posedAgo = 1f;
    private int _crankShown = -1, _frameShown = -1, _level = -1;

    public static TrafficRider Create(int look, float drawn)
    {
        var r = new TrafficRider { Name = "Rider", _index = (int)((uint)look % Looks) };
        r._look = LookAt(r._index);
        r._crank = (look >> 8 & 255) / 255f * Mathf.Tau;
        r._far = new MeshInstance3D { Name = "Far", MaterialOverride = HumanMeshBuilder.Material(), Visible = false, VisibilityRangeEnd = drawn };
        r.AddChild(ZoomRanges.Track(r._far));
        return r;
    }

    private static Look LookAt(int index)
    {
        var now = CarLevels.Current;
        if (Made[index] is { } look && look.For == now) return look;
        int which = index % BicycleCatalog.All.Length;
        var spec = BicycleCatalog.All[which];
        if (Bikes[which] is not { } meshes || meshes.For != now) Bikes[which] = meshes = new BikeMeshes { For = now };
        var person = StreetPeople.Adult(index * 3 + 1).Look;
        return Made[index] = new Look
        {
            Person = new FigureLook(person.Palette, Helmet: true, Pedalling: true) { Finest = HumanMeshBuilder.RealLight, Age = person.Age }.InStyle(), Frame = BikeFrame.For(spec), Bike = spec.Look, Meshes = meshes, For = now,
        };
    }

    /// <summary>This tick, after its body was put in its place at <paramref name="at"/> (world).</summary>
    public void Ride(Vector3 at, float dt, float speed)
    {
        _crank = Mathf.PosMod(_crank + speed / Development * Mathf.Tau * dt, Mathf.Tau);
        // a headless run draws nothing (its mesh store is not for two threads, RenderGate)
        if (Core.RenderGate.Active) return;
        if (_look.For != CarLevels.Current) (_look, _level) = (LookAt(_index), -1);
        float d = LodScale.ViewPosition.DistanceTo(at) / LodScale.At(at, 2f);
        int level = d < SkinnedTo + (_level == 0 ? 3f : 0f) ? 0 : d < MidTo + (_level == 1 ? 6f : 0f) ? 1 : 2;
        // its frames come one a tick, whoever asks first; until then it is drawn as near
        if (level > 0 && !_look.Ready) { BakeOne(_look); level = 0; }
        if (level != _level) Take(level);
        if (level == 0)
        {
            if (LodScale.InCone(at, 2f)) Pose(d, dt, speed);
        }
        // past MidTo a rider is a dozen pixels high: it keeps the frame it came with
        else if (level == 1 || _frameShown < 0)
        {
            int f = Mathf.Min(Frames - 1, (int)(_crank / Mathf.Tau * Frames));
            if (f == _frameShown) return;
            _frameShown = f;
            _far.Mesh = level == 1 ? _look.Mid[f] : _look.Far[f];
        }
    }

    private void Take(int level)
    {
        _level = level;
        _frameShown = _crankShown = -1;
        _posedAgo = 1f;
        bool near = level == 0;
        _far.Visible = !near;
        // a realistic rider's far mesh carries its two materials itself
        _far.MaterialOverride = _look.Person.Real != HumanMeshBuilder.RealNone ? null : HumanMeshBuilder.Material();
        if (near)
        {
            var figure = HumanMeshBuilder.FigureMaterial();
            if (_rider == null)
            {
                AddChild(_bike = new MeshInstance3D { Name = "Bike", MaterialOverride = figure });
                AddChild(_cranks = new MeshInstance3D { Name = "Cranks", MaterialOverride = figure });
                AddChild(_rider = new SkinnedFigure { Name = "Figure", MaterialOverride = figure });
            }
            // the realistic bikes have rubber, metal and paint of their own (#2864); the nodes outlive a change of style
            _bike!.MaterialOverride = _cranks!.MaterialOverride = BikeMeshBuilder.Real ? HumanMeshBuilder.VehicleMaterial(plain: true) : figure;
            _bike.Mesh = BikeOf(_look);
            _rider.Show(_look.Person);
            _posed = false;
        }
        else if (_rider != null)
        {
            _bike!.QueueFree();
            _cranks!.QueueFree();
            _rider.QueueFree();
            (_bike, _cranks, _rider) = (null, null, null);
        }
    }

    private void Pose(float d, float dt, float speed)
    {
        _posedAgo += dt;
        if (d > SmoothTo && _posedAgo < 1f / PoseHz) return;
        int step = Mathf.Min(CrankSteps - 1, (int)(_crank / Mathf.Tau * CrankSteps));
        // standing at a light nothing moves
        if (step == _crankShown) return;
        // cranks not built yet: one a drawn frame for all the riders (a realistic one takes milliseconds), the pose waits with them
        if (_look.Meshes.Cranks[step] == null && _crankShown >= 0)
        {
            ulong now = Engine.GetProcessFrames();
            if (_cranksAt == now) return;
            _cranksAt = now;
        }
        _posedAgo = 0f;
        _crankShown = step;
        _cranks!.Mesh = CranksOf(_look, step);
        // the first pose of a figure is solved on it (its rest, its head); from then on a step known already is only set
        if (_posed && _look.Poses[step] is { } known) { _rider!.Replay(known); return; }
        HumanMeshBuilder.PoseCyclist(_rider!, _look.Frame, RidingPosition.Hoods, RidingPosition.Hoods, 1f, step * Mathf.Tau / CrankSteps, 0f, Vector3.Zero);
        _look.Poses[step] ??= _rider!.CopyBones();
        _posed = true;
    }

    private static ArrayMesh BikeOf(Look look) => look.Meshes.Bike ??= BikeMeshBuilder.Build(look.Bike, includeCranks: false, frame: look.Frame);

    private static ArrayMesh CranksOf(Look look, int step) =>
        look.Meshes.Cranks[step] ??= BikeMeshBuilder.BuildCranks(look.Bike, step * Mathf.Tau / CrankSteps, look.Frame);

    /// <summary>The next of a look's far frames: posed and read here (at most one a drawn frame), thinned on a worker.</summary>
    private static void BakeOne(Look look)
    {
        ulong now = Engine.GetProcessFrames();
        if (_bakedAt == now || look.Baked >= Frames) return;
        _bakedAt = now;
        Bake(look, look.Baked++, wait: false);
    }

    /// <summary>A weld that joins only what is in one place already.</summary>
    private static readonly Vector3 AsIs = new(0.0005f, 0.0005f, 0.0005f);

    private static void Bake(Look look, int frame, bool wait)
    {
        float crank = (frame + 0.5f) / Frames * Mathf.Tau;
        var figure = new SkinnedFigure();
        bool real = look.Person.Real != HumanMeshBuilder.RealNone;
        figure.Show(real ? look.Person with { Real = HumanMeshBuilder.RealFar } : look.Person);
        HumanMeshBuilder.PoseCyclist(figure, look.Frame, RidingPosition.Hoods, RidingPosition.Hoods, 1f, crank, 0f, Vector3.Zero);
        var posed = figure.Baked();
        var person = real ? new() : MeshThinner.Read(posed);
        var thin = figure.Skin!.Thin;
        figure.Free();
        Material? cloth = real ? HumanMeshBuilder.FigureMaterial() : null, paint = real ? HumanMeshBuilder.Material() : null;
        List<MeshThinner.Corner> midWheels = new(), farWheels = new();
        if (BikeMeshBuilder.Real)
        {
            midWheels = MeshThinner.Read(look.Meshes.MidWheels ??= BikeMeshBuilder.DistantWheels(look.Bike, look.Frame, 24));
            farWheels = MeshThinner.Read(look.Meshes.FarWheels ??= BikeMeshBuilder.DistantWheels(look.Bike, look.Frame, 14));
        }
        var bike = MeshThinner.Read(BikeMeshBuilder.Real ? look.Meshes.Bare ??= BikeMeshBuilder.DistantBike(look.Bike, look.Frame) : BikeOf(look));
        bike.AddRange(MeshThinner.Read(CranksOf(look, (int)(crank / Mathf.Tau * CrankSteps))));
        void Thin()
        {
            // a bike is thin tubes: welded across it hard, in its own plane finely, so its wheels and frame keep their lines
            look.Mid[frame] = MeshThinner.Build((person, new Vector3(0.035f, 0.035f, 0.035f)), (bike, new Vector3(0.05f, 0.022f, 0.022f)), (midWheels, AsIs));
            look.Far[frame] = MeshThinner.Build((person, new Vector3(0.12f, 0.12f, 0.12f)), (bike, new Vector3(0.3f, 0.06f, 0.06f)), (farWheels, AsIs));
            if (real)
                using (TrafficWorker.Hold())
                {
                    var worn = MeshThinner.Surfaces(posed, thin);
                    foreach (var mesh in new[] { look.Mid[frame]!, look.Far[frame]! })
                    {
                        mesh.SurfaceSetMaterial(0, paint);
                        MeshThinner.Add(mesh, worn, cloth!);
                    }
                }
            lock (look)
                if (Array.TrueForAll(look.Far, m => m != null)) look.Ready = true;
        }
        if (wait) Thin();
        else TrafficWorker.Run($"cyclist frame {frame}", Thin);
    }

    /// <summary>For the model viewer: every rider near, and the first three (one a bike) at each of their levels.</summary>
    [Core.Showcase("Traffic", "Cyclist")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseRiders()
    {
        for (int i = 0; i < Looks; i++)
        {
            int index = i;
            yield return ($"{index}", () => Shown(index, 0));
            if (i >= BicycleCatalog.All.Length) continue;
            yield return ($"{index} mid", () => Shown(index, 1));
            yield return ($"{index} far", () => Shown(index, 2));
        }
        static Node3D Shown(int index, int level)
        {
            var r = Create(index, 0f);
            r._crank = 1.2f;
            if (level > 0)
                for (int f = 0; f < Frames; f++)
                    if (r._look.Far[f] == null) Bake(r._look, f, wait: true);
            r.Take(level);
            if (level == 0) r.Pose(0f, 1f, 5f);
            else
            {
                r._far.Mesh = (level == 1 ? r._look.Mid : r._look.Far)[1];
                GD.Print($"[trafficcars] cyclist {index} {(level == 1 ? "mid" : "far")}: {CarLevels.TrianglesOf((ArrayMesh)r._far.Mesh)} triangles");
            }
            return r;
        }
    }
}

/// <summary>Thins a baked mesh by welding its corners to a grid (#2746): each triangle keeps its colour, one that folds up goes.</summary>
public static class MeshThinner
{
    public readonly record struct Corner(Vector3 At, Vector3 Normal, Color Colour);

    /// <summary>A mesh's triangles, three corners each; without a face's drawn pixels (<c>avatar.gdshaderinc</c>'s finish 11: they need its shader).</summary>
    public static List<Corner> Read(ArrayMesh mesh)
    {
        var to = new List<Corner>();
        for (int s = 0; s < mesh.GetSurfaceCount(); s++)
        {
            using var arrays = mesh.SurfaceGetArrays(s);
            var at = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var colours = arrays[(int)Mesh.ArrayType.Color].AsColorArray();
            var normals = arrays[(int)Mesh.ArrayType.Normal].VariantType == Variant.Type.Nil ? null : arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
            var index = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
            for (int i = 0; i + 2 < index.Length; i += 3)
            {
                if (Mathf.RoundToInt((1f - colours[index[i]].A) * 255f) == 11) continue;
                for (int k = 0; k < 3; k++)
                    to.Add(new Corner(at[index[i + k]], normals is { Length: > 0 } ? normals[index[i + k]] : new Vector3(0f, 0f, 1f), colours[index[i + k]] with { A = 1f }));
            }
        }
        return to;
    }

    /// <summary>
    /// A posed realistic figure's surfaces as they are, the first with only the triangles of <paramref name="thin"/>
    /// (<see cref="Real.RealThin"/>) and the vertices these use. Inside <see cref="TrafficWorker.Hold"/>.
    /// </summary>
    public static List<(Godot.Collections.Array Arrays, Mesh.ArrayFormat Format)> Surfaces(ArrayMesh posed, int[]? thin)
    {
        var to = new List<(Godot.Collections.Array, Mesh.ArrayFormat)>();
        for (int s = 0; s < posed.GetSurfaceCount(); s++)
        {
            var arrays = posed.SurfaceGetArrays(s);
            if (s == 0 && thin != null) Keep(arrays, thin);
            to.Add((arrays, posed.SurfaceGetFormat(s)));
        }
        return to;
    }

    /// <summary>Those surfaces added to <paramref name="mesh"/>, in <paramref name="material"/>.</summary>
    public static void Add(ArrayMesh mesh, List<(Godot.Collections.Array Arrays, Mesh.ArrayFormat Format)> surfaces, Material material)
    {
        foreach (var (arrays, format) in surfaces)
        {
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, null, null, format);
            mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, material);
        }
    }

    /// <summary>A surface's arrays cut down to <paramref name="triangles"/>: the vertices no triangle uses go, from every channel.</summary>
    private static void Keep(Godot.Collections.Array arrays, int[] triangles)
    {
        int count = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array().Length;
        var now = new int[count];
        Array.Fill(now, -1);
        var kept = new List<int>();
        var index = new int[triangles.Length];
        for (int i = 0; i < triangles.Length; i++)
        {
            ref int at = ref now[triangles[i]];
            if (at < 0) { at = kept.Count; kept.Add(triangles[i]); }
            index[i] = at;
        }
        for (int a = 0; a < (int)Mesh.ArrayType.Index; a++)
        {
            var v = arrays[a];
            switch (v.VariantType)
            {
                case Variant.Type.PackedVector3Array: arrays[a] = Pick(v.AsVector3Array()); break;
                case Variant.Type.PackedVector2Array: arrays[a] = Pick(v.AsVector2Array()); break;
                case Variant.Type.PackedColorArray: arrays[a] = Pick(v.AsColorArray()); break;
                case Variant.Type.PackedFloat32Array: arrays[a] = Pick(v.AsFloat32Array()); break;
                case Variant.Type.PackedByteArray: arrays[a] = Pick(v.AsByteArray()); break;
            }
        }
        arrays[(int)Mesh.ArrayType.Index] = index;

        // (a tangent is four numbers in a row, a mark as many as its format has)
        T[] Pick<T>(T[] from)
        {
            int each = from.Length / count;
            var to = new T[kept.Count * each];
            for (int i = 0; i < kept.Count; i++) Array.Copy(from, kept[i] * each, to, i * each, each);
            return to;
        }
    }

    /// <summary>Each part welded to its own grid (m), all in one mesh. Any thread.</summary>
    public static ArrayMesh Build(params (List<Corner> Tris, Vector3 Cell)[] parts)
    {
        var at = new List<Vector3>();
        var normals = new List<Vector3>();
        var colours = new List<Color>();
        var index = new List<int>();
        foreach (var (tris, cell) in parts)
        {
            // a cell's corners meet at their mean, whatever their colour, so nothing opens between two colours
            var cells = new Dictionary<Vector3I, (Vector3 Sum, int Count)>();
            Vector3I Cell(Vector3 p) => (Vector3I)(p / cell).Floor();
            foreach (var c in tris)
            {
                var key = Cell(c.At);
                cells.TryGetValue(key, out var was);
                cells[key] = (was.Sum + c.At, was.Count + 1);
            }
            var ids = new Dictionary<(Vector3I, Color), int>();
            var seen = new HashSet<(Vector3I, Vector3I, Vector3I)>();
            var sums = new List<Vector3>();
            int first = at.Count;
            for (int i = 0; i < tris.Count; i += 3)
            {
                Vector3I a = Cell(tris[i].At), b = Cell(tris[i + 1].At), c = Cell(tris[i + 2].At);
                if (a == b || b == c || a == c) continue;
                // the same three cells the same way round: one face
                if (!seen.Add(Least(a, b, c))) continue;
                for (int k = 0; k < 3; k++)
                {
                    var corner = tris[i + k];
                    var key = (k == 0 ? a : k == 1 ? b : c, corner.Colour);
                    if (!ids.TryGetValue(key, out int id))
                    {
                        ids[key] = id = at.Count;
                        var (sum, n) = cells[key.Item1];
                        at.Add(sum / n);
                        sums.Add(Vector3.Zero);
                        colours.Add(corner.Colour);
                    }
                    sums[id - first] += corner.Normal;
                    index.Add(id);
                }
            }
            foreach (var n in sums) normals.Add(n.LengthSquared() > 1e-6f ? n.Normalized() : Vector3.Up);
        }
        using var hold = TrafficWorker.Hold();
        var mesh = new ArrayMesh();
        if (index.Count == 0) return mesh;
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = at.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = normals.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = colours.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = index.ToArray();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    /// <summary>The three turned so the least comes first: the same face whichever corner it was given from.</summary>
    private static (Vector3I, Vector3I, Vector3I) Least(Vector3I a, Vector3I b, Vector3I c) =>
        a < b && a < c ? (a, b, c) : b < c ? (b, c, a) : (c, a, b);
}
