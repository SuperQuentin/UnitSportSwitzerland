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
    /// <summary>
    /// Half a moulded cover: its foot open and upright, its long edges and ends rounded inwards to a flat top drawn in by
    /// <see cref="LiftPart.Inset"/>, in <see cref="LiftPart.Panels"/> panels along z with a dark joint between them.
    /// </summary>
    Hood,
}

/// <summary>One solid of a station or a pylon, centred on <paramref name="At"/> (a tube and a ramp too: the middle of their height).</summary>
/// <param name="Solid">Whether bodies meet it.</param>
public readonly record struct LiftPart(LiftShape Shape, Transform3D At, Vector3 Size, LiftSurface Surface, Color Colour, bool Solid)
{
    /// <summary>A <see cref="LiftShape.Frustum"/>'s: how far its top is in from its foot on each side, across and along, m.</summary>
    public Vector2 Inset { get; init; }
    /// <summary>A <see cref="LiftShape.Hood"/>'s panels.</summary>
    public int Panels { get; init; }
    /// <summary>Which face of a hall's room it is (<see cref="LiftHall"/>).</summary>
    public LiftRoom Room { get; init; }
    /// <summary>What it is as a face inside a hall: such parts are in a mesh of their own.</summary>
    public LiftFinish Finish { get; init; }
    /// <summary>Which of its axes (0 to 2) its grain or ribs run along, where not its longest.</summary>
    public int? Along { get; init; }

    /// <summary>Rounded by this at a <see cref="LiftShape.Hood"/>'s edges, in so many steps.</summary>
    public const float Round = 0.24f;
    public const int RoundSteps = 3;

    /// <summary>
    /// A hood's edge from its foot up: how far in on x and on z, and how high over the foot. The first <see cref="RoundSteps"/> + 1 are
    /// the rounding, the last the flat top's edge.
    /// </summary>
    public (float X, float Z, float Y)[] Edge()
    {
        float height = Size.Y, t = 0, turn = 0;
        // the rounding starts at the foot: the corner it replaces is as high over it as the rounding takes
        for (int i = 0; i < 8; i++)
        {
            turn = MathF.Atan2(Inset.X, height - t);
            t = Math.Min(Round * MathF.Tan(turn / 2), height * 0.4f);
        }
        float radius = t / Math.Max(1e-4f, MathF.Tan(turn / 2)), z = Inset.Y / Math.Max(1e-4f, Inset.X);
        var edge = new (float, float, float)[RoundSteps + 2];
        for (int i = 0; i <= RoundSteps; i++)
        {
            float a = turn * i / RoundSteps, x = radius * (1 - MathF.Cos(a));
            edge[i] = (x, x * z, radius * MathF.Sin(a));
        }
        edge[^1] = (Inset.X, Inset.Y, height);
        return edge;
    }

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
    /// <summary>
    /// Written as they look, kept as the shader takes them (linear). In the Cartoon sun a linear 0.55 is already white: the lightest here
    /// stay below it, and concrete shows as a railway platform's top does.
    /// </summary>
    public static readonly Color Steel = C(0.60f, 0.61f, 0.63f), Dark = C(0.29f, 0.30f, 0.32f), Cover = C(0.72f, 0.73f, 0.74f),
        Accent = C(0.72f, 0.13f, 0.11f), Concrete = C(0.49f, 0.49f, 0.50f), Panel = C(0.68f, 0.67f, 0.64f), Pane = C(0.42f, 0.56f, 0.66f),
        Yellow = C(0.93f, 0.72f, 0.10f), Rubber = C(0.16f, 0.16f, 0.17f), Wood = C(0.50f, 0.36f, 0.22f), Worn = C(0.68f, 0.69f, 0.70f), Screen = C(0.35f, 0.58f, 0.65f);

    private static Color C(float r, float g, float b) => new Color(r, g, b).SrgbToLinear();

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

    /// <summary>A moulded cover's half on its foot's middle, up or (<paramref name="hanging"/>) down from it.</summary>
    public void Hood(Vector3 foot, Vector3 size, Vector2 inset, int panels, LiftSurface surface, Color colour, bool hanging)
    {
        // (turned over its length, not mirrored)
        var basis = hanging ? new Basis(Vector3.Left, Vector3.Down, Vector3.Back) : Basis.Identity;
        All.Add(new LiftPart(LiftShape.Hood, new Transform3D(basis, foot + basis.Y * (size.Y / 2)), size, surface, colour, true) { Inset = inset, Panels = panels });
    }

    /// <summary>The colours lifts wear, one a line; linear.</summary>
    public static readonly Color[] Liveries = [new(0.07f, 0.13f, 0.42f), new(0.62f, 0.08f, 0.07f), new(0.05f, 0.27f, 0.20f), new(0.20f, 0.22f, 0.25f), new(0.05f, 0.30f, 0.48f)];
}
