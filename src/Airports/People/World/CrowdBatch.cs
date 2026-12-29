using Godot;

namespace UnitSport.Airports.People;

/// <summary>Many copies of one mesh, placed afresh every frame (#2609): the mesh never changes, only where its copies are.</summary>
internal sealed class CrowdBatch
{
    private readonly MultiMesh _multi;
    private readonly MultiMeshInstance3D _node;
    private int _n, _wanted;

    public CrowdBatch(Node3D parent, string name, Mesh mesh, Material look, Aabb bounds, bool tinted, int room)
    {
        _multi = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = tinted, Mesh = mesh, InstanceCount = room, VisibleInstanceCount = 0, CustomAabb = bounds };
        _node = new MultiMeshInstance3D { Name = name, Multimesh = _multi, MaterialOverride = look, Layers = 1u | Terminal.HallLight.Layer, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false };
        parent.AddChild(_node);
    }

    public void Free() => _node.QueueFree();

    public void Begin()
    {
        // (more room makes the whole buffer anew: before anything is placed)
        if (_wanted > _multi.InstanceCount) _multi.InstanceCount = Math.Max(_wanted, _multi.InstanceCount * 2);
        (_n, _wanted) = (0, 0);
    }

    public void Add(in Transform3D at)
    {
        if (++_wanted > _multi.InstanceCount) return;
        _multi.SetInstanceTransform(_n++, at);
    }

    public void Add(in Transform3D at, Color tint)
    {
        if (++_wanted > _multi.InstanceCount) return;
        _multi.SetInstanceTransform(_n, at);
        _multi.SetInstanceColor(_n++, tint);
    }

    private int _shown = -1;

    public int End()
    {
        if (_n != _shown)
        {
            if (_n > 0 != _shown > 0) _node.Visible = _n > 0;
            _multi.VisibleInstanceCount = _shown = _n;
        }
        return _n;
    }
}
