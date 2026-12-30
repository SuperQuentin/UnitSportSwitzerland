using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Styles;

namespace UnitSport.Airports.Terminal;

/// <summary>
/// What a terminal's outside and its jet bridges' wear in the realistic styles (<c>shaders/real_outside.gdshader</c>, #3533) over the
/// figures' paint their meshes carry, which Cartoon and PS1 go on drawing. Put on and taken off as the style is changed. Main thread.
/// </summary>
internal static class OutsideLook
{
    private static ShaderMaterial? _walls, _halls;
    private static readonly List<(WeakReference<GeometryInstance3D> Node, bool Panes)> Worn = [];
    private static bool _real;

    /// <summary>Dresses <paramref name="node"/>, now and whenever the style changes. <paramref name="panes"/>: the glass of halls not built yet.</summary>
    public static T Wear<T>(T node, bool panes = false) where T : GeometryInstance3D
    {
        Keep();
        Worn.RemoveAll(w => !w.Node.TryGetTarget(out var n) || !GodotObject.IsInstanceValid(n));
        Worn.Add((new(node), panes));
        if (_real) node.MaterialOverride = Look(panes);
        return node;
    }

    /// <summary>Once a frame: the style as it is now.</summary>
    public static void Keep()
    {
        if (_real == StyleKit.Realistic) return;
        _real = !_real;
        foreach (var (weak, panes) in Worn)
            if (weak.TryGetTarget(out var n) && GodotObject.IsInstanceValid(n)) n.MaterialOverride = _real ? Look(panes) : null;
    }

    private static ShaderMaterial Look(bool panes)
    {
        _walls ??= StyleKit.Own("res://shaders/real_outside.gdshader");
        if (!panes) return _walls;
        if (_halls == null) (_halls = StyleKit.Own("res://shaders/real_outside.gdshader")).SetShaderParameter("halls", 1f);
        return _halls;
    }
}
