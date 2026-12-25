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
public partial class TrafficCar : AnimatableBody3D
{
    private static readonly StringName LampsLit = "lamps_lit";
    private static ShaderMaterial? _lampMaterial;
    private static ShaderMaterial LampMaterial => _lampMaterial ??= new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/traffic_lamps.gdshader") };

    /// <summary>A level is kept this share past where it was taken, so a car keeping pace at a switch does not flicker.</summary>
    private const float Keep = 0.06f;
    private const float TailDim = 0.42f, TailBraking = 1f;
    /// <summary>Slowing by this much (m/s²) lights the brake lamps; they stay lit at least <see cref="BrakeHold"/> s.</summary>
    private const float BrakesAt = 0.9f, BrakeHold = 0.35f;

    private MeshInstance3D _body = null!, _lamps = null!;
    private CarLevelSet _set = null!;
    private int _level = -1;
    private Node3D? _nearParts;
    private MeshInstance3D[] _wheels = Array.Empty<MeshInstance3D>();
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
        var car = new TrafficCar { SyncToPhysics = false, Look = look, _set = CarLevels.For(look), _phase = 1f + (roll >> 8 & 63) / 128f, _roll = roll };
        car._body = new MeshInstance3D { Name = "Body", VisibilityRangeEnd = drawn };
        car._lamps = new MeshInstance3D { Name = "Lamps", MaterialOverride = LampMaterial, VisibilityRangeEnd = drawn, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        car.AddChild(ZoomRanges.Track(car._body));
        car.AddChild(ZoomRanges.Track(car._lamps));
        // from under the bumper to the roof, as long and as wide as the model
        const float under = 0.18f;
        car.AddChild(new CollisionShape3D
        {
            Shape = new BoxShape3D { Size = new Vector3(m.Width, m.Height - under, m.Length) },
            Position = new Vector3(0f, (m.Height + under) * 0.5f, (m.Back - m.Front) * 0.5f),
        });
        car.LightUp(new Vector4(1f, TailDim, 0f, 0f));
        return car;
    }

    private uint _roll;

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
        float d = LodScale.ViewPosition.DistanceTo(at) / LodScale.At(at, 3f);
        int level = _level < 0 ? CarLevels.Speck : _level;
        while (level > 0 && d < CarLevels.Until[level - 1] * (1f - (_level < 0 ? 0f : Keep))) level--;
        while (level < CarLevels.Speck && d > CarLevels.Until[level]) level++;
        if (level != _level) Take(level);
        if (_nearParts is { Visible: true } && speed > 0.01f)
        {
            _spin = Mathf.PosMod(_spin + speed * dt, 1000f);
            for (int i = 0; i < _wheels.Length; i++)
            {
                var hub = _set.Wheels[i].Hub;
                // rolling to −Z turns the top forward: a negative turn about +X; the left wheels are the right ones turned round
                _wheels[i].Transform = new Transform3D(new Basis(Vector3.Right, -_spin / hub.Y), hub);
            }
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
            _nearParts!.Visible = true;
        }
        else if (_nearParts != null)
        {
            if (level == CarLevels.Mid) _nearParts.Visible = false;
            else UndressNear();
        }
    }

    private void UndressNear()
    {
        _nearParts?.QueueFree();
        (_nearParts, _wheels) = (null, Array.Empty<MeshInstance3D>());
    }

    private void DressNear()
    {
        _nearParts = new Node3D { Name = "Near" };
        _wheels = new MeshInstance3D[_set.Wheels.Length];
        for (int i = 0; i < _wheels.Length; i++)
            _nearParts.AddChild(_wheels[i] = new MeshInstance3D { Mesh = _set.Wheels[i].Mesh, Position = _set.Wheels[i].Hub });
        if (_set.Seat is { } seat)
            _nearParts.AddChild(new MeshInstance3D
            {
                Name = "Driver", Mesh = TrafficDrivers.Seated(TrafficCars.ModelOf(Look), seat, _roll), Position = _set.SeatOffset,
                MaterialOverride = HumanMeshBuilder.FigureMaterial(), CastShadow = ShadowOff,
            });
        AddChild(_nearParts);
    }

    private const GeometryInstance3D.ShadowCastingSetting ShadowOff = GeometryInstance3D.ShadowCastingSetting.Off;

    private void LightUp(Vector4 lit)
    {
        if (lit == _lit) return;
        _lit = lit;
        _lamps.SetInstanceShaderParameter(LampsLit, lit);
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
                    car.Take(level);
                    // braking and indicating right, so every lamp shows
                    car.LightUp(new Vector4(1f, TailBraking, 0f, 1f));
                    return car;
                });
            }
        }
    }
}

/// <summary>The people at the traffic's wheels (#2746): a few looks a model, seated once and drawn as plain meshes (no bones).</summary>
public static class TrafficDrivers
{
    /// <summary>How many different drivers a model has.</summary>
    private const int Looks = 4;
    private static readonly Dictionary<(int, int, (VisualStyle, bool)), ArrayMesh> Meshes = new();

    public static ArrayMesh Seated(int model, DriverSeat seat, uint roll)
    {
        int who = (int)(roll % Looks);
        var key = (model, who, CarLevels.Current);
        if (Meshes.TryGetValue(key, out var mesh)) return mesh;
        // others in another model: 40 grown-ups to choose from
        var palette = StreetPeople.Adult(model * 7 + who * 11).Look.Palette;
        var figure = new DriverFigure(palette, seat, HumanMeshBuilder.FigureMaterial());
        mesh = new ArrayMesh();
        foreach (var part in new[] { figure.Body, figure.Head })
        {
            var baked = part.Baked();
            for (int s = 0; s < baked.GetSurfaceCount(); s++)
                mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, baked.SurfaceGetArrays(s), null, null, baked.SurfaceGetFormat(s));
        }
        figure.Body.Free();
        figure.Head.Free();
        return Meshes[key] = mesh;
    }
}
