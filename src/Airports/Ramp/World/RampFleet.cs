using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Avatar;

namespace UnitSport.Airports.Ramp;

/// <summary>
/// An airport's ramp vehicles as they are seen from afar (#2818): one plain mesh a kind, all of a kind drawn at once wherever they are. Only what moved
/// is written. Near the camera a <see cref="RampRig"/> takes a vehicle's place.
/// </summary>
public partial class RampFleet : Node3D
{
    private sealed class Kind
    {
        public required MultiMesh All;
        public required MultiMeshInstance3D Node;
        public readonly List<int> Who = [];
        /// <summary>What the engine has: asking it for them would wait for the drawing.</summary>
        public readonly List<Transform3D> At = [];
    }

    private readonly Kind?[] _kinds = new Kind?[Enum.GetValues<RampVehicle>().Length];
    private readonly List<(RampVehicle V, int At)> _seen = [];

    private readonly bool _shadows;

    public RampFleet(bool shadows = false)
    {
        Name = shadows ? "FleetNear" : "Fleet";
        _shadows = shadows;
        SetProcess(false);
    }

    /// <summary>A vehicle more, not to be seen yet: its number.</summary>
    public int Add(RampVehicle v)
    {
        _seen.Add((v, -1));
        return _seen.Count - 1;
    }

    private readonly List<MultiMeshInstance3D> _nodes = [];
    private Aabb _box = new(new Vector3(-6000, -200, -6000), new Vector3(12000, 400, 12000));

    /// <summary>All of these are within so many metres of the eye: the shadows' depth is spread over no more than that.</summary>
    public void Around(Vector3 eye, float within)
    {
        if (_box.Size.X < 6000 && _box.GetCenter().DistanceTo(eye) < 50) return;
        _box = new Aabb(eye - new Vector3(within, 60, within), new Vector3(2 * within, 120, 2 * within));
        foreach (var n in _nodes) (n.CustomAabb, n.Multimesh.CustomAabb) = (_box, _box);
    }

    private int _made;
    /// <summary>One kind's mesh and node more; false: all there are of those added are there.</summary>
    public bool Make()
    {
        while (_made < _seen.Count && _kinds[(int)_seen[_made].V] != null) _made++;
        if (_made >= _seen.Count) return false;
        Of(_seen[_made].V);
        return true;
    }

    private Kind Of(RampVehicle v)
    {
        if (_kinds[(int)v] is { } had) return had;
        // one box for good: worked out from its instances it would be anew whenever one moves
        var box = _box;
        var all = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = Mesh(v), InstanceCount = 128, VisibleInstanceCount = 0, CustomAabb = box };
        var node = new MultiMeshInstance3D { Name = v.ToString(), Multimesh = all, MaterialOverride = HumanMeshBuilder.Material(), CastShadow = _shadows ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off, CustomAabb = box, Visible = false };
        AddChild(node);
        _nodes.Add(node);
        return _kinds[(int)v] = new Kind { All = all, Node = node };
    }

    public void Put(int who, in Transform3D at)
    {
        var (v, i) = _seen[who];
        var k = Of(v);
        if (i < 0)
        {
            i = k.Who.Count;
            if (i >= k.All.InstanceCount) Grow(k);
            k.Who.Add(who);
            k.At.Add(at);
            _seen[who] = (v, i);
            k.All.SetInstanceTransform(i, at);
            k.All.VisibleInstanceCount = k.Who.Count;
            if (i == 0) k.Node.Visible = true;
        }
        else { k.At[i] = at; k.All.SetInstanceTransform(i, at); }
    }

    public void Hide(int who)
    {
        var (v, i) = _seen[who];
        if (i < 0) return;
        var k = _kinds[(int)v]!;
        // the last one takes its place
        int last = k.Who.Count - 1;
        if (i != last)
        {
            k.All.SetInstanceTransform(i, k.At[i] = k.At[last]);
            k.Who[i] = k.Who[last];
            _seen[k.Who[i]] = (v, i);
        }
        k.Who.RemoveAt(last);
        k.At.RemoveAt(last);
        _seen[who] = (v, -1);
        k.All.VisibleInstanceCount = last;
        if (last == 0) k.Node.Visible = false;
    }

    private static void Grow(Kind k)
    {
        k.All.InstanceCount *= 2;
        for (int i = 0; i < k.At.Count; i++) k.All.SetInstanceTransform(i, k.At[i]);
    }

    private static readonly Dictionary<RampVehicle, ArrayMesh> Meshes = new();

    /// <summary>A vehicle all in one, as it drives, on plain wheels: some milliseconds the first time.</summary>
    public static ArrayMesh Mesh(RampVehicle v)
    {
        lock (Meshes) { if (Meshes.TryGetValue(v, out var made)) return made; }
        var rig = RampRig.Create(v, plain: true);
        var tool = new SurfaceTool();
        tool.Begin(Godot.Mesh.PrimitiveType.Triangles);
        void Take(Node3D n, Transform3D at)
        {
            if (!n.Visible) return;
            if (n is MeshInstance3D { Mesh: { } mesh })
            {
                mesh = RampModels.Plain(mesh);
                for (int i = 0; i < mesh.GetSurfaceCount(); i++) tool.AppendFrom(mesh, i, at);
            }
            foreach (var c in n.GetChildren()) if (c is Node3D child) Take(child, at * child.Transform);
        }
        Take(rig, Transform3D.Identity);
        rig.Free();
        var all = tool.Commit();
        lock (Meshes) return Meshes[v] = all;
    }

    [Core.Showcase("Airport")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseFar()
    {
        foreach (var v in Enum.GetValues<RampVehicle>())
            yield return ($"Ramp, from afar: {v}", () => new MeshInstance3D { Mesh = Mesh(v), MaterialOverride = HumanMeshBuilder.Material() });
    }
}
