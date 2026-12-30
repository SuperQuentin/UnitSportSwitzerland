using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Airports.Terminal;
using UnitSport.Core;
using UnitSport.Player;
using UnitSport.Styles;
using UnitSport.Terrain;

namespace UnitSport.World.Ropeways;

/// <summary>
/// The boarding places near the camera (#3383): gates, loading carpets, the boards on the snow, and the safety bars of the
/// chairs people ride, and the chairs' bubbles. All of it by the lift's own time (<see cref="LiftBoarding"/>), so it is the same on every peer. Shut
/// gates are solid. Nothing is built or allocated per frame.
/// </summary>
public partial class LiftBoardingLayer : Node3D, IOriginShiftAware
{
    /// <summary>How near the camera a station's gates, and a line's bars, are drawn, m.</summary>
    private const float StationRange = 300f, BarRange = 500f;

    private sealed class Place
    {
        public required RopewayLine Line;
        public required LiftLoading At;
        public required Node3D Root;
        public Node3D[] Arms = [];
        public CollisionShape3D? Shut;
        public Node3D? Ribs;
        public MultiMeshInstance3D? Bars, Bubbles;
        /// <summary>Who rides which chair, a mark each, and the bar each instance was last posed with.</summary>
        public bool[] Taken = [];
        public float Open = -1;
    }

    private readonly RopewayService _service;
    private readonly IWorldGround _ground;
    private readonly ShaderMaterial _material, _station;
    private readonly Dictionary<int, Place> _places = new();
    private readonly HashSet<int> _want = new();
    private readonly List<int> _gone = new();
    private double _sincePoll = double.MaxValue;
    private int _rebuilt;

    public LiftBoardingLayer(RopewayService service, IWorldGround ground)
    {
        Name = "LiftBoardingLayer";
        _service = service;
        _ground = ground;
        _material = StyleKit.Material(MaterialRole.Prop);
        _material.SetShaderParameter("flicker", 0f);
        _station = StyleKit.Material(MaterialRole.Ropeway);
        _station.SetShaderParameter("flicker", 0f);
    }

    public override void _Process(double delta)
    {
        if (_ground.Origin is not { } origin || GetViewport()?.GetCamera3D() is not { } cam) return;
        Position = Vector3.Zero;   // placed in world space, as RopewayLayer's carriers are
        _sincePoll += delta;
        if (_sincePoll >= 1)
        {
            _sincePoll = 0;
            Poll(origin, cam.GlobalPosition);
        }
        foreach (var (_, p) in _places) Move(p, origin);
    }

    private void Poll(WorldOrigin origin, Vector3 camera)
    {
        if (_service.Rebuilt != _rebuilt)
        {
            _rebuilt = _service.Rebuilt;
            Clear();
        }
        var (e, n) = origin.ToLv95(camera);
        _want.Clear();
        foreach (var line in _service.Near(e, n))
        {
            if (!LiftBoarding.Loads(line) || Distance(line, e, n) > BarRange) continue;
            _want.Add(line.Id);
            // the ground first: a boarding place stands on it
            if (!_places.ContainsKey(line.Id) && Make(line, origin) is { } made) _places[line.Id] = made;
            if (_places.TryGetValue(line.Id, out var p)) p.Root.Visible = Ends(line, e, n) < StationRange;
        }
        _gone.Clear();
        foreach (var (id, _) in _places) if (!_want.Contains(id)) _gone.Add(id);
        foreach (int id in _gone)
        {
            Free(_places[id]);
            _places.Remove(id);
        }
    }

    /// <summary>Between two places a line is looked at for how near it is, or how far it reaches, m.</summary>
    private const float Step = 25f;

    /// <summary>From an LV95 point to the nearest of a line's places, flat, to within half a <see cref="Step"/>.</summary>
    private static double Distance(RopewayLine line, double e, double n)
    {
        double best = double.MaxValue;
        for (float s = 0; s < line.Length + Step; s += Step)
        {
            var (le, ln, _, _, _) = line.At(Math.Min(s, line.Length));
            best = Math.Min(best, GlobalPos.HorizontalDistance(le, ln, e, n));
        }
        return best;
    }

    private static double Ends(RopewayLine line, double e, double n)
    {
        double End(Index i)
        {
            var (le, ln) = line.Point(i);
            return GlobalPos.HorizontalDistance(le, ln, e, n);
        }
        return Math.Min(End(0), End(^1));
    }

    private void Clear()
    {
        foreach (var (_, p) in _places) Free(p);
        _places.Clear();
    }

    private static void Free(Place p)
    {
        p.Root.QueueFree();
        p.Bars?.QueueFree();
        p.Bubbles?.QueueFree();
    }

    public void OnOriginShifted(OriginShift shift)
    {
        // rare: everything is placed again in the new world space, now
        Position = Vector3.Zero;
        Clear();
        _sincePoll = double.MaxValue;
    }

    private Place? Make(RopewayLine line, WorldOrigin origin)
    {
        var at = LiftLoading.Of(line);
        int places = LiftBoarding.Places(line);
        bool chair = line.Kind == RopewayKind.Chair;
        if (On(line, false, new LiftSpot(at.Leaf, (at.Waits[0].Up + at.Waits[^1].Up) / 2, 0, -1, 0), origin) is not { } gate
            // on a carpet the board is past its end
            || On(line, false, new LiftSpot(places == 1 ? LiftBoarding.Across(line, 0) : 0, at.Carpet is { } c ? c.Up1 + 0.35f : at.Load, 0, 0, 1), origin) is not { } load
            || On(line, true, new LiftSpot(0, at.Unload - line.Length, 0, 0, 1), origin) is not { } unload) return null;
        var root = new Node3D { Name = $"Boarding_{line.Id}" };
        AddChild(root);
        MeshInstance3D Put(Mesh mesh, Transform3D where, Node3D? on = null)
        {
            var node = new MeshInstance3D { Mesh = mesh, MaterialOverride = _station, Transform = where };
            (on ?? root).AddChild(node);
            return node;
        }
        var p = new Place { Line = line, At = at, Root = root };
        Put(LiftBoardingMeshes.Line(places, false), load);
        Put(LiftBoardingMeshes.Line(places, true), unload);
        if (at.Gated)
        {
            var gates = Put(LiftBoardingMeshes.GatePosts(places), gate);
            p.Arms = new Node3D[places];
            for (int lane = 0; lane < places; lane++)
                p.Arms[lane] = Put(LiftBoardingMeshes.GateArm(), LiftBoardingMeshes.ArmFrame(lane, places, 0), gates);
            var body = new StaticBody3D { Name = "Shut", Position = new Vector3(0, LiftBoardingMeshes.GateHeight / 2, 0) };
            p.Shut = new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(places * LiftBoarding.SeatPitch, LiftBoardingMeshes.GateHeight, 0.08f) } };
            body.AddChild(p.Shut);
            gates.AddChild(body);
        }
        if (at.Carpet is { } belt0 && On(line, false, new LiftSpot(0, belt0.Up0, 0, 0, 1), origin) is { } from
            && On(line, false, new LiftSpot(0, belt0.Up1, 0, 0, 1), origin) is { } to)
        {
            // laid from one end to the other, whatever the ground's slope between
            var along = to.Origin - from.Origin;
            float length = along.Length();
            var bed = new Transform3D(Basis.LookingAt(along / length, Vector3.Up), from.Origin);
            Put(LiftBoardingMeshes.Carpet(places, length), bed);
            var belt = new Node3D { Transform = bed };
            root.AddChild(belt);
            p.Ribs = Put(LiftBoardingMeshes.Ribs(places, length), Transform3D.Identity, belt);
        }
        if (chair)
        {
            int count = RopewayMotion.Count(line);
            Vector3 Cable(float s)
            {
                var (e, n, alt, _, _) = line.At(Math.Min(s, line.Length));
                return origin.ToWorld(e, n, alt);
            }
            var box = new Aabb(Cable(0), Vector3.Zero);
            for (float s = Step; s < line.Length + Step; s += Step) box = box.Expand(Cable(s));
            MultiMeshInstance3D Each(string what, Mesh mesh, Material? material)
            {
                var mm = new MultiMesh
                {
                    TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = mesh, InstanceCount = count,
                    CustomAabb = box.Grow(30f),   // they move every frame
                };
                var node = new MultiMeshInstance3D { Name = $"{what}_{line.Id}", Multimesh = mm, MaterialOverride = material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
                AddChild(node);
                return node;
            }
            p.Bars = Each("Bars", LiftBoardingMeshes.Bar(places), _material);
            p.Taken = new bool[count];
            if (line.Bubble)
            {
                var bubble = LiftBoardingMeshes.Bubble(places);
                bubble.SurfaceSetMaterial(0, _material);   // its frame; the sheet has its own
                p.Bubbles = Each("Bubbles", bubble, null);
            }
        }
        return p;
    }

    /// <summary>What a built station's ground lies over its plan's floor (<see cref="LiftStationParts"/>), m.</summary>
    private const float Laid = 0.03f;

    /// <summary>
    /// A place of one of the line's stations, facing as it says: on the plan's floor at a chairlift, on the snow at a drag lift. Null before the
    /// ground there is loaded.
    /// </summary>
    private Transform3D? On(RopewayLine line, bool top, in LiftSpot spot, WorldOrigin origin)
    {
        var plan = LiftStationPlan.Of(line, top);
        var (e, n, _, de, dn) = plan.InWorld(spot);
        var at = origin.ToWorld(e, n, 0);
        if (!_ground.TryGetHeight(at, out float g)) return null;
        if (plan.Graded) g = plan.Frame(origin, _ground).Origin.Y + plan.Floor + Laid;
        return new Transform3D(new Basis(Vector3.Up, Mathf.Atan2(-de, dn)), at with { Y = g });
    }

    private void Move(Place p, WorldOrigin origin)
    {
        double time = RopewayService.TimeOf(p.Line);
        if (p.Root.Visible)
        {
            float open = p.At.Gated ? LiftBoarding.Gates(p.Line, p.At, time, RopewayService.IsOpen(p.Line)) : 0;
            if (open != p.Open)
            {
                for (int lane = 0; lane < p.Arms.Length; lane++) p.Arms[lane].Transform = LiftBoardingMeshes.ArmFrame(lane, p.Arms.Length, open);
                p.Open = open;
            }
            if (p.Shut != null)
            {
                // it never shuts on somebody standing in it
                bool shut = open < 0.3f && (!p.Shut.Disabled || !AnyoneIn(p.Shut));
                if (p.Shut.Disabled == shut) p.Shut.Disabled = !shut;
            }
            if (p.Ribs != null)
                p.Ribs.Position = new Vector3(0, 0, -TerminalMotion.Phase(time, LiftBoardingMeshes.RibPitch, p.At.Belt) * LiftBoardingMeshes.RibPitch);
        }
        if (p.Bars == null) return;
        Array.Clear(p.Taken);
        foreach (var rider in FootPlayer.InTree)
            if (rider.LiftLine == p.Line.Id && rider.LiftCarrier >= 0 && rider.LiftCarrier < p.Taken.Length) p.Taken[rider.LiftCarrier] = true;
        LiftPeople.Instance?.Mark(p.Line, p.Taken);
        var bars = p.Bars.Multimesh;
        var bubbles = p.Bubbles?.Multimesh;
        for (int i = 0; i < p.Taken.Length; i++)
        {
            var (e, n, alt, de, dn, _) = RopewayMotion.Place(p.Line, i, time);
            float down = p.Taken[i] ? LiftBoarding.Bar(p.Line, p.At, i, time) : 0;
            var chair = new Transform3D(new Basis(Vector3.Up, Mathf.Atan2(-de, dn)), origin.ToWorld(e, n, alt));
            bars.SetInstanceTransform(i, chair * LiftBoardingMeshes.BarFrame(p.Line.Hang, down));
            bubbles?.SetInstanceTransform(i, chair * LiftBoardingMeshes.BubbleFrame(p.Line.Hang, LiftBoarding.Bubble(p.Line, p.At, i, time)));
        }
    }

    /// <summary>Whether a player stands in the gate line.</summary>
    private static bool AnyoneIn(CollisionShape3D gate)
    {
        var into = gate.GlobalTransform.AffineInverse();
        float half = ((BoxShape3D)gate.Shape).Size.X / 2 + 0.4f;
        foreach (var body in FootPlayer.InTree)
        {
            var at = into * body.GlobalPosition;
            if (Math.Abs(at.X) < half && Math.Abs(at.Z) < 0.6f && Math.Abs(at.Y) < 2) return true;
        }
        return false;
    }
}
