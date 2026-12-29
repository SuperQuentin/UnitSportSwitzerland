using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.World.Ropeways;

public enum LiftShape : byte
{
    Box,
    /// <summary>An upright tube, <c>Size</c> = (radius at the foot, height, radius at the top).</summary>
    Tube,
    /// <summary>A ramp, <c>Size</c> = (width, drop, length): solid under a top that falls towards +z to nothing.</summary>
    Ramp,
    /// <summary>A box whose top is drawn in by <see cref="LiftPart.Inset"/> on each side (out, where negative).</summary>
    Frustum,
}

/// <summary>One solid of a station or a pylon, centred on <paramref name="At"/> (a tube and a ramp too: the middle of their height).</summary>
/// <param name="Solid">Whether bodies meet it.</param>
public readonly record struct LiftPart(LiftShape Shape, Transform3D At, Vector3 Size, LiftSurface Surface, Color Colour, bool Solid)
{
    /// <summary>A <see cref="LiftShape.Frustum"/>'s: how far its top is in from its foot on each side, across and along, m.</summary>
    public Vector2 Inset { get; init; }

    /// <summary>Its box in the axes it stands in.</summary>
    public Aabb Box
    {
        get
        {
            var half = Shape == LiftShape.Tube ? new Vector3(Math.Max(Size.X, Size.Z), Size.Y / 2, Math.Max(Size.X, Size.Z)) : (Size + new Vector3(Math.Max(0, -Inset.X), 0, Math.Max(0, -Inset.Y)) * 2) / 2;
            var b = At.Basis;
            var reach = new Vector3(
                Math.Abs(b.X.X) * half.X + Math.Abs(b.Y.X) * half.Y + Math.Abs(b.Z.X) * half.Z,
                Math.Abs(b.X.Y) * half.X + Math.Abs(b.Y.Y) * half.Y + Math.Abs(b.Z.Y) * half.Z,
                Math.Abs(b.X.Z) * half.X + Math.Abs(b.Y.Z) * half.Y + Math.Abs(b.Z.Z) * half.Z);
            return new Aabb(At.Origin - reach, reach * 2);
        }
    }
}

/// <summary>A list of <see cref="LiftPart"/> being put together. Godot maths only: what stands where is unit-tested.</summary>
public sealed class LiftParts
{
    public static readonly Color Steel = new(0.46f, 0.48f, 0.50f), Dark = new(0.20f, 0.21f, 0.23f), Cover = new(0.86f, 0.87f, 0.88f),
        Accent = new(0.72f, 0.13f, 0.11f), Concrete = new(0.36f, 0.355f, 0.34f), Panel = new(0.56f, 0.54f, 0.49f), Pane = new(0.42f, 0.56f, 0.66f),
        Yellow = new(0.93f, 0.72f, 0.10f), Rubber = new(0.10f, 0.10f, 0.11f), Wood = new(0.50f, 0.36f, 0.22f);

    public readonly List<LiftPart> All = new();

    public void Box(Vector3 centre, Vector3 size, LiftSurface surface, Color colour, bool solid = true, float yaw = 0)
    {
        if (size.X > 0 && size.Y > 0 && size.Z > 0)
            All.Add(new LiftPart(LiftShape.Box, new Transform3D(new Basis(Vector3.Up, yaw), centre), size, surface, colour, solid));
    }

    /// <summary>A box between two corners.</summary>
    public void Between(Vector3 a, Vector3 b, LiftSurface surface, Color colour, bool solid = true) => Box((a + b) / 2, (b - a).Abs(), surface, colour, solid);

    /// <summary>A round post from its foot up.</summary>
    public void Post(Vector3 foot, float height, float radius, LiftSurface surface, Color colour, bool solid = true, float? top = null) =>
        All.Add(new LiftPart(LiftShape.Tube, new Transform3D(Basis.Identity, foot + new Vector3(0, height / 2, 0)), new Vector3(radius, height, top ?? radius), surface, colour, solid));

    /// <summary>A round bar between two points.</summary>
    public void Bar(Vector3 a, Vector3 b, float radius, LiftSurface surface, Color colour, bool solid = false)
    {
        var along = b - a;
        float length = along.Length();
        if (length < 1e-3f) return;
        var y = along / length;
        var x = (Math.Abs(y.Y) > 0.9f ? Vector3.Right : Vector3.Up).Cross(y).Normalized();
        All.Add(new LiftPart(LiftShape.Tube, new Transform3D(new Basis(x, y, x.Cross(y)), (a + b) / 2), new Vector3(radius, length, radius), surface, colour, solid));
    }

    /// <summary>A ramp from the middle of its top edge, going down along a flat unit direction.</summary>
    public void Ramp(Vector3 top, Vector3 down, float width, float drop, float length, LiftSurface surface, Color colour)
    {
        var z = down;
        All.Add(new LiftPart(LiftShape.Ramp, new Transform3D(new Basis(Vector3.Up.Cross(z), Vector3.Up, z), top + z * (length / 2) - new Vector3(0, drop / 2, 0)),
            new Vector3(width, drop, length), surface, colour, true));
    }

    /// <summary>A box whose top is drawn in (or out) by <paramref name="inset"/> m on each side, across and along.</summary>
    public void Frustum(Vector3 centre, Vector3 size, Vector2 inset, LiftSurface surface, Color colour, bool solid = true) =>
        All.Add(new LiftPart(LiftShape.Frustum, new Transform3D(Basis.Identity, centre), size, surface, colour, solid) { Inset = inset });

    /// <summary>The colours lifts wear, one a line.</summary>
    public static readonly Color[] Liveries = [new(0.07f, 0.13f, 0.42f), new(0.62f, 0.08f, 0.07f), new(0.05f, 0.27f, 0.20f), new(0.20f, 0.22f, 0.25f), new(0.05f, 0.30f, 0.48f)];
}
