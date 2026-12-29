using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Avatar;

namespace UnitSport.World.Ropeways;

/// <summary>
/// The room of a gondola's or a cable car's cabin (#2341), what its model and its deck are both built from. In the cabin's
/// own frame: the origin on the floor's middle, −Z the way it faces, +X its right, m.
/// </summary>
/// <param name="HalfWidth">Half its outside width; the station's platform ends 0.1 m past it.</param>
/// <param name="Height">Floor to ceiling.</param>
/// <param name="DoorHalf">Half the way in, in the middle of one side.</param>
/// <param name="DoorSide">1: the door is on its right, −1: on its left. Always the platform's side.</param>
/// <param name="Bench">How deep the bench along either end is; 0: everybody stands.</param>
/// <param name="Hang">The floor below the cable.</param>
public readonly record struct CabinShape(float HalfWidth, float HalfLength, float Height, float DoorHalf, int DoorSide, float Bench, float Hang)
{
    public const float Wall = 0.06f, DoorHeight = 2.0f, BenchHeight = 0.45f;
    /// <summary>From the cabin's side to the platform's edge, and how far over it the sill reaches.</summary>
    public const float Gap = 0.1f, Sill = 0.12f;
    /// <summary>The doors let a walker through from this far open.</summary>
    public const float Passable = 0.6f;

    /// <summary>
    /// The cabin of carrier <paramref name="i"/>. A gondola turns left at both ends, so its platform is always on its right; a
    /// cable car's cabins face up the line on two tracks, each with its platform on the outside, or both with the one between them (<see cref="RopewayLine.Island"/>).
    /// </summary>
    public static CabinShape Of(RopewayLine line, int i)
    {
        if (line.Shuttle)
        {
            int side = i == 1 != line.Island ? -1 : 1;
            return line.Small ? new(1.0f, 1.3f, 2.2f, 0.45f, side, 0, line.Hang) : new(2.0f, 2.1f, 2.4f, 0.75f, side, 0, line.Hang);
        }
        float half = Math.Clamp(0.55f + 0.05f * line.Seats, 0.75f, 1.3f);
        // knees and a walker between the two benches
        return new(0.95f, half, 2.08f, 0.42f, 1, Math.Min(0.42f, half - Wall - 0.42f), line.Hang);
    }

    /// <summary>What a walker meets at it and in it. Door 0 is its one door, with a sill over the gap to the platform while open.</summary>
    public VehicleDeck Deck()
    {
        var boxes = new List<DeckBox>();
        void Box(float x0, float x1, float y0, float y1, float z0, float z1, DeckPart part = DeckPart.Solid, int door = -1) =>
            boxes.Add(new DeckBox(new Vector3((x0 + x1) / 2, (y0 + y1) / 2, (z0 + z1) / 2),
                new Vector3(MathF.Abs(x1 - x0), y1 - y0, MathF.Abs(z1 - z0)), Basis.Identity, part, door));
        float w = HalfWidth, l = HalfLength, h = Height, inX = w - Wall, inZ = l - Wall, s = DoorSide;
        Box(-w, w, -0.12f, 0, -l, l);
        Box(-w, w, h, h + 0.12f, -l, l);
        Box(-w, w, 0, h, -l, -inZ);
        Box(-w, w, 0, h, inZ, l);
        Box(-s * w, -s * inX, 0, h, -inZ, inZ);
        Box(s * inX, s * w, 0, h, -inZ, -DoorHalf);
        Box(s * inX, s * w, 0, h, DoorHalf, inZ);
        Box(s * inX, s * w, DoorHeight, h, -DoorHalf, DoorHalf);
        Box(s * inX, s * w, 0, DoorHeight, -DoorHalf, DoorHalf, DeckPart.DoorShut, 0);
        Box(s * (w - 0.01f), s * (w + Gap + Sill), -0.1f, 0, -DoorHalf, DoorHalf, DeckPart.DoorStep, 0);
        if (Bench > 0)
        {
            Box(-inX, inX, 0, BenchHeight, -inZ, -inZ + Bench);
            Box(-inX, inX, 0, BenchHeight, inZ - Bench, inZ);
        }
        return new VehicleDeck(0, boxes.ToArray(), new Aabb(new Vector3(-w, -0.1f, -l), new Vector3(2 * w, h + 0.1f, 2 * l)), Poles());
    }

    /// <summary>
    /// How far behind one another two of these follow without touching, along a rail that turns with this radius, m: on the
    /// turn their inner corners come together first. With the racks on their ends and a gap.
    /// </summary>
    public float Room(float radius)
    {
        float half = HalfLength + 0.15f;
        return MathF.Max(2 * half, 2 * radius * MathF.Atan(half / MathF.Max(0.1f, radius - HalfWidth)));
    }

    /// <summary>What a standing passenger holds, on the floor plan (x, z).</summary>
    public Vector2[] Poles() => Bench > 0 ? [] : [new(-0.8f * DoorSide, -0.95f), new(-0.8f * DoorSide, 0.95f)];
}
