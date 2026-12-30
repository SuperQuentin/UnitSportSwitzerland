using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Player;
using UnitSport.Styles;
using UnitSport.Terrain;

namespace UnitSport.World.Ropeways;

/// <summary>
/// The lifts' carriers round the camera (#912): the lines within <see cref="DrawRange"/> m, one
/// MultiMesh per part per line, each carrier where <see cref="RopewayMotion"/> puts it on the shared
/// clock. Lines within <see cref="NearRange"/> m are posed every frame, the others every tenth.
/// Nothing is allocated per frame: the instance transforms are written in place.
///
/// <para>
/// The carriers are placed in world space from LV95 every pose, so the layer itself stays at the
/// origin: the floating origin moves every node under the world by each shift (#185), which would
/// count it twice. Each line's culling box is redone on a shift.
/// </para>
/// </summary>
public partial class RopewayLayer : Node3D, IOriginShiftAware
{
    private const float DrawRange = 3000f, NearRange = 1200f;
    private readonly RopewayService _service;
    private readonly IWorldGround _ground;
    private readonly ShaderMaterial _material;
    private readonly Dictionary<long, Drawn> _drawn = new();
    private readonly List<long> _gone = new();
    private readonly HashSet<long> _want = new();
    private double _sincePoll = double.MaxValue;
    private int _rebuilt;
    private int _frame;

    private sealed class Drawn
    {
        public required RopewayLine Line;
        public required MultiMeshInstance3D Main;
        public MultiMeshInstance3D? Bar, Box;
        /// <summary>The carrier's scale: a chair as wide as its seats, a cable car's big cabin.</summary>
        public Vector3 Scale = Vector3.One;
        public bool Near;
        // a drag lift's pieces: the height its rider stands at (NaN: nobody), how far each stem leans, how far it is let down
        public float[] Rider = [], Lean = [], Out = [];
        public double Posed;
    }

    public RopewayLayer(RopewayService service, IWorldGround ground)
    {
        Name = "RopewayLayer";
        _service = service;
        _ground = ground;
        _material = StyleKit.Material(MaterialRole.Prop);
        _material.SetShaderParameter("flicker", 0f);
    }

    /// <summary>This client's ropeways: a bottom station is what E at it outlines (#1286).</summary>
    public static RopewayLayer? Instance { get; private set; }

    public override void _EnterTree() => Instance = this;

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
    }

    /// <summary>A line's bottom station, while it stands (<see cref="LiftWorks"/>).</summary>
    public Node3D? BottomStation(long line) => LiftWorks.Instance?.Station(line, top: false);

    public override void _Process(double delta)
    {
        if (_ground.Origin is not { } origin || GetViewport()?.GetCamera3D() is not { } cam) return;
        _sincePoll += delta;
        if (_sincePoll >= 1.0)
        {
            _sincePoll = 0;
            Poll(origin, cam.GlobalPosition);
        }
        _frame++;
        Position = Vector3.Zero;
        foreach (var (_, d) in _drawn)
            if (d.Near || _frame % 10 == 0) Pose(d, origin, RopewayService.TimeOf(d.Line));
    }

    private void Poll(WorldOrigin origin, Vector3 camera)
    {
        var (e, n) = origin.ToLv95(camera);
        // the OSM details arrived and the lines were built again: drop the old ones
        if (_service.Rebuilt != _rebuilt)
        {
            _rebuilt = _service.Rebuilt;
            foreach (var (_, old) in _drawn) Free(old);
            _drawn.Clear();
        }
        _want.Clear();
        foreach (var line in _service.Near(e, n))
        {
            if (line.Goods) continue;
            double nearest = double.MaxValue;
            for (int i = 0; i < line.E.Length; i++)
                nearest = Math.Min(nearest, (line.E[i] - e) * (line.E[i] - e) + (line.N[i] - n) * (line.N[i] - n));
            // between vertices a line may pass closer: a vertex within range plus the longest span is enough
            if (nearest > (DrawRange + 500) * (DrawRange + 500)) continue;
            _want.Add(line.Key);
            if (!_drawn.TryGetValue(line.Key, out var d)) _drawn[line.Key] = d = Make(line);
            d.Near = nearest < NearRange * NearRange;
        }
        _gone.Clear();
        foreach (var (key, d) in _drawn)
            if (!_want.Contains(key)) _gone.Add(key);
        foreach (var key in _gone)
        {
            Free(_drawn[key]);
            _drawn.Remove(key);
        }
    }

    private static void Free(Drawn d)
    {
        d.Main.QueueFree();
        d.Bar?.QueueFree();
        d.Box?.QueueFree();
    }

    /// <summary>The cabin floor is 3.22 m below its grip: 1.4 high puts it at the cable car hang of 4.5 m.</summary>
    public static readonly Vector3 CableCarScale = new(2.2f, 1.4f, 2.2f), SmallCableCarScale = new(1.05f, 1.4f, 1.53f);

    private Drawn Make(RopewayLine line)
    {
        int count = RopewayMotion.Count(line);
        MultiMeshInstance3D Instance(ArrayMesh mesh)
        {
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = mesh, InstanceCount = count };
            // the carriers move every frame: a box round the whole line, or the renderer culls by the stale one
            mm.CustomAabb = Bounds(line);
            var node = new MultiMeshInstance3D { Multimesh = mm, MaterialOverride = _material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            AddChild(node);
            return node;
        }
        var main = Instance(line.Kind switch
        {
            RopewayKind.Chair => ChairMeshBuilder.Mesh(line.Seats, line.Heating),
            RopewayKind.Gondola or RopewayKind.CableCar => RopewayMeshBuilder.Mesh(RopewayMeshBuilder.Part.Cabin),
            _ => DragLiftMeshes.Rope(),
        });
        bool drag = LiftBoarding.IsDrag(line);
        var bar = drag ? Instance(DragLiftMeshes.Piece(line.Kind, LiftBoarding.Places(line))) : null;
        var scale = line.Kind switch
        {
            RopewayKind.CableCar => line.Small ? SmallCableCarScale : CableCarScale,
            _ => Vector3.One,
        };
        return new Drawn
        {
            Line = line, Main = main, Bar = bar, Box = line.Kind == RopewayKind.TBar ? Instance(DragLiftMeshes.Box()) : null, Scale = scale,
            Rider = drag ? new float[count] : [], Lean = drag ? new float[count] : [], Out = drag ? new float[count] : [],
        };
    }

    public void OnOriginShifted(OriginShift shift)
    {
        Position = Vector3.Zero;
        foreach (var (_, d) in _drawn)
        {
            var box = Bounds(d.Line);
            d.Main.Multimesh.CustomAabb = box;
            if (d.Bar != null) d.Bar.Multimesh.CustomAabb = box;
            if (d.Box != null) d.Box.Multimesh.CustomAabb = box;
            d.Near = true;   // posed this frame, whatever its range
        }
    }

    /// <summary>The line's box in world space, generous: the carriers hang below it and the down side runs beside it.</summary>
    private Aabb Bounds(RopewayLine line)
    {
        var origin = _ground.Origin!;
        var box = new Aabb(origin.ToWorld(line.E[0], line.N[0], line.Alt[0]), Vector3.Zero);
        for (int i = 1; i < line.E.Length; i++) box = box.Expand(origin.ToWorld(line.E[i], line.N[i], line.Alt[i]));
        return box.Grow(15f);
    }

    private void Pose(Drawn d, WorldOrigin origin, double time)
    {
        var line = d.Line;
        if (d.Bar != null) { PoseDrag(d, d.Bar.Multimesh, origin, time); return; }
        var main = d.Main.Multimesh;
        int count = main.InstanceCount;
        var cabins = line.Cabin && d.Near ? LiftCabins.Instance : null;
        for (int i = 0; i < count; i++)
        {
            var (e, n, alt, de, dn, up) = RopewayMotion.Place(line, i, time);
            // near by it is a cabin one walks into, drawn by itself (#2341)
            if (cabins != null && cabins.Has(line.Id, i))
            {
                main.SetInstanceTransform(i, new Transform3D(Basis.Identity.Scaled(Vector3.Zero), origin.ToWorld(e, n, alt)));
                continue;
            }
            var at = origin.ToWorld(e, n, alt);
            var basis = new Basis(Vector3.Up, Mathf.Atan2(-de, dn)).Scaled(d.Scale);
            main.SetInstanceTransform(i, new Transform3D(basis, at));
        }
    }

    /// <summary>
    /// A drag lift's pieces: let down to the thighs' height where one is taken, with a rider leaning forward into its hand as the rope pulls from
    /// ahead (<see cref="HumanMeshBuilder.DragStem"/>); wound in under the cable everywhere else.
    /// </summary>
    private void PoseDrag(Drawn d, MultiMesh pieces, WorldOrigin origin, double time)
    {
        var line = d.Line;
        var at = LiftLoading.Of(line);
        float dt = (float)Math.Clamp(time - d.Posed, 0, 1), tied = DragLiftMeshes.RopeAt(line.Kind);
        d.Posed = time;
        Array.Fill(d.Rider, float.NaN);
        foreach (var rider in FootPlayer.InTree)
            if (rider.LiftLine == line.Id && rider.LiftCarrier >= 0 && rider.LiftCarrier < d.Rider.Length) d.Rider[rider.LiftCarrier] = rider.GlobalPosition.Y;
        LiftPeople.Instance?.Mark(line, d.Rider);
        for (int i = 0; i < d.Rider.Length; i++)
        {
            var (e, n, alt, de, dn, up) = RopewayMotion.Place(line, i, time);
            var cable = origin.ToWorld(e, n, alt);
            bool taken = up && !float.IsNaN(d.Rider[i]);
            d.Lean[i] = taken ? LiftBoarding.Lean(line, at, i, time) : Mathf.MoveToward(d.Lean[i], 0, dt * 2);
            float s = up ? RopewayMotion.Loop(line, i, time) : 0;
            d.Out[i] = taken ? 1 : Mathf.MoveToward(d.Out[i], up && s < at.Load + 2 ? 1 : 0, dt * 1.5f);
            var foot = cable;
            if (taken)
            {
                var (e1, n1, _, _, _) = line.At(s - LiftBoarding.Behind(line, at, i, time));
                foot = origin.ToWorld(e1, n1, alt);
                foot.Y = d.Rider[i] + HumanMeshBuilder.DragBarHeight;
            }
            else if (line.Kind == RopewayKind.RopeTow) foot.Y = cable.Y - tied;   // the handle stands on the rope
            else
            {
                float wound = cable.Y - DragLiftMeshes.BoxLow - 0.05f - tied;
                float down = _ground.TryGetHeight(cable, out float h) ? h + HumanMeshBuilder.DragBarHeight : wound;
                foot.Y = Mathf.Lerp(wound, Mathf.Min(down, wound), d.Out[i]);
            }
            var stem = new Transform3D(new Basis(Vector3.Up, Mathf.Atan2(-de, dn)) * new Basis(Vector3.Right, -HumanMeshBuilder.DragStemLean * d.Lean[i]), foot);
            pieces.SetInstanceTransform(i, stem);
            var knot = stem * new Vector3(0, tied, 0);
            if (d.Lean[i] > 0 && up)
            {
                // the rope goes on in the stem's line to the cable ahead
                float lead = Mathf.Clamp((cable.Y - knot.Y) * Mathf.Tan(HumanMeshBuilder.DragStemLean) + 0.5f, 0.3f, 3f) * d.Lean[i];
                var (e2, n2, alt2, _, _) = line.At(s + lead);
                cable = origin.ToWorld(e2, n2, alt2);
            }
            if (d.Box is { } boxes)
            {
                var hung = new Transform3D(stem.Basis, cable);
                boxes.Multimesh.SetInstanceTransform(i, hung);
                cable = hung * new Vector3(0, -DragLiftMeshes.BoxLow, 0);
            }
            d.Main.Multimesh.SetInstanceTransform(i, DragLiftMeshes.RopeFrame(cable, knot));
        }
    }
}
