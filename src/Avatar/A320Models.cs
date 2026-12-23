using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;

namespace UnitSport.Avatar;

/// <summary>
/// The whole A320 once per tail colour (#2645), for an airport's many: meshed off the main thread, and a copy with the same meshes always
/// made ahead there for the next one who asks. Main thread only, but for the making itself.
/// </summary>
public static class A320Models
{
    /// <summary>One colour's: the model itself, never shown, and the next copy of it.</summary>
    private sealed class Paint
    {
        public required Task<Node3D> Model, Next;
    }

    private static readonly Dictionary<uint, Paint> Made = new();
    private static (Aabb Lower, Aabb Upper)? _bounds;

    /// <summary>What a shot hits of it, measured where it was meshed: reading a mesh back from the renderer takes tens of ms.</summary>
    public static (Aabb Lower, Aabb Upper)? Bounds => _bounds;

    /// <summary>Whether one in this colour can be had at once; if not, it is on its way.</summary>
    public static bool Ready(Color tail)
    {
        if (Made.TryGetValue(tail.ToArgb32(), out var made)) return made.Next.IsCompleted;
        // the materials they all share, before two threads want the first
        HumanMeshBuilder.FigureMaterial();
        CarRig.GlassMaterial();
        var model = UnitSport.Airports.Terminal.TerminalBuilding.Aside(() => Mesh(tail));
        Made[tail.ToArgb32()] = new Paint { Model = model, Next = model.ContinueWith(static m => Copy(m.Result), TaskScheduler.Default) };
        return false;
    }

    /// <summary>A model in this colour, the caller's own; null while there is none.</summary>
    public static Node3D? Take(Color tail)
    {
        // (a client is told of a body when it stands there: the last milliseconds of a copy are waited for, a meshing is not)
        if (!Ready(tail) && (!Made[tail.ToArgb32()].Model.IsCompletedSuccessfully || Core.RenderGate.Active)) return null;
        var made = Made[tail.ToArgb32()];
        if (made.Model.IsFaulted || made.Next.IsFaulted) return null;
        var one = made.Next.Result;
        var model = made.Model.Result;
        made.Next = UnitSport.Airports.Terminal.TerminalBuilding.Aside(() => Copy(model));
        return one;
    }

    private static Node3D Copy(Node3D model)
    {
        using var gate = Core.RenderGate.Hold();
        return (Node3D)model.Duplicate(0);
    }

    private static Node3D Mesh(Color tail)
    {
        using var gate = Core.RenderGate.Hold();
        using var kept = MeshBounds.Keep();
        var model = A320MeshBuilder.Build(tail);
        _bounds ??= MeshBounds.Split(model, Player.Hurtbox.Cut);
        return model;
    }

    /// <summary>Lets go of them all: those drawn keep their meshes.</summary>
    public static void Clear()
    {
        foreach (var made in Made.Values)
        {
            var model = made.Model;
            made.Next.ContinueWith(next =>
            {
                if (next.IsCompletedSuccessfully) next.Result.Free();
                if (model.IsCompletedSuccessfully) model.Result.Free();
            }, TaskScheduler.Default);
        }
        Made.Clear();
    }
}
