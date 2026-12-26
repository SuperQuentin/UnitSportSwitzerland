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
        public readonly List<int> Who = [];
    }

    private readonly Kind?[] _kinds = new Kind?[Enum.GetValues<RampVehicle>().Length];
    private readonly List<(RampVehicle V, int At)> _seen = [];

    public RampFleet()
    {
        Name = "Fleet";
        SetProcess(false);
    }

    /// <summary>A vehicle more, not to be seen yet: its number.</summary>
    public int Add(RampVehicle v)
    {
        _seen.Add((v, -1));
        return _seen.Count - 1;
    }

    private Kind Of(RampVehicle v)
    {
        if (_kinds[(int)v] is { } had) return had;
        // an airport's extent at once: worked out from its instances it would be anew whenever one moves
        var box = new Aabb(new Vector3(-6000, -200, -6000), new Vector3(12000, 400, 12000));
        var all = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = Mesh(v), InstanceCount = 32, VisibleInstanceCount = 0, CustomAabb = box };
        AddChild(new MultiMeshInstance3D { Name = v.ToString(), Multimesh = all, MaterialOverride = HumanMeshBuilder.Material(), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, CustomAabb = box });
        return _kinds[(int)v] = new Kind { All = all };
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
            _seen[who] = (v, i);
            k.All.SetInstanceTransform(i, at);
            k.All.VisibleInstanceCount = k.Who.Count;
        }
        else k.All.SetInstanceTransform(i, at);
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
            k.All.SetInstanceTransform(i, k.All.GetInstanceTransform(last));
            k.Who[i] = k.Who[last];
            _seen[k.Who[i]] = (v, i);
        }
        k.Who.RemoveAt(last);
        _seen[who] = (v, -1);
        k.All.VisibleInstanceCount = last;
    }

    private static void Grow(Kind k)
    {
        var had = new Transform3D[k.Who.Count];
        for (int i = 0; i < had.Length; i++) had[i] = k.All.GetInstanceTransform(i);
        k.All.InstanceCount *= 2;
        for (int i = 0; i < had.Length; i++) k.All.SetInstanceTransform(i, had[i]);
    }

    private static readonly Dictionary<RampVehicle, ArrayMesh> Meshes = new();

    /// <summary>A vehicle all in one, as it drives, on plain wheels: some milliseconds the first time.</summary>
    public static ArrayMesh Mesh(RampVehicle v)
    {
        lock (Meshes) { if (Meshes.TryGetValue(v, out var made)) return made; }
        var rig = RampRig.Create(v);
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
