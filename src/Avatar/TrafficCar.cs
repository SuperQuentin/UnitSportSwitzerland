using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Styles;

namespace UnitSport.Avatar;

/// <summary>
/// A car of the AI traffic (#2746), the client's own (<c>World/Traffic</c>) or the server's (<c>World/TrafficView</c>): the player's
/// model at the level its size on screen asks for (<see cref="CarLevels"/>), its lamps, and near the camera its turning wheels and its
/// driver. Its box is the model's own size and there at once; the meshes come when a worker has built them. Two mesh instances a
/// car wherever it is, their mesh swapped at a level; nothing is built or allocated per frame.
/// </summary>
public sealed class TrafficCar
{
    private static readonly StringName LampsLit = "lamps_lit";
    private static ShaderMaterial? _lampMaterial;
    private static ShaderMaterial LampMaterial => _lampMaterial ??= new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/traffic_lamps.gdshader") };

    /// <summary>A level is kept this share past where it was taken, so a car keeping pace at a switch does not flicker.</summary>
    private const float Keep = 0.06f;
    private const float TailDim = 0.42f, TailBraking = 1f;
    /// <summary>Slowing by this much (m/s²) lights the brake lamps; they stay lit at least <see cref="BrakeHold"/> s.</summary>
    private const float BrakesAt = 0.9f, BrakeHold = 0.35f;

    /// <summary>What stands in the scene: the solid body its meshes hang on. No script on it, one would be called at every move.</summary>
    public AnimatableBody3D Node { get; } = new() { SyncToPhysics = false };
    private MeshInstance3D _body = null!, _lamps = null!;
    private MeshInstance3D? _driver;
    private CarLevelSet _set = null!;
    private int _level = -1;
    private Node3D? _nearParts;
    /// <summary>One draw for the wheels of one mesh, an instance a wheel.</summary>
    private MultiMesh[] _wheels = Array.Empty<MultiMesh>();
    private float _spin, _brake;
    private Vector4 _lit = new(-1f, 0f, 0f, 0f);
    private float _phase;

    /// <summary>What it looks like (<see cref="TrafficCars.Look"/>).</summary>
    public ushort Look { get; private set; }
    /// <summary>The level drawn, -1 while its meshes are being built.</summary>
    public int Level => _level;
    /// <summary>For checks: its brake lamps, and its left and right indicators, are on.</summary>
    public (bool Brake, bool Left, bool Right) Lit => (_lit.Y >= TailBraking, _lit.Z > 0f, _lit.W > 0f);

    /// <summary>A car wearing <paramref name="look"/>, drawn to <paramref name="drawn"/> m, <paramref name="roll"/> (any number) for its driver and its blink.</summary>
    public static TrafficCar Create(ushort look, float drawn, uint roll)
    {
        var m = TrafficCars.Models[TrafficCars.ModelOf(look)];
        var car = new TrafficCar { Look = look, _set = CarLevels.For(look), _phase = 1f + (roll >> 8 & 63) / 128f, _tick = roll };
        car._body = new MeshInstance3D { Name = "Body", VisibilityRangeEnd = drawn };
        car._lamps = new MeshInstance3D { Name = "Lamps", MaterialOverride = LampMaterial, VisibilityRangeEnd = drawn, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        car.Node.AddChild(ZoomRanges.Track(car._body));
        car.Node.AddChild(ZoomRanges.Track(car._lamps));
        // from under the bumper to the roof, as long and as wide as the model
        const float under = 0.18f;
        car.Node.AddChild(new CollisionShape3D
        {
            Shape = new BoxShape3D { Size = new Vector3(m.Width, m.Height - under, m.Length) },
            Position = new Vector3(0f, (m.Height + under) * 0.5f, (m.Back - m.Front) * 0.5f),
        });
        car.LightUp(new Vector4(1f, TailDim, 0f, 0f));
        return car;
    }

    private uint _tick;
    private bool _lampsShown = true;

    /// <summary>The sun is well up (or there is no clock: a viewer).</summary>
    private static bool BroadDay => World.DayNight.Instance is not { SunElevationDeg: < 5f };

    /// <summary>
    /// This tick, after it was put in its place: its level by its distance from the view, its wheels rolled on, its lamps by how it
    /// drives. <paramref name="turn"/> is where it indicates: -1 left, 1 right, 0 neither.
    /// </summary>
    public void Drive(Vector3 at, float dt, float speed, float accel, int turn)
    {
        bool slowing = accel < -BrakesAt && speed > 0.2f || speed < 0.15f;
        _brake = slowing ? BrakeHold : Mathf.Max(0f, _brake - dt);
        LightUp(new Vector4(1f, _brake > 0f ? TailBraking : TailDim, turn < 0 ? _phase : 0f, turn > 0 ? _phase : 0f));

        if (_set.For != CarLevels.Current || _set.Dropped)
        {
            // another style: its wheels and driver too
            (_set, _level) = (CarLevels.For(Look), -1);
            UndressNear();
        }
        if (!_set.Ready) return;
        // far away its level can wait a few ticks
        if (_level >= CarLevels.Far && (++_tick & 3) != 0) return;
        float d = LodScale.ViewPosition.DistanceTo(at) / LodScale.At(at, 3f);
        int level = _level < 0 ? CarLevels.Speck : _level;
        while (level > 0 && d < CarLevels.Until[level - 1] * (1f - (_level < 0 ? 0f : Keep))) level--;
        while (level < CarLevels.Speck && d > CarLevels.Until[level]) level++;
        if (level != _level) Take(level);
        // a lamp of a speck is under a pixel: a draw for it only where it shines
        bool lamps = level < CarLevels.Speck || !BroadDay;
        if (lamps != _lampsShown) _lamps.Visible = _lampsShown = lamps;
        // whoever sits in it is asked for on the way, and takes a few frames to make
        if (level <= CarLevels.Mid && _driver is not { Mesh: not null } && _set.Seat is { } seat
            && TrafficDrivers.Seated(TrafficCars.ModelOf(Look), seat, TrafficCars.DriverOf(Look)) is { } person && _driver != null)
            _driver.Mesh = person;
        if (_nearParts != null && speed > 0.01f && LodScale.InCone(at, 3f))
        {
            _spin = Mathf.PosMod(_spin + speed * dt, 1000f);
            TurnWheels();
        }
    }

    private void TurnWheels()
    {
        for (int i = 0; i < _wheels.Length; i++)
        {
            var hubs = _set.Wheels[i].Hubs;
            // rolling to −Z turns the top forward: a negative turn about +X
            for (int k = 0; k < hubs.Length; k++)
                _wheels[i].SetInstanceTransform(k, new Transform3D(new Basis(Vector3.Right, -_spin / hubs[k].Y), hubs[k]));
        }
    }

    private void Take(int level)
    {
        _level = level;
        _body.Mesh = _set.Body[level];
        _lamps.Mesh = _set.Lamps[level];
        if (level == CarLevels.Near)
        {
            if (_nearParts == null) DressNear();
        }
        // not only hidden: a hidden node is still moved with its car every tick
        else if (_nearParts != null) UndressNear();
    }

    private void UndressNear()
    {
        _nearParts?.QueueFree();
        (_nearParts, _driver, _wheels) = (null, null, Array.Empty<MultiMesh>());
    }

    private void DressNear()
    {
        _nearParts = new Node3D { Name = "Near" };
        _wheels = new MultiMesh[_set.Wheels.Length];
        for (int i = 0; i < _wheels.Length; i++)
        {
            var (mesh, hubs) = _set.Wheels[i];
            _wheels[i] = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = mesh, InstanceCount = hubs.Length };
            var node = new MultiMeshInstance3D { Name = $"Wheels{i}", Multimesh = _wheels[i] };
            _nearParts.AddChild(node);
            // a film shows them (standing: it keeps an instancer as it was announced)
            Movie.ReplayWatch.Instanced(node);
        }
        TurnWheels();
        if (_set.Seat is { } seat)
            _nearParts.AddChild(_driver = new MeshInstance3D
            {
                Name = "Driver", Mesh = TrafficDrivers.Seated(TrafficCars.ModelOf(Look), seat, TrafficCars.DriverOf(Look)), Position = _set.SeatOffset,
                MaterialOverride = HumanMeshBuilder.FigureMaterial(), CastShadow = ShadowOff,
            });
        Node.AddChild(_nearParts);
    }

    private const GeometryInstance3D.ShadowCastingSetting ShadowOff = GeometryInstance3D.ShadowCastingSetting.Off;

    private void LightUp(Vector4 lit)
    {
        if (lit == _lit) return;
        _lit = lit;
        _lamps.SetInstanceShaderParameter(LampsLit, lit);
    }

    /// <summary>
    /// (#2917, #3546) Every traffic model with each of its drivers (--models): how far the driver's hair stays under the roof, the
    /// least gap over the hair's top, printed per driver; a hair through the roof shows as a negative gap.
    /// </summary>
    [Core.Showcase("Traffic", "Driver under the roof")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseRoofs()
    {
        for (int i = 0; i < TrafficCars.Models.Length; i++)
        {
            int model = i;
            yield return ($"{TrafficCars.Models[model].Name} drivers", () =>
            {
                var root = new Node3D();
                for (int d = 0; d < TrafficCars.Drivers; d++)
                {
                    ushort look = TrafficCars.Look(model, TrafficCars.PaintsOf(TrafficCars.Models[model])[0], d);
                    var set = CarLevels.Now(look);
                    var car = Create(look, 0f, (uint)d);
                    car._set = set;
                    if (set.Seat is { } seat)
                    {
                        var driver = TrafficDrivers.Now(model, seat, d);
                        float gap = TrafficDrivers.RoofGap(set.Body[CarLevels.Near], driver, set.SeatOffset);
                        GD.Print(System.FormattableString.Invariant(
                            $"[trafficcars] {TrafficCars.Models[model].Name} driver {d} (person {TrafficCars.PersonOf(model, d)}): {gap * 100f:F0} cm over the hair{(gap < 0f ? " THROUGH THE ROOF" : "")}"));
                    }
                    car.Take(CarLevels.Near);
                    car.Node.Position = new Vector3(d * 2.6f, 0f, 0f);
                    root.AddChild(car.Node);
                }
                return root;
            });
        }
    }

    /// <summary>Every traffic model: as a player meets it near, then each level beside it, its triangles in the name (--models).</summary>
    [Core.Showcase("Traffic", "Traffic car")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseLevels()
    {
        string[] names = { "near", "mid", "far", "speck" };
        for (int i = 0; i < TrafficCars.Models.Length; i++)
        {
            int model = i;
            var paints = TrafficCars.PaintsOf(TrafficCars.Models[i]);
            ushort look = TrafficCars.Look(i, paints[i % paints.Length]);
            for (int l = 0; l < CarLevels.Count; l++)
            {
                int level = l;
                yield return ($"{TrafficCars.Models[model].Name} {names[level]}", () =>
                {
                    var set = CarLevels.Now(look);
                    GD.Print($"[trafficcars] {TrafficCars.Models[model].Name} {names[level]}: {set.Triangles(level)} triangles");
                    var car = Create(look, 0f, (uint)model * 977u);
                    car._set = set;
                    if (set.Seat is { } seat) TrafficDrivers.Now(model, seat, 0);
                    car.Take(level);
                    // braking and indicating right, so every lamp shows
                    car.LightUp(new Vector4(1f, TailBraking, 0f, 1f));
                    return car.Node;
                });
            }
        }
    }
}

/// <summary>
/// The people at the traffic's wheels (#2746), drawn as plain meshes (no bones). A few people for every model: a person is two skins to
/// build, a seat only a pose. Made on the main thread (the figures' caches are its own), a step a drawn frame, as their car comes nearer.
/// </summary>
public static class TrafficDrivers
{
    /// <summary>
    /// (#2917, #3546) A seated person's hair under a car's roof: the tall styles (a crest, spikes, a topknot, tails high on the
    /// sides, a quiff) came through the roof of the lower cars. At the wheel they wear a low style of the same kind instead.
    /// </summary>
    public static HumanPalette UnderRoof(HumanPalette p) => p.Appearance.Hair switch
    {
        HairStyle.Mohawk or HairStyle.Spiky or HairStyle.Quiff => p.With(p.Appearance with { Hair = HairStyle.Short }),
        HairStyle.PunkBeehive => p.With(p.Appearance with { Hair = HairStyle.Bun }),
        HairStyle.Twintails => p.With(p.Appearance with { Hair = HairStyle.Ponytail }),
        _ => p,
    };
    private static readonly Dictionary<(int, int, (VisualStyle, bool)), ArrayMesh?> Meshes = new();
    private static readonly Queue<((int, int, (VisualStyle, bool)) Key, DriverSeat Seat)> Asked = new();
    private static ((int, int, (VisualStyle, bool)) Key, DriverFigure Figure, ArrayMesh Mesh, int Step)? _making;
    private static ulong _steppedAt = ulong.MaxValue;

    /// <summary>The driver of a car, or null while being made: the first to ask puts it in the queue, every one who asks moves that on.</summary>
    public static ArrayMesh? Seated(int model, DriverSeat seat, int driver)
    {
        var key = (model, driver & 3, CarLevels.Current);
        if (!Meshes.TryGetValue(key, out var mesh))
        {
            Meshes[key] = null;
            Asked.Enqueue((key, seat));
        }
        if (mesh != null) return mesh;
        ulong frame = Engine.GetProcessFrames();
        if (_steppedAt != frame) Step();
        _steppedAt = frame;
        return null;
    }

    /// <summary>The same, made at once: the model viewer.</summary>
    /// <summary>
    /// (#2917) The least height (m) between a seated driver's hair and the body over it: over each of the driver's points in its
    /// top 20 cm, the highest of the body's triangles straight above that point. Negative: the hair comes through. +inf with
    /// nothing above (an open car).
    /// </summary>
    public static float RoofGap(ArrayMesh? body, ArrayMesh driver, Vector3 seatOffset)
    {
        if (body is null) return float.PositiveInfinity;
        var tris = new List<(Vector3 A, Vector3 B, Vector3 C)>();
        for (int s = 0; s < body.GetSurfaceCount(); s++)
        {
            var arrays = body.SurfaceGetArrays(s);
            var v = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var ix = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
            if (ix.Length == 0) for (int k = 0; k + 2 < v.Length; k += 3) tris.Add((v[k], v[k + 1], v[k + 2]));
            else for (int k = 0; k + 2 < ix.Length; k += 3) tris.Add((v[ix[k]], v[ix[k + 1]], v[ix[k + 2]]));
        }
        var points = new List<Vector3>();
        float top = float.MinValue;
        for (int s = 0; s < driver.GetSurfaceCount(); s++)
            foreach (var p in driver.SurfaceGetArrays(s)[(int)Mesh.ArrayType.Vertex].AsVector3Array())
            {
                var q = p + seatOffset;
                points.Add(q);
                top = Mathf.Max(top, q.Y);
            }
        float gap = float.PositiveInfinity;
        foreach (var q in points)
        {
            if (q.Y < top - 0.2f) continue;
            float over = float.NegativeInfinity;
            foreach (var (a, b, c) in tris)
                if (HeightAt(a, b, c, q.X, q.Z) is { } y && y > q.Y - 0.3f) over = Mathf.Max(over, y);
            if (over > float.NegativeInfinity) gap = Mathf.Min(gap, over - q.Y);
        }
        return gap;
    }

    /// <summary>The height of triangle abc over (x, z), or null when (x, z) is outside it seen from above.</summary>
    private static float? HeightAt(Vector3 a, Vector3 b, Vector3 c, float x, float z)
    {
        float d = (b.Z - c.Z) * (a.X - c.X) + (c.X - b.X) * (a.Z - c.Z);
        if (Mathf.Abs(d) < 1e-8f) return null;
        float u = ((b.Z - c.Z) * (x - c.X) + (c.X - b.X) * (z - c.Z)) / d;
        float v = ((c.Z - a.Z) * (x - c.X) + (a.X - c.X) * (z - c.Z)) / d;
        float w = 1f - u - v;
        if (u < 0f || v < 0f || w < 0f) return null;
        return u * a.Y + v * b.Y + w * c.Y;
    }

    public static ArrayMesh Now(int model, DriverSeat seat, int driver)
    {
        ArrayMesh? mesh;
        while ((mesh = Seated(model, seat, driver)) == null) Step();
        return mesh;
    }

    private static void Step()
    {
        if (_making is not var (key, figure, mesh, step))
        {
            if (!Asked.TryDequeue(out var next)) return;
            // another style by now: the skins are the new one's
            if (next.Key.Item3 != CarLevels.Current) { Meshes.Remove(next.Key); return; }
            var palette = UnderRoof(StreetPeople.Adult(TrafficCars.PersonOf(next.Key.Item1, next.Key.Item2)).Look.Palette);
            _making = (next.Key, new DriverFigure(palette, next.Seat, HumanMeshBuilder.FigureMaterial(), finest: HumanMeshBuilder.RealLight), new ArrayMesh(), 0);
            return;
        }
        var part = step == 0 ? figure.Body : figure.Head;
        var baked = part.Baked();
        for (int s = 0; s < baked.GetSurfaceCount(); s++)
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, baked.SurfaceGetArrays(s), null, null, baked.SurfaceGetFormat(s));
        if (step == 0) { _making = (key, figure, mesh, 1); return; }
        figure.Body.Free();
        figure.Head.Free();
        _making = null;
        Meshes[key] = mesh;
    }
}
