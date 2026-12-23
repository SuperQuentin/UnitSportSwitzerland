using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.Airports.Bridges;

// Plain C# (linked into the unit tests).

/// <summary>A box somebody walks on or against, in its part's frame.</summary>
public readonly record struct BridgeBox(Transform3D At, Vector3 Size)
{
    public static BridgeBox Between(float x0, float y0, float z0, float x1, float y1, float z1) =>
        new(new Transform3D(Basis.Identity, new Vector3(x0 + x1, y0 + y1, z0 + z1) / 2), new Vector3(x1 - x0, y1 - y0, z1 - z0));
}

/// <summary>
/// What of a jet bridge is solid (#424). The walk has no step-up, so every floor meets the next at the very same height, and a corridor's
/// walls stand in the same plane in every tunnel: a part sliding in another shows no edge to whoever walks or stands there.
/// </summary>
public static class BridgeSolids
{
    private const float Thick = 0.3f, Side = 0.15f, Wide = BridgeSize.Walk + Side;
    /// <summary>A round room's wall is this many upright strips; those across an opening are out.</summary>
    public const int Strips = 48;
    private const float Strip = MathF.PI * 2 / Strips;

    /// <summary>Half the angle a room's opening takes of its wall, for half its width.</summary>
    public static float Opening(float half) => MathF.Asin(half / BridgeSize.Drum);

    private static void Corridor(List<BridgeBox> l, Transform3D at, float from, float to, float half = BridgeSize.Walk)
    {
        foreach (var b in new[]
        {
            BridgeBox.Between(-half - Side, -Thick, from, half + Side, 0, to), BridgeBox.Between(-half - Side, BridgeSize.Room, from, half + Side, BridgeSize.Room + Side, to),
            BridgeBox.Between(-half - Side, 0, from, -half, BridgeSize.Room, to), BridgeBox.Between(half, 0, from, half + Side, BridgeSize.Room, to),
        })
            l.Add(new BridgeBox(at * b.At, b.Size));
    }

    public static List<BridgeBox> Tunnel(BridgePlan p)
    {
        var l = new List<BridgeBox>();
        Corridor(l, Transform3D.Identity, 0, p.Tunnel);
        return l;
    }

    /// <summary>A round room's floor and ceiling, round enough to look the same however it is turned, and nowhere past where the tunnel's floor begins.</summary>
    public static List<BridgeBox> Room()
    {
        const int across = 6;
        const float r = BridgeSize.Hinge - 0.01f;
        var l = new List<BridgeBox> { BridgeBox.Between(-2, BridgeSize.Room, -2, 2, BridgeSize.Room + Side, 2) };
        var size = new Vector3(2 * r * MathF.Sin(MathF.PI / across / 2), Thick, 2 * r * MathF.Cos(MathF.PI / across / 2));
        for (int i = 0; i < across; i++) l.Add(new BridgeBox(new Transform3D(new Basis(Vector3.Up, MathF.PI * i / across), new Vector3(0, -Thick / 2, 0)), size));
        return l;
    }

    /// <summary>What turns with an opening of a round room, z out through it: the level floor to where the tunnel's begins, and the wall's two edges.</summary>
    public static List<BridgeBox> Doorway(float half = BridgeSize.Walk)
    {
        var l = new List<BridgeBox> { BridgeBox.Between(-half - Side, -Thick, 0, half + Side, 0, BridgeSize.Hinge) };
        foreach (int side in new[] { -1, 1 }) l.Add(Upright(side * (Opening(half) + Strip * 0.6f), Strip * 1.2f));
        return l;
    }

    /// <summary>One strip of a round room's wall, by its number: 0 is ahead (z), and on round toward x.</summary>
    public static BridgeBox Wall(int strip) => Upright(strip * Strip, Strip);

    private static BridgeBox Upright(float angle, float takes)
    {
        const float r = BridgeSize.Drum + 0.06f;
        var turn = new Basis(Vector3.Up, angle);
        return new BridgeBox(new Transform3D(turn, turn * new Vector3(0, BridgeSize.Room / 2, r)), new Vector3(2 * r * MathF.Tan(takes / 2) + 0.01f, BridgeSize.Room, 0.12f));
    }

    /// <summary>Whether a strip of the wall stands, with an opening of half that width at an angle (about up, from ahead).</summary>
    public static bool Stands(int strip, float opening, float half = BridgeSize.Walk) => MathF.Abs(BridgeMotion.Wrap(strip * Strip - opening)) >= Opening(half) + Strip / 2;

    /// <summary>The cab before its round room, to the front edge; its shutter not.</summary>
    public static List<BridgeBox> Front()
    {
        var l = new List<BridgeBox>();
        Corridor(l, Transform3D.Identity, 1.2f, BridgeSize.Front);
        return [l[0], l[1], Wall(-BridgeSize.Walk - Side, -BridgeSize.Walk), Wall(BridgeSize.Walk, BridgeSize.Walk + Side), .. Doorway().GetRange(1, 2)];
        static BridgeBox Wall(float a, float b) => BridgeBox.Between(a, 0, BridgeSize.Hinge, b, BridgeSize.Room, BridgeSize.Front);
    }

    public static BridgeBox Shutter() => BridgeBox.Between(-BridgeSize.Walk, 0, BridgeSize.Front - 0.08f, BridgeSize.Walk, BridgeSize.Room, BridgeSize.Front);

    /// <summary>Out of the cab onto the aircraft's floor, there while the flap is down: the flap, and the hood's sides.</summary>
    public static List<BridgeBox> Step()
    {
        const float run = BridgeSize.Flap, drop = BridgeSize.FlapDrop;
        float length = MathF.Sqrt(run * run + drop * drop), angle = MathF.Atan2(drop, run);
        var tilt = new Basis(Vector3.Right, angle);
        return
        [
            new BridgeBox(new Transform3D(tilt, new Vector3(0, 0, BridgeSize.Front)) * new Transform3D(Basis.Identity, new Vector3(0, -0.02f, length / 2)), new Vector3(2 * BridgeSize.Walk, 0.04f, length)),
            BridgeBox.Between(-Wide, -0.1f, BridgeSize.Front, -BridgeSize.Walk, 2.1f, BridgeSize.Front + 0.2f),
            BridgeBox.Between(BridgeSize.Walk, -0.1f, BridgeSize.Front, Wide, 2.1f, BridgeSize.Front + 0.2f),
        ];
    }

    /// <summary>The fixed link in the building's frame, from the gate's door to the rotunda's floor.</summary>
    public static List<BridgeBox> Link(BridgePlan p)
    {
        var l = new List<BridgeBox>();
        const float w = BridgeSize.Walk;
        var door = BridgeParts.Level(p.DoorAt, p.DoorY, p.DoorOut);
        if (p.Turn == 0) Corridor(l, door, -0.05f, BridgeSize.Landing);
        else
        {
            // the landing's room: open to the gate behind and to the link at one side
            var way = p.LinkOut;
            float end = p.Off + w, side = new Vector2(door.Basis.X.X, door.Basis.X.Z).Dot(way) > 0 ? 1 : -1;
            void Add(BridgeBox b) => l.Add(new BridgeBox(door * b.At, b.Size));
            Add(BridgeBox.Between(-w - Side, -Thick, -0.05f, w + Side, 0, end + Side));
            Add(BridgeBox.Between(-w - Side, BridgeSize.Room, -0.05f, w + Side, BridgeSize.Room + Side, end + Side));
            Add(BridgeBox.Between(-w - Side, 0, end, w + Side, BridgeSize.Room, end + Side));
            Add(BridgeBox.Between(Math.Min(-side * w, -side * (w + Side)), 0, 0, Math.Max(-side * w, -side * (w + Side)), BridgeSize.Room, end));
            if (p.Off - w > 0.05f) Add(BridgeBox.Between(Math.Min(side * w, side * (w + Side)), 0, 0, Math.Max(side * w, side * (w + Side)), BridgeSize.Room, p.Off - w));
        }
        var flight = BridgeParts.Level(p.FlightAt, p.DoorY, p.LinkOut);
        float level = p.Run + p.Level;
        if (p.Run > 0.01f)
        {
            float length = MathF.Sqrt(p.Run * p.Run + p.Rise * p.Rise);
            var slope = new Transform3D(new Basis(Vector3.Right, -MathF.Atan2(p.Rise, p.Run)), Vector3.Zero);
            l.Add(new BridgeBox(flight * slope * new Transform3D(Basis.Identity, new Vector3(0, -Thick / 2, length / 2)), new Vector3(2 * Wide, Thick, length)));
            float lo = Math.Min(0, p.Rise), hi = Math.Max(0, p.Rise) + BridgeSize.Room;
            foreach (int s in new[] { -1, 1 })
            {
                var b = BridgeBox.Between(Math.Min(s * w, s * Wide), lo, 0, Math.Max(s * w, s * Wide), hi, p.Run);
                l.Add(new BridgeBox(flight * b.At, b.Size));
            }
        }
        if (p.Level > 0.01f) Corridor(l, BridgeParts.Level(p.FlightAt + p.LinkOut * p.Run, p.RotundaY, p.LinkOut), 0, level - p.Run);
        return l;
    }
}
